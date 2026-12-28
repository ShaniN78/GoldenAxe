using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

[Explicit("Writes Camp Live 3D proof frames for the pull request.")]
public class CaptureCampEnvironmentProofTests
{
    [TearDown]
    public void RestoreActorOverlay()
    {
        CampEnvironment3D.Enabled = false;
        Stage1Environment3D.Enabled = false;
    }

    [Test]
    public void CaptureCampSleepingAndThiefFrames()
    {
        Live3DCameraTuner.Reset();
        CampEnvironment3D.Enabled = true;
        Stage1Environment3D.Enabled = true;
        Directory.CreateDirectory("/opt/cursor/artifacts");

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var sleep = new Game(data, startInCamp: true);
        for (var i = 0; i < 10; i++)
            sleep.Tick(default);
        SavePresent(data, sleep, "/opt/cursor/artifacts/camp_3d_sleeping.png");

        var chase = new Game(data, startInCamp: true);
        var controller = new CodedController();
        Game best = chase;
        var bestScore = double.NegativeInfinity;
        for (var i = 0; i < 800; i++)
        {
            chase.Tick(controller.Read(chase));
            if (chase.Hero.State is FighterState.Sleeping or FighterState.GettingUp)
                continue;
            var fire = chase.Actors.FirstOrDefault(a => a.Kind == ActorKind.Campfire && !a.IsGone);
            var thieves = chase.Actors.Where(a => a.Kind == ActorKind.Thief && !a.IsGone).ToArray();
            if (fire == null || thieves.Length == 0)
                continue;
            var nearest = thieves.Min(t => Math.Abs(t.X - fire.X) + Math.Abs(t.Z - fire.Z));
            var heroGap = Math.Abs(chase.Hero.X - fire.X) + Math.Abs(chase.Hero.Z - fire.Z);
            var score = (nearest is > 18 and < 90 ? 40 : 0) + (heroGap < 100 ? 20 : 0)
                + thieves.Length * 8 + Math.Min(i, 400) / 40.0;
            if (score > bestScore)
            {
                bestScore = score;
                best = chase;
            }
            if (score >= 68 && i > 220)
                break;
        }
        SavePresent(data, best, "/opt/cursor/artifacts/camp_3d_thieves.png");
        Assert.That(File.Exists("/opt/cursor/artifacts/camp_3d_sleeping.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/camp_3d_thieves.png"), Is.True);
        Assert.That(best.Hero.State, Is.Not.EqualTo(FighterState.Sleeping));
    }

    [Test]
    public void CaptureLockedCampHeroLeftAndRightBottom()
    {
        Live3DCameraTuner.Reset();
        CampEnvironment3D.Enabled = true;
        Stage1Environment3D.Enabled = true;
        Directory.CreateDirectory("/opt/cursor/artifacts");

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var left = new Game(data, startInCamp: true);
        for (var i = 0; i < 520 && left.Hero.State is FighterState.Sleeping or FighterState.GettingUp; i++)
            left.Tick(default);
        for (var i = 0; i < 80; i++)
            left.Tick(new GameInput(X: -1, Z: -1));
        SavePresent(data, left, "/opt/cursor/artifacts/camp_locked_hero_left.png");

        var right = new Game(data, startInCamp: true);
        for (var i = 0; i < 520 && right.Hero.State is FighterState.Sleeping or FighterState.GettingUp; i++)
            right.Tick(default);
        var controller = new CodedController();
        for (var i = 0; i < 90; i++)
            right.Tick(new GameInput(X: 1, Z: 1));
        for (var i = 0; i < 220; i++)
            right.Tick(controller.Read(right));
        SavePresent(data, right, "/opt/cursor/artifacts/camp_locked_hero_right_bottom.png");

        Assert.That(File.Exists("/opt/cursor/artifacts/camp_locked_hero_left.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/camp_locked_hero_right_bottom.png"), Is.True);
        Assert.That(left.Hero.State, Is.Not.EqualTo(FighterState.Sleeping));
        Assert.That(right.Hero.X, Is.GreaterThan(left.Hero.X + 20),
            "the second proof frame must show the hero farther right than the first");
        Assert.That(right.Hero.Z, Is.GreaterThan(left.Hero.Z + 8),
            "the second proof frame must show the hero farther down the clearing than the first");
    }

    private static void SavePresent(ArcadeData data, Game game, string path)
    {
        var hd = HdPresenter.CreateDefault();
        using var presenter = new Live3DPresenter(hd);
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        var effects = new PresentationEffects();
        effects.Update(game, 1f / 60f, world3D: true);
        presenter.Lighting = effects.Rig;
        presenter.Particles = effects.Pool;
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data)
        {
            HideLive3DActor = actor => presenter.ShouldRender3D(actor, game)
        };
        var log = new HdDrawLog { Catalog = hd.Catalog };
        renderer.HdLog = log;
        renderer.Draw(screen, game, effects: true);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, log, game, dest), Is.True);
        Assert.That(presenter.DrewWorld, Is.True, "proof frames must come from the Camp 3D world compositor");
        SaveBgra(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }
}
