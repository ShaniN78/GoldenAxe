using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

[Explicit("Writes Live 3D polish proof frames for the pull request.")]
public class CaptureLive3DPolishProofTests
{
    [TearDown]
    public void RestoreWorldFlags()
    {
        CampEnvironment3D.Enabled = false;
        Stage1Environment3D.Enabled = false;
    }

    [Test]
    public void CaptureCampBedrollAndThrowFrames()
    {
        Live3DCameraTuner.Reset();
        CampEnvironment3D.Enabled = true;
        Stage1Environment3D.Enabled = true;
        Directory.CreateDirectory("/opt/cursor/artifacts");

        var campData = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var sleep = new Game(campData, startInCamp: true);
        for (var i = 0; i < 10; i++)
            sleep.Tick(default);
        SavePresent(campData, sleep, "/opt/cursor/artifacts/camp_bedroll_aligned.png");

        Stage1Environment3D.Enabled = true;
        CampEnvironment3D.Enabled = false;
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var hero = game.Hero;
        var victim = game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 16, hero.X + 16, hero.Z);
        victim.Cooldown = 10000;
        game.Tick(new GameInput(1, Attack: true));
        for (var tick = 0; tick < 200 && !(hero.State == FighterState.Throwing && victim.Y < hero.Y - 12); tick++)
            game.Tick(default);
        Assert.That(victim.HeldBy, Is.SameAs(hero));
        var overhead = Present(data, game);

        for (var tick = 0; tick < 240 && victim.State != FighterState.Flying; tick++)
            game.Tick(default);
        Assert.That(victim.State, Is.EqualTo(FighterState.Flying));
        for (var tick = 0; tick < 40 && victim.State == FighterState.Flying && game.Ground(victim.X, victim.Z) - victim.Y > 22; tick++)
            game.Tick(default);
        var falling = Present(data, game);
        SaveSideBySide("/opt/cursor/artifacts/throw_overhead_and_fall.png", overhead, falling);

        Assert.That(File.Exists("/opt/cursor/artifacts/camp_bedroll_aligned.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/throw_overhead_and_fall.png"), Is.True);
    }

    private static void SavePresent(ArcadeData data, Game game, string path)
    {
        var dest = Present(data, game);
        SaveBgra(path, dest.Pixels, dest.Width, dest.Height);
    }

    private static Frame Present(ArcadeData data, Game game)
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
        return new Frame(dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
    }

    private static void SaveSideBySide(string path, Frame left, Frame right)
    {
        var width = left.Width + right.Width;
        var height = Math.Max(left.Height, right.Height);
        var pixels = new int[width * height];
        Blit(pixels, width, left, 0);
        Blit(pixels, width, right, left.Width);
        SaveBgra(path, pixels, width, height);
    }

    private static void Blit(int[] dest, int destWidth, Frame src, int offsetX)
    {
        for (var y = 0; y < src.Height; y++)
        {
            for (var x = 0; x < src.Width; x++)
                dest[y * destWidth + offsetX + x] = src.Pixels[y * src.Width + x];
        }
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

    private readonly record struct Frame(int[] Pixels, int Width, int Height);
}
