using System;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

[Explicit("Writes Stage 2 Turtle Village proof frames for the pull request.")]
public class CaptureStage2EnvironmentProofTests
{
    [TearDown]
    public void RestoreActorOverlay()
    {
        Stage2Environment3D.Enabled = false;
        Stage1Environment3D.Enabled = false;
        CampEnvironment3D.Enabled = false;
    }

    [Test]
    public void CaptureStage2OpeningTurtleAndVillageFrames()
    {
        Live3DCameraTuner.Reset();
        Stage2Environment3D.Enabled = true;
        Stage1Environment3D.Enabled = true;
        Directory.CreateDirectory("/opt/cursor/artifacts");

        var data = new ArcadeData(ArcadeData.AssetDirectory, 1);
        var opening = WalkTo(data, 4232);
        SavePresent(data, opening, "/opt/cursor/artifacts/stage2_opening_plateau_pit.png");

        var turtle = WalkTo(data, 4488);
        TestContext.WriteLine($"turtle progress={turtle.Progress:0} x={turtle.Hero.X:0} z={turtle.Hero.Z:0} y={turtle.Hero.Y:0}");
        SavePresent(data, turtle, "/opt/cursor/artifacts/stage2_turtle_shell_step.png");

        var village = WalkTo(data, 5312);
        for (var i = 0; i < 160; i++)
            village.Tick(default);
        TestContext.WriteLine($"village progress={village.Progress:0} health={village.Hero.Health} boss={village.BossPaletteTick}");
        SavePresent(data, village, "/opt/cursor/artifacts/stage2_village_huts_boss.png");
        Assert.That(File.Exists("/opt/cursor/artifacts/stage2_opening_plateau_pit.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/stage2_turtle_shell_step.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/stage2_village_huts_boss.png"), Is.True);
        Assert.That(village.Progress, Is.GreaterThanOrEqualTo(5200));
    }

    private static Game WalkTo(ArcadeData data, int progress)
    {
        var game = new Game(data);
        game.Hero.Invulnerable = 100000;
        var controller = new CodedController();
        for (var i = 0; i < 60 * 240; i++)
        {
            game.Tick(controller.Read(game));
            if (game.Progress >= progress && game.Hero.Health > 0)
                break;
            if (game.GameOver)
                break;
        }
        return game;
    }

    private static void SavePresent(ArcadeData data, Game game, string path)
    {
        var hd = HdPresenter.CreateDefault();
        using var presenter = new Live3DPresenter(hd);
        if (!presenter.TryInitialize() || presenter.FallbackReason != null)
            Assert.Ignore(presenter.FallbackReason ?? "OpenGL context unavailable");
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
        Assert.That(presenter.DrewWorld, Is.True, presenter.FallbackReason ?? "Stage 2 proof frames must come from the Live 3D world");
        SaveBgra(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
        TestContext.WriteLine(path);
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
