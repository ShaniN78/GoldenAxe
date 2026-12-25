using System;
using System.Collections.Generic;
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
        Assert.That(catalog.Actors.Count, Is.GreaterThanOrEqualTo(15));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x13, "ax")?.Model, Is.EqualTo("characters/ido.glb"));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x14, "tyris")?.Model, Is.EqualTo("characters/hero_amazon.glb"));
        Assert.That(catalog.TryBind(ActorKind.Hero, 0x15, "gilius")?.Model, Is.EqualTo("characters/shani.glb"));
        Assert.That(catalog.TryBind(ActorKind.Amazon, 0x63)?.Model, Is.EqualTo("characters/amazon.glb"));
        Assert.That(catalog.TryBind(ActorKind.Heninger, 0x1a)?.Model, Is.EqualTo("characters/heninger.glb"));
        Assert.That(catalog.TryBind(ActorKind.Skeleton, 0x71)?.Model, Is.EqualTo("characters/skeleton.glb"));
        Assert.That(catalog.TryBind(ActorKind.Skeleton, 0x6f)?.Model, Is.EqualTo("characters/armored_skeleton.glb"));
        Assert.That(catalog.TryBind(ActorKind.RedDragon, 0x44)?.Model, Is.EqualTo("characters/red_dragon.glb"));
        Assert.That(catalog.TintFor(catalog.TryBind(ActorKind.Heninger, 0x1a), 0x1a)[0], Is.GreaterThan(0.9f));
        Assert.That(catalog.TintFor(catalog.TryBind(ActorKind.Heninger, 0x1f), 0x1f, stone: true)[0], Is.LessThan(0.7f));

        foreach (var name in CharacterFiles)
        {
            var bytes = catalog.TryReadModel(name);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty, name);
            using var stream = new MemoryStream(bytes);
            var gltf = ModelRoot.ReadGLB(stream);
            var model = GltfModelCache.Decode(name, gltf);
            Assert.That(model.Primitives, Is.Not.Empty, name);
            Assert.That(model.Texture, Is.Not.Null, name + " missing baseColorTexture");
            var expectedTexture = ExpectedTexture(name);
            Assert.That(model.Texture.Width, Is.EqualTo(expectedTexture), name);
            Assert.That(model.Texture.Height, Is.EqualTo(expectedTexture), name);
            var expectedJoints = name.Contains("red_dragon") ? 22 : name.Contains("dragon") ? 75 : name.Contains("chicken") ? 18 : 28;
            Assert.That(model.JointCount, Is.GreaterThanOrEqualTo(expectedJoints), name);
            foreach (var clip in ExpectedClips(name))
                Assert.That(model.ClipIndex.ContainsKey(clip), Is.True, name + " missing " + clip);
            if (!name.Contains("dragon") && !name.Contains("chicken"))
                Assert.That(gltf.LogicalNodes.Any(n => n.Name == "mixamorig:RightHand"), Is.True, name);
        }

        foreach (var name in WeaponFiles)
        {
            var bytes = catalog.TryReadModel(name);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty, name);
            using var stream = new MemoryStream(bytes);
            var model = GltfModelCache.Decode(name, ModelRoot.ReadGLB(stream));
            Assert.That(model.Primitives, Is.Not.Empty, name);
            Assert.That(model.Texture, Is.Not.Null, name + " missing baseColorTexture");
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
        var skip = AnimationDriver.SkippedAttackSetupTicks(slash);
        Assert.That(AnimationDriver.NormalizedTime(slash),
            Is.EqualTo((ticks - skip) / (float)Math.Max(1, slash.ScriptTicks - skip)).Within(0.0001));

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
    public void ArcadeLaneDepthStaysInsideTheClipVolume()
    {
        Assert.That(ObliqueCamera.ToNdcZ(4240f), Is.GreaterThan(-1f).And.LessThan(1f));
        Assert.That(ObliqueCamera.ToNdcZ(4096f), Is.GreaterThan(-1f).And.LessThan(1f));
        Assert.That(ObliqueCamera.ToNdcZ(4300f), Is.GreaterThan(-1f).And.LessThan(1f));
    }

    private static readonly string[] CharacterFiles =
    [
        "characters/ido.glb", "characters/hero_amazon.glb", "characters/shani.glb",
        "characters/tyris.glb", "characters/gilius.glb", "characters/death_adder.glb",
        "characters/heninger.glb", "characters/longmoan.glb", "characters/amazon.glb", "characters/bad_brother.glb",
        "characters/skeleton.glb", "characters/armored_skeleton.glb", "characters/knight.glb", "characters/thief_gnome.glb",
        "characters/chicken_leg.glb", "characters/dragon.glb", "characters/red_dragon.glb",
        "characters/alex.glb", "characters/villager_man.glb", "characters/villager_woman.glb",
        "characters/villager_boy.glb", "characters/villager_girl.glb", "characters/king.glb",
        "characters/princess.glb"
    ];

    private static string[] ExpectedClips(string name)
    {
        if (name.Contains("dragon") || name.Contains("chicken"))
            return ["Idle", "Walk", "Run", "Attack", "Hurt"];
        if (name.Contains("thief"))
            return ["Idle", "Walk", "Run", "Jump", "Hurt", "Sleep"];
        if (name.Contains("villager") || name.Contains("king") || name.Contains("princess"))
            return ["Idle", "Walk", "Run", "Cry", "Hurt", "Sleep"];
        if (name.Contains("ido") || name.Contains("shani") || name.Contains("hero_amazon"))
            return ["Idle", "Walk", "Run", "Jump", "Attack", "JumpAttack", "Plunge", "Dash", "Magic", "Hurt", "Sleep"];
        return ["Idle", "Walk", "Run", "Jump", "Attack", "JumpAttack", "Dash", "Magic", "Hurt", "Sleep"];
    }

    private static int ExpectedTexture(string name) =>
        name.Contains("shani") || name.Contains("hero_amazon") || name.Contains("ido") ? 4096
        : 1024;

    private static readonly string[] WeaponFiles =
    [
        "weapons/ido_sword.glb", "weapons/tyris_sword.glb", "weapons/gilius_axe.glb", "weapons/death_adder_axe.glb",
        "weapons/heninger_club.glb", "weapons/enemy_sword.glb", "weapons/enemy_shield.glb", "weapons/bad_brother_hammer.glb"
    ];

    [Test]
    public void Live3DPipelineDrawsShadedPixelsInsideIdoAndHeningerHitboxes()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var heninger = game.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 16, game.Hero.X + 56, game.Hero.Z);
        heninger.Y = game.Ground(heninger.X, heninger.Z);
        game.Tick(default);

        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        var models = new GltfModelCache(catalog);
        var snapshot = SceneExtractor.Extract(game, null);
        var idoSnap = snapshot.Actors.First(a => a.Kind == ActorKind.Hero);
        var heningerSnap = snapshot.Actors.First(a => a.Id == heninger.Id);

        var software = new Software3DRasterizer(catalog, models);
        Assert.That(software.TryRender(snapshot, game), Is.True);
        Assert.That(software.OpaquePixels, Is.GreaterThan(200), "software Live 3D must shade character pixels");
        Assert.That(Live3DCoverage.ActorHasPixels(software.Readback, Software3DRasterizer.Width, Software3DRasterizer.Height,
            idoSnap, snapshot), Is.True, "Ido software pixels must land in the projected hitbox");
        Assert.That(Live3DCoverage.ActorHasPixels(software.Readback, Software3DRasterizer.Width, Software3DRasterizer.Height,
            heningerSnap, snapshot), Is.True, "Heninger software pixels must land in the projected hitbox");
        AssertShaded(software.Readback, idoSnap, snapshot, "Ido software");
        AssertShaded(software.Readback, heningerSnap, snapshot, "Heninger software");

        var device = GlDevice.TryCreate();
        if (device == null)
            return;
        try
        {
            var renderer = new Live3DRenderer(device, catalog, models);
            Assert.That(renderer.TryRender(snapshot, game), Is.True);
            Assert.That(renderer.OpaquePixels, Is.GreaterThan(200), "GPU Live 3D must shade character pixels");
            Assert.That(Live3DCoverage.ActorHasPixels(renderer.Readback, GlDevice.Width, GlDevice.Height,
                idoSnap, snapshot), Is.True, "Ido GPU pixels must land in the projected hitbox");
            Assert.That(Live3DCoverage.ActorHasPixels(renderer.Readback, GlDevice.Width, GlDevice.Height,
                heningerSnap, snapshot), Is.True, "Heninger GPU pixels must land in the projected hitbox");
            AssertShaded(renderer.Readback, idoSnap, snapshot, "Ido GPU");
            AssertShaded(renderer.Readback, heningerSnap, snapshot, "Heninger GPU");
            renderer.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    [Test]
    public void Live3DPipelineDrawsTexturedLooksForHeroesBossAndDragon()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        AssertLook(data, 0, ActorKind.Hero, Moves.Ax, 0x13, "Ido");
        AssertLook(data, 1, ActorKind.Hero, Moves.Ax, 0x14, "Tyris");
        AssertLook(data, 2, ActorKind.Hero, Moves.Ax, 0x15, "Gilius");
        AssertLook(data, 0, ActorKind.Heninger, Moves.Heninger, 0x1a, "Heninger");
        AssertLook(data, 0, ActorKind.DeathAdder, Moves.DeathAdder, 0x50, "DeathAdder");
        AssertLook(data, 0, ActorKind.BlueDragon, Moves.BlueDragon, 0x43, "Dragon");
    }

    private static void AssertLook(ArcadeData data, int character, ActorKind kind, Moves moves, int palette, string label)
    {
        var game = new Game(data, character);
        if (kind != ActorKind.Hero)
        {
            var actor = game.Add(kind, moves, palette, 16, game.Hero.X + 56, game.Hero.Z);
            actor.Y = game.Ground(actor.X, actor.Z);
        }
        game.Tick(default);
        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        var models = new GltfModelCache(catalog);
        var snapshot = SceneExtractor.Extract(game, null);
        var target = kind == ActorKind.Hero
            ? snapshot.Actors.First(a => a.Kind == ActorKind.Hero)
            : snapshot.Actors.First(a => a.Kind == kind);
        var software = new Software3DRasterizer(catalog, models);
        Assert.That(software.TryRender(snapshot, game), Is.True, label);
        Assert.That(Live3DCoverage.ActorHasPixels(software.Readback, Software3DRasterizer.Width, Software3DRasterizer.Height,
            target, snapshot), Is.True, label + " software pixels must land in the projected hitbox");
        AssertShaded(software.Readback, target, snapshot, label + " software");
        AssertTextured(software.Readback, target, snapshot, label);
    }

    private static void AssertTextured(int[] pixels, ActorSnapshot actor, SceneSnapshot snapshot, string label)
    {
        var scale = HdAssetKeys.Scale;
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, snapshot.CameraX, snapshot.CameraY);
        var cx = (int)Math.Round(sx * scale);
        var cy = (int)Math.Round((sy - 20) * scale);
        var unique = new HashSet<int>();
        var width = GlDevice.Width;
        for (var y = cy - 28; y <= cy + 28; y++)
        for (var x = cx - 28; x <= cx + 28; x++)
        {
            if ((uint)x >= (uint)width || (uint)y >= (uint)GlDevice.Height)
                continue;
            var pixel = pixels[y * width + x];
            if (((pixel >> 24) & 255) < 250)
                continue;
            unique.Add(pixel & 0x00ffffff);
        }
        Assert.That(unique.Count, Is.GreaterThan(8), label + " must show textured shaded colour variation");
    }

    [Test]
    public void Live3DPresenterKeepsSpritesWhenAnActorHasNo3DPixels()
    {
        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        Assert.That(presenter.ShouldRender3D(game.Hero, game), Is.True);
        Assert.That(presenter.ShouldSuppressSprite(game.Hero, game), Is.False,
            "sprites must stay visible until a 3D frame has actually drawn the actor");

        var opening = new Game(data, playOpening: true);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, new HdDrawLog(), opening, dest), Is.True);
        Assert.That(presenter.Available, Is.True, "an off-screen opening pose must not disable Live 3D");
        presenter.Dispose();
    }

    private static void AssertShaded(int[] pixels, ActorSnapshot actor, SceneSnapshot snapshot, string label)
    {
        var scale = HdAssetKeys.Scale;
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, snapshot.CameraX, snapshot.CameraY);
        var cx = (int)Math.Round(sx * scale);
        var cy = (int)Math.Round((sy - 20) * scale);
        var shaded = 0;
        var width = GlDevice.Width;
        for (var y = cy - 24; y <= cy + 24; y++)
        for (var x = cx - 24; x <= cx + 24; x++)
        {
            if ((uint)x >= (uint)width || (uint)y >= (uint)GlDevice.Height)
                continue;
            var pixel = pixels[y * width + x];
            var alpha = (pixel >> 24) & 255;
            var luma = (pixel & 255) + ((pixel >> 8) & 255) + ((pixel >> 16) & 255);
            if (alpha >= 250 && luma > 40)
                shaded++;
        }
        Assert.That(shaded, Is.GreaterThan(20), label + " must draw non-transparent shaded 3D pixels");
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
