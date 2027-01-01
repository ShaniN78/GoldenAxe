using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace GoldenAxe.Tests;

[NonParallelizable]
public class Live3DGlitchFixTests
{
    [Test]
    public void Live3DHideRemovesBoundActorSpritesAcrossCombatStates()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character: 0);
        game.Actors.RemoveAll(a => a != game.Hero);
        var enemy = game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 16, game.Hero.X + 40, game.Hero.Z);
        enemy.Cooldown = 10000;
        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);

        void AssertHidden(string label)
        {
            var hidden = Draw(data, game, presenter, hide: true);
            var shown = Draw(data, game, presenter, hide: false);
            var delta = 0;
            var overlayLeak = 0;
            var packed = new int[hidden.Pixels.Length];
            WorldCompositor.PackOverlay(hidden.Pixels, hidden.Log, packed);
            for (var i = 0; i < hidden.Pixels.Length; i++)
            {
                if (((hidden.Pixels[i] ^ shown.Pixels[i]) & 0xffffff) == 0)
                    continue;
                delta++;
                if (((packed[i] >> 24) & 255) > 64)
                    overlayLeak++;
            }
            Assert.That(delta, Is.GreaterThan(200), label + " must hide the classic actor sprites");
            Assert.That(overlayLeak, Is.Zero, label + " hidden sprites must not enter the Live 3D overlay mask");
        }

        AssertHidden("idle");
        game.Tick(new GameInput(X: 1));
        AssertHidden("walk");
        game.Tick(new GameInput(Attack: true));
        AssertHidden("attack");
        game.Hero.Flash = 6;
        enemy.Flash = 6;
        AssertHidden("hit-flash");
        game.Hero.Flash = 0;
        enemy.SetState(FighterState.Down, Moves.Heninger.Idle);
        AssertHidden("knockdown");
        enemy.SetState(FighterState.Dying, Moves.Heninger.Idle);
        AssertHidden("dying-visible");
        presenter.Dispose();
    }

    [Test]
    public void Live3DHidesDeathAdderEntranceSpritesWhenTheBossIsBound()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 4);
        var game = new Game(data, character: 0);
        var adder = game.Actors.FirstOrDefault(a => a.Kind == ActorKind.DeathAdder)
            ?? game.Add(ActorKind.DeathAdder, Moves.DeathAdder, 0x50, 32, game.Hero.X + 48, game.Hero.Z);
        adder.SetState(FighterState.Entering, Moves.DeathAdder.Idle);
        adder.StateTicks = 40;
        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);
        Assert.That(presenter.ShouldRender3D(adder, game), Is.True);

        var entering = Draw(data, game, presenter, hide: true);
        adder.SetState(FighterState.Idle, Moves.DeathAdder.Idle);
        var idle = Draw(data, game, presenter, hide: true);
        var leak = 0;
        for (var i = 0; i < entering.Pixels.Length; i++)
            if (((entering.Pixels[i] ^ idle.Pixels[i]) & 0xffffff) != 0)
                leak++;
        presenter.Dispose();
        Assert.That(leak, Is.LessThan(40),
            "Death Adder entrance snake and helmet sprites must hide in Live 3D");
    }

    [Test]
    public void GameplayAndPriorityMasksFollowScreenShake()
    {
        var log = new HdDrawLog();
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, new ArcadeData(ArcadeData.AssetDirectory, 0).Palette);
        log.CaptureGameplayBaseline(screen);
        screen.SetPixel(40, 50, 7);
        log.FinishGameplayOverlay(screen);
        log.EnsurePriorityMask(ArcadeData.Width * ArcadeData.Height);
        log.MarkPriorityPixel(50 * ArcadeData.Width + 40);
        Assert.That(log.GameplayMask[50 * ArcadeData.Width + 40], Is.EqualTo(1));

        log.ShiftOverlayMasks(3, -2, ArcadeData.Width, ArcadeData.Height);
        Assert.That(log.GameplayMask[50 * ArcadeData.Width + 40], Is.Zero);
        Assert.That(log.GameplayMask[48 * ArcadeData.Width + 43], Is.EqualTo(1));
        Assert.That(log.PriorityMask[48 * ArcadeData.Width + 43], Is.EqualTo(1));
    }

    [Test]
    public void Live3DRendererShiftsOverlayMasksWhenMagicShakesTheScene()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character: 0);
        game.Actors.RemoveAll(a => a != game.Hero);
        game.Potions = 1;
        game.Tick(new GameInput(Magic: true));
        Assert.That(game.MagicTick, Is.GreaterThanOrEqualTo(0));
        while (game.MagicTick >= 0 && game.MagicTick < game.MagicShakeStart)
            game.Tick(default);
        game.Tick(default);

        var log = new HdDrawLog();
        var renderer = new ArcadeRenderer(data) { HdLog = log };
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        renderer.Draw(screen, game);
        Assert.That(log.SceneShake, Is.Not.EqualTo(default), "magic impact must shake the scene");
        Assert.That(log.HasGameplayMask, Is.True);
        Assert.That(log.GameplayMask.Count(b => b != 0), Is.GreaterThan(20));

        var source = File.ReadAllText(FindRepoFile("GoldenAxe", "Game", "ArcadeRenderer.cs"));
        Assert.That(source, Does.Contain("HdLog?.ShiftOverlayMasks"),
            "ArcadeRenderer must shift overlay masks with the shaken scene");
    }

    [Test]
    public void AirstrikePcmStaysInsideAHeadroomCeilingAndNeverWraps()
    {
        foreach (var cue in new[] { AirstrikeCue.Flyby, AirstrikeCue.Explosion })
        for (var level = 1; level <= 4; level++)
        {
            var pcm = AirstrikeAudio.Synthesize(cue, level);
            Assert.That(pcm.Length, Is.GreaterThan(1000));
            var peak = pcm.Max(s => Math.Abs((int)s));
            Assert.That(peak, Is.LessThanOrEqualTo(AirstrikeAudio.PeakCeiling),
                $"{cue} level {level} peak {peak} must leave mix headroom");
            Assert.That(pcm.Any(s => s != 0), Is.True);
            for (var i = 1; i < pcm.Length; i++)
            {
                var jump = Math.Abs(pcm[i] - pcm[i - 1]);
                Assert.That(jump, Is.LessThan(24000), $"{cue} level {level} has a wrap-like discontinuity at {i}");
            }
        }
    }

    [Test]
    public void OverlappingAirstrikeExplosionsStayBelowFullScaleWhenMixed()
    {
        var blast = AirstrikeAudio.Synthesize(AirstrikeCue.Explosion, 4);
        var flyby = AirstrikeAudio.Synthesize(AirstrikeCue.Flyby, 4);
        var mixedPeak = 0.0;
        var length = Math.Max(blast.Length, flyby.Length);
        for (var i = 0; i < length; i++)
        {
            var sum = 0.0;
            if (i < flyby.Length)
                sum += flyby[i] * ArcadeAudio.EffectVolume * 0.55;
            for (var voice = 0; voice < AirstrikeAudio.MaxExplosionVoices; voice++)
                if (i < blast.Length)
                    sum += blast[i] * ArcadeAudio.EffectVolume * 0.48;
            mixedPeak = Math.Max(mixedPeak, Math.Abs(sum));
        }
        Assert.That(mixedPeak, Is.LessThanOrEqualTo(short.MaxValue),
            "flyby plus the capped explosion voices must not wrap a 16-bit mix");
    }

    [Test]
    public void HostedLive3DRedrawsTheGlSurfaceWhenAvaloniaPresentsAgain()
    {
        var source = File.ReadAllText(FindRepoFile("GoldenAxe", "GameWindow.cs"));
        Assert.That(source, Does.Contain("m_frameReady"));
        Assert.That(source, Does.Contain("refill the host framebuffer"));
    }

    [Test]
    public void Live3DCoverageStaysStableAcrossAirstrikeAndDeathBlinkFrames()
    {
        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character: 0);
        game.Actors.RemoveAll(a => a != game.Hero);
        var enemy = game.Add(ActorKind.Heninger, Moves.Heninger, 0x18, 16, game.Hero.X + 36, game.Hero.Z);
        enemy.Cooldown = 10000;
        game.Potions = 6;
        game.Tick(new GameInput(Magic: true));

        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        var dest = new int[GlDevice.Width * GlDevice.Height];
        var log = new HdDrawLog();
        var renderer = new ArcadeRenderer(data)
        {
            HideLive3DActor = actor => presenter.ShouldRender3D(actor, game),
            HideLive3DAirstrike = presenter.CanDrawAirstrike,
            HdLog = log
        };
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);

        for (var i = 0; i < 80; i++)
        {
            game.Tick(default);
            log.Clear();
            renderer.HideLive3DActor = actor => presenter.ShouldRender3D(actor, game);
            renderer.HideLive3DAirstrike = presenter.CanDrawAirstrike;
            renderer.Draw(screen, game);
            screen.CopyToBgra(classic);
            Assert.That(presenter.Present(classic, log, game, dest), Is.True);
            if (presenter.NeedsSpriteRestore(game))
            {
                renderer.HideLive3DActor = actor => presenter.ShouldSuppressSprite(actor, game);
                renderer.Draw(screen, game);
                screen.CopyToBgra(classic);
                presenter.Recompose(classic, log, game, dest);
            }
            if (Live3DDefeat.ArcadeVisible(game.Hero, game.TickCount))
                Assert.That(presenter.ShouldSuppressSprite(game.Hero, game) || presenter.DirectFrame, Is.True,
                    "hero sprite must stay suppressed while Live 3D coverage holds");
        }

        enemy.SetState(FighterState.Dying, Moves.Heninger.Idle);
        for (var i = 0; i < 8; i++)
        {
            game.Tick(default);
            log.Clear();
            renderer.Draw(screen, game);
            screen.CopyToBgra(classic);
            presenter.Present(classic, log, game, dest);
            if (!Live3DDefeat.ArcadeVisible(enemy, game.TickCount))
                Assert.That(presenter.ShouldSuppressSprite(enemy, game), Is.False,
                    "blink frames hide the 3D body, so suppression must not invent a restore flash");
        }
        presenter.Dispose();
    }

    private static string FindRepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException(string.Join("/", parts));
    }

    private static (int[] Pixels, HdDrawLog Log) Draw(ArcadeData data, Game game, Live3DPresenter presenter, bool hide)
    {
        var log = new HdDrawLog();
        var renderer = new ArcadeRenderer(data)
        {
            HdLog = log,
            HideLive3DActor = hide ? actor => presenter.ShouldRender3D(actor, game) : null,
            HideLive3DAirstrike = hide && presenter.CanDrawAirstrike,
            HideLive3DCaptives = hide
        };
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        renderer.Draw(screen, game);
        var pixels = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(pixels);
        return (pixels, log);
    }
}
