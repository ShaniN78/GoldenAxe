using System;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

[Explicit("Writes Stage 1 before/after proof frames for the pull request.")]
public class CaptureStage1EnvironmentProofTests
{
    [TearDown]
    public void RestoreActorOverlay() => Stage1Environment3D.Enabled = false;

    [Test]
    public void CaptureStage1WildernessAndBurningVillageFrames()
    {
        Live3DCameraTuner.Reset();

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        Stage1Environment3D.Enabled = false;
        SavePresent(data, TickOpening(data), TestArtifacts.Output("stage1_before_wilderness.png"));
        SavePresent(data, WalkToVillage(data), TestArtifacts.Output("stage1_before_village.png"));

        Stage1Environment3D.Enabled = true;
        SavePresent(data, TickOpening(data), TestArtifacts.Output("stage1_after_wilderness.png"));
        var village = WalkToVillage(data);
        TestContext.WriteLine($"village progress={village.Progress:0} health={village.Hero.Health}");
        SavePresent(data, village, TestArtifacts.Output("stage1_after_village.png"));
        Assert.That(village.Progress, Is.GreaterThanOrEqualTo(4860));
    }

    private static Game TickOpening(ArcadeData data)
    {
        var game = new Game(data);
        for (var i = 0; i < 24; i++)
            game.Tick(default);
        return game;
    }

    private static Game WalkToVillage(ArcadeData data)
    {
        var village = new Game(data);
        var controller = new CodedController();
        for (var i = 0; i < 60 * 180; i++)
        {
            village.Tick(controller.Read(village));
            if (village.Progress >= 4900 && village.Hero.Health > 0)
                break;
            if (village.GameOver || village.Hero.Health <= 0)
                break;
        }
        return village;
    }

    private static void SavePresent(ArcadeData data, Game game, string path)
    {
        var hd = HdPresenter.CreateDefault();
        using var presenter = new Live3DPresenter(hd);
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        var effects = new PresentationEffects();
        effects.Update(game, 1f / 60f);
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
        if (!presenter.DrewWorld)
            effects.Composite(dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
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
