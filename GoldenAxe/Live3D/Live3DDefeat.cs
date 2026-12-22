using System;

namespace GoldenAxe;

/// <summary>Classic Golden Axe defeat visibility, freeze, and stone discoloration for Live 3D.</summary>
internal static class Live3DDefeat
{
    public const int StoneFadeTicks = 120;

    public static bool IsLying(ActorSnapshot actor) =>
        actor.State is FighterState.Down or FighterState.Dying or FighterState.Petrified
            or FighterState.Collapsing or FighterState.StruckByOwnAxe
        || actor.Kind == ActorKind.Villager && actor.Palette == 0x42 && actor.AnimationAddress == 0xa1ae;

    public static bool IsLying(Fighter actor) =>
        actor.State is FighterState.Down or FighterState.Dying or FighterState.Petrified
            or FighterState.Collapsing or FighterState.StruckByOwnAxe;

    /// <summary>Matches <see cref="ArcadeRenderer"/> dying blink: hidden when TickCount % 4 &lt; 2.</summary>
    public static bool ArcadeVisible(Fighter actor, int tickCount)
    {
        if (actor.State == FighterState.Gone)
            return false;
        if (actor.State == FighterState.Dying && actor.Kind is not (ActorKind.Fireball or ActorKind.Flame)
            && tickCount % 4 < 2)
            return false;
        return true;
    }

    public static bool ArcadeVisible(ActorSnapshot actor, int tickCount)
    {
        if (actor.State == FighterState.Gone)
            return false;
        if (actor.State == FighterState.Dying && actor.Kind is not (ActorKind.Fireball or ActorKind.Flame)
            && tickCount % 4 < 2)
            return false;
        return true;
    }

    /// <summary>Classic petrify overlays a stone palette that fades in over 120 ticks.</summary>
    public static float StoneAmount(ActorSnapshot actor, int tickCount)
    {
        if (actor.State != FighterState.Petrified && !actor.Stone)
            return 0f;
        var age = Math.Max(0, tickCount - actor.PetrifiedTick);
        return Math.Clamp(age / (float)StoneFadeTicks, 0f, 1f);
    }

    public static int PoseTick(ActorSnapshot actor, int tickCount) =>
        IsLying(actor) && !MixamoAnimator.IsCryingVillager(actor) ? 0 : tickCount;

    public static float PoseTime(ActorSnapshot actor, float time) =>
        IsLying(actor) && !MixamoAnimator.IsCryingVillager(actor) ? 1f : time;
}
