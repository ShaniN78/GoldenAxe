using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SharpGLTF.Schema2;

namespace GoldenAxe.Tests;

public class Live3DStage3EnvironmentTests
{
    [SetUp]
    public void EnableStage3World()
    {
        Live3DCameraTuner.Reset();
        Stage3Environment3D.Enabled = true;
        Stage2Environment3D.Enabled = true;
        Stage1Environment3D.Enabled = true;
        CampEnvironment3D.Enabled = true;
    }

    [TearDown]
    public void RestoreLegacyOverlay()
    {
        Stage3Environment3D.Enabled = false;
        Stage2Environment3D.Enabled = false;
        Stage1Environment3D.Enabled = false;
        CampEnvironment3D.Enabled = false;
    }

    [Test]
    public void Stage3TownActivatesTheFull3DWorldAndSkipsCamp()
    {
        Assert.That(Stage3Environment3D.IsStage3(2, false), Is.True);
        Assert.That(Stage3Environment3D.IsStage3(2, true), Is.False);
        Assert.That(Stage3Environment3D.IsStage3(1, false), Is.False);
        Assert.That(Stage3Environment3D.IsStage3(0, false), Is.False);

        var data = new ArcadeData(ArcadeData.AssetDirectory, 2);
        var game = new Game(data);
        Assert.That(game.AreaIndex, Is.EqualTo(2));
        Assert.That(game.IsCamp, Is.False);
        Assert.That(Stage3Environment3D.IsActive(game), Is.True);
        Assert.That(Stage2Environment3D.IsActive(game), Is.False);
        Assert.That(Stage1Environment3D.IsActive(game), Is.False);
        Assert.That(Live3DWorld.IsActive(game), Is.True);
        Assert.That(Live3DWorld.FloorY(game, SceneExtractor.Extract(game, null)), Is.EqualTo(Stage3Environment3D.FloorY));

        var snapshot = SceneExtractor.Extract(game, null);
        Assert.That(Stage3Environment3D.IsActive(snapshot), Is.True);

        Stage3Environment3D.Enabled = false;
        Assert.That(Stage3Environment3D.IsActive(game), Is.False);
        Assert.That(Live3DWorld.IsActive(game), Is.False);
        Stage3Environment3D.Enabled = true;

        var campGame = new Game(new ArcadeData(ArcadeData.AssetDirectory, 1), startInCamp: true);
        Assert.That(campGame.IsCamp, Is.True);
        Assert.That(Stage3Environment3D.IsActive(campGame), Is.False);
    }

    [Test]
    public void HeightMapWalkablePitGapAndBlockedCellsStayAligned()
    {
        Assert.That(Stage3HeightField.Ground(4200, 4240), Is.EqualTo(Stage3HeightField.ClearingY));
        Assert.That(Stage3HeightField.Ground(4600, 4200), Is.EqualTo(Stage3HeightField.NeckY));
        Assert.That(Stage3HeightField.Ground(4760, 4200), Is.EqualTo(Stage3HeightField.BridgeY));
        Assert.That(Stage3HeightField.Ground(4880, 4200), Is.EqualTo(Stage3HeightField.BridgeY));
        Assert.That(Stage3HeightField.Ground(5100, 4200), Is.EqualTo(Stage3HeightField.ClearingY));
        Assert.That(Stage3HeightField.Ground(4500, 4300), Is.EqualTo(Stage3HeightField.PitY));
        Assert.That(Stage3HeightField.Ground(4816, 4200), Is.EqualTo(Stage3HeightField.PitY));
        Assert.That(Stage3HeightField.Ground(4200, 4360), Is.EqualTo(Stage3HeightField.BlockedY));
        Assert.That(Stage3HeightField.Ground(5100, 4300), Is.EqualTo(Stage3HeightField.BlockedY));

        Assert.That(Stage3HeightField.WalkableBounds(out var walkMinX, out var walkMaxX, out var walkMinZ, out var walkMaxZ), Is.True);
        Assert.That(walkMinX, Is.EqualTo(4104));
        Assert.That(walkMaxX, Is.EqualTo(5623));
        Assert.That(walkMinZ, Is.EqualTo(4040));
        Assert.That(walkMaxZ, Is.EqualTo(4311));

        Assert.That(Stage3HeightField.PitBounds(out var pitMinX, out var pitMaxX, out var pitMinZ, out var pitMaxZ), Is.True);
        Assert.That(pitMinX, Is.EqualTo(4432));
        Assert.That(pitMaxX, Is.EqualTo(4943));
        Assert.That(pitMinZ, Is.EqualTo(3968));
        Assert.That(pitMaxZ, Is.EqualTo(4479));

        Assert.That(Stage3HeightField.IsJumpGap(4816, 4200), Is.True);
        Assert.That(Stage3HeightField.IsWalkable(4816, 4200), Is.False);

        Assert.That(Stage3TerrainMesh.HasGeometry, Is.True);
        Assert.That(Stage3TerrainMesh.WalkableCellsMatchHeightMap(), Is.True,
            "every walkable HeightMap cell must carry a top at the arcade ground Y");
        Assert.That(Stage3TerrainMesh.AllPitCellsAreOpen(), Is.True,
            "every pit cell ground>=5248 must stay open sea");
        Assert.That(Stage3TerrainMesh.JumpGapIsOpenSea(), Is.True,
            "X 4800-4831 must have zero floor mesh so the jump gap stays open");
        Assert.That(Stage3TerrainMesh.BlockedLedgeIsCoveredAndDistinctFromPits(), Is.True,
            "blocked 3840 ledge must stay solid, not open pit");
        Assert.That(Stage3TerrainMesh.DirtTop.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage3TerrainMesh.OpeningDirt.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage3TerrainMesh.ShellRamp.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage3TerrainMesh.WoodenSteps.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage3TerrainMesh.BridgeTop.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage3TerrainMesh.TownTop.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage3TerrainMesh.ShellRim.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage3TerrainMesh.Water.Indices.Length, Is.GreaterThan(0));
        Assert.That(Stage3TerrainTextures.AllReady, Is.True);
        var textureRoot = Path.Combine(AppContext.BaseDirectory, "Assets", "3D", "environment", "stage3", "textures");
        foreach (var name in new[]
                 {
                     "dirt_albedo.png", "neck_albedo.png", "cobble_albedo.png", "shell_albedo.png", "hide_albedo.png",
                     "dirt_normal.png", "cobble_rough.png", "hide_rough.png"
                 })
            Assert.That(File.Exists(Path.Combine(textureRoot, name)), Is.True, name);
        var dirtMean = MeanRgb(Stage3TerrainTextures.DirtAlbedo);
        Assert.That(dirtMean.R, Is.GreaterThan(dirtMean.B + 20f), "opening dirt must stay the original warm ochre");
        var cobbleMean = MeanRgb(Stage3TerrainTextures.CobbleAlbedo);
        Assert.That(cobbleMean.R, Is.GreaterThan(80f), "town cobbles must keep the original hand-painted arcade stones");
        Assert.That(Math.Abs(cobbleMean.R - cobbleMean.G), Is.LessThan(16f),
            "town cobbles must stay the original warm grey-brown flagstones");
        var hideMean = MeanRgb(Stage3TerrainTextures.HideAlbedo);
        Assert.That(hideMean.R, Is.GreaterThan(hideMean.B), "turtle hide must stay the original dark brown pebbles");
        Assert.That(Stage3TerrainMesh.WaterLeavesSkyBehindBridges(), Is.True,
            "sea must stay in the pits and foreground so the broken bridges silhouette against open sky");
    }

    [Test]
    public void Stage3KitLoadsValidatedPbrPropsAndKeepsTownRhythm()
    {
        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        foreach (var path in Stage3Environment3D.ModelPaths().Distinct())
        {
            var bytes = catalog.TryReadModel(path);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty, path);
            using var stream = new MemoryStream(bytes);
            var model = GltfModelCache.Decode(path, ModelRoot.ReadGLB(stream));
            Assert.That(model.Primitives, Is.Not.Empty, path);
            Assert.That(model.Primitives[0].BaseColorTexture, Is.Not.Null, path);
        }

        var shelter = Decode(catalog, Stage3Environment3D.ShelterModel);
        Assert.That(MaxY(shelter), Is.EqualTo(4.2f).Within(0.05f));
        Assert.That(MinY(shelter), Is.EqualTo(0f).Within(0.02f));
        var palisade = Decode(catalog, Stage3Environment3D.PalisadeModel);
        Assert.That(MaxY(palisade), Is.EqualTo(4.6f).Within(0.05f));
        var head = Decode(catalog, Stage3Environment3D.CreatureHeadModel);
        Assert.That(MaxY(head), Is.EqualTo(4.8f).Within(0.05f));
        var house = Decode(catalog, Stage3Environment3D.TimberHouseModel);
        Assert.That(MaxY(house), Is.EqualTo(5.6f).Within(0.05f));
        var gate = Decode(catalog, Stage3Environment3D.StoneGatehouseModel);
        Assert.That(MaxY(gate), Is.EqualTo(5.6f).Within(0.05f));

        Assert.That(Stage3Environment3D.Instances.Any(i => i.Kind == Stage3PropKind.Shelter), Is.True);
        Assert.That(Stage3Environment3D.Instances.Count(i => i.Kind == Stage3PropKind.Palisade), Is.GreaterThanOrEqualTo(8));
        Assert.That(Stage3Environment3D.Instances.Count(i => i.Kind == Stage3PropKind.BrokenBridge), Is.EqualTo(2));
        Assert.That(Stage3Environment3D.Instances.Any(i => i.Kind == Stage3PropKind.CreatureHead), Is.True);
        Assert.That(Stage3Environment3D.Instances.Any(i => i.Kind == Stage3PropKind.TimberHouse), Is.True);
        Assert.That(Stage3Environment3D.Instances.Count(i => i.Kind == Stage3PropKind.StoneGatehouse), Is.EqualTo(2));
        Assert.That(Stage3Environment3D.Instances.Any(i => i.Kind == Stage3PropKind.PlasterFacade), Is.True);
        Assert.That(Stage3Environment3D.Instances.Count, Is.LessThanOrEqualTo(Stage3Environment3D.MaxInstances));

        var palisades = Stage3Environment3D.Instances.Where(i => i.Kind == Stage3PropKind.Palisade).OrderBy(i => i.X).ToArray();
        for (var i = 1; i < palisades.Length; i++)
        {
            if (Math.Abs(palisades[i].Scale - palisades[i - 1].Scale) > 0.001f)
                continue;
            var spacing = palisades[i].X - palisades[i - 1].X;
            var native = Stage3Environment3D.PalisadeSpacing(palisades[i].Scale);
            if (spacing > native * 1.8f)
                continue;
            Assert.That(spacing, Is.EqualTo(native).Within(0.6f),
                "palisade tiles must sit side-by-side at native width");
        }

        var bridges = Stage3Environment3D.Instances.Where(i => i.Kind == Stage3PropKind.BrokenBridge).OrderBy(i => i.X).ToArray();
        Assert.That(bridges[0].X, Is.LessThan(Stage3HeightField.JumpGapMinX));
        Assert.That(bridges[1].X, Is.GreaterThan(Stage3HeightField.JumpGapMaxX));
        Assert.That(bridges[0].Y, Is.EqualTo(Stage3Environment3D.BridgeOriginY(bridges[0].Scale)).Within(0.05f));
        Assert.That(bridges[1].Y, Is.EqualTo(Stage3Environment3D.BridgeOriginY(bridges[1].Scale)).Within(0.05f));
        var creatureHead = Stage3Environment3D.Instances.Single(i => i.Kind == Stage3PropKind.CreatureHead);
        Assert.That(creatureHead.Y, Is.EqualTo(Stage3Environment3D.HeadOriginY).Within(0.05f));
        Assert.That(creatureHead.Z, Is.GreaterThan(4280f));
        Assert.That(Stage3Environment3D.Instances.Single(i => i.Kind == Stage3PropKind.StoneGatehouse && Math.Abs(i.X - 5136) < 1).Z,
            Is.EqualTo(4168f).Within(0.1f));
        Assert.That(Stage3Environment3D.Instances.Single(i => i.Kind == Stage3PropKind.StoneGatehouse && Math.Abs(i.X - 5472) < 1).Z,
            Is.EqualTo(4040f).Within(0.1f));
    }

    [Test]
    public void BossProgressShiftsStage3LightingTowardSunset()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 2);
        var game = new Game(data);
        Assert.That(data.Stops[^1], Is.EqualTo(Stage3Environment3D.BossProgress));
        var day = Stage3Environment3D.MoodFor(game);
        Assert.That(day, Is.Not.Null);
        Assert.That(day.Value.AmbientB, Is.GreaterThan(day.Value.AmbientR));
        Assert.That(Stage3Environment3D.BossBlend(game), Is.EqualTo(0f));
        Assert.That(Stage3Environment3D.TurtleBlink(0), Is.EqualTo(0f));
        Assert.That(Stage3Environment3D.TurtleBlink(115), Is.EqualTo(1f));
        Assert.That(Stage3Environment3D.DoorOpenAmount(0), Is.EqualTo(0f));
        Assert.That(Stage3Environment3D.DoorOpenAmount(20), Is.EqualTo(1f));
        Assert.That(Game.DoorEntranceDuration, Is.EqualTo(94));

        game.Hero.Invulnerable = 100000;
        var controller = new CodedController();
        for (var i = 0; i < 60 * 300 && game.Progress < Stage3Environment3D.BossProgress; i++)
            game.Tick(controller.Read(game));
        Assert.That(game.Progress, Is.GreaterThanOrEqualTo(Stage3Environment3D.BossProgress));
        for (var i = 0; i < 160; i++)
            game.Tick(default);
        Assert.That(Stage3Environment3D.BossBlend(game), Is.GreaterThan(0.8f));
        var boss = Stage3Environment3D.MoodFor(game);
        Assert.That(boss, Is.Not.Null);
        Assert.That(boss.Value.SunR, Is.GreaterThan(boss.Value.SunB));
        Assert.That(boss.Value.GradeR, Is.GreaterThan(day.Value.GradeR));
    }

    [Test]
    public void GpuStage3WorldKeepsFightersVisibleAgainstTheOpaqueGround()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 2);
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
                "Stage 3 3D world must fill the Live 3D framebuffer");
            renderer.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    private static (float R, float G, float B) MeanRgb(GltfTexture texture)
    {
        double r = 0, g = 0, b = 0;
        var pixels = texture.Width * texture.Height;
        for (var i = 0; i < pixels; i++)
        {
            r += texture.Rgba[i * 4];
            g += texture.Rgba[i * 4 + 1];
            b += texture.Rgba[i * 4 + 2];
        }
        return ((float)(r / pixels), (float)(g / pixels), (float)(b / pixels));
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
