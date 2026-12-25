using System;

namespace GoldenAxe;

/// <summary>
/// Live 3D Camp presentation: high-res campfire prop, warm fire scale, and a
/// sleep/get-up render offset so the lying hero rests beside the logs.
/// Arcade camp simulation positions stay unchanged.
/// </summary>
internal static class CampScene3D
{
    public const string CampfireModel = "props/campfire.glb";
    public const float CampfireHeightArcade = 22f;
    public const float CampfireDepthBias = 1.5f;
    public const float CampfireMeshRadius = 0.953f;
    public const float CampfireMeshHeight = 1.351f;
    public const float SleepClearanceArcade = 8f;
    /// <summary>
    /// Sleep poses extend ~46 arcade units toward the fire after yaw and camera scale.
    /// The campfire sits 24 units to the hero's right, so the sleeper is drawn left.
    /// </summary>
    public const float SleepOffsetX = -48f;
    public const float SleepOffsetZ = -4f;

    public static bool IsCampfire(ActorKind kind) => kind == ActorKind.Campfire;

    public static float CampfireScale => CampfireHeightArcade / CampfireMeshHeight;

    public static float CampfireRadiusArcade => CampfireMeshRadius * CampfireScale;

    public static float CampfireLightIntensity => 1.62f;

    public static float CampfireLightRadius => 128f;

    public static (double X, double Z) HeroRenderOffset(ActorSnapshot actor) =>
        HeroRenderOffset(actor.Kind, actor.State, actor.State == FighterState.GettingUp
            ? AnimationDriver.NormalizedTime(actor) : 0f);

    public static (double X, double Z) HeroRenderOffset(ActorKind kind, FighterState state, float getUpTime)
    {
        if (kind != ActorKind.Hero)
            return (0, 0);
        if (state == FighterState.Sleeping)
            return (SleepOffsetX, SleepOffsetZ);
        if (state == FighterState.GettingUp)
        {
            var remain = 1f - Math.Clamp(getUpTime, 0f, 1f);
            return (SleepOffsetX * remain, SleepOffsetZ * remain);
        }
        return (0, 0);
    }

    public static CampfireSnapshot FromActor(Fighter fire, Game game)
    {
        var ground = game.Ground(fire.X, fire.Z);
        return new CampfireSnapshot(fire.Id, fire.X, fire.Z, fire.Y, ground);
    }
}
