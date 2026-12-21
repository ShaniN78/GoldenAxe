using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SharpGLTF.Schema2;

namespace GoldenAxe.Tests;

public class Live3DTests
{
    [Test]
    public void StartupDefaultsToLive3DAndFallsBackToHdWhenUnavailable()
    {
        var ready = new DisplayModeController(live3DAvailable: true);
        Assert.That(ready.Mode, Is.EqualTo(PictureMode.Hd3D));
        Assert.That(ready.UseLive3D, Is.True);

        var missing = new DisplayModeController(live3DAvailable: false);
        Assert.That(missing.Mode, Is.EqualTo(PictureMode.HdModern));
        Assert.That(missing.UseLive3D, Is.False);
        missing.ToggleLive3D();
        Assert.That(missing.Mode, Is.EqualTo(PictureMode.HdModern));

        ready.FallBackToHd();
        Assert.That(ready.Mode, Is.EqualTo(PictureMode.HdModern));
        Assert.That(ready.UseHd, Is.True);
        Assert.That(ready.Live3DAvailable, Is.False);
        ready.ToggleLive3D();
        Assert.That(ready.Mode, Is.EqualTo(PictureMode.HdModern));
    }

    [Test]
    public void ManifestAndStarterGlbsLoadWithSevenClips()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Assets", "3D");
        var catalog = new Assets3DCatalog([root]);
        Assert.That(catalog.Actors, Has.Count.EqualTo(2));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x13, "ax")?.Model, Is.EqualTo("ido_ax.glb"));
        Assert.That(catalog.TryBind(ActorKind.Heninger, 0x1a)?.Model, Is.EqualTo("heninger.glb"));
        Assert.That(catalog.TintFor(catalog.TryBind(ActorKind.Heninger, 0x1a), 0x1a)[0], Is.GreaterThan(0.9f));

        foreach (var name in new[] { "ido_ax.glb", "heninger.glb" })
        {
            var bytes = catalog.TryReadModel(name);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty);
            using var stream = new MemoryStream(bytes);
            var model = GltfModelCache.Decode(name, ModelRoot.ReadGLB(stream));
            Assert.That(model.Primitives, Is.Not.Empty);
            Assert.That(model.JointCount, Is.GreaterThanOrEqualTo(16));
            foreach (var clip in new[] { "idle", "walk", "run", "slash", "jump", "hurt", "knockdown" })
            {
                Assert.That(model.ClipIndex.ContainsKey(clip), Is.True, name + " missing " + clip);
                Assert.That(model.ClipDuration[clip], Is.GreaterThan(0));
            }
        }
    }

    [Test]
    public void ObliqueCameraMatchesGameProjectWithinOneArcadePixel()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        double[] lanes = [game.Hero.Z - 24, game.Hero.Z, game.Hero.Z + 18, game.Hero.Z + 37];
        double[] heights = [0, 8, 21, 40];
        foreach (var z in lanes)
        foreach (var lift in heights)
        {
            var y = game.Ground(game.Hero.X, z) - lift;
            var arcade = game.ProjectView(game.Hero.X, z, y);
            var camera = ObliqueCamera.Project(game.Hero.X, z, y, game.ViewCamera.X, game.ViewCamera.Y);
            Assert.That(Math.Abs(camera.X - arcade.X), Is.LessThanOrEqualTo(1));
            Assert.That(Math.Abs(camera.Y - arcade.Y), Is.LessThanOrEqualTo(1));

            var (mx, mz, my) = ObliqueCamera.ModelToArcade(game.Hero.X, z, y, 1, 0, 0, 0, ObliqueCamera.ArtisticYaw(1));
            var feet = ObliqueCamera.Project(mx, mz, my, game.ViewCamera.X, game.ViewCamera.Y);
            Assert.That(Math.Abs(feet.X - arcade.X), Is.LessThanOrEqualTo(1), "feet X must match the sprite anchor");
            Assert.That(Math.Abs(feet.Y - arcade.Y), Is.LessThanOrEqualTo(1), "feet Y must match the sprite anchor");
        }
    }

    [Test]
    public void AnimationDriverSelectsClipsAndKeepsSlashTimeOnTheArcadeTick()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var idle = Snapshot(game.Hero, game);
        Assert.That(AnimationDriver.SelectClip(idle, Moves.Ax), Is.EqualTo(Live3DClip.Idle));

        game.Hero.SetState(FighterState.Walking, Moves.Ax.Walk);
        Assert.That(AnimationDriver.SelectClip(Snapshot(game.Hero, game), Moves.Ax), Is.EqualTo(Live3DClip.Walk));

        game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        var slash = Snapshot(game.Hero, game);
        Assert.That(AnimationDriver.SelectClip(slash, Moves.Ax), Is.EqualTo(Live3DClip.Slash));
        Assert.That(game.TryGetAttack(Moves.Ax.Attacks[0], out var attack), Is.True);
        var contact = attack[2];
        while (game.Hero.Animation.Index < contact)
            game.Hero.Animation.Tick();
        slash = Snapshot(game.Hero, game);
        var ticks = AnimationDriver.ClipTicks(slash);
        var expected = 0;
        for (var i = 0; i < contact; i++)
            expected += game.Hero.Animation.Steps[i].Duration;
        Assert.That(ticks, Is.EqualTo(expected + game.Hero.Animation.StepTicks));
        Assert.That(AnimationDriver.NormalizedTime(slash), Is.EqualTo(ticks / (float)slash.ScriptTicks).Within(0.0001));

        var driver = new AnimationDriver();
        driver.Drive(SnapshotIdle(game), Moves.Ax);
        game.Hero.SetState(FighterState.Walking, Moves.Ax.Walk);
        var fade = driver.Drive(Snapshot(game.Hero, game), Moves.Ax);
        Assert.That(fade.Clip, Is.EqualTo(Live3DClip.Walk));
        Assert.That(fade.WeightFromPrevious, Is.GreaterThan(0));
        game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        var intoSlash = driver.Drive(Snapshot(game.Hero, game), Moves.Ax);
        Assert.That(intoSlash.Clip, Is.EqualTo(Live3DClip.Slash));
        Assert.That(intoSlash.WeightFromPrevious, Is.EqualTo(0), "attacks must not cross-fade");
    }

    [Test]
    public void Live3DSuppressionLeavesClassicAndHdPixelsUnchangedWhenOff()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var classic = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var suppressed = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data);
        renderer.Draw(classic, game, effects: false);
        renderer.HideLive3DActor = actor => actor.Kind is ActorKind.Hero or ActorKind.Heninger;
        renderer.Draw(suppressed, game, effects: false);
        Assert.That(suppressed.Pixels.SequenceEqual(classic.Pixels), Is.False, "hiding 3D actors must remove their 2D sprites");

        renderer.HideLive3DActor = null;
        var restored = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        renderer.Draw(restored, game, effects: false);
        Assert.That(restored.Pixels, Is.EqualTo(classic.Pixels));
    }

    private static ActorSnapshot Snapshot(Fighter actor, Game game)
    {
        game.TryGetAttack(actor.Animation.Address, out var attack);
        return new ActorSnapshot(
            actor.Id, actor.Kind, actor.Palette, actor.State,
            actor.X, actor.Z, actor.Y, game.Ground(actor.X, actor.Z),
            actor.Facing, actor.Animation.Address, actor.Animation.Index, actor.Animation.StepTicks,
            actor.Animation.ScriptTicks, actor.Animation.Steps.Select(s => s.Duration).ToArray(),
            actor.Animation.Current.Body, actor.Flash, true,
            attack != null && attack.Length > 2 ? attack[2] : -1,
            0, 0, 0, 0);
    }

    private static ActorSnapshot SnapshotIdle(Game game)
    {
        game.Hero.SetState(FighterState.Idle, Moves.Ax.Idle);
        return Snapshot(game.Hero, game);
    }
}
