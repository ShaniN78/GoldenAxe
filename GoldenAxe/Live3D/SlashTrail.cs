using System;
using System.Collections.Generic;
using System.Numerics;

namespace GoldenAxe;

/// <summary>Builds a metallic crescent ribbon that follows the weapon tip through the active slash.</summary>
internal static class SlashTrail
{
    public static bool Active(ActorSnapshot actor, Live3DClip clip, float time)
    {
        if (clip is not (Live3DClip.Slash or Live3DClip.Plunge))
            return false;
        if (actor.Kind == ActorKind.Hero)
        {
            var hero = HeroFor(actor.Palette);
            if (hero != null && (actor.AnimationAddress == hero.Knee || actor.AnimationAddress == hero.Throw ||
                                 Array.IndexOf(hero.Moves.Attacks ?? [], actor.AnimationAddress) == 3))
                return false;
        }
        if (actor.State is FighterState.Grabbing or FighterState.Throwing)
            return false;
        if (actor.Kind is ActorKind.BadBrother or ActorKind.Heninger)
            return false;
        return time >= 0.40f && time <= 0.92f;
    }

    public static PosedPrimitive Build(IReadOnlyList<Vector3> inners, IReadOnlyList<Vector3> tips, bool gold)
    {
        var segments = Math.Min(inners.Count, tips.Count) - 1;
        if (segments < 1)
            return null;

        var positions = new float[(segments + 1) * 2 * 3];
        var normals = new float[positions.Length];
        var uvs = new float[(segments + 1) * 2 * 2];
        var indices = new uint[segments * 12];
        for (var i = 0; i <= segments; i++)
        {
            var inner = inners[i];
            var tip = tips[i];
            var along = tip - inner;
            var next = i < segments ? tips[i + 1] - tips[i] : tips[i] - tips[i - 1];
            var n = Vector3.Cross(along, next);
            if (n.LengthSquared() < 1e-8f)
                n = Vector3.UnitY;
            n = Vector3.Normalize(n);
            Write(positions, i * 2, inner);
            Write(positions, i * 2 + 1, tip);
            Write(normals, i * 2, n);
            Write(normals, i * 2 + 1, n);
            var v = i / (float)Math.Max(1, segments);
            uvs[i * 4] = 0;
            uvs[i * 4 + 1] = v;
            uvs[i * 4 + 2] = 1;
            uvs[i * 4 + 3] = v;
        }

        var cursor = 0;
        for (var i = 0; i < segments; i++)
        {
            uint a = (uint)(i * 2);
            uint b = a + 1;
            uint c = a + 2;
            uint d = a + 3;
            indices[cursor++] = a; indices[cursor++] = b; indices[cursor++] = d;
            indices[cursor++] = a; indices[cursor++] = d; indices[cursor++] = c;
            indices[cursor++] = a; indices[cursor++] = d; indices[cursor++] = b;
            indices[cursor++] = a; indices[cursor++] = c; indices[cursor++] = d;
        }

        var color = gold
            ? new Vector4(1.00f, 0.90f, 0.50f, 0.80f)
            : new Vector4(0.88f, 0.93f, 1.00f, 0.78f);
        return new PosedPrimitive
        {
            Source = new GltfPrimitive
            {
                Positions = positions,
                Normals = normals,
                Uvs = uvs,
                Indices = indices,
                BaseColor = color
            },
            Positions = positions,
            Normals = normals,
            Uvs = uvs,
            BaseColor = color,
            Metal = true,
            Trail = true
        };
    }

    public static float BladeLength(GltfModel weapon, float characterScale)
    {
        if (weapon?.Primitives == null || weapon.Primitives.Count == 0)
            return 22f;
        var src = weapon.Primitives[0];
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        for (var i = 1; i < src.Positions.Length; i += 3)
        {
            minY = Math.Min(minY, src.Positions[i]);
            maxY = Math.Max(maxY, src.Positions[i]);
        }
        return Math.Max(8f, (maxY - minY) * 0.70f * characterScale);
    }

    private static void Write(float[] dest, int index, Vector3 value)
    {
        dest[index * 3] = value.X;
        dest[index * 3 + 1] = value.Y;
        dest[index * 3 + 2] = value.Z;
    }

    private static HeroDefinition HeroFor(int palette)
    {
        foreach (var hero in HeroDefinition.All)
        {
            if (hero.Palette == palette)
                return hero;
        }
        return null;
    }
}
