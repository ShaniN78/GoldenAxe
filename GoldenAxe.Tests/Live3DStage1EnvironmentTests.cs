using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SharpGLTF.Schema2;

namespace GoldenAxe.Tests;

public class Live3DStage1EnvironmentTests
{
    [SetUp]
    public void ResetFlags()
    {
        Live3DCameraTuner.Reset();
        Stage1Environment3D.Enabled = true;
    }

    [TearDown]
    public void RestoreLegacyOverlay() => Stage1Environment3D.Enabled = false;

    [Test]
    public void Stage1LayoutCoversTheArcadeScrollAndWalkLane()
    {
        Assert.That(Stage1Environment3D.IsStage1(0, false), Is.True);
        Assert.That(Stage1Environment3D.IsStage1(0, true), Is.False);
        Assert.That(Stage1Environment3D.IsStage1(1, false), Is.False);
        Assert.That(Stage1Environment3D.ArcadeUnitsPerMeter, Is.EqualTo(40.8f).Within(0.01f));
        Assert.That(Stage1Environment3D.GroundTileArcade, Is.EqualTo(326.4f).Within(0.05f));
        Assert.That(Stage1Environment3D.FloorY, Is.EqualTo(4864f));
        Assert.That(Stage1Environment3D.LedgeY, Is.EqualTo(4816f));

        var grounds = Stage1Environment3D.Instances
            .Where(i => i.Kind is Stage1PropKind.WildernessGround or Stage1PropKind.VillageGround)
            .ToArray();
        Assert.That(grounds, Is.Not.Empty);
        Assert.That(grounds.Min(i => i.X - Stage1Environment3D.HalfWidth(i)), Is.LessThanOrEqualTo(4104f));
        Assert.That(grounds.Max(i => i.X + Stage1Environment3D.HalfWidth(i)), Is.GreaterThanOrEqualTo(5623f));
        foreach (var ground in grounds)
        {
            var walkY = ground.Y - Stage1Environment3D.WalkSurfaceMeters * Stage1Environment3D.ArcadeUnitsPerMeter;
            Assert.That(walkY, Is.EqualTo(Stage1Environment3D.FloorY).Within(0.05f),
                "ground walk surface must sit on arcade floor Y=4864");
        }

        Assert.That(Stage1Environment3D.Instances.Any(i => i.Kind == Stage1PropKind.Ledge), Is.False,
            "the real cliff is HeightMap geometry, not stretched village ledge tiles");
        Stage1HeightField.CliffBounds(out var cliffMinX, out var cliffMaxX, out var cliffMinZ, out var cliffMaxZ);
        Assert.That(cliffMinX, Is.EqualTo(4832));
        Assert.That(cliffMaxX, Is.EqualTo(5207));
        Assert.That(cliffMinZ, Is.EqualTo(4168));
        Assert.That(cliffMaxZ, Is.EqualTo(4223));
        Assert.That(Stage1CliffMesh.HasGeometry, Is.True);
        Assert.That(Stage1CliffMesh.CoversOnlyCliffCells(), Is.True);
        Assert.That(Stage1CliffMesh.BossArenaHasNoCliff(), Is.True);
        Assert.That(ArcadeFloorMaps.Stage1Ready, Is.True, "Stage 1 arcade floor maps must load at 1024x1024");
        Assert.That(ArcadeFloorMaps.WorldTile, Is.EqualTo(256f));
        Assert.That(Stage1HeightField.Ground(5000, 4200), Is.EqualTo(Stage1HeightField.LedgeY));
        Assert.That(Stage1HeightField.Ground(5000, 4240), Is.EqualTo(Stage1HeightField.FloorY));
        Assert.That(Stage1HeightField.Ground(5400, 4200), Is.EqualTo(Stage1HeightField.FloorY));

        Assert.That(Stage1Environment3D.Instances.Any(i => i.Kind == Stage1PropKind.Tree), Is.True);
        Assert.That(Stage1Environment3D.Instances.Any(i => i.Kind == Stage1PropKind.CottageBurning), Is.True);
        Assert.That(Stage1Environment3D.Instances.Any(i => i.Kind == Stage1PropKind.FirePile), Is.True);
        Assert.That(Stage1Environment3D.Instances.Any(i => i.Kind == Stage1PropKind.Fence), Is.True);

        var cottages = Stage1Environment3D.Instances
            .Where(i => i.Kind is Stage1PropKind.CottageIntact or Stage1PropKind.CottageBurning)
            .OrderBy(i => i.X)
            .ToArray();
        Assert.That(cottages.Length, Is.GreaterThanOrEqualTo(4));
        for (var i = 1; i < cottages.Length; i++)
        {
            var gap = cottages[i].X - cottages[i - 1].X;
            var needed = Stage1Environment3D.HalfWidth(cottages[i]) + Stage1Environment3D.HalfWidth(cottages[i - 1]);
            Assert.That(gap, Is.GreaterThan(needed * 0.92f), "village cottages must read as separate houses");
        }

        foreach (var fire in Stage1Environment3D.Instances.Where(i => i.Kind == Stage1PropKind.FirePile))
        {
            Assert.That(fire.Scale, Is.LessThan(0.6f), "fire piles must stay smaller than a fighter");
            var onPlateauTerrace = fire.X <= Stage1Environment3D.PlateauEndX && fire.Z < Stage1Environment3D.LedgeFrontZ && fire.Z > 4160f;
            Assert.That(fire.Y, Is.EqualTo(onPlateauTerrace ? Stage1Environment3D.LedgeY : Stage1Environment3D.FloorY).Within(0.05f),
                "fire piles must rest on the real cliff or the flat street");
            if (onPlateauTerrace)
                Assert.That(Stage1Environment3D.FrontZ(fire), Is.LessThanOrEqualTo(Stage1Environment3D.LedgeFrontZ - 8f),
                    "terrace fire piles must sit behind the front beam");
            if (!onPlateauTerrace)
                Assert.That(fire.Z, Is.LessThan(4304f), "street fire piles must stay on the cobbles above the front fence");
        }

        foreach (var cottage in cottages)
        {
            var back = cottage.Z - 2.1f * Stage1Environment3D.ArcadeUnitsPerMeter * cottage.Scale;
            var front = Stage1Environment3D.FrontZ(cottage);
            if (cottage.X <= Stage1Environment3D.PlateauEndX)
            {
                Assert.That(cottage.Y, Is.EqualTo(Stage1Environment3D.LedgeY).Within(0.05f),
                    "plateau cottage foundations must sit on the real HeightMap cliff");
                var villageGroundZ = Stage1Environment3D.LaneZ - Stage1Environment3D.VillageWalkMeshZ * Stage1Environment3D.ArcadeUnitsPerMeter;
                var villageWallLipZ = villageGroundZ + Stage1Environment3D.VillageWallLipLocalZ * Stage1Environment3D.ArcadeUnitsPerMeter;
                Assert.That(back, Is.GreaterThan(villageWallLipZ + 8f), "plateau cottages must sit fully in front of the street retaining wall lip");
                Assert.That(cottage.Scale, Is.LessThanOrEqualTo(0.24f), "cottage roofs must fit above the terrace inside the arcade frame");
                Assert.That(front, Is.LessThanOrEqualTo(Stage1Environment3D.LedgeFrontZ - 12f),
                    "cottage foundations must sit behind the terrace front beam and off the lower street");
            }
            else
            {
                Assert.That(cottage.Y, Is.EqualTo(Stage1Environment3D.FloorY).Within(0.05f),
                    "ruins cottages must sit on the flat floor behind the walk lane");
                Assert.That(cottage.Z, Is.LessThan(4136f),
                    "ruins cottages must stay behind the boss-arena walkable back edge");
                Assert.That(front, Is.LessThan(4168f),
                    "ruins cottages must not create a fake raised ledge inside the walkable lane");
            }
        }

        foreach (var tree in Stage1Environment3D.Instances.Where(i => i.Kind == Stage1PropKind.Tree))
        {
            var height = 8.0f * Stage1Environment3D.ArcadeUnitsPerMeter * tree.Scale;
            Assert.That(tree.Scale, Is.LessThanOrEqualTo(0.20f));
            Assert.That(height, Is.GreaterThan(Stage1Environment3D.HeroHeightArcade),
                "gnarled trees must stay taller than Ido without filling the frame");
            Assert.That(height, Is.LessThan(Stage1Environment3D.HeroHeightArcade * 1.6f),
                "gnarled trees must leave trunks and branches visible against the forest sky");
        }

        foreach (var boulder in Stage1Environment3D.Instances.Where(i => i.Kind == Stage1PropKind.Boulder))
            Assert.That(boulder.Scale, Is.LessThanOrEqualTo(0.26f), "boulders must stay smaller than the old lane-filling clusters");
    }

    [Test]
    public void Stage1CullingKeepsOnlyTheCameraWindowPlusMargin()
    {
        var visible = new Stage1Instance[Stage1Environment3D.MaxInstances];
        var startCount = Stage1Environment3D.CollectVisible(4160, visible);
        Assert.That(startCount, Is.GreaterThan(2));
        Assert.That(startCount, Is.LessThan(Stage1Environment3D.Instances.Count),
            "far village props must be culled at the wilderness start");
        for (var i = 0; i < startCount; i++)
            Assert.That(Stage1Environment3D.Visible(visible[i], 4160), Is.True);

        var villageCount = Stage1Environment3D.CollectVisible(5000, visible);
        Assert.That(villageCount, Is.GreaterThan(2));
        var villageKinds = visible.Take(villageCount).Select(v => v.Kind).ToHashSet();
        Assert.That(villageKinds.Contains(Stage1PropKind.CottageBurning) || villageKinds.Contains(Stage1PropKind.VillageGround), Is.True);
    }

    [Test]
    public void Stage1KitLoadsEmissiveFlamesWindowsAndBlendCards()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Assets", "3D");
        var catalog = new Assets3DCatalog([root]);
        foreach (Stage1PropKind kind in Enum.GetValues<Stage1PropKind>())
        {
            var path = Stage1Environment3D.ModelPath(kind);
            var bytes = catalog.TryReadModel(path);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty, path);
            using var stream = new MemoryStream(bytes);
            var model = GltfModelCache.Decode(path, ModelRoot.ReadGLB(stream));
            Assert.That(model.Primitives, Is.Not.Empty, path);
            foreach (var primitive in model.Primitives)
            {
                Assert.That(primitive.BaseColorTexture, Is.Not.Null, path);
                if (primitive.BaseColorTexture != GltfTexture.White)
                    Assert.That(primitive.BaseColorTexture.Width, Is.EqualTo(1024), path);
            }
        }

        var burning = Decode(catalog, "environment/stage1/stage1_cottage_burning.glb");
        Assert.That(burning.Primitives.Any(p => p.EmissiveTexture != null && p.EmissiveStrength >= 3f), Is.True,
            "burning cottage must load emissive ember/flame maps");
        Assert.That(burning.Primitives.Any(p => p.AlphaBlend), Is.True, "flame cards must stay BLEND");

        var intact = Decode(catalog, "environment/stage1/stage1_cottage_intact.glb");
        Assert.That(intact.Primitives.Any(p => p.EmissiveFactor.X > 0.9f && p.EmissiveStrength >= 5f), Is.True,
            "intact cottage windows must keep the warm emissive factor");

        var fire = Decode(catalog, "environment/stage1/stage1_fire_pile.glb");
        Assert.That(fire.Primitives.Any(p => p.EmissiveTexture != null), Is.True);
        Assert.That(fire.Primitives.Any(p => p.AlphaBlend), Is.True);

        var potion = Decode(catalog, Stage1Environment3D.PotionModel);
        Assert.That(potion.Primitives, Is.Not.Empty);
        var meat = Decode(catalog, Stage1Environment3D.FoodModel);
        Assert.That(meat.Primitives, Is.Not.Empty);
        var sign = Decode(catalog, Stage1Environment3D.TurtleVillageSignModel);
        Assert.That(sign.Primitives, Is.Not.Empty);
        Assert.That(sign.Primitives[0].BaseColorTexture, Is.Not.Null);
        Assert.That(sign.Primitives[0].NormalTexture, Is.Not.Null);
        Assert.That(sign.Primitives[0].MetallicRoughnessTexture, Is.Not.Null);
        Assert.That(sign.Primitives[0].EmissiveTexture, Is.Null);
        Assert.That(sign.Primitives[0].EmissiveFactor.LengthSquared(), Is.EqualTo(0f),
            "Turtle Village tombstone must stay carved stone with zero emissive");

        var wall = Decode(catalog, Stage1CliffRocks.WallModel);
        Assert.That(wall.Primitives, Is.Not.Empty);
        Assert.That(wall.Primitives[0].BaseColorTexture, Is.Not.Null);
        Assert.That(wall.Primitives[0].NormalTexture, Is.Not.Null);
        Assert.That(wall.Primitives[0].MetallicRoughnessTexture, Is.Not.Null);
        Assert.That(wall.Primitives[0].EmissiveFactor.LengthSquared(), Is.EqualTo(0f));
        var end = Decode(catalog, Stage1CliffRocks.EndModel);
        Assert.That(end.Primitives, Is.Not.Empty);
        Assert.That(end.Primitives[0].NormalTexture, Is.Not.Null);
    }

    [Test]
    public void Stage1CliffRocksTileTheHeightMapLedgeWithoutEnteringTheBossArena()
    {
        Assert.That(Stage1CliffRocks.Instances, Is.Not.Empty);
        Assert.That(Stage1CliffRocks.CoversOnlyCliffBounds(), Is.True);
        Assert.That(Stage1CliffRocks.BossArenaHasNoRocks(), Is.True);
        Assert.That(Stage1CliffMesh.BossArenaHasNoCliff(), Is.True);

        var walls = Stage1CliffRocks.Instances.Where(r => r.Model == Stage1CliffRocks.WallModel).ToArray();
        var ends = Stage1CliffRocks.Instances.Where(r => r.Model == Stage1CliffRocks.EndModel).ToArray();
        Assert.That(walls, Is.Not.Empty);
        Assert.That(walls.Any(w => Math.Abs(w.Yaw) < 0.01f), Is.True, "front cliff walls face the camera");
        Assert.That(walls.All(w => w.ClipMaxX - w.ClipMinX >= Stage1CliffRocks.WallTileArcade - 0.1f), Is.True,
            "GLB walls must cover long HeightMap runs; short step faces stay on the solid cliff mesh");
        Assert.That(ends.All(e => e.ClipMaxZ - e.ClipMinZ >= Stage1CliffRocks.EndTileArcade - 0.1f), Is.True,
            "GLB end caps are reserved for full-depth cliff sides");
        Assert.That(Stage1CliffMesh.Faces.Indices.Length, Is.GreaterThan(0),
            "stepped cliff ends keep solid HeightMap faces so the stair stays readable");

        foreach (var wall in walls)
        {
            Assert.That(wall.Y, Is.EqualTo(Stage1Environment3D.FloorY).Within(0.05f));
            Assert.That(wall.ClipMaxX, Is.GreaterThan(wall.ClipMinX));
            Assert.That(wall.X, Is.GreaterThanOrEqualTo(wall.ClipMinX - 0.1f));
            Assert.That(wall.ClipMaxX, Is.LessThanOrEqualTo(5208.05f));
        }

        var front = walls.Where(w => Math.Abs(w.Yaw) < 0.01f).OrderBy(w => w.X).ToArray();
        Assert.That(front.Length, Is.GreaterThanOrEqualTo(4));
        for (var i = 1; i < front.Length; i++)
        {
            if (Math.Abs(front[i].Z - front[i - 1].Z) > 0.1f)
                continue;
            if (Math.Abs(front[i].ClipMinX - front[i - 1].ClipMinX) > 0.1f)
                continue;
            Assert.That(front[i].X - front[i - 1].X, Is.EqualTo(Stage1CliffRocks.WallTileArcade).Within(0.05f),
                "front wall tiles must stay 82 arcade units apart so rock proportions are not stretched");
        }
    }

    [Test]
    public void TurtleVillageSignSitsAtTheArcadeBackdropX()
    {
        var sign = Stage1Environment3D.Instances.Single(i => i.Kind == Stage1PropKind.TurtleVillageSign);
        Assert.That(sign.X, Is.EqualTo(Stage1Environment3D.TurtleVillageSignX).Within(0.1f));
        Assert.That(sign.X, Is.InRange(5400f, 5490f));
        Assert.That(sign.Z, Is.LessThan(4136f), "the sign must sit behind the flat boss-arena walk lane");
        Assert.That(sign.Y, Is.EqualTo(Stage1Environment3D.FloorY).Within(0.05f));
        Assert.That(Stage1HeightField.Ground(sign.X, 4240), Is.EqualTo(Stage1HeightField.FloorY));
    }

    [Test]
    public void DroppedPickupsExtractAboveTheHeightMapFloor()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var potion = game.Add(ActorKind.Potion, Moves.Thief, 0x4a, 1, 4980, 4240);
        potion.Y = game.Ground(potion.X, potion.Z) + 12;
        var meat = game.Add(ActorKind.Food, Moves.Thief, 0x7f, 1, 5010, 4210);
        meat.Y = game.Ground(meat.X, meat.Z);
        var snapshot = SceneExtractor.Extract(game, null);
        Assert.That(snapshot.Pickups.Any(p => p.Kind == ActorKind.Potion), Is.True);
        Assert.That(snapshot.Pickups.Any(p => p.Kind == ActorKind.Food), Is.True);
        foreach (var pickup in snapshot.Pickups)
        {
            Assert.That(pickup.DrawY, Is.LessThan(pickup.Ground - 4),
                "pickup draw Y must sit above the floor (arcade Y grows downward)");
            Assert.That(pickup.Ground, Is.EqualTo(game.Ground(pickup.X, pickup.Z)).Within(0.01));
        }
        var cliffPotion = snapshot.Pickups.Single(p => p.Kind == ActorKind.Food);
        Assert.That(cliffPotion.Ground, Is.EqualTo(Stage1HeightField.LedgeY).Within(0.01),
            "a pickup on the raised cliff must use HeightMap 4816");
    }

    [Test]
    public void MultiPointLightPackingAndAttenuationMatchThePbrShader()
    {
        Assert.That(LightingRig.MaxPointLights, Is.GreaterThanOrEqualTo(8));
        Assert.That(Live3DRenderer.FragmentSource, Does.Contain("uPointPos[12]"));
        Assert.That(Live3DRenderer.FragmentSource, Does.Contain("uEmissiveMap"));

        var rig = new LightingRig();
        rig.Begin(Stage1Environment3D.VillageMood);
        var light = new PointLight
        {
            X = 5000, Y = 4774, Z = 4120,
            R = 1f, G = 0.48f, B = 0.14f,
            Radius = 260f, Intensity = 1.6f,
            Kind = PointLightKind.Torch
        };
        Assert.That(rig.TryAdd(light), Is.True);
        Assert.That(rig.PointCount, Is.EqualTo(1));
        Assert.That(rig[0].X, Is.EqualTo(5000));
        Assert.That(rig[0].Radius, Is.EqualTo(260f));

        var atSource = rig.PointContribution(5000, 4774, 4120);
        var halfway = rig.PointContribution(5000 + 130, 4774, 4120);
        var outside = rig.PointContribution(5000 + 300, 4774, 4120);
        Assert.That(atSource, Is.GreaterThan(halfway));
        Assert.That(halfway, Is.GreaterThan(0f));
        Assert.That(outside, Is.EqualTo(0f));

        var dist = 130f;
        var atten = 1f - dist / 260f;
        atten *= atten * 1.6f;
        Assert.That(halfway, Is.EqualTo(atten).Within(0.001f));

        for (var i = 0; i < LightingRig.MaxPointLights + 3; i++)
        {
            rig.TryAdd(new PointLight
            {
                X = i, Y = 0, Z = 0, R = 1, G = 1, B = 1,
                Radius = 40, Intensity = 0.2f + i * 0.05f, Kind = PointLightKind.Impact
            });
        }
        Assert.That(rig.PointCount, Is.EqualTo(LightingRig.MaxPointLights));
    }

    [Test]
    public void Stage1BackdropWallsLeaveOpenSkyAndBadBrothersKeepWarmSkin()
    {
        var catalog = Assets3DCatalog.CreateDefault();
        var wilderness = Decode(catalog, "environment/stage1/stage1_ground_wilderness.glb");
        var village = Decode(catalog, "environment/stage1/stage1_ground_village.glb");
        Assert.That(MaxY(wilderness), Is.LessThan(0.90f),
            "wilderness rock wall must sit low enough for an open outdoor sky");
        Assert.That(MaxY(village), Is.LessThan(0.82f),
            "village wall and timber must not form an indoor ceiling across the top of the frame");

        var olive = catalog.TintFor(catalog.TryBind(ActorKind.BadBrother, 0x38), 0x38);
        var ruddy = catalog.TintFor(catalog.TryBind(ActorKind.BadBrother, 0x39), 0x39);
        Assert.That(olive[1], Is.LessThanOrEqualTo(olive[0] + 0.02f),
            "palette 0x38 must not wash Bad Brother skin green");
        Assert.That(olive[1], Is.LessThanOrEqualTo(Math.Max(olive[0], olive[2]) + 0.02f));
        Assert.That(ruddy[0], Is.GreaterThan(ruddy[2]));
        Assert.That(olive[0], Is.GreaterThan(0.90f));
        Assert.That(ruddy[0], Is.GreaterThan(0.90f));

        var brother = Decode(catalog, "characters/bad_brother.glb");
        Assert.That(brother.Primitives[0].BaseColorTexture, Is.Not.Null);
        Assert.That(brother.Primitives[0].MetallicRoughnessTexture, Is.Not.Null);
        var skinRough = MeanSkinRoughness(brother);
        Assert.That(skinRough, Is.InRange(0.55f, 0.65f),
            "Bad Brother skin roughness must catch sunset and firelight on the muscles");

        Assert.That(Live3DRenderer.FragmentSource, Does.Contain("mix(groundAmbient, skyAmbient, hemi)"));
        Assert.That(Stage1Environment3D.WildernessMood.AmbientB, Is.GreaterThan(Stage1Environment3D.WildernessMood.AmbientR));
        Assert.That(Stage1Environment3D.VillageMood.SunR, Is.GreaterThan(Stage1Environment3D.VillageMood.SunB));
    }

    [Test]
    public void Stage1FireLightsFlickerAndStayInsideTheVillageScroll()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var rig = new LightingRig();
        rig.Collect(game);
        Assert.That(rig.Stage.AmbientB, Is.GreaterThan(rig.Stage.AmbientR),
            "wilderness Stage 1 mood must stay cooler than the burning village");

        var burning = Stage1Environment3D.Instances.First(i => i.Kind == Stage1PropKind.CottageBurning);
        var a = Stage1Environment3D.LightFor(burning, 0);
        var b = Stage1Environment3D.LightFor(burning, 11);
        Assert.That(a.Intensity, Is.Not.EqualTo(b.Intensity).Within(0.0001f));
        Assert.That(a.Radius, Is.GreaterThan(200f));
        Assert.That(a.G, Is.LessThan(a.R));
    }

    [Test]
    public void CampAndLaterStagesDoNotActivateTheStage1World()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        Assert.That(Stage1Environment3D.IsActive(game), Is.True);
        Stage1Environment3D.Enabled = false;
        Assert.That(Stage1Environment3D.IsActive(game), Is.False);
        Stage1Environment3D.Enabled = true;

        var snapshot = SceneExtractor.Extract(game, null);
        Assert.That(Stage1Environment3D.IsActive(snapshot), Is.True);
        snapshot = new SceneSnapshot { AreaIndex = 1, IsCamp = false };
        Assert.That(Stage1Environment3D.IsActive(snapshot), Is.False);
        snapshot = new SceneSnapshot { AreaIndex = 0, IsCamp = true };
        Assert.That(Stage1Environment3D.IsActive(snapshot), Is.False);
    }

    [Test]
    public void GpuStage1WorldKeepsFightersVisibleAgainstTheOpaqueGround()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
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
            Assert.That(renderer.TryRender(snapshot, game, lighting), Is.True);
            Assert.That(renderer.DrewEnvironment, Is.True);
            Assert.That(renderer.OpaquePixels, Is.GreaterThan(GlDevice.Width * GlDevice.Height / 2),
                "Stage 1 3D world must fill the Live 3D framebuffer");
            var hero = snapshot.Actors.First(a => a.Kind == ActorKind.Hero);
            Assert.That(Live3DCoverage.ActorHasPixels(renderer.ActorCoverage, GlDevice.Width, GlDevice.Height,
                hero, snapshot), Is.True,
                "Ido must still shade 3D pixels on the Stage 1 wilderness");
            var matched = 0;
            for (var i = 0; i < renderer.ActorCoverage.Length; i++)
            {
                var cov = renderer.ActorCoverage[i];
                if (((cov >> 24) & 255) < 200)
                    continue;
                var live = renderer.Readback[i];
                var dr = Math.Abs((live & 255) - (cov & 255));
                var dg = Math.Abs(((live >> 8) & 255) - ((cov >> 8) & 255));
                var db = Math.Abs(((live >> 16) & 255) - ((cov >> 16) & 255));
                if (dr + dg + db <= 48)
                    matched++;
            }
            Assert.That(matched, Is.GreaterThan(80),
                "Ido must remain visible in the Stage 1 colour framebuffer, not only in the coverage pass");
            renderer.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    private static GltfModel Decode(Assets3DCatalog catalog, string path)
    {
        var bytes = catalog.TryReadModel(path);
        using var stream = new MemoryStream(bytes);
        return GltfModelCache.Decode(path, ModelRoot.ReadGLB(stream));
    }

    private static float MaxY(GltfModel model)
    {
        var max = float.NegativeInfinity;
        foreach (var primitive in model.Primitives)
        {
            for (var i = 1; i < primitive.Positions.Length; i += 3)
                max = Math.Max(max, primitive.Positions[i]);
        }
        return max;
    }

    private static float MeanSkinRoughness(GltfModel model)
    {
        var albedo = model.Primitives[0].BaseColorTexture;
        var mr = model.Primitives[0].MetallicRoughnessTexture;
        var sum = 0f;
        var count = 0;
        var width = Math.Min(albedo.Width, mr.Width);
        var height = Math.Min(albedo.Height, mr.Height);
        for (var y = 0; y < height; y += 4)
        {
            for (var x = 0; x < width; x += 4)
            {
                var ai = (y * albedo.Width + x) * 4;
                var r = albedo.Rgba[ai];
                var g = albedo.Rgba[ai + 1];
                var b = albedo.Rgba[ai + 2];
                if (r < 90 || r < g + 8 || g < b || r - b < 18)
                    continue;
                var mi = (y * mr.Width + x) * 4;
                sum += mr.Rgba[mi + 1] / 255f;
                count++;
            }
        }
        Assert.That(count, Is.GreaterThan(40), "Bad Brother albedo must still contain warm skin islands");
        return sum / count;
    }
}
