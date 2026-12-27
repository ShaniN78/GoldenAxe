using System;
using System.Collections.Generic;

namespace GoldenAxe;

internal enum Live3DClip
{
    Idle, Walk, Run, Slash, Jump, Hurt, Knockdown, Magic, Ride, Laugh, Sleep, GetUp, Plunge
}

/// <summary>
/// Maps arcade animation scripts onto skeletal clips. Clip time follows script ticks so contact poses land on the hit tick.
/// </summary>
internal sealed class AnimationDriver
{
    public const int LocomotionFadeTicks = 3;

    private readonly Dictionary<int, Live3DClip> m_last = new();
    private readonly Dictionary<int, int> m_fade = new();
    private readonly Dictionary<int, Live3DClip> m_from = new();
    private readonly Dictionary<int, int> m_fadeStart = new();

    public void Reset()
    {
        m_last.Clear();
        m_fade.Clear();
        m_from.Clear();
        m_fadeStart.Clear();
    }

    public static int ClipTicks(ActorSnapshot actor)
    {
        var ticks = 0;
        var durations = actor.StepDurations ?? [];
        var last = Math.Min(actor.AnimationIndex, durations.Length);
        for (var i = 0; i < last; i++)
            ticks += durations[i];
        return ticks + Math.Max(0, actor.StepTicks);
    }

    public static float NormalizedTime(ActorSnapshot actor)
    {
        var skip = SkippedAttackSetupTicks(actor);
        var duration = Math.Max(1, actor.ScriptTicks - skip);
        return Math.Clamp((ClipTicks(actor) - skip) / (float)duration, 0, 1);
    }

    /// <summary>
    /// Ground combos whose first step is a long ready hold start on step 1.
    /// Clip time must ignore that skipped hold or the 3D swing begins mid-arc.
    /// </summary>
    public static int SkippedAttackSetupTicks(ActorSnapshot actor)
    {
        if (actor.AttackContactStep < 0 || actor.StepDurations == null || actor.StepDurations.Length < 2)
            return 0;
        return actor.StepDurations[0] >= 30 ? actor.StepDurations[0] : 0;
    }

    public static Live3DClip SelectClip(ActorSnapshot actor, Moves moves)
    {
        if (actor.Kind is ActorKind.King or ActorKind.Princess)
            return actor.AnimationAddress != 0 ? Live3DClip.Magic : Live3DClip.Idle;
        if (actor.Kind == ActorKind.Villager)
            return SelectVillagerClip(actor);
        if (actor.Mounted)
        {
            if (actor.State == FighterState.Magic)
                return Live3DClip.Magic;
            if (actor.State is FighterState.Down or FighterState.Dying or FighterState.Collapsing or FighterState.Flying or FighterState.StruckByOwnAxe)
                return Live3DClip.Knockdown;
            return Live3DClip.Ride;
        }
        if (actor.State == FighterState.Sleeping)
            return Live3DClip.Sleep;
        if (actor.State is FighterState.GettingUp or FighterState.Emerging)
            return Live3DClip.GetUp;
        if (actor.State == FighterState.Chuckling)
            return Live3DClip.Laugh;
        if (actor.ThrowFlight && actor.State == FighterState.Flying && actor.Ground - actor.Y > 5.0)
            return Live3DClip.Hurt;
        if (actor.State is FighterState.Down or FighterState.Dying or FighterState.Collapsing or FighterState.Flying or FighterState.StruckByOwnAxe or FighterState.Petrified)
            return Live3DClip.Knockdown;
        if (actor.State is FighterState.Hurt or FighterState.Held)
            return Live3DClip.Hurt;
        if (actor.AnimationAddress == Moves.DeathAdderCast)
            return Live3DClip.Magic;
        if (actor.State is FighterState.Jumping or FighterState.Falling or FighterState.Crouching)
        {
            if (IsHeroPlunge(actor))
                return Live3DClip.Plunge;
            if (moves != null && actor.AnimationAddress == moves.JumpAttack)
                return Live3DClip.Slash;
            return Live3DClip.Jump;
        }
        if (actor.State == FighterState.Magic)
            return Live3DClip.Magic;
        if (actor.State is FighterState.Attacking or FighterState.Dashing or FighterState.Grabbing or FighterState.Throwing)
            return Live3DClip.Slash;
        if (moves != null)
        {
            if (actor.AnimationAddress == moves.Run || actor.State is FighterState.Fleeing or FighterState.RunningToPosition)
                return Live3DClip.Run;
            if (actor.AnimationAddress == moves.Walk || actor.AnimationAddress == moves.WalkUp || actor.State == FighterState.Walking)
                return Live3DClip.Walk;
            if (Array.IndexOf(moves.Attacks ?? [], actor.AnimationAddress) >= 0)
                return Live3DClip.Slash;
            if (IsHeroPlunge(actor))
                return Live3DClip.Plunge;
            if (actor.AnimationAddress == moves.Jump || actor.AnimationAddress == moves.JumpAttack)
                return Live3DClip.Jump;
            if (actor.AnimationAddress == moves.Hurt || actor.AnimationAddress == moves.FollowUpHurt)
                return Live3DClip.Hurt;
            if (actor.AnimationAddress == moves.Fly || actor.AnimationAddress == moves.Collapse)
                return Live3DClip.Knockdown;
        }
        if (actor.State == FighterState.Walking)
            return Live3DClip.Walk;
        return Live3DClip.Idle;
    }

    private static Live3DClip SelectVillagerClip(ActorSnapshot actor)
    {
        if (actor.AnimationAddress == 0xa1ae)
            return Live3DClip.Knockdown;
        if (actor.Palette == 0x42)
            return actor.AnimationAddress == 0xa170 ? Live3DClip.Walk : Live3DClip.Knockdown;
        if (actor.Palette == 0x18)
        {
            if (actor.AnimationAddress == 0xa280 || actor.State is FighterState.Attacking)
                return Live3DClip.Slash;
            return Live3DClip.Run;
        }
        if (actor.AnimationAddress is 0xa342 or 0xa35c)
            return Live3DClip.Idle;
        return Live3DClip.Run;
    }

    public static bool IsLocomotion(Live3DClip clip) => clip is Live3DClip.Idle or Live3DClip.Walk or Live3DClip.Run;

    public static string ClipName(Live3DClip clip) => clip switch
    {
        Live3DClip.Walk => "walk",
        Live3DClip.Run => "run",
        Live3DClip.Slash => "slash",
        Live3DClip.Jump => "jump",
        Live3DClip.Hurt => "hurt",
        Live3DClip.Knockdown => "knockdown",
        Live3DClip.Magic => "magic",
        Live3DClip.Ride => "ride",
        Live3DClip.Laugh => "laugh",
        Live3DClip.Sleep => "sleep",
        Live3DClip.GetUp => "getup",
        Live3DClip.Plunge => "plunge",
        _ => "idle"
    };

    internal static bool IsHeroPlunge(ActorSnapshot actor)
    {
        if (actor.Kind != ActorKind.Hero)
            return false;
        foreach (var hero in HeroDefinition.All)
        {
            if (hero.Palette == actor.Palette)
                return actor.AnimationAddress == hero.Plunge;
        }
        return false;
    }

    public (Live3DClip Clip, float WeightFromPrevious) Drive(ActorSnapshot actor, Moves moves, int? tick = null)
    {
        var clip = SelectClip(actor, moves);
        if (!m_last.TryGetValue(actor.Id, out var previous))
        {
            m_last[actor.Id] = clip;
            m_fade[actor.Id] = 0;
            return (clip, 0);
        }

        if (clip != previous)
        {
            var fade = IsLocomotion(previous) && IsLocomotion(clip) ? LocomotionFadeTicks : 0;
            m_from[actor.Id] = previous;
            m_fade[actor.Id] = fade;
            m_fadeStart[actor.Id] = tick.GetValueOrDefault();
            m_last[actor.Id] = clip;
        }

        var remaining = m_fade.GetValueOrDefault(actor.Id);
        if (remaining <= 0)
            return (clip, 0);
        if (tick.HasValue)
        {
            // Paused and repeated presentations of the same simulation tick
            // must sample the same pose. A missed frame must not prolong a fade.
            remaining = Math.Clamp(LocomotionFadeTicks - (tick.Value - m_fadeStart[actor.Id]), 0, LocomotionFadeTicks);
            m_fade[actor.Id] = remaining;
        }
        else
            m_fade[actor.Id] = remaining - 1;
        var weight = remaining / (float)LocomotionFadeTicks;
        return (clip, weight);
    }

    public Live3DClip PreviousClip(int actorId) => m_from.GetValueOrDefault(actorId, Live3DClip.Idle);
}
