using System;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

[Explicit("Writes Stage 1 and Stage 2 arcade floor proof frames.")]
public class CaptureStage12FloorProofTests
{
    [TearDown]
    public void RestoreWorldFlags()
    {
        Stage1Environment3D.Enabled = false;
        Stage2Environment3D.Enabled = false;
        CampEnvironment3D.Enabled = false;
    }

    [Test]
    public void CaptureStage1AndStage2FloorFrames()
    {
        Live3DCameraTuner.Reset();
        Directory.CreateDirectory("/opt/cursor/artifacts");

        Stage1Environment3D.Enabled = true;
        Stage2Environment3D.Enabled = false;
        var stage1 = new ArcadeData(ArcadeData.AssetDirectory, 0);
        SavePresent(stage1, TickOpening(stage1), "/opt/cursor/artifacts/stage1_floor_wilderness.png");
        var village = WalkTo(stage1, 5050);
        TestContext.WriteLine($"stage1 village progress={village.Progress:0} health={village.Hero.Health}");
        SavePresent(stage1, village, "/opt/cursor/artifacts/stage1_floor_village.png");
        Assert.That(village.Progress, Is.GreaterThanOrEqualTo(4900));

        Stage1Environment3D.Enabled = true;
        Stage2Environment3D.Enabled = true;
        var stage2 = new ArcadeData(ArcadeData.AssetDirectory, 1);
        var village2 = WalkTo(stage2, 5120);
        for (var i = 0; i < 40; i++)
            village2.Tick(default);
        TestContext.WriteLine($"stage2 village progress={village2.Progress:0} health={village2.Hero.Health} boss={village2.BossPaletteTick}");
        SavePresent(stage2, village2, "/opt/cursor/artifacts/stage2_floor_village.png");

        var chasm = WalkTo(stage2, 4300);
        TestContext.WriteLine($"stage2 chasm progress={chasm.Progress:0} health={chasm.Hero.Health}");
        SavePresent(stage2, chasm, "/opt/cursor/artifacts/stage2_floor_chasm.png");

        Assert.That(File.Exists("/opt/cursor/artifacts/stage1_floor_wilderness.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/stage1_floor_village.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/stage2_floor_village.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/stage2_floor_chasm.png"), Is.True);
        Assert.That(village2.Progress, Is.GreaterThanOrEqualTo(5000));
    }

    private static Game TickOpening(ArcadeData data)
    {
        var game = new Game(data);
        for (var i = 0; i < 24; i++)
            game.Tick(default);
        return game;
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
        Assert.That(presenter.DrewWorld, Is.True, presenter.FallbackReason ?? "Floor proof frames must come from the Live 3D world");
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
