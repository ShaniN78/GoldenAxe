using System;
using System.Linq;

namespace GoldenAxe;

/// <summary>Reads simulation state for rendering. Never mutates <see cref="Game"/>.</summary>
internal static class SceneExtractor
{
    public static SceneSnapshot Extract(Game game, HdDrawLog log)
    {
        var snapshot = new SceneSnapshot
        {
            TickCount = game.TickCount,
            CameraX = game.ViewCamera.X,
            CameraY = game.ViewCamera.Y,
            AreaIndex = game.AreaIndex,
            IsCamp = game.IsCamp,
            SceneShake = log?.SceneShake ?? default
        };
        foreach (var actor in game.Actors.Concat(game.StoneBodies).Concat(game.FadingPickups))
        {
            if (Stage1Environment3D.IsPickup(actor.Kind))
            {
                if (actor.State == FighterState.Gone && actor.PickupTick < 0)
                    continue;
                if (snapshot.Pickups.Exists(p => p.Id == actor.Id))
                    continue;
                var ground = game.Ground(actor.X, actor.Z);
                var drawY = Stage1Environment3D.PickupDrawY(actor.Y, ground, actor.Kind);
                snapshot.Pickups.Add(new PickupSnapshot(actor.Id, actor.Kind, actor.X, actor.Z, actor.Y, ground, drawY));
                continue;
            }
            if (CampScene3D.IsCampfire(actor.Kind))
            {
                if (actor.IsGone || snapshot.Campfires.Exists(f => f.Id == actor.Id))
                    continue;
                snapshot.Campfires.Add(CampScene3D.FromActor(actor, game));
                continue;
            }
            if (actor.State == FighterState.Gone || !Live3DDefeat.ArcadeVisible(actor, game.TickCount))
                continue;
            var steps = actor.Animation.Steps;
            var durations = steps == null ? [] : steps.Select(s => s.Duration).ToArray();
            game.TryGetAttack(actor.Animation.Address, out var attack);
            var mounted = actor.Mount != null;
            var mountId = mounted ? actor.Mount.Id : 0;
            var lift = 0f;
            var facing = actor.Facing;
            var x = actor.X;
            var y = actor.Y;
            var z = actor.Z;
            var state = actor.State;
            if (mounted)
            {
                var mount = actor.Mount;
                facing = mount.Facing;
                x = mount.X;
                y = mount.Y;
                z = mount.Z;
                lift = Live3DMount.SeatLift(mount.Kind, actor.Kind, actor.Palette);
                var (fx, fz) = ObliqueCamera.ArcadeForward(facing, mixamoOrDragon: true);
                var length = MathF.Sqrt(fx * fx + fz * fz);
                if (length > 1e-4f)
                {
                    var offset = Live3DMount.SeatOffsetForward(mount.Kind);
                    x += offset * fx / length;
                    z += offset * fz / length;
                }
                y -= lift;
                if (actor.State != FighterState.Magic)
                    state = mount.State;
            }
            if (Live3DThrowPose.IsOverheadHold(actor))
                y -= Live3DThrowPose.CarryLiftArcade;
            if (game.IsCamp && actor.Kind == ActorKind.Hero)
            {
                var preview = new ActorSnapshot(
                    actor.Id, actor.Kind, actor.Palette, state,
                    x, z, y, game.Ground(x, z), facing,
                    actor.Animation.Address, actor.Animation.Index, actor.Animation.StepTicks,
                    actor.Animation.ScriptTicks, durations,
                    actor.Animation.Current?.Body ?? [0, 0, 0, 0],
                    actor.Flash, true, -1, 0, 0, 0, 0);
                var rest = CampScene3D.HeroRenderOffset(preview);
                x += rest.X;
                z += rest.Z;
                y = game.Ground(x, z);
                if (CampEnvironment3D.IsActive(game))
                    y -= CampEnvironment3D.SleepLift(preview);
            }
            snapshot.Actors.Add(new ActorSnapshot(
                actor.Id, actor.Kind, actor.Palette, state,
                x, z, y, game.Ground(x, z),
                facing,
                actor.Animation.Address, actor.Animation.Index, actor.Animation.StepTicks,
                actor.Animation.ScriptTicks, durations,
                actor.Animation.Current?.Body ?? [0, 0, 0, 0],
                actor.Flash,
                actor.Health > 0 || actor.State is FighterState.Dying or FighterState.Down or FighterState.Collapsing,
                attack != null && attack.Length > 2 ? attack[2] : -1,
                attack != null && attack.Length > 6 ? attack[3] : 0,
                attack != null && attack.Length > 6 ? attack[4] : 0,
                attack != null && attack.Length > 6 ? attack[5] : 0,
                attack != null && attack.Length > 6 ? attack[6] : 0,
                mounted,
                actor.State == FighterState.Petrified,
                lift,
                mountId,
                actor.PetrifiedTick,
                actor.HeldBy?.Id ?? 0,
                actor.CombatKnockback,
                Live3DThrowPose.IsThrowFlight(actor),
                Live3DThrowPose.IsOverheadHold(actor)));
        }
        CastleRescue.AppendCaptives(game, snapshot);
        if (game.RuneChests?.Chest is { } chest)
        {
            snapshot.Chest = new RuneChestSnapshot(
                chest.X, chest.Z, game.Ground(chest.X, chest.Z), chest.Solved, chest.Birthday, game.TickCount,
                game.RuneChests.LidClip, game.RuneChests.LidClipTime, game.RuneChests.OpenTicks,
                game.RuneChests.LidBurstActive);
        }
        return snapshot;
    }
}
