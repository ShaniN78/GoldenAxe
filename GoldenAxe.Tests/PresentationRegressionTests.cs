using System;
using System.IO;
using System.Linq;
using Avalonia.Input;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class PresentationRegressionTests
{
    private const float Step = 1f / 60;
    private readonly ArcadeData m_data = new(ArcadeData.AssetDirectory);

    [Test]
    public void CombatBurstsFireOnTransitionsAndResetWithTheGame()
    {
        var game = new Game(m_data);
        var effects = new PresentationEffects();
        effects.Update(game, Step);
        for (var i = 0; i < 2; i++)
        {
            game.Tick(default);
            game.Hero.SetState(FighterState.Attacking);
            game.Hero.Flash = 4;
            effects.Update(game, Step);
            Assert.That(Count(effects, ParticleKind.Trail), Is.EqualTo(10));
            Assert.That(Count(effects, ParticleKind.Spark), Is.EqualTo(13));
        }

        var replacement = new Game(m_data);
        replacement.Tick(default);
        replacement.Tick(default);
        effects.Update(replacement, Step);
        Assert.That(Count(effects, ParticleKind.Trail), Is.Zero);
        Assert.That(Count(effects, ParticleKind.Spark), Is.Zero);
    }

    [Test]
    public void PickupSparklesBurstOnArrivalAndCollectionOnly()
    {
        var game = new Game(m_data);
        var effects = new PresentationEffects();
        var potion = game.Add(ActorKind.Potion, Moves.Thief, 0x4a, 1, game.Hero.X + 30, game.Hero.Z);
        effects.Update(game, Step);
        Assert.That(Count(effects, ParticleKind.Sparkle), Is.EqualTo(10));
        for (var i = 0; i < 8; i++)
        {
            game.Tick(default);
            effects.Update(game, Step);
        }
        Assert.That(Count(effects, ParticleKind.Sparkle), Is.EqualTo(11));

        potion.X = game.Hero.X;
        potion.Y = game.Hero.Y;
        game.Tick(default);
        game.Tick(default);
        effects.Update(game, Step);
        Assert.That(Count(effects, ParticleKind.Sparkle), Is.EqualTo(21));
        game.Tick(default);
        effects.Update(game, Step);
        Assert.That(Count(effects, ParticleKind.Sparkle), Is.EqualTo(21));
    }

    private static int Count(PresentationEffects effects, ParticleKind kind) =>
        effects.Pool.Live.ToArray().Count(p => p.Kind == kind);

    [Test]
    public void GpuLitWorldOnlyChangesPixelsTouchedByParticles()
    {
        var effects = new PresentationEffects();
        effects.Pool.TrySpawn(new Particle
        {
            X = 4, Y = 4, Life = 1, Size = 2, R = 255, Additive = true
        });
        var pixels = new int[64];
        Array.Fill(pixels, 0x40707070);
        effects.Composite(pixels, 8, 8, null, world3D: true);
        Assert.That(pixels[0], Is.EqualTo(0x40707070));
        Assert.That(pixels[4 * 8 + 4], Is.Not.EqualTo(0x40707070));
    }

    [Test]
    public void PauseAndSaveGlyphsStayInHudMaskAfterRedraw()
    {
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"checkpoint-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SaveGameStore(path);
            Assert.That(store.Save(new AreaCheckpoint(0, 0, 30, 2, 1)), Is.True);
            var log = new HdDrawLog();
            using var campaign = new Campaign(false, store) { HdLog = log };
            foreach (var key in new[] { Key.F9, Key.Pause, Key.F5 })
            {
                campaign.SetKey(key, true);
                campaign.SetKey(key, false);
            }
            campaign.Update(Step);
            AssertLabels(log);
            campaign.Redraw();
            AssertLabels(log);
        }
        finally
        {
            File.Delete(path);
        }

        static void AssertLabels(HdDrawLog log)
        {
            foreach (var top in new[] { 40, (ArcadeData.Height - 8) / 2 })
            {
                var ink = 0;
                for (var y = top; y < top + 8; y++)
                    for (var x = 140; x < 180; x++)
                        ink += log.HudMask[y * ArcadeData.Width + x];
                Assert.That(ink, Is.GreaterThan(20), $"Label at row {top}");
            }
        }
    }

    [Test]
    public void AlbumWaitsForCompositedPixelsOnlyWhenAnHdPhotoWins()
    {
        var album = new VictoryAlbum();
        var game = new Game(m_data, random: new Random(42));
        var renderer = new ArcadeRenderer(m_data) { HdLog = new HdDrawLog() };
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, m_data.Palette);
        for (var i = 0; i < 120 && !album.NeedsPresentedFrame; i++)
        {
            game.Tick(default);
            album.Consider(game, screen, renderer);
        }
        Assert.That(album.NeedsPresentedFrame, Is.True);
        var pixels = new int[ArcadeData.Width * ArcadeData.Height * 4];
        Array.Fill(pixels, unchecked((int)0xffff0000));
        album.CapturePresentedFrame(pixels, ArcadeData.Width * 2, ArcadeData.Height * 2);
        album.Consider(game, screen, renderer);
        Assert.That(album.NeedsPresentedFrame, Is.False);
        album.Draw(screen, seconds: 10, brightness: 1);
        var output = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(output);
        Assert.That(output.Count(p => ((p >> 16) & 255) > 210 && ((p >> 8) & 255) < 40 && (p & 255) < 40),
            Is.GreaterThan(1000), "The photo should show the red presented image.");
    }
}
