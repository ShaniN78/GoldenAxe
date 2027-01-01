using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

[Explicit("Writes Live 3D airstrike proof frames for the pull request.")]
public class CaptureAirstrikeProofTests
{
    [TearDown]
    public void RestoreWorldFlags() => Stage1Environment3D.Enabled = false;

    [Test]
    public void CaptureLive3DAirstrikeProofFrames()
    {
        Live3DCameraTuner.Reset();
        Stage1Environment3D.Enabled = true;
        Directory.CreateDirectory("/opt/cursor/artifacts");

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        SavePresent(data, FlyTo(data, potions: 1, ticks: 110), "/opt/cursor/artifacts/airstrike_bomber_flyby.png");
        SavePresent(data, FlyUntil(data, potions: 3, g => OnScreenBlast(g) && g.Airstrike.Bombs.Any(b => b.Falling) && g.Airstrike.FlightProgress < 0.98f),
            "/opt/cursor/artifacts/airstrike_bombs_detonating.png");
        SavePresent(data, FlyUntil(data, potions: 6, g => g.Airstrike.Bombs.Count(b => b.Falling) >= 2 && OnScreenBlast(g)),
            "/opt/cursor/artifacts/airstrike_level4_salvo.png");

        Assert.That(File.Exists("/opt/cursor/artifacts/airstrike_bomber_flyby.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/airstrike_bombs_detonating.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/airstrike_level4_salvo.png"), Is.True);
    }

    private static Game FlyTo(ArcadeData data, int potions, int ticks)
    {
        var game = new Game(data, character: 0);
        for (var i = 0; i < 20; i++)
            game.Tick(default);
        game.Actors.RemoveAll(a => a != game.Hero && a.Kind != ActorKind.Heninger);
        if (!game.Actors.Exists(a => a.Kind == ActorKind.Heninger))
            game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 16, game.Hero.X + 48, game.Hero.Z);
        typeof(Game).GetProperty(nameof(Game.Potions))!.SetValue(game, potions);
        game.Tick(new GameInput(Magic: true));
        Assert.That(game.Airstrike.Active, Is.True);
        for (var i = 0; i < ticks; i++)
            game.Tick(default);
        return game;
    }

    private static bool OnScreenBlast(Game game) =>
        game.Airstrike.Bombs.Any(b =>
        {
            if (!b.Exploding)
                return false;
            var p = game.ProjectView(b.X, b.Z, b.Ground);
            return p.X is >= 16 and <= 300;
        });

    private static Game FlyUntil(ArcadeData data, int potions, Func<Game, bool> ready)
    {
        var game = FlyTo(data, potions, 0);
        for (var i = 0; i < 800 && game.Airstrike.Active && !ready(game); i++)
            game.Tick(default);
        Assert.That(ready(game), Is.True, "The airstrike never reached the requested proof pose.");
        return game;
    }

    private static void SavePresent(ArcadeData data, Game game, string path)
    {
        var hd = HdPresenter.CreateDefault();
        using var presenter = new Live3DPresenter(hd);
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        presenter.Lighting = new LightingRig();
        presenter.Lighting.Collect(game);
        var effects = new PresentationEffects();
        effects.Update(game, 1f / 60f, world3D: true);
        presenter.Lighting = effects.Rig;
        presenter.Particles = effects.Pool;
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data)
        {
            HideLive3DActor = actor => presenter.ShouldRender3D(actor, game),
            HideLive3DAirstrike = presenter.CanDrawAirstrike
        };
        var log = new HdDrawLog { Catalog = hd.Catalog };
        renderer.HdLog = log;
        renderer.Draw(screen, game, effects: true);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, log, game, dest), Is.True);
        SaveBgra(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        using var img = SKImage.FromBitmap(bmp);
        using var encoded = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        encoded.SaveTo(fs);
    }
}
