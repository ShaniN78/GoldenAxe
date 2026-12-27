using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>
/// Live 3D visual carry and throw rotation. Grab, lift and landing stay on the arcade simulation.
/// </summary>
internal static class Live3DThrowPose
{
    public const float OverheadPitch = 1.92f;
    public const float LiftFullArcade = 16f;
    public const float FallRecoverArcade = 48f;
    public const float KnightFallRecoverArcade = 104f;
    public const float CarryLiftArcade = 24f;

    public static bool IsKnightCarry(ActorSnapshot actor)
    {
        if (actor.Kind != ActorKind.Hero)
            return false;
        foreach (var hero in HeroDefinition.All)
        {
            if (hero.Palette == actor.Palette)
                return actor.AnimationAddress == hero.ThrownByKnight;
        }
        return false;
    }

    public static bool IsKnightCarry(Fighter actor) =>
        actor.Kind == ActorKind.Hero && actor.Animation.Address == HeroAddress(actor);

    public static bool IsOverheadHold(Fighter actor)
    {
        if (actor.State != FighterState.Held)
            return false;
        if (IsKnightCarry(actor))
            return true;
        if (actor.HeldBy?.State == FighterState.Throwing)
            return true;
        return (actor.HeldBy?.Y ?? actor.Y) - actor.Y > 4.0;
    }

    public static bool IsThrowFlight(Fighter actor)
    {
        if (actor.State != FighterState.Flying || actor.CombatKnockback)
            return false;
        if (actor.Kind == ActorKind.Hero)
            return IsKnightCarry(actor);
        return actor.Moves != null && actor.Animation.Address == actor.Moves.Fly;
    }

    public static float PitchRadians(ActorSnapshot actor)
    {
        if (actor.OverheadHold || actor.State == FighterState.Held && (IsKnightCarry(actor) || actor.Ground - actor.Y > 4.0))
        {
            if (IsKnightCarry(actor))
                return OverheadPitch;
            var lift = Math.Max(0.0, actor.Ground - actor.Y);
            var amount = Math.Clamp((float)lift / LiftFullArcade, 0.55f, 1f);
            return OverheadPitch * amount;
        }

        if (!actor.ThrowFlight || actor.State != FighterState.Flying)
            return 0f;

        var height = Math.Max(0.0, actor.Ground - actor.Y);
        var recover = IsKnightCarry(actor) ? KnightFallRecoverArcade : FallRecoverArcade;
        var remain = Math.Clamp((float)height / recover, 0f, 1f);
        return OverheadPitch * remain;
    }

    public static void Apply(List<PosedPrimitive> posed, float pitch)
    {
        if (posed == null || Math.Abs(pitch) < 0.001f)
            return;

        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
        float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
        foreach (var primitive in posed)
        {
            if (primitive.Positions == null || primitive.Trail)
                continue;
            for (var i = 0; i < primitive.Positions.Length; i += 3)
            {
                minX = Math.Min(minX, primitive.Positions[i]);
                maxX = Math.Max(maxX, primitive.Positions[i]);
                minY = Math.Min(minY, primitive.Positions[i + 1]);
                maxY = Math.Max(maxY, primitive.Positions[i + 1]);
                minZ = Math.Min(minZ, primitive.Positions[i + 2]);
                maxZ = Math.Max(maxZ, primitive.Positions[i + 2]);
            }
        }
        if (!float.IsFinite(minX))
            return;

        var cy = (minY + maxY) * 0.5f;
        var cz = (minZ + maxZ) * 0.5f;
        var c = MathF.Cos(pitch);
        var s = MathF.Sin(pitch);
        foreach (var primitive in posed)
        {
            if (primitive.Positions == null || primitive.Trail)
                continue;
            for (var i = 0; i < primitive.Positions.Length; i += 3)
            {
                var y = primitive.Positions[i + 1] - cy;
                var z = primitive.Positions[i + 2] - cz;
                primitive.Positions[i + 1] = cy + y * c - z * s;
                primitive.Positions[i + 2] = cz + y * s + z * c;
                if (primitive.Normals == null)
                    continue;
                var ny = primitive.Normals[i + 1];
                var nz = primitive.Normals[i + 2];
                primitive.Normals[i + 1] = ny * c - nz * s;
                primitive.Normals[i + 2] = ny * s + nz * c;
            }
        }
    }

    private static int HeroAddress(Fighter actor)
    {
        foreach (var hero in HeroDefinition.All)
        {
            if (hero.Palette == actor.Palette)
                return hero.ThrownByKnight;
        }
        return 0;
    }
}
