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
        foreach (var actor in game.Actors.Concat(game.StoneBodies))
        {
            if (actor.State == FighterState.Gone)
                continue;
            var steps = actor.Animation.Steps;
            var durations = steps == null ? [] : steps.Select(s => s.Duration).ToArray();
            game.TryGetAttack(actor.Animation.Address, out var attack);
            var mounted = actor.Mount != null;
            var lift = mounted ? MountLift(actor.Mount.Kind) : 0f;
            snapshot.Actors.Add(new ActorSnapshot(
                actor.Id, actor.Kind, actor.Palette, actor.State,
                actor.X, actor.Z, actor.Y - lift, game.Ground(actor.X, actor.Z),
                actor.Facing,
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
                lift));
        }
        CastleRescue.AppendCaptives(game, snapshot);
        return snapshot;
    }

    private static float MountLift(ActorKind mount) => mount is ActorKind.BlueDragon or ActorKind.RedDragon ? 28f : 22f;
}
