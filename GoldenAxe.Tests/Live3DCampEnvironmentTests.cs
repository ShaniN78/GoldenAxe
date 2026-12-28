using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SharpGLTF.Schema2;

namespace GoldenAxe.Tests;

public class Live3DCampEnvironmentTests
{
    [SetUp]
    public void EnableCampWorld()
    {
        Live3DCameraTuner.Reset();
        CampEnvironment3D.Enabled = true;
        Stage1Environment3D.Enabled = true;
    }

    [TearDown]
    public void RestoreLegacyOverlay()
    {
        CampEnvironment3D.Enabled = false;
        Stage1Environment3D.Enabled = false;
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void EveryCampBonusStageActivatesTheFull3DNightWorld(int area)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, area);
        var game = new Game(data, startInCamp: true);
        Assert.That(game.IsCamp, Is.True);
        Assert.That(CampEnvironment3D.IsCamp(game), Is.True);
        Assert.That(CampEnvironment3D.IsActive(game), Is.True);
        Assert.That(Stage1Environment3D.IsActive(game), Is.False,
            "camp bonus stages must not reuse the Stage 1 daylight world");

        var snapshot = SceneExtractor.Extract(game, null);
        Assert.That(snapshot.IsCamp, Is.True);
        Assert.That(CampEnvironment3D.IsActive(snapshot), Is.True);
        Assert.That(Stage1Environment3D.IsActive(snapshot), Is.False);

        CampEnvironment3D.Enabled = false;
        Assert.That(CampEnvironment3D.IsActive(game), Is.False);
        CampEnvironment3D.Enabled = true;
    }

    [Test]
    public void Stage1AndLaterCombatStagesDoNotActivateTheCampWorld()
    {
        var stage1 = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        Assert.That(stage1.IsCamp, Is.False);
        Assert.That(CampEnvironment3D.IsActive(stage1), Is.False);
        Assert.That(Stage1Environment3D.IsActive(stage1), Is.True);

        var later = new SceneSnapshot { AreaIndex = 2, IsCamp = false };
        Assert.That(CampEnvironment3D.IsActive(later), Is.False);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void CampClearingKeepsAFlatWalkSurfaceAndFramesPropsOutsidePlay(int area)
    {
        var game = Camp(area);
        var layout = CampEnvironment3D.BuildLayout(game);
        Assert.That(layout, Is.Not.Empty);

        var floor = (float)game.Hero.Y;
        var grounds = layout.Where(i => i.Kind == CampPropKind.Ground).ToArray();
        Assert.That(grounds, Is.Not.Empty);
        foreach (var ground in grounds)
        {
            var walkY = ground.Y - CampEnvironment3D.WalkSurfaceMeters * CampEnvironment3D.ArcadeUnitsPerMeter;
            Assert.That(walkY, Is.EqualTo(floor).Within(0.05f),
                "camp ground walk surface must sit on the arcade camp floor");
        }

        CampEnvironment3D.WalkBounds(game, out var minX, out var maxX, out var minZ, out var maxZ);
        Assert.That(maxX - minX, Is.GreaterThan(200f));
        Assert.That(maxZ - minZ, Is.GreaterThan(80f));

        Assert.That(layout.Any(i => i.Kind == CampPropKind.Tree), Is.True);
        Assert.That(layout.Any(i => i.Kind == CampPropKind.Boulder), Is.True);
        Assert.That(layout.Any(i => i.Kind == CampPropKind.Cliff), Is.True);
        Assert.That(layout.Any(i => i.Kind == CampPropKind.FallenLog), Is.True);
        Assert.That(layout.Any(i => i.Kind == CampPropKind.Bedroll), Is.True);

        foreach (var prop in layout.Where(i => i.Kind is not CampPropKind.Ground and not CampPropKind.Bedroll))
        {
            Assert.That(CampEnvironment3D.OverlapsWalkable(prop, minX, maxX, minZ, maxZ), Is.False,
                $"{prop.Kind} at ({prop.X:0},{prop.Z:0}) must stay outside the playable clearing");
            Assert.That(prop.Y, Is.EqualTo(floor).Within(0.05f));
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void BedrollSitsUnderTheSleepingHeroAndClearOfTheCampfire(int character)
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), character, startInCamp: true);
        var fire = game.Actors.Single(a => a.Kind == ActorKind.Campfire);
        var arcadeHeroX = game.Hero.X;
        var arcadeHeroZ = game.Hero.Z;
        var layout = CampEnvironment3D.BuildLayout(game);
        var bed = layout.Single(i => i.Kind == CampPropKind.Bedroll);

        var snapshot = SceneExtractor.Extract(game, null);
        var sleeper = snapshot.Actors.Single(a => a.Kind == ActorKind.Hero);
        Assert.That(sleeper.X, Is.EqualTo(arcadeHeroX + CampScene3D.SleepOffsetX).Within(0.01));
        Assert.That(sleeper.Z, Is.EqualTo(arcadeHeroZ + CampScene3D.SleepOffsetZ).Within(0.01));
        Assert.That(bed.X, Is.EqualTo((float)sleeper.X).Within(10f),
            "bedroll must sit under the sleeping hero render position");
        Assert.That(bed.Z, Is.EqualTo((float)sleeper.Z + CampEnvironment3D.BedrollOffsetZ).Within(0.05f));
        Assert.That(bed.Y, Is.EqualTo((float)game.Hero.Y).Within(0.05f));
        Assert.That(Math.Abs(MathF.Cos(bed.Yaw)), Is.GreaterThan(0.92f),
            "bedroll long axis must run left-to-right with the sleeping hero on screen");

        CampEnvironment3D.BedrollWorldBounds(bed, out _, out var bedRight, out _, out _);
        var fireLeft = (float)fire.X - CampScene3D.CampfireRadiusArcade;
        Assert.That(bedRight + CampScene3D.SleepClearanceArcade, Is.LessThan(fireLeft),
            $"bedroll must stay clear of the campfire logs, bedRight={bedRight:0.00} fireLeft={fireLeft:0.00}");

        Assert.That(game.Hero.X, Is.EqualTo(arcadeHeroX), "arcade camp rest X stays unchanged");
        Assert.That(game.Hero.Z, Is.EqualTo(arcadeHeroZ));
        Assert.That(fire.X, Is.EqualTo(arcadeHeroX + 24).Within(0.01));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void SleepingHeroRenderedBoundsRestSquarelyOnTheBedrollClearOfTheCampfire(int character)
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0), character, startInCamp: true);
        var fire = game.Actors.Single(a => a.Kind == ActorKind.Campfire);
        var arcadeHeroX = game.Hero.X;
        var arcadeHeroZ = game.Hero.Z;
        var snapshot = SceneExtractor.Extract(game, null);
        var sleeper = snapshot.Actors.Single(a => a.Kind == ActorKind.Hero);
        var bed = CampEnvironment3D.BuildLayout(game).Single(i => i.Kind == CampPropKind.Bedroll);

        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        var models = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(models);
        var binding = catalog.TryBind(ActorKind.Hero, game.Hero.Palette, game.Character.MagicKey);
        var model = models.TryLoad(binding.Model);
        var posed = draw.Pose(model, binding, sleeper, Live3DClip.Sleep, 0, null, 0, game.TickCount, false);
        var yaw = ObliqueCamera.ArtisticYaw(sleeper.Facing, model.FacesPlusZ);

        float bodyMinX = float.PositiveInfinity, bodyMaxX = float.NegativeInfinity;
        foreach (var prim in posed)
        {
            if (prim.Positions == null || prim.Metal)
                continue;
            for (var i = 0; i < prim.Positions.Length; i += 3)
            {
                ObliqueCamera.TransformModel(prim.Positions[i], prim.Positions[i + 1], prim.Positions[i + 2],
                    yaw, Live3DCameraTuner.PitchRadians, Live3DCameraTuner.Scale, out var rx, out _, out _);
                bodyMinX = Math.Min(bodyMinX, (float)sleeper.X + rx);
                bodyMaxX = Math.Max(bodyMaxX, (float)sleeper.X + rx);
            }
        }

        var instance = model.Template.CreateInstance();
        MixamoAnimator.Pose(instance, model, sleeper, Live3DClip.Sleep, 0, null, 0, game.TickCount);
        var head = MixamoAnimator.JointPosition(instance, "mixamorig:Head") * model.Scale;
        var boot = MixamoAnimator.JointPosition(instance, "mixamorig:LeftFoot") * model.Scale;
        ObliqueCamera.TransformModel(head.X, head.Y, head.Z, yaw, Live3DCameraTuner.PitchRadians, Live3DCameraTuner.Scale,
            out var headX, out _, out _);
        ObliqueCamera.TransformModel(boot.X, boot.Y, boot.Z, yaw, Live3DCameraTuner.PitchRadians, Live3DCameraTuner.Scale,
            out var bootX, out _, out _);
        var worldHeadX = (float)sleeper.X + headX;
        var worldBootX = (float)sleeper.X + bootX;
        Assert.That(worldBootX, Is.GreaterThan(worldHeadX + 12f),
            "the sleeper lies left-to-right on screen, head on the left and boots on the right");

        CampEnvironment3D.BedrollWorldBounds(bed, out var bedMinX, out var bedMaxX, out var bedMinZ, out var bedMaxZ);
        Assert.That(bedMaxX - bedMinX, Is.GreaterThan(bedMaxZ - bedMinZ + 8f),
            "bedroll long axis must run left-to-right under the sleeper");
        Assert.That(worldHeadX, Is.GreaterThanOrEqualTo(bedMinX - 1.5f),
            "the hero's head must rest on the bedroll, not hang off the left edge");
        Assert.That(worldBootX, Is.LessThanOrEqualTo(bedMaxX + 1.5f),
            "the hero's boots must rest on the bedroll, not hang off the right edge");
        Assert.That(bodyMinX, Is.GreaterThanOrEqualTo(bedMinX - 1.5f));
        Assert.That(bodyMaxX, Is.LessThanOrEqualTo(bedMaxX + 1.5f),
            "sleeping body must rest squarely on the bedroll from head to boots");

        var bodyCenterX = (bodyMinX + bodyMaxX) * 0.5f;
        Assert.That(bed.X, Is.EqualTo(bodyCenterX).Within(6f), "bedroll must be centered under the sleeper");
        Assert.That(bed.Z, Is.EqualTo((float)sleeper.Z + CampEnvironment3D.BedrollOffsetZ).Within(0.05f));

        float heroMinSX = float.PositiveInfinity, heroMaxSX = float.NegativeInfinity;
        float heroMinSY = float.PositiveInfinity, heroMaxSY = float.NegativeInfinity;
        foreach (var prim in posed)
        {
            if (prim.Positions == null || prim.Metal)
                continue;
            for (var i = 0; i < prim.Positions.Length; i += 3)
            {
                var (sx, sy) = ObliqueCamera.ProjectHero(sleeper.X, sleeper.Z, sleeper.Y, sleeper.Facing,
                    prim.Positions[i], prim.Positions[i + 1], prim.Positions[i + 2], yaw,
                    snapshot.CameraX, snapshot.CameraY, 0, 0);
                heroMinSX = Math.Min(heroMinSX, (float)sx);
                heroMaxSX = Math.Max(heroMaxSX, (float)sx);
                heroMinSY = Math.Min(heroMinSY, (float)sy);
                heroMaxSY = Math.Max(heroMaxSY, (float)sy);
            }
        }
        float bedMinSX = float.PositiveInfinity, bedMaxSX = float.NegativeInfinity;
        float bedMinSY = float.PositiveInfinity, bedMaxSY = float.NegativeInfinity;
        foreach (var x in new[] { bedMinX, bedMaxX })
        foreach (var z in new[] { bedMinZ, bedMaxZ })
        {
            var (sx, sy) = ObliqueCamera.Project(x, z, bed.Y, snapshot.CameraX, snapshot.CameraY);
            bedMinSX = Math.Min(bedMinSX, (float)sx);
            bedMaxSX = Math.Max(bedMaxSX, (float)sx);
            bedMinSY = Math.Min(bedMinSY, (float)sy);
            bedMaxSY = Math.Max(bedMaxSY, (float)sy);
        }
        Assert.That(heroMinSX, Is.GreaterThanOrEqualTo(bedMinSX - 2f));
        Assert.That(heroMaxSX, Is.LessThanOrEqualTo(bedMaxSX + 2f),
            "on screen the sleeper must lie on the bedroll from head to boots");
        Assert.That((heroMinSY + heroMaxSY) * 0.5f, Is.EqualTo((bedMinSY + bedMaxSY) * 0.5f).Within(6f),
            "on screen the bedroll must sit under the sleeper, not leave the body on the far edge");

        CampEnvironment3D.BedrollPillowAndFoot(bed, out var pillowX, out var footX);
        Assert.That(pillowX, Is.LessThan(footX), "the rolled pillow sits on the left, the foot of the mat on the right");
        Assert.That(Math.Abs(worldHeadX - pillowX), Is.LessThan(Math.Abs(worldHeadX - footX)),
            "head must rest nearer the rolled pillow than the foot of the mat");
        Assert.That(Math.Abs(worldBootX - footX), Is.LessThan(Math.Abs(worldBootX - pillowX)),
            "boots must rest nearer the foot of the mat than the pillow");

        var fireLeft = (float)fire.X - CampScene3D.CampfireRadiusArcade;
        Assert.That(bedMaxX + CampScene3D.SleepClearanceArcade, Is.LessThan(fireLeft),
            $"rotated bedroll must stay clear of the campfire, bedMaxX={bedMaxX:0.00} fireLeft={fireLeft:0.00}");
        Assert.That(bodyMaxX + CampScene3D.SleepClearanceArcade, Is.LessThan(fireLeft));

        Assert.That(game.Hero.X, Is.EqualTo(arcadeHeroX), "arcade camp rest X stays unchanged");
        Assert.That(game.Hero.Z, Is.EqualTo(arcadeHeroZ));
        Assert.That(fire.X, Is.EqualTo(arcadeHeroX + 24).Within(0.01));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void Live3DCampLayoutStaysLockedWhenTheHeroWalksTheClearing(int area)
    {
        var game = Camp(area);
        WakeHero(game);
        var rest = SnapshotCampFrame(game);
        Assert.That(rest.Layout, Is.Not.Empty);

        foreach (var (x, z) in WalkableCampSamples(game))
        {
            PlaceHero(game, x, z);
            game.Tick(default);
            var frame = SnapshotCampFrame(game);
            AssertLockedCampFrame(rest, frame, game,
                $"hero at ({game.Hero.X:0.0},{game.Hero.Z:0.0}) must not drag the night-camp world");
        }
    }

    [Test]
    public void Live3DCampCameraAndPropsStayPutWhileHeroAndCoopPartnerChaseThieves()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, startInCamp: true);
        Assert.That(game.JoinPlayer2(2), Is.True);
        game.PlaceCampHeroes();
        WakeHero(game);
        if (game.Hero2 != null)
        {
            game.Hero2.SetState(FighterState.Idle, game.Hero2.Moves.Idle);
            game.Hero2.Y = game.Ground(game.Hero2.X, game.Hero2.Z);
        }

        var rest = SnapshotCampFrame(game);
        var startHero = (game.Hero.X, game.Hero.Z);
        var startHero2 = game.Hero2 == null ? startHero : (game.Hero2.X, game.Hero2.Z);

        for (var i = 0; i < 90; i++)
            game.TickCoop(new CoopInput(new GameInput(X: -1, Z: -1), new GameInput(X: 1, Z: 1)));
        var left = SnapshotCampFrame(game);
        Assert.That(Math.Abs(game.Hero.X - startHero.X) + Math.Abs(game.Hero.Z - startHero.Z), Is.GreaterThan(12),
            "P1 must actually walk the camp clearing");
        AssertLockedCampFrame(rest, left, game, "P1 walking up-left must leave the camp frame locked");

        for (var i = 0; i < 140; i++)
            game.TickCoop(new CoopInput(new GameInput(X: 1, Z: 1), new GameInput(X: -1, Z: -1)));
        var right = SnapshotCampFrame(game);
        Assert.That(Math.Abs(game.Hero.X - startHero.X) + Math.Abs(game.Hero.Z - startHero.Z), Is.GreaterThan(12),
            "P1 must reach the lower-right of the clearing");
        if (game.Hero2 != null)
        {
            Assert.That(Math.Abs(game.Hero2.X - startHero2.X) + Math.Abs(game.Hero2.Z - startHero2.Z), Is.GreaterThan(8),
                "P2 must walk the camp clearing independently of the locked world");
        }
        AssertLockedCampFrame(rest, right, game, "co-op chase must leave campfire, bedroll and ground locked");

        var awake = SceneExtractor.Extract(game, null);
        foreach (var actor in awake.Actors.Where(a => a.Kind is ActorKind.Hero or ActorKind.Thief))
        {
            var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, awake.CameraX, awake.CameraY);
            var arcade = game.Project(actor.X, actor.Z, actor.Y);
            Assert.That(sx, Is.EqualTo(arcade.X).Within(0.05),
                $"{actor.Kind} 3D feet X must stay on the arcade hitbox");
            Assert.That(sy, Is.EqualTo(arcade.Y).Within(0.05),
                $"{actor.Kind} 3D feet Y must stay on the arcade hitbox");
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void CampGroundCoversTheViewportBottomWithNoNightSkyGap(int area)
    {
        var game = Camp(area);
        WakeHero(game);
        // Walking toward the back of the clearing is what currently drags the ground
        // up the screen and opens a night-sky gap under the camp floor.
        PlaceHero(game, game.Hero.X, MinWalkZ(game));
        game.Tick(default);
        var snapshot = SceneExtractor.Extract(game, null);
        var layout = CampEnvironment3D.BuildLayout(game);
        var grounds = layout.Where(i => i.Kind == CampPropKind.Ground).ToArray();
        Assert.That(grounds, Is.Not.Empty);

        var floor = CampEnvironment3D.FloorY(game);
        var frontZ = grounds.Max(g => g.Z + CampEnvironment3D.GroundMeshFrontMeters * CampEnvironment3D.ArcadeUnitsPerMeter * g.Scale);
        var backZ = grounds.Min(g => g.Z - CampEnvironment3D.GroundMeshBackMeters * CampEnvironment3D.ArcadeUnitsPerMeter * g.Scale);
        var leftX = grounds.Min(g => g.X - CampEnvironment3D.GroundMeshHalfWidthMeters * CampEnvironment3D.ArcadeUnitsPerMeter * g.Scale);
        var rightX = grounds.Max(g => g.X + CampEnvironment3D.GroundMeshHalfWidthMeters * CampEnvironment3D.ArcadeUnitsPerMeter * g.Scale);

        foreach (var x in new[] { leftX + 8f, (leftX + rightX) * 0.5f, rightX - 8f })
        {
            var (_, frontY) = ObliqueCamera.Project(x, frontZ, floor, snapshot.CameraX, snapshot.CameraY);
            Assert.That(frontY, Is.GreaterThanOrEqualTo(ArcadeData.Height - 0.5),
                $"camp ground front must cover the viewport bottom, frontY={frontY:0.00} at x={x:0.0}");
        }

        var (_, backY) = ObliqueCamera.Project((leftX + rightX) * 0.5f, backZ, floor, snapshot.CameraX, snapshot.CameraY);
        Assert.That(backY, Is.LessThan(ArcadeData.Height * 0.62),
            "the far camp ground edge must sit behind the clearing so night sky can read above the trees");
        var viewLeft = 4096 - snapshot.CameraX - 8;
        var viewRight = viewLeft + ArcadeData.Width;
        Assert.That(leftX, Is.LessThan(viewLeft),
            "camp ground must extend past the left edge of the locked viewport");
        Assert.That(rightX, Is.GreaterThan(viewRight),
            "camp ground must extend past the right edge of the locked viewport");
    }

    [Test]
    public void CampNightMoodIsCoolMoonlightAndCampfireLightFlickers()
    {
        var game = Camp(0);
        var mood = CampEnvironment3D.MoodFor(game);
        Assert.That(mood, Is.Not.Null);
        Assert.That(mood.Value.AmbientB, Is.GreaterThan(mood.Value.AmbientR),
            "night camp ambient must read as cool moonlight");
        Assert.That(mood.Value.SunB, Is.GreaterThan(mood.Value.SunR * 0.85f));
        Assert.That(mood.Value.AmbientR + mood.Value.AmbientG + mood.Value.AmbientB, Is.LessThan(0.95f),
            "night ambient must stay darker than the Stage 1 wilderness day");

        var rig = new LightingRig();
        rig.Collect(game);
        Assert.That(rig.Stage.AmbientB, Is.GreaterThan(rig.Stage.AmbientR));
        var torch = rig.Points.ToArray().Single(light => light.Kind == PointLightKind.Torch);
        Assert.That(torch.R, Is.GreaterThan(torch.B));
        Assert.That(torch.G, Is.GreaterThan(torch.B));
        Assert.That(torch.Intensity, Is.GreaterThan(1.2f));
        Assert.That(torch.Radius, Is.GreaterThanOrEqualTo(CampScene3D.CampfireLightRadius));

        var fire = game.Actors.Single(a => a.Kind == ActorKind.Campfire);
        var a = CampEnvironment3D.CampfireLight(fire, 0);
        var b = CampEnvironment3D.CampfireLight(fire, 11);
        Assert.That(a.Intensity, Is.Not.EqualTo(b.Intensity).Within(0.0001f));

        var sleeper = SceneExtractor.Extract(game, null).Actors.Single(x => x.Kind == ActorKind.Hero);
        Assert.That(rig.PointContribution((float)sleeper.X, (float)sleeper.Y, (float)sleeper.Z), Is.GreaterThan(0.15f),
            "campfire light must still reach the sleeping hero on the bedroll");
    }

    [Test]
    public void CampKitLoadsBedrollLogAndReusedForestProps()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Assets", "3D");
        var catalog = new Assets3DCatalog([root]);
        foreach (CampPropKind kind in Enum.GetValues<CampPropKind>())
        {
            var path = CampEnvironment3D.ModelPath(kind);
            var bytes = catalog.TryReadModel(path);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty, path);
            using var stream = new MemoryStream(bytes);
            var model = GltfModelCache.Decode(path, ModelRoot.ReadGLB(stream));
            Assert.That(model.Primitives, Is.Not.Empty, path);
            foreach (var primitive in model.Primitives)
            {
                Assert.That(primitive.BaseColorTexture, Is.Not.Null, path);
                Assert.That(primitive.NormalTexture, Is.Not.Null, path);
                Assert.That(primitive.MetallicRoughnessTexture, Is.Not.Null, path);
            }
        }

        var bed = Decode(catalog, CampEnvironment3D.BedrollModel);
        Assert.That(MinY(bed), Is.EqualTo(0f).Within(0.02f), "bedroll bottom sits at Y=0");
        Assert.That(MaxY(bed) - MinY(bed), Is.EqualTo(0.441f).Within(0.03f));
        var log = Decode(catalog, CampEnvironment3D.FallenLogModel);
        Assert.That(MinY(log), Is.EqualTo(0f).Within(0.02f));
        Assert.That(MaxX(log) - MinX(log), Is.EqualTo(2.60f).Within(0.05f));
        Assert.That(catalog.TryResolveModel(CampScene3D.CampfireModel), Is.Not.Null);
        Assert.That(catalog.TryResolveModel("characters/thief_gnome.glb"), Is.Not.Null);
    }

    [Test]
    public void GpuCampWorldFillsTheFramebufferAndKeepsTheSleeperVisible()
    {
        var game = Camp(0);
        game.Tick(default);
        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        var models = new GltfModelCache(catalog);
        var snapshot = SceneExtractor.Extract(game, null);
        var lighting = new LightingRig();
        lighting.Collect(game);
        var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("OpenGL context unavailable");
        try
        {
            var renderer = new Live3DRenderer(device, catalog, models);
            Assert.That(renderer.TryRender(snapshot, game, lighting), Is.True, renderer.LastError);
            Assert.That(renderer.DrewEnvironment, Is.True, "Camp Live 3D must draw the opaque night world");
            Assert.That(renderer.OpaquePixels, Is.GreaterThan(GlDevice.Width * GlDevice.Height / 2),
                "Camp 3D world must fill the Live 3D framebuffer with zero 2D backdrop");
            var hero = snapshot.Actors.First(a => a.Kind == ActorKind.Hero);
            Assert.That(Live3DCoverage.ActorHasPixels(renderer.ActorCoverage, GlDevice.Width, GlDevice.Height,
                hero, snapshot), Is.True, "the sleeping hero must still shade 3D pixels on the camp world");
            var fire = snapshot.Campfires.Single();
            Assert.That(renderer.DrewCampfire(fire.Id), Is.True);
            renderer.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    [Test]
    public void Live3DCampPresentUsesTheWorldCompositorInsteadOfThe2DBackdrop()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = Camp(0);
        for (var i = 0; i < 8; i++)
            game.Tick(default);
        var hd = HdPresenter.CreateDefault();
        using var presenter = new Live3DPresenter(hd);
        if (!presenter.TryInitialize())
            Assert.Ignore(presenter.FallbackReason ?? "OpenGL context unavailable");
        var effects = new PresentationEffects();
        effects.Update(game, 1f / 60f, world3D: true);
        presenter.Lighting = effects.Rig;
        presenter.Particles = effects.Pool;
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var arcade = new ArcadeRenderer(data)
        {
            HideLive3DActor = actor => presenter.ShouldRender3D(actor, game)
        };
        var log = new HdDrawLog { Catalog = hd.Catalog };
        arcade.HdLog = log;
        arcade.Draw(screen, game, effects: true);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, log, game, dest), Is.True);
        Assert.That(presenter.DrewWorld, Is.True,
            "Camp Live 3D must composite the opaque 3D night world, not the 2D camp backdrop");
        var opaque = dest.Count(p => ((p >> 24) & 255) >= 250);
        Assert.That(opaque, Is.GreaterThan(dest.Length / 2));
    }

    private static Game Camp(int area) =>
        new(new ArcadeData(ArcadeData.AssetDirectory, area), startInCamp: true);

    private static void WakeHero(Game game)
    {
        for (var i = 0; i < 520 && game.Hero.State is FighterState.Sleeping or FighterState.GettingUp; i++)
            game.Tick(default);
        Assert.That(game.Hero.State, Is.Not.EqualTo(FighterState.Sleeping));
        Assert.That(game.Hero.State, Is.Not.EqualTo(FighterState.GettingUp));
    }

    private static void PlaceHero(Game game, double x, double z)
    {
        game.Hero.X = x;
        game.Hero.Z = z;
        game.Hero.Y = game.Ground(x, z);
    }

    private static double MinWalkZ(Game game)
    {
        CampEnvironment3D.WalkBounds(game, out _, out _, out var minZ, out _);
        return minZ + 4;
    }

    private static IEnumerable<(double X, double Z)> WalkableCampSamples(Game game)
    {
        CampEnvironment3D.WalkBounds(game, out var minX, out var maxX, out var minZ, out var maxZ);
        var floor = game.Hero.Y;
        double[] xs = [minX + 8, (minX + maxX) * 0.5, maxX - 8];
        double[] zs = [minZ + 4, (minZ + maxZ) * 0.5, maxZ - 4];
        foreach (var x in xs)
        foreach (var z in zs)
        {
            if (Math.Abs(game.Ground(x, z) - floor) < 0.5)
                yield return (x, z);
        }
    }

    private readonly record struct CampFrame(
        double CameraX, double CameraY,
        float BedX, float BedZ, float FireX, float FireZ,
        float Ground0X, float Ground0Z,
        float TreeX, float TreeZ,
        (float X, float Z, float Y, CampPropKind Kind, int Id)[] Layout);

    private static CampFrame SnapshotCampFrame(Game game)
    {
        var snapshot = SceneExtractor.Extract(game, null);
        var layout = CampEnvironment3D.BuildLayout(game);
        var bed = layout.Single(i => i.Kind == CampPropKind.Bedroll);
        var fire = game.Actors.Single(a => a.Kind == ActorKind.Campfire);
        var ground = layout.First(i => i.Kind == CampPropKind.Ground);
        var tree = layout.First(i => i.Kind == CampPropKind.Tree);
        return new CampFrame(
            snapshot.CameraX, snapshot.CameraY,
            bed.X, bed.Z, (float)fire.X, (float)fire.Z,
            ground.X, ground.Z, tree.X, tree.Z,
            layout.Select(i => (i.X, i.Z, i.Y, i.Kind, i.Id)).ToArray());
    }

    private static void AssertLockedCampFrame(CampFrame rest, CampFrame now, Game game, string because)
    {
        Assert.That(now.CameraX, Is.EqualTo(rest.CameraX).Within(0.001), because + " (CameraX)");
        Assert.That(now.CameraY, Is.EqualTo(rest.CameraY).Within(0.001), because + " (CameraY)");
        Assert.That(now.Layout.Length, Is.EqualTo(rest.Layout.Length), because + " (instance count)");
        for (var i = 0; i < rest.Layout.Length; i++)
        {
            Assert.That(now.Layout[i].Kind, Is.EqualTo(rest.Layout[i].Kind), because);
            Assert.That(now.Layout[i].Id, Is.EqualTo(rest.Layout[i].Id), because);
            Assert.That(now.Layout[i].X, Is.EqualTo(rest.Layout[i].X).Within(0.01f), because + $" ({rest.Layout[i].Kind} X)");
            Assert.That(now.Layout[i].Z, Is.EqualTo(rest.Layout[i].Z).Within(0.01f), because + $" ({rest.Layout[i].Kind} Z)");
            Assert.That(now.Layout[i].Y, Is.EqualTo(rest.Layout[i].Y).Within(0.01f), because + $" ({rest.Layout[i].Kind} Y)");
        }

        AssertProjectedLock(rest.BedX, rest.BedZ, now.BedX, now.BedZ, rest, now, game, "bedroll", because);
        AssertProjectedLock(rest.FireX, rest.FireZ, now.FireX, now.FireZ, rest, now, game, "campfire", because);
        AssertProjectedLock(rest.Ground0X, rest.Ground0Z, now.Ground0X, now.Ground0Z, rest, now, game, "ground", because);
        AssertProjectedLock(rest.TreeX, rest.TreeZ, now.TreeX, now.TreeZ, rest, now, game, "tree", because);
    }

    private static void AssertProjectedLock(float restX, float restZ, float nowX, float nowZ,
        CampFrame rest, CampFrame now, Game game, string name, string because)
    {
        var floor = game.Ground(restX, restZ);
        var (rx, ry) = ObliqueCamera.Project(restX, restZ, floor, rest.CameraX, rest.CameraY);
        var (nx, ny) = ObliqueCamera.Project(nowX, nowZ, game.Ground(nowX, nowZ), now.CameraX, now.CameraY);
        Assert.That(nx, Is.EqualTo(rx).Within(0.05), because + $" ({name} screen X)");
        Assert.That(ny, Is.EqualTo(ry).Within(0.05), because + $" ({name} screen Y)");
    }

    private static GltfModel Decode(Assets3DCatalog catalog, string path)
    {
        var bytes = catalog.TryReadModel(path);
        using var stream = new MemoryStream(bytes);
        return GltfModelCache.Decode(path, ModelRoot.ReadGLB(stream));
    }

    private static float MinY(GltfModel model) => Extrema(model, 1, true);
    private static float MaxY(GltfModel model) => Extrema(model, 1, false);
    private static float MinX(GltfModel model) => Extrema(model, 0, true);
    private static float MaxX(GltfModel model) => Extrema(model, 0, false);

    private static float Extrema(GltfModel model, int axis, bool min)
    {
        var value = min ? float.PositiveInfinity : float.NegativeInfinity;
        foreach (var primitive in model.Primitives)
        {
            for (var i = axis; i < primitive.Positions.Length; i += 3)
                value = min ? Math.Min(value, primitive.Positions[i]) : Math.Max(value, primitive.Positions[i]);
        }
        return value;
    }
}
