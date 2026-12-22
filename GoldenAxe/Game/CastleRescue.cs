// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// for any purpose. The software is provided as is, without warranty of any kind.

using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>Plays the set-6 castle rescue before the parchment map.</summary>
internal static class CastleRescue
{
    private const int ReleaseTick = 302;
    private const int ReunitedAge = 200;
    internal const int FadeTicks = 45;
    internal const int Duration = ReleaseTick + ReunitedAge + 120 + FadeTicks;
    internal const int KingId = -1;
    internal const int PrincessId = -2;

    internal static byte HudOpacity(int tick) =>
        (byte)Math.Round(255 * Math.Clamp(1 - tick / 120.0, 0, 1));

    internal static void Draw(PixelScreenData screen, Game game, ArcadeData data, ArcadeRenderer renderer)
    {
        if (!TryPan(game, data, out var panX, out var panY, out var tick))
            return;
        var chain = Math.Clamp((tick - 150) / 2, 0, 76);
        for (var link = chain - 10; link >= -10; link -= 10)
        {
            Pose(1078, 0x8d, 108, link);
            Pose(1078, 0x8d, 206, link);
        }
        Pose(1076, 0x8d, 105, chain);
        Pose(1077, 0x8d, 203, chain);
        if (renderer.HideLive3DCaptives)
            return;

        foreach (var captive in CaptivePoses(data, tick, panX, panY))
            Pose(captive.Frame, captive.Palette, captive.ScreenX - panX, captive.ScreenY - panY);

        void Pose(int frame, int palette, int x, int y)
        {
            var bounds = data.Frames[frame];
            renderer.Sprite(screen, frame, palette, x + panX - bounds.Ox, y + panY - bounds.Oy, false);
        }
    }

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

    internal static bool Visible(Game game) =>
        game != null && game.AreaIndex == ArcadeData.AreaCount - 1 && !game.IsCamp;

    private static bool TryPan(Game game, ArcadeData data, out int panX, out int panY, out int tick)
    {
        panX = panY = tick = 0;
        if (!Visible(game) || data == null)
            return false;
        tick = game.RescuingCaptives ? game.EndStateTicks : 0;
        var throneCameraX = 4096 - 7 - data.Stops[^1];
        panX = (int)Math.Round(game.ViewCamera.X - throneCameraX);
        if (panX >= ArcadeData.Width)
            return false;
        panY = (int)Math.Round(game.ViewCamera.Y - data.CameraRange(throneCameraX).High);
        return true;
    }

    private static List<CaptivePose> CaptivePoses(ArcadeData data, int tick, int panX, int panY)
    {
        var chain = Math.Clamp((tick - 150) / 2, 0, 76);
        var release = tick - ReleaseTick;
        var poses = new List<CaptivePose>(2);
        if (release < 0)
        {
            poses.Add(Make(data, PrincessId, ActorKind.Princess, 525, 0x5a, 193, 10 + chain, panX, panY, false));
            poses.Add(Make(data, KingId, ActorKind.King, 531, 0x5c, 94, 10 + chain, panX, panY, false));
            return poses;
        }

        var right = release switch
        {
            < 12 => 525, < 18 => 526, < 24 => 527, < 180 => 528 + (release - 24) / 8 % 3,
            < 190 => 536, < ReunitedAge => 537, _ => 538
        };
        var rightX = Math.Max(105, 193 - Math.Max(0, release - 22) / 2);
        poses.Add(Make(data, PrincessId, ActorKind.Princess, right, right == 538 ? 0x5b : 0x5a, rightX,
            Math.Min(166, 151 + release) - data.Frames[right].Height, panX, panY, true));

        var left = release switch { < 12 => 532, < 24 => 533, < ReunitedAge => 534, _ => 535 };
        var leftX = left switch { 532 => 91, 533 => 86, 534 => 79, _ => 81 };
        poses.Add(Make(data, KingId, ActorKind.King, left, 0x5c, leftX,
            Math.Min(180, 154 + release) - data.Frames[left].Height, panX, panY, true));
        return poses;
    }

    private static CaptivePose Make(ArcadeData data, int id, ActorKind kind, int frame, int palette,
        int x, int y, int panX, int panY, bool celebrate) =>
        new(id, kind, frame, palette, x + panX, y + panY, celebrate);

    private readonly record struct CaptivePose(
        int Id, ActorKind Kind, int Frame, int Palette, int ScreenX, int ScreenY, bool Celebrate);
}
