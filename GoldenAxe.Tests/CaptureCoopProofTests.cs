using System;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class CaptureCoopProofTests
{
    [Test]
    public void CaptureLive3DStage1IdoAndShani()
    {
        Live3DCameraTuner.Reset();
        Stage1Environment3D.Enabled = true;
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character: 0);
        Assert.That(game.JoinPlayer2(2), Is.True);
        game.Hero.X = game.Progress + 90;
        game.Hero2.X = game.Progress + 130;
        game.Hero2.Z = game.Hero.Z;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Hero2.Y = game.Ground(game.Hero2.X, game.Hero2.Z);
        for (var i = 0; i < 12; i++)
            game.Tick(default);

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

        var artifact = "/opt/cursor/artifacts/coop_2p_stage1.png";
        Directory.CreateDirectory("/opt/cursor/artifacts");
        SaveBgra(artifact, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
        Assert.That(File.Exists(artifact), Is.True);
        Assert.That(game.HeroKeyOf(game.Hero), Is.EqualTo("ax"));
        Assert.That(game.HeroKeyOf(game.Hero2), Is.EqualTo("gilius"));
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
