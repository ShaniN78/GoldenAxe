using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SharpGLTF.Schema2;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DBatch2Tests
{
    private static readonly (string File, int Palette, string Role)[] VillagerBindings =
    [
        ("characters/alex.glb", 0x42, "Alex"),
        ("characters/villager_man.glb", 0x4d, "villager man"),
        ("characters/villager_woman.glb", 0x4e, "villager woman"),
        ("characters/villager_boy.glb", 0x4b, "villager boy"),
        ("characters/villager_girl.glb", 0x4c, "villager girl"),
        ("characters/heninger.glb", 0x18, "ambush soldier")
    ];

    private static readonly string[] Batch2Files =
    [
        "characters/alex.glb", "characters/villager_man.glb", "characters/villager_woman.glb",
        "characters/villager_boy.glb", "characters/villager_girl.glb", "characters/king.glb",
        "characters/princess.glb"
    ];

    [Test]
    public void Batch2GlbsLoadWithMeshes1024Textures28BoneRigsAndBakedClips()
    {
        var catalog = Catalog();
        foreach (var name in Batch2Files)
        {
            var bytes = catalog.TryReadModel(name);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty, name);
            using var stream = new MemoryStream(bytes);
            var gltf = ModelRoot.ReadGLB(stream);
            var model = GltfModelCache.Decode(name, gltf);
            Assert.That(model.Primitives, Is.Not.Empty, name);
            Assert.That(model.Texture, Is.Not.Null, name + " missing baseColorTexture");
            Assert.That(model.Texture.Width, Is.EqualTo(1024), name);
            Assert.That(model.Texture.Height, Is.EqualTo(1024), name);
            Assert.That(model.JointCount, Is.EqualTo(28), name);
            var clips = name.Contains("alex")
                ? new[] { "Idle", "Walk", "Run", "Jump", "Attack", "JumpAttack", "Dash", "Magic", "Hurt", "Sleep" }
                : new[] { "Idle", "Walk", "Run", "Cry", "Hurt", "Sleep" };
            foreach (var clip in clips)
                Assert.That(model.ClipIndex.ContainsKey(clip), Is.True, name + " missing " + clip);
            Assert.That(gltf.LogicalNodes.Any(n => n.Name == "mixamorig:RightHand"), Is.True, name);
        }
    }

    [Test]
    public void PaletteAndRoutineMappingsResolveToTheExactBatch2Rigs()
    {
        var catalog = Catalog();
        foreach (var (file, palette, role) in VillagerBindings)
            Assert.That(catalog.TryBind(ActorKind.Villager, palette)?.Model, Is.EqualTo(file), role);

        Assert.That(catalog.TryBind(ActorKind.King, 0x5c)?.Model, Is.EqualTo("characters/king.glb"));
        Assert.That(catalog.TryBind(ActorKind.Princess, 0x5a)?.Model, Is.EqualTo("characters/princess.glb"));
        Assert.That(catalog.TryBind(ActorKind.Princess, 0x5b)?.Model, Is.EqualTo("characters/princess.glb"));
        Assert.That(catalog.TryBind(ActorKind.Heninger, 0x18)?.Model, Is.EqualTo("characters/heninger.glb"),
            "combat Heninger palette 0x18 must stay on the enemy rig");

        Assert.That(catalog.TryBind(ActorKind.Villager, 0x4b)?.Height, Is.EqualTo(34).Within(0.01), "boy child scale");
        Assert.That(catalog.TryBind(ActorKind.Villager, 0x4c)?.Height, Is.EqualTo(32).Within(0.01), "girl child scale");
        Assert.That(catalog.TryBind(ActorKind.King, 0x5c)?.Height, Is.GreaterThan(catalog.TryBind(ActorKind.Princess, 0x5a)!.Height));

        var stage1 = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var opening = new Game(stage1, playOpening: true);
        var alex = opening.Actors.Single(a => a.Kind == ActorKind.Villager && a.Palette == 0x42);
        var soldier = opening.Actors.Single(a => a.Kind == ActorKind.Villager && a.Palette == 0x18);
        Assert.That(catalog.TryBind(alex.Kind, alex.Palette)?.Model, Is.EqualTo("characters/alex.glb"));
        Assert.That(catalog.TryBind(soldier.Kind, soldier.Palette)?.Model, Is.EqualTo("characters/heninger.glb"));

        var village = new ArcadeData(ArcadeData.AssetDirectory, 1);
        foreach (var (routine, palette, file) in new (int, int, string)[]
                 {
                     (0x99c0, 0x4d, "characters/villager_man.glb"),
                     (0x99c8, 0x4d, "characters/villager_man.glb"),
                     (0x99da, 0x4e, "characters/villager_woman.glb"),
                     (0x99ec, 0x4b, "characters/villager_boy.glb"),
                     (0x99fe, 0x4c, "characters/villager_girl.glb"),
                     (0x9a9a, 0x4c, "characters/villager_girl.glb")
                 })
        {
            var spawn = village.Spawns.First(s => s.Routine == routine);
            var game = new Game(village);
            game.Spawn(spawn);
            var villager = game.Actors.Single(a => a.Kind == ActorKind.Villager);
            Assert.That(villager.Palette, Is.EqualTo(palette), $"routine 0x{routine:x}");
            Assert.That(catalog.TryBind(villager.Kind, villager.Palette)?.Model, Is.EqualTo(file), $"routine 0x{routine:x}");
        }
    }

    [Test]
    public void AlexVillagersAndRoyalsSelectWoundedRunAndCelebrationClips()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var opening = new Game(data, playOpening: true);
        var alex = opening.Actors.Single(a => a.Palette == 0x42);
        Assert.That(AnimationDriver.SelectClip(Snapshot(alex, opening), Moves.Thief), Is.EqualTo(Live3DClip.Walk),
            "Alex should use a moving wounded gait while still on the crutch");

        for (var tick = 0; tick < 140; tick++)
            opening.Tick(default);
        alex = opening.Actors.Single(a => a.Palette == 0x42);
        Assert.That(alex.Animation.Address, Is.EqualTo(0xa1ae));
        Assert.That(AnimationDriver.SelectClip(Snapshot(alex, opening), Moves.Thief), Is.EqualTo(Live3DClip.Knockdown),
            "collapsed Alex must lie or kneel on the dirt");

        var village = new ArcadeData(ArcadeData.AssetDirectory, 1);
        var crowd = new Game(village);
        crowd.Spawn(village.Spawns.First(s => s.Routine == 0x99c0));
        crowd.Spawn(village.Spawns.First(s => s.Routine == 0x99da));
        crowd.Spawn(village.Spawns.First(s => s.Routine == 0x99ec));
        crowd.Spawn(village.Spawns.First(s => s.Routine == 0x99fe));
        foreach (var villager in crowd.Actors.Where(a => a.Kind == ActorKind.Villager))
            Assert.That(AnimationDriver.SelectClip(Snapshot(villager, crowd), villager.Moves), Is.EqualTo(Live3DClip.Run),
                $"palette 0x{villager.Palette:x} must flee with Running");

        var castle = CastleRescueGame(complete: false);
        var hanging = SceneExtractor.Extract(castle, null);
        var king = hanging.Actors.Single(a => a.Kind == ActorKind.King);
        var princess = hanging.Actors.Single(a => a.Kind == ActorKind.Princess);
        Assert.That(AnimationDriver.SelectClip(king, null), Is.EqualTo(Live3DClip.Idle));
        Assert.That(AnimationDriver.SelectClip(princess, null), Is.EqualTo(Live3DClip.Idle));

        var rescued = CastleRescueGame(complete: true);
        for (var tick = 0; tick < 320; tick++)
            rescued.Tick(default);
        var reunion = SceneExtractor.Extract(rescued, null);
        Assert.That(AnimationDriver.SelectClip(reunion.Actors.Single(a => a.Kind == ActorKind.King), null),
            Is.EqualTo(Live3DClip.Magic), "rescued King should celebrate");
        Assert.That(AnimationDriver.SelectClip(reunion.Actors.Single(a => a.Kind == ActorKind.Princess), null),
            Is.EqualTo(Live3DClip.Magic), "rescued Princess should celebrate");
    }

    [Test]
    public void Batch2ActorsUseMainCameraDefaultsAndLaneDepthBands()
    {
        Assert.That(Live3DCameraTuner.DefaultPitchDegrees, Is.EqualTo(9f));
        Assert.That(Live3DCameraTuner.DefaultYawDegrees, Is.EqualTo(25f));
        Assert.That(Live3DCameraTuner.DefaultScale, Is.EqualTo(1.55f));
        Assert.That(Live3DCameraTuner.DefaultFootY, Is.EqualTo(0f));

        var opening = OpeningAlexGame();
        var openingSnap = SceneExtractor.Extract(opening, null);
        var alex = openingSnap.Actors.Single(a => a.Palette == 0x42);
        var ido = openingSnap.Actors.Single(a => a.Kind == ActorKind.Hero);
        Assert.That(Live3DDefeat.IsLying(alex), Is.True, "collapsed Alex must freeze as a lying body");
        var openingBands = Live3DDepth.AssignBands(openingSnap.Actors);
        var alexBand = openingBands.First(b => b.Actor.Id == alex.Id);
        var idoBand = openingBands.First(b => b.Actor.Id == ido.Id);
        Assert.That(alexBand.Group, Is.LessThan(idoBand.Group),
            "collapsed Alex stays in a background depth band so he never covers standing Ido");

        var villageData = new ArcadeData(ArcadeData.AssetDirectory, 1);
        var village = new Game(villageData);
        village.Spawn(villageData.Spawns.First(s => s.Routine == 0x99c0));
        var villager = village.Actors.Single(a => a.Kind == ActorKind.Villager);
        villager.X = village.Hero.X + 40;
        villager.Z = village.Hero.Z - 20;
        villager.Y = village.Ground(villager.X, villager.Z);
        var villageSnap = SceneExtractor.Extract(village, null);
        var villageBands = Live3DDepth.AssignBands(villageSnap.Actors);
        Assert.That(villageBands.Any(b => b.Actor.Id == villager.Id), Is.True);
        var heroBand = villageBands.First(b => b.Actor.Kind == ActorKind.Hero);
        var villagerBand = villageBands.First(b => b.Actor.Id == villager.Id);
        Assert.That(villagerBand.Actor.Z, Is.LessThan(heroBand.Actor.Z));
        Assert.That(heroBand.NearNdc, Is.LessThan(villagerBand.FarNdc),
            "a closer hero must occupy a nearer band than a farther villager");

        var castle = CastleRescueGame(complete: true);
        var castleSnap = SceneExtractor.Extract(castle, null);
        var castleBands = Live3DDepth.AssignBands(castleSnap.Actors);
        Assert.That(castleBands.Any(b => b.Actor.Kind == ActorKind.King), Is.True);
        Assert.That(castleBands.Any(b => b.Actor.Kind == ActorKind.Princess), Is.True);
        var king = castleSnap.Actors.Single(a => a.Kind == ActorKind.King);
        var princess = castleSnap.Actors.Single(a => a.Kind == ActorKind.Princess);
        var kingBand = castleBands.First(b => b.Actor.Id == king.Id);
        var princessBand = castleBands.First(b => b.Actor.Id == princess.Id);
        Assert.That(king.Z, Is.GreaterThan(princess.Z));
        Assert.That(kingBand.NearNdc, Is.LessThan(princessBand.FarNdc),
            "the nearer King lane must sort in front of the Princess");
    }

    [Test]
    public void Live3DSuppressesVillagerAlexKingAndPrincessSpritesAfterTheyDraw()
    {
        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);

        var opening = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), playOpening: true);
        for (var tick = 0; tick < 140; tick++)
            opening.Tick(default);
        var alex = opening.Actors.Single(a => a.Palette == 0x42);
        var soldier = opening.Actors.Single(a => a.Palette == 0x18);
        Assert.That(presenter.ShouldRender3D(alex, opening), Is.True);
        Assert.That(presenter.ShouldRender3D(soldier, opening), Is.True);
        Assert.That(presenter.ShouldRender3D(opening.Hero, opening), Is.True);

        PresentLive(presenter, opening);
        Assert.That(presenter.ShouldSuppressSprite(alex, opening), Is.True, "Alex 2D sprite must hide in Live 3D");
        Assert.That(presenter.ShouldSuppressSprite(soldier, opening), Is.True, "ambush soldier 2D sprite must hide in Live 3D");
        Assert.That(presenter.ShouldSuppressSprite(opening.Hero, opening), Is.True);

        var village = new Game(new ArcadeData(ArcadeData.AssetDirectory, 1));
        var villageData = new ArcadeData(ArcadeData.AssetDirectory, 1);
        village.Spawn(villageData.Spawns.First(s => s.Routine == 0x99c0));
        village.Spawn(villageData.Spawns.First(s => s.Routine == 0x99da));
        village.Spawn(villageData.Spawns.First(s => s.Routine == 0x99ec));
        village.Spawn(villageData.Spawns.First(s => s.Routine == 0x99fe));
        foreach (var villager in village.Actors.Where(a => a.Kind == ActorKind.Villager))
            Assert.That(presenter.ShouldRender3D(villager, village), Is.True, $"palette 0x{villager.Palette:x}");
        PresentLive(presenter, village);
        foreach (var villager in village.Actors.Where(a => a.Kind == ActorKind.Villager))
        {
            if (!Live3DCoverage.ActorOnScreen(Snapshot(villager, village), SceneExtractor.Extract(village, null)))
                continue;
            Assert.That(presenter.ShouldSuppressSprite(villager, village), Is.True,
                $"villager palette 0x{villager.Palette:x} 2D sprite must hide in Live 3D");
        }

        var castle = CastleRescueGame(complete: true);
        PresentLive(presenter, castle);
        Assert.That(presenter.ShouldSuppressCaptives(castle), Is.True, "King and Princess 2D sprites must hide in Live 3D");
        presenter.Dispose();
    }

    [Test]
    public void ClassicAndHdModernKeepVillagerAlexAndCaptiveSprites()
    {
        var openingData = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var opening = new Game(openingData, playOpening: true);
        for (var tick = 0; tick < 140; tick++)
            opening.Tick(default);

        var classic = DrawClassic(openingData, opening, hide3D: false);
        var hidden = DrawClassic(openingData, opening, hide3D: true);
        Assert.That(hidden.SequenceEqual(classic), Is.False, "the hide path must be able to remove Live 3D sprites");
        var classicAgain = DrawClassic(openingData, opening, hide3D: false);
        Assert.That(classicAgain, Is.EqualTo(classic), "Classic must keep Alex, the soldier and Ido sprites when Live 3D is off");

        var hd = HdPresenter.CreateDefault();
        var hdClassic = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        hd.Present(classic, ArcadeData.Width, ArcadeData.Height, new HdDrawLog(), hdClassic);
        var hdHidden = new int[hdClassic.Length];
        hd.Present(hidden, ArcadeData.Width, ArcadeData.Height, new HdDrawLog(), hdHidden);
        Assert.That(hdClassic.SequenceEqual(hdHidden), Is.False, "HD Modern still shows the classic sprites when Live 3D is off");

        var castleData = new ArcadeData(ArcadeData.AssetDirectory, 4);
        var castle = CastleRescueGame(complete: true);
        var castleClassic = DrawClassic(castleData, castle, hide3D: false);
        var castleHidden = DrawClassic(castleData, castle, hide3D: true);
        Assert.That(castleHidden.SequenceEqual(castleClassic), Is.False, "hiding captives must change the castle rescue picture");
        Assert.That(DrawClassic(castleData, castle, hide3D: false), Is.EqualTo(castleClassic),
            "Classic castle rescue must keep King and Princess sprites when Live 3D is off");
    }

    [Test]
    public void Live3DPipelineDrawsBatch2LooksInsideTheirHitboxes()
    {
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var software = new Software3DRasterizer(catalog, models);

        var opening = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), playOpening: true);
        for (var tick = 0; tick < 140; tick++)
            opening.Tick(default);
        var openingSnap = SceneExtractor.Extract(opening, null);
        Assert.That(software.TryRender(openingSnap, opening), Is.True);
        AssertActorDrawn(software, openingSnap, openingSnap.Actors.Single(a => a.Palette == 0x42), "Alex");
        AssertActorDrawn(software, openingSnap, openingSnap.Actors.Single(a => a.Kind == ActorKind.Hero), "Ido");

        var villageData = new ArcadeData(ArcadeData.AssetDirectory, 1);
        foreach (var routine in new[] { 0x99c0, 0x99da, 0x99ec, 0x99fe })
        {
            var game = new Game(villageData);
            game.Spawn(villageData.Spawns.First(s => s.Routine == routine));
            var villager = game.Actors.Single(a => a.Kind == ActorKind.Villager);
            villager.X = game.Hero.X + 48;
            villager.Z = game.Hero.Z;
            villager.Y = game.Ground(villager.X, villager.Z);
            var snapshot = SceneExtractor.Extract(game, null);
            Assert.That(software.TryRender(snapshot, game), Is.True);
            AssertActorDrawn(software, snapshot, snapshot.Actors.Single(a => a.Id == villager.Id),
                "villager 0x" + villager.Palette.ToString("x"));
        }

        var castle = CastleRescueGame(complete: true);
        var castleSnap = SceneExtractor.Extract(castle, null);
        Assert.That(software.TryRender(castleSnap, castle), Is.True);
        AssertActorDrawn(software, castleSnap, castleSnap.Actors.Single(a => a.Kind == ActorKind.King), "King");
        AssertActorDrawn(software, castleSnap, castleSnap.Actors.Single(a => a.Kind == ActorKind.Princess), "Princess");
    }

    [Test]
    public void WriteLive3DVerificationArtifacts()
    {
        var artifacts = "/opt/cursor/artifacts";
        if (!Directory.Exists(artifacts))
            Assert.Ignore("Walkthrough artifacts directory is not mounted.");
        Directory.CreateDirectory(artifacts);

        var openingData = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var opening = new Game(openingData, playOpening: true);
        for (var tick = 0; tick < 140; tick++)
            opening.Tick(default);
        WriteLiveFrame(openingData, opening, Path.Combine(artifacts, "batch2_stage1_alex.png"));

        var portraits = new List<(string Label, int[] Pixels)>
        {
            ("alex", RenderLivePortrait(new ArcadeData(ArcadeData.AssetDirectory, 0), OpeningAlexGame(), a => a.Palette == 0x42)),
            ("villager_man", RenderVillagerPortrait(0x99c0)),
            ("villager_woman", RenderVillagerPortrait(0x99da)),
            ("villager_boy", RenderVillagerPortrait(0x99ec)),
            ("villager_girl", RenderVillagerPortrait(0x99fe))
        };
        var castle = CastleRescueGame(complete: true);
        portraits.Add(("king", RenderLivePortrait(new ArcadeData(ArcadeData.AssetDirectory, 4), castle, a => a.Kind == ActorKind.King)));
        portraits.Add(("princess", RenderLivePortrait(new ArcadeData(ArcadeData.AssetDirectory, 4), castle, a => a.Kind == ActorKind.Princess)));

        WriteContactSheet(portraits, Path.Combine(artifacts, "batch2_villagers_and_royals.png"));
        Assert.That(File.Exists(Path.Combine(artifacts, "batch2_stage1_alex.png")), Is.True);
        Assert.That(File.Exists(Path.Combine(artifacts, "batch2_villagers_and_royals.png")), Is.True);
    }

    [Test]
    public void ShippedCharacterAndWeaponGlbCountsMatchTheLive3DCast()
    {
        var characters = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Assets", "3D", "characters"), "*.glb");
        var weapons = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Assets", "3D", "weapons"), "*.glb");
        Assert.That(characters, Has.Length.EqualTo(22));
        Assert.That(weapons, Has.Length.EqualTo(8));
        foreach (var name in Batch2Files)
            Assert.That(File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "3D", name)), Is.True, name);
    }

    private static void PresentLive(Live3DPresenter presenter, Game game)
    {
        var data = game.AreaIndex == 0
            ? new ArcadeData(ArcadeData.AssetDirectory, 0)
            : new ArcadeData(ArcadeData.AssetDirectory, game.AreaIndex);
        var classicScreen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        new ArcadeRenderer(data).Draw(classicScreen, game, effects: false);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        classicScreen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, new HdDrawLog(), game, dest), Is.True);
    }

    private static int[] DrawClassic(ArcadeData data, Game game, bool hide3D)
    {
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data);
        if (hide3D)
        {
            renderer.HideLive3DActor = actor => actor.Kind is ActorKind.Hero or ActorKind.Villager;
            renderer.HideLive3DCaptives = true;
        }
        renderer.Draw(screen, game, effects: false);
        return screen.Pixels.Select(p => (int)p).ToArray();
    }

    private static Game CastleRescueGame(bool complete)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 4);
        var game = new Game(data);
        if (complete)
        {
            typeof(Game).GetProperty(nameof(Game.Complete), BindingFlags.Instance | BindingFlags.Public)!
                .SetValue(game, true);
        }
        var throneX = 4096 - 7 - data.Stops[^1];
        var cameraY = data.CameraRange(throneX, extendLower: false).Low;
        typeof(Game).GetProperty(nameof(Game.CameraX), BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(game, (double)throneX);
        typeof(Game).GetProperty(nameof(Game.CameraY), BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(game, (double)cameraY);
        game.ViewCamera.Reset(throneX, cameraY);
        game.Hero.X = throneX + 80;
        game.Hero.Z = 4240;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        return game;
    }

    private static Assets3DCatalog Catalog() =>
        new([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);

    private static void AssertActorDrawn(Software3DRasterizer software, SceneSnapshot snapshot, ActorSnapshot actor, string label)
    {
        Assert.That(Live3DCoverage.ActorHasPixels(software.Readback, Software3DRasterizer.Width, Software3DRasterizer.Height,
            actor, snapshot), Is.True, label + " software pixels must land in the projected hitbox");
    }

    private static Game OpeningAlexGame()
    {
        var opening = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), playOpening: true);
        for (var tick = 0; tick < 140; tick++)
            opening.Tick(default);
        return opening;
    }

    private static int[] RenderVillagerPortrait(int routine)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 1);
        var game = new Game(data);
        game.Spawn(data.Spawns.First(s => s.Routine == routine));
        var villager = game.Actors.Single(a => a.Kind == ActorKind.Villager);
        villager.X = game.Hero.X + 56;
        villager.Z = game.Hero.Z;
        villager.Y = game.Ground(villager.X, villager.Z);
        game.Hero.X -= 120;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        for (var tick = 0; tick < 8; tick++)
            game.Tick(default);
        villager.X = game.Hero.X + 56;
        villager.Y = game.Ground(villager.X, villager.Z);
        return RenderLivePortrait(data, game, a => a.Id == villager.Id);
    }

    private static int[] RenderLivePortrait(ArcadeData data, Game game, Func<ActorSnapshot, bool> match)
    {
        var dest = PresentLiveFrame(data, game);
        var snapshot = SceneExtractor.Extract(game, null);
        return CropActor(dest, snapshot, snapshot.Actors.First(match));
    }

    private static int[] CropActor(int[] pixels, SceneSnapshot snapshot, ActorSnapshot actor)
    {
        const int cropW = 240;
        const int cropH = 320;
        var crop = new int[cropW * cropH];
        Array.Fill(crop, unchecked((int)0xff203040));
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, snapshot.CameraX, snapshot.CameraY);
        var cx = (int)Math.Round(sx * HdAssetKeys.Scale);
        var cy = (int)Math.Round(sy * HdAssetKeys.Scale);
        var left = cx - cropW / 2;
        var top = cy - cropH + 48;
        var width = ArcadeData.Width * HdAssetKeys.Scale;
        var height = ArcadeData.Height * HdAssetKeys.Scale;
        for (var y = 0; y < cropH; y++)
        for (var x = 0; x < cropW; x++)
        {
            var sxPix = left + x;
            var syPix = top + y;
            if ((uint)sxPix >= (uint)width || (uint)syPix >= (uint)height)
                continue;
            crop[y * cropW + x] = pixels[syPix * width + sxPix] | unchecked((int)0xff000000);
        }
        return crop;
    }

    private static void WriteLiveFrame(ArcadeData data, Game game, string path)
    {
        var dest = PresentLiveFrame(data, game);
        WriteBgraPng(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
    }

    private static int[] PresentLiveFrame(ArcadeData data, Game game)
    {
        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data)
        {
            HideLive3DActor = actor => presenter.ShouldRender3D(actor, game),
            HideLive3DCaptives = CastleRescue.Visible(game)
        };
        renderer.Draw(screen, game, effects: false);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, new HdDrawLog(), game, dest), Is.True);
        if (presenter.NeedsSpriteRestore(game))
        {
            renderer.HideLive3DActor = actor => presenter.ShouldSuppressSprite(actor, game);
            renderer.HideLive3DCaptives = presenter.ShouldSuppressCaptives(game);
            renderer.Draw(screen, game, effects: false);
            screen.CopyToBgra(classic);
            Assert.That(presenter.Present(classic, new HdDrawLog(), game, dest), Is.True);
        }
        presenter.Dispose();
        return dest;
    }

    private static void WriteContactSheet(List<(string Label, int[] Pixels)> portraits, string path)
    {
        const int cropW = 240;
        const int cropH = 320;
        const int cols = 4;
        var rows = (portraits.Count + cols - 1) / cols;
        var width = cols * cropW;
        var height = rows * (cropH + 28);
        var sheet = new int[width * height];
        Array.Fill(sheet, unchecked((int)0xff101820));
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        for (var i = 0; i < portraits.Count; i++)
        {
            var col = i % cols;
            var row = i / cols;
            var ox = col * cropW;
            var oy = row * (cropH + 28);
            var pixels = portraits[i].Pixels;
            for (var y = 0; y < cropH; y++)
            for (var x = 0; x < cropW; x++)
                sheet[(oy + y) * width + ox + x] = pixels[y * cropW + x];
        }
        var colors = new SKColor[sheet.Length];
        for (var i = 0; i < sheet.Length; i++)
        {
            var p = sheet[i];
            colors[i] = new SKColor((byte)((p >> 16) & 255), (byte)((p >> 8) & 255), (byte)(p & 255), 255);
        }
        bitmap.Pixels = colors;
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.White, TextSize = 18, IsAntialias = true, Typeface = SKTypeface.Default };
        for (var i = 0; i < portraits.Count; i++)
        {
            var col = i % cols;
            var row = i / cols;
            canvas.DrawText(portraits[i].Label, col * cropW + 10, row * (cropH + 28) + cropH + 20, paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static void WriteBgraPng(string path, int[] pixels, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var colors = new SKColor[pixels.Length];
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            colors[i] = new SKColor((byte)((p >> 16) & 255), (byte)((p >> 8) & 255), (byte)(p & 255), 255);
        }
        bitmap.Pixels = colors;
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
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
}
