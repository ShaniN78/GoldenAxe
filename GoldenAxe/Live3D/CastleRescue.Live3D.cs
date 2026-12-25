// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// for any purpose. The software is provided as is, without warranty of any kind.

namespace GoldenAxe;

internal static partial class CastleRescue
{
    internal static void AppendCaptives(Game game, SceneSnapshot snapshot)
    {
        if (game?.Data == null || snapshot == null)
            return;
        if (!TryPan(game, game.Data, out var panX, out var panY, out var tick))
            return;
        foreach (var captive in CaptivePoses(game.Data, tick, panX, panY))
        {
            var bounds = game.Data.Frames[captive.Frame];
            var feetX = captive.ScreenX + bounds.Width / 2.0;
            var worldX = feetX + 4096 - game.ViewCamera.X - 8;
            var z = captive.Kind == ActorKind.King ? 4184.0 : 4168.0;
            var ground = game.Ground(worldX, z);
            if (ground is <= 3840 or >= 5248)
            {
                z = 4240;
                ground = game.Ground(worldX, z);
            }
            snapshot.Actors.Add(new ActorSnapshot(
                captive.Id, captive.Kind, captive.Palette,
                captive.Celebrate ? FighterState.Magic : FighterState.Idle,
                worldX, z, ground, ground,
                captive.Kind == ActorKind.King ? 1 : -1,
                captive.Celebrate ? 1 : 0, 0, 0, 1, [1],
                [-bounds.Width / 2, bounds.Width / 2, -bounds.Height, 0],
                0, true, -1, 0, 0, 0, 0));
        }
    }
}
