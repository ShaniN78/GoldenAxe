using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SharpGLTF.Schema2;

namespace GoldenAxe.Tests;

public class Live3DStage2EnvironmentTests
{
    [SetUp]
    public void EnableStage2World()
    {
        Live3DCameraTuner.Reset();
        Stage2Environment3D.Enabled = true;
        Stage1Environment3D.Enabled = true;
        CampEnvironment3D.Enabled = true;
    }

    [TearDown]
    public void RestoreLegacyOverlay()
    {
        Stage2Environment3D.Enabled = false;
        Stage1Environment3D.Enabled = false;
        CampEnvironment3D.Enabled = false;
    }

    [Test]
    public void Stage2TurtleVillageActivatesTheFull3DWorld()
    {
        Assert.That(Stage2Environment3D.IsStage2(1, false), Is.True);
        Assert.That(Stage2Environment3D.IsStage2(1, true), Is.False);
        Assert.That(Stage2Environment3D.IsStage2(0, false), Is.False);

        var data = new ArcadeData(ArcadeData.AssetDirectory, 1);
        var game = new Game(data);
        Assert.That(game.AreaIndex, Is.EqualTo(1));
        Assert.That(game.IsCamp, Is.False);
        Assert.That(Stage2Environment3D.IsActive(game), Is.True);
        Assert.That(Stage1Environment3D.IsActive(game), Is.False);
        Assert.That(Live3DWorld.IsActive(game), Is.True);
        Assert.That(Live3DWorld.FloorY(game, SceneExtractor.Extract(game, null)), Is.EqualTo(Stage2Environment3D.FloorY));

        var snapshot = SceneExtractor.Extract(game, null);
        Assert.That(Stage2Environment3D.IsActive(snapshot), Is.True);

        Stage2Environment3D.Enabled = false;
        Assert.That(Stage2Environment3D.IsActive(game), Is.False);
        Assert.That(Live3DWorld.IsActive(game), Is.False);
        Stage2Environment3D.Enabled = true;
    }

    [Test]
    public void HeightMapWalkablePitAndBlockedCellsStayAligned()
    {
        Assert.That(Stage2HeightField.Ground(4200, 4240), Is.EqualTo(Stage2HeightField.PlateauY));
        Assert.That(Stage2HeightField.Ground(4460, 4260), Is.EqualTo(Stage2HeightField.LipY));
        Assert.That(Stage2HeightField.Ground(4300, 4336), Is.EqualTo(Stage2HeightField.PitY));
        Assert.That(Stage2HeightField.Ground(5000, 4240), Is.EqualTo(Stage2HeightField.TurtleY));
        Assert.That(Stage2HeightField.Ground(5200, 4340), Is.EqualTo(Stage2HeightField.BlockedY));

        Assert.That(Stage2HeightField.WalkableBounds(out var walkMinX, out var walkMaxX, out var walkMinZ, out var walkMaxZ), Is.True);
        Assert.That(walkMinX, Is.EqualTo(4104));
        Assert.That(walkMaxX, Is.EqualTo(5623));
        Assert.That(walkMinZ, Is.EqualTo(4136));
        Assert.That(walkMaxZ, Is.EqualTo(4335));

        Assert.That(Stage2HeightField.PitBounds(out var pitMinX, out var pitMaxX, out var pitMinZ, out var pitMaxZ), Is.True);
        Assert.That(pitMinX, Is.EqualTo(4104));
        Assert.That(pitMaxX, Is.EqualTo(4743));
        Assert.That(pitMinZ, Is.EqualTo(4216));
        Assert.That(pitMaxZ, Is.EqualTo(4479));

        Assert.That(Stage2HeightField.BlockedBounds(out var blockMinX, out var blockMaxX, out var blockMinZ, out _), Is.True);
        Assert.That(blockMinX, Is.EqualTo(4744));
        Assert.That(blockMaxX, Is.EqualTo(5623));
        Assert.That(blockMinZ, Is.EqualTo(4304));

        Assert.That(Stage2TerrainMesh.HasGeometry, Is.True);
        Assert.That(Stage2TerrainMesh.WalkableCellsMatchHeightMap(), Is.True,
            "every walkable HeightMap cell must carry a top at the arcade ground Y");
        Assert.That(Stage2TerrainMesh.AllPitCellsAreOpen(), Is.True,
            "every pit cell ground>=5248 must stay open chasm");
        Assert.That(Stage2TerrainMesh.BlockedLedgeIsCoveredAndDistinctFromPits(), Is.True,
            "blocked 3840 ledge must be solid shell, not open pit");
        Assert.That(Stage2TerrainMesh.HasEightyUnitStep(), Is.True);
        Assert.That(Stage2HeightField.Ground(4490, 4180), Is.EqualTo(Stage2HeightField.PlateauY));
        Assert.That(Stage2HeightField.Ground(4520, 4180), Is.EqualTo(Stage2HeightField.TurtleY));
        Assert.That(Stage2CliffDressing.CoversPitBoundaries(), Is.True);
        Assert.That(Stage2CliffDressing.Instances.Any(p => p.Model == Stage2CliffDressing.HangingModel), Is.True);
        Assert.That(Stage2CliffDressing.DiagonalRootsKeepNativeSpan(), Is.True,
            "hanging-root tiles on the pit diagonal must keep a native span, not 8-unit slivers");
        Assert.That(Stage2CliffDressing.DiagonalRootsFaceTheChasm(), Is.True,
            "opening pit diagonal hanging roots must face the chasm sideways, not the camera");
        Assert.That(Stage2CliffDressing.Instances.Any(p =>
            p.Model == Stage2CliffDressing.HangingModel && p.X >= 4420f && p.X <= 4540f), Is.True,
            "opening pit diagonal must carry hanging-root cliff slabs");
        Assert.That(Stage2TerrainMesh.TurtleEarth.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage2TerrainMesh.DiagonalCliff.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage2TerrainTextures.AllReady, Is.True);
        Assert.That(ArcadeFloorMaps.Stage2Ready, Is.True, "Stage 2 arcade floor maps must load at 1024x1024");
        Assert.That(Stage2TerrainMesh.VillagePaving.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage2TerrainMesh.Barnacles.Indices.Length, Is.GreaterThan(0));
    }

    [Test]
    public void Stage2KitLoadsValidatedPbrPropsAndKeepsVillageRhythm()
    {
        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        foreach (var path in Stage2Environment3D.ModelPaths().Distinct())
        {
            var bytes = catalog.TryReadModel(path);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty, path);
            using var stream = new MemoryStream(bytes);
            var model = GltfModelCache.Decode(path, ModelRoot.ReadGLB(stream));
            Assert.That(model.Primitives, Is.Not.Empty, path);
            Assert.That(model.Primitives[0].BaseColorTexture, Is.Not.Null, path);
        }

        var hut = Decode(catalog, Stage2Environment3D.HutSmallModel);
        Assert.That(MaxY(hut), Is.EqualTo(3.2f).Within(0.05f));
        Assert.That(MinY(hut), Is.EqualTo(0f).Within(0.02f));
        var hall = Decode(catalog, Stage2Environment3D.VillageHallModel);
        Assert.That(MaxY(hall), Is.EqualTo(4.8f).Within(0.05f));

        Assert.That(Stage2Environment3D.Instances.Any(i => i.Kind == Stage2PropKind.Sign), Is.True);
        Assert.That(Stage2Environment3D.Instances.Count(i => i.Kind == Stage2PropKind.HutPorch), Is.EqualTo(3));
        Assert.That(Stage2Environment3D.Instances.Any(i => i.Kind == Stage2PropKind.VillageHall), Is.True);
        Assert.That(Stage2Environment3D.Instances.Any(i => i.Kind == Stage2PropKind.RootsTree), Is.True);
        Assert.That(Stage2Environment3D.Instances.Count(i => i.Kind == Stage2PropKind.BushyTree), Is.GreaterThanOrEqualTo(20));
        Assert.That(Stage2Environment3D.Instances.Count, Is.LessThanOrEqualTo(Stage2Environment3D.MaxInstances));

        var huts = Stage2Environment3D.Instances
            .Where(i => i.Kind is Stage2PropKind.HutSmall or Stage2PropKind.HutPorch or Stage2PropKind.VillageHall)
            .OrderBy(i => i.X)
            .ToArray();
        Assert.That(huts[0].Kind, Is.EqualTo(Stage2PropKind.HutSmall));
        Assert.That(huts[^2].Kind, Is.EqualTo(Stage2PropKind.VillageHall));
        Assert.That(huts[^1].Kind, Is.EqualTo(Stage2PropKind.HutSmall));
        foreach (var hutInstance in huts)
            Assert.That(hutInstance.Y, Is.EqualTo(Stage2HeightField.TurtleY).Within(0.05f));
    }

    [Test]
    public void BossProgressShiftsStage2LightingTowardAutumn()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 1);
        var game = new Game(data);
        Assert.That(data.Stops[^1], Is.EqualTo(Stage2Environment3D.BossProgress));
        var day = Stage2Environment3D.MoodFor(game);
        Assert.That(day, Is.Not.Null);
        Assert.That(day.Value.AmbientB, Is.GreaterThan(day.Value.AmbientR));
        Assert.That(Stage2Environment3D.BossBlend(game), Is.EqualTo(0f));

        game.Hero.Invulnerable = 100000;
        var controller = new CodedController();
        for (var i = 0; i < 60 * 240 && game.Progress < Stage2Environment3D.BossProgress; i++)
            game.Tick(controller.Read(game));
        Assert.That(game.Progress, Is.GreaterThanOrEqualTo(Stage2Environment3D.BossProgress));
        for (var i = 0; i < 160; i++)
            game.Tick(default);
        Assert.That(Stage2Environment3D.BossBlend(game), Is.GreaterThan(0.8f));
        var boss = Stage2Environment3D.MoodFor(game);
        Assert.That(boss, Is.Not.Null);
        Assert.That(boss.Value.SunR, Is.GreaterThan(boss.Value.SunB));
        Assert.That(boss.Value.GradeR, Is.GreaterThan(day.Value.GradeR));
    }

    [Test]
    public void GpuStage2WorldKeepsFightersVisibleAgainstTheOpaqueGround()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 1);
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
            Assert.That(renderer.TryRender(snapshot, game, lighting), Is.True, renderer.LastError);
            Assert.That(renderer.DrewEnvironment, Is.True);
            Assert.That(renderer.OpaquePixels, Is.GreaterThan(GlDevice.Width * GlDevice.Height / 2),
                "Stage 2 3D world must fill the Live 3D framebuffer");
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

    private static float MinY(GltfModel model) => Extrema(model, true);
    private static float MaxY(GltfModel model) => Extrema(model, false);

    private static float Extrema(GltfModel model, bool min)
    {
        var value = min ? float.PositiveInfinity : float.NegativeInfinity;
        foreach (var primitive in model.Primitives)
        {
            for (var i = 1; i < primitive.Positions.Length; i += 3)
                value = min ? Math.Min(value, primitive.Positions[i]) : Math.Max(value, primitive.Positions[i]);
        }
        return value;
    }
}
