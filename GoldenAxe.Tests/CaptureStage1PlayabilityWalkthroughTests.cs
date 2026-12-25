using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class CaptureStage1PlayabilityWalkthroughTests
{
    [TearDown]
    public void RestoreActorOverlay() => Stage1Environment3D.Enabled = false;

    [Test]
    public void WalkStage1Live3DFromWildernessToTheBadBrothers()
    {
        Live3DCameraTuner.Reset();
        Stage1Environment3D.Enabled = true;

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var controller = new CodedController();
        var hd = HdPresenter.CreateDefault();
        using var presenter = new Live3DPresenter(hd);
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        var captured = new bool[5];

        for (var i = 0; i < 90 && game.Opening != null; i++)
            game.Tick(controller.Read(game));
        for (var i = 0; i < 24; i++)
            game.Tick(default);
        SavePresent(data, game, hd, presenter, TestArtifacts.Output("walkthrough_01_wilderness_start_rock.png"));
        captured[0] = true;

        var lastProgress = game.Progress;
        var stall = 0;
        for (var tick = 0; tick < 60 * 420; tick++)
        {
            if (game.Hero.Health < game.HeroHealthLimit)
                game.Hero.Health = game.HeroHealthLimit;
            game.Tick(controller.Read(game));
            if (game.Progress <= lastProgress + 0.01)
                stall++;
            else
            {
                stall = 0;
                lastProgress = game.Progress;
            }
            if (tick % 600 == 0)
                TestContext.WriteLine($"tick={tick} progress={game.Progress:0} stall={stall} enemies={game.Actors.Count(a => a.IsEnemy && a.Health > 0)}");

            if (!captured[1] && game.Progress >= 4760 && game.Progress < 4880)
            {
                SavePresent(data, game, hd, presenter, TestArtifacts.Output("walkthrough_02_cliff_ascent_rock.png"));
                captured[1] = true;
            }

            if (!captured[2] && game.Progress >= 4920 && game.Progress < 5100)
            {
                EnsureCliffPickups(game);
                SavePresent(data, game, hd, presenter, TestArtifacts.Output("walkthrough_03_cliff_potions_rock.png"));
                game.Actors.RemoveAll(a => a.Kind is ActorKind.Potion or ActorKind.Food);
                captured[2] = true;
            }

            if (!captured[3] && game.Progress >= 5180 && game.Progress < 5312)
            {
                SavePresent(data, game, hd, presenter, TestArtifacts.Output("walkthrough_04_cliff_end_turtle_sign_rock.png"));
                captured[3] = true;
            }

            if (game.Progress >= 5312)
            {
                SavePresent(data, game, hd, presenter, TestArtifacts.Output("walkthrough_05_boss_arena_flat_rock.png"));
                captured[4] = true;
                break;
            }

            if (game.GameOver)
                Assert.Fail($"Stage 1 walkthrough reached Game Over at progress {game.Progress:0}.");
        }

        if (!captured[4])
            Assert.Fail($"Walkthrough stalled at progress {game.Progress:0}, stallTicks={stall}.");

        Assert.That(captured, Is.All.True, "every Stage 1 walkthrough beat must be captured");
        Assert.That(game.Progress, Is.GreaterThanOrEqualTo(5312));
    }

    private static void EnsureCliffPickups(Game game)
    {
        if (!game.Actors.Exists(a => a.Kind == ActorKind.Potion && a.State != FighterState.Gone))
        {
            var lower = game.Add(ActorKind.Potion, Moves.Thief, 0x4a, 1, game.Progress + 90, 4260);
            lower.Y = game.Ground(lower.X, lower.Z);
            var upper = game.Add(ActorKind.Potion, Moves.Thief, 0x4a, 1, game.Progress + 140, 4200);
            upper.Y = game.Ground(upper.X, upper.Z);
        }
    }

    private static void SavePresent(ArcadeData data, Game game, HdPresenter hd, Live3DPresenter presenter, string path)
    {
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
        if (presenter.NeedsSpriteRestore(game))
        {
            renderer.HideLive3DActor = actor => presenter.ShouldSuppressSprite(actor, game);
            log.Clear();
            renderer.Draw(screen, game, effects: true);
            screen.CopyToBgra(classic);
            presenter.Recompose(classic, log, game, dest);
        }
        if (!presenter.DrewWorld)
            effects.Composite(dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        SaveBgra(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
        TestContext.WriteLine($"{Path.GetFileName(path)} progress={game.Progress:0} health={game.Hero.Health}");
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
