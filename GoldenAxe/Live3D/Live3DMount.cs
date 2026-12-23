using System;

namespace GoldenAxe;

/// <summary>Saddle attachment for a 3D rider seated on a chicken or dragon.</summary>
internal static class Live3DMount
{
    public static float RiderHeight(ActorKind kind, int palette) => kind switch
    {
        ActorKind.Hero when palette == 0x15 => 34f,
        ActorKind.Hero => 46f,
        ActorKind.Thief => 28f,
        ActorKind.BadBrother => 56f,
        ActorKind.DeathAdder => 58f,
        ActorKind.Longmoan => 48f,
        ActorKind.Knight => 50f,
        _ => 46f
    };

    /// <summary>Hip height of the procedural riding pose, measured on the 46-unit Mixamo hero.</summary>
    public static float SeatedHip(float riderHeight) => riderHeight * (25.1f / 46f);

    public static float SaddleHeight(ActorKind mount) =>
        mount is ActorKind.BlueDragon or ActorKind.RedDragon ? 37f : 34f;

    public static float SeatLift(ActorKind mount, ActorKind riderKind, int riderPalette)
    {
        var lift = SaddleHeight(mount) - SeatedHip(RiderHeight(riderKind, riderPalette));
        return Math.Clamp(lift, 2f, 24f);
    }

    /// <summary>
    /// Offset along the mount's camera-facing forward axis so the rider sits on the saddle.
    /// After the 60° Live 3D yaw, Mixamo +Z points toward the foreground camera, so a pure
    /// arcade-X shift no longer tracks the chicken or dragon spine.
    /// </summary>
    public static float SeatOffsetForward(ActorKind mount) =>
        mount is ActorKind.BlueDragon or ActorKind.RedDragon ? 0f : 0.5f;

    /// <summary>
    /// Chicken Leg tail-whip now lives in the baked Attack clip, so Live 3D no longer
    /// adds a rigid-body yaw on top of the mount and rider.
    /// </summary>
    public static float ExtraYaw(ActorSnapshot actor, SceneSnapshot snapshot)
    {
        _ = actor;
        _ = snapshot;
        return 0f;
    }

    public static int DrawOrder(ActorSnapshot actor)
    {
        if (actor.Mounted)
            return 2;
        if (actor.Kind is ActorKind.Chicken or ActorKind.BlueDragon or ActorKind.RedDragon)
            return 1;
        return 0;
    }
}
