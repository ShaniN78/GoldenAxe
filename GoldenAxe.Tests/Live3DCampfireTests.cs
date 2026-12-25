using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SharpGLTF.Schema2;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DCampfireTests
{
    [SetUp]
    public void ResetCamera() => Live3DCameraTuner.Reset();

    [Test]
    public void CampfireGlbLoadsAsAGroundedHighResProp()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "3D", CampScene3D.CampfireModel);
        Assert.That(File.Exists(path), Is.True, path);
        using var stream = File.OpenRead(path);
        var root = ModelRoot.ReadGLB(stream);
        var model = GltfModelCache.Decode(CampScene3D.CampfireModel, root);
        Assert.That(model.Primitives, Is.Not.Empty);
        Assert.That(model.Skinned, Is.False);
        Assert.That(model.Texture, Is.Not.Null);
        Assert.That(model.Texture.Width, Is.EqualTo(1024));
        Assert.That(model.Texture.Height, Is.EqualTo(1024));
        var tris = model.Primitives.Sum(p => p.Indices.Length / 3);
        Assert.That(tris, Is.EqualTo(8000));

        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        foreach (var primitive in model.Primitives)
        {
            Assert.That(primitive.BaseColorTexture, Is.Not.Null);
            Assert.That(primitive.NormalTexture, Is.Not.Null);
            Assert.That(primitive.MetallicRoughnessTexture, Is.Not.Null);
            for (var i = 0; i < primitive.Positions.Length; i += 3)
            {
                minX = Math.Min(minX, primitive.Positions[i]);
                maxX = Math.Max(maxX, primitive.Positions[i]);
                minY = Math.Min(minY, primitive.Positions[i + 1]);
                maxY = Math.Max(maxY, primitive.Positions[i + 1]);
            }
        }
        Assert.That(minY, Is.LessThan(-0.5f), "campfire pivot sits near the mesh centre, logs below the origin");
        Assert.That(maxY, Is.GreaterThan(0.5f), "flames rise above the origin");
        Assert.That(maxY - minY, Is.EqualTo(CampScene3D.CampfireMeshHeight).Within(0.02f));
        Assert.That(Math.Max(Math.Abs(minX), Math.Abs(maxX)), Is.EqualTo(CampScene3D.CampfireMeshRadius).Within(0.02f));
        Assert.That(CampScene3D.CampfireHeightArcade, Is.LessThan(Stage1Environment3D.HeroHeightArcade),
            "the campfire stays shorter than a standing hero");
        Assert.That(new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")])
            .TryResolveModel(CampScene3D.CampfireModel), Is.Not.Null);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void SleepingHeroRestsClearOfTheCampfireWithoutMovingArcadeCamp(int character)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, character, startInCamp: true);
        var fire = game.Actors.Single(a => a.Kind == ActorKind.Campfire);
        var arcadeHeroX = game.Hero.X;
        var arcadeHeroZ = game.Hero.Z;
        Assert.That(fire.X, Is.EqualTo(arcadeHeroX + 24).Within(0.01));
        Assert.That(game.Hero.State, Is.EqualTo(FighterState.Sleeping));

        var snapshot = SceneExtractor.Extract(game, null);
        Assert.That(snapshot.Campfires, Has.Count.EqualTo(1));
        Assert.That(snapshot.Campfires[0].X, Is.EqualTo(fire.X).Within(0.01));
        Assert.That(snapshot.Actors.Any(a => a.Kind == ActorKind.Campfire), Is.False);
        var sleeping = snapshot.Actors.Single(a => a.Kind == ActorKind.Hero);
        Assert.That(sleeping.X, Is.EqualTo(arcadeHeroX + CampScene3D.SleepOffsetX).Within(0.01));
        Assert.That(game.Hero.X, Is.EqualTo(arcadeHeroX), "arcade camp rest X stays on the recorded spawn");
        Assert.That(game.Hero.Z, Is.EqualTo(arcadeHeroZ));

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(models);
        var binding = catalog.TryBind(ActorKind.Hero, game.Hero.Palette, game.Character.MagicKey);
        var model = models.TryLoad(binding.Model);
        var posed = draw.Pose(model, binding, sleeping, Live3DClip.Sleep, 0, null, 0, game.TickCount, false);
        var yaw = ObliqueCamera.ArtisticYaw(sleeping.Facing, model.FacesPlusZ);
        float sleepMaxX = float.NegativeInfinity;
        foreach (var prim in posed)
        {
            if (prim.Positions == null)
                continue;
            for (var i = 0; i < prim.Positions.Length; i += 3)
            {
                ObliqueCamera.TransformModel(prim.Positions[i], prim.Positions[i + 1], prim.Positions[i + 2],
                    yaw, Live3DCameraTuner.PitchRadians, Live3DCameraTuner.Scale, out var rx, out _, out _);
                sleepMaxX = Math.Max(sleepMaxX, (float)sleeping.X + rx);
            }
        }

        var fireLeft = (float)fire.X - CampScene3D.CampfireRadiusArcade;
        Assert.That(sleepMaxX + CampScene3D.SleepClearanceArcade, Is.LessThan(fireLeft),
            $"sleeping {game.Character.MagicKey} must lie clear of the logs, sleepMaxX={sleepMaxX:0.00} fireLeft={fireLeft:0.00}");

        game.Hero.SetState(FighterState.GettingUp, game.Character.Moves.GetUp);
        var waking = SceneExtractor.Extract(game, null).Actors.Single(a => a.Kind == ActorKind.Hero);
        Assert.That(waking.X, Is.GreaterThan(sleeping.X - 0.01),
            "get-up starts from the sleep rest offset");
        game.Hero.SetState(FighterState.Idle, game.Character.Moves.Idle);
        var awake = SceneExtractor.Extract(game, null).Actors.Single(a => a.Kind == ActorKind.Hero);
        Assert.That(awake.X, Is.EqualTo(arcadeHeroX).Within(0.01),
            "the woken hero returns to the arcade camp position to chase thieves");
        Assert.That(game.Hero.X, Is.EqualTo(arcadeHeroX));
    }

    [Test]
    public void CampLightingKeepsAWarmFlickeringCampfireTorch()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, startInCamp: true);
        var fire = game.Actors.Single(a => a.Kind == ActorKind.Campfire);
        var rig = new LightingRig();
        rig.Collect(game);
        Assert.That(rig.Stage.Embers, Is.True);
        var torch = rig.Points.ToArray().Single(light => light.Kind == PointLightKind.Torch);
        Assert.That(torch.X, Is.EqualTo((float)fire.X).Within(0.01f));
        Assert.That(torch.R, Is.GreaterThan(torch.B));
        Assert.That(torch.Radius, Is.EqualTo(CampScene3D.CampfireLightRadius).Within(0.01f));
        Assert.That(torch.Intensity, Is.GreaterThan(1.2f));
        var sleeper = SceneExtractor.Extract(game, null).Actors.Single(a => a.Kind == ActorKind.Hero);
        Assert.That(rig.PointContribution((float)sleeper.X, (float)sleeper.Y, (float)sleeper.Z), Is.GreaterThan(0.15f),
            "campfire light must still reach the sleeping hero after the rest offset");
    }

    [Test]
    public void Live3DCampDrawsTheCampfirePropWhenOpenGlIsAvailable()
    {
        using var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("OpenGL context unavailable");
        var catalog = Assets3DCatalog.CreateDefault();
        var models = new GltfModelCache(catalog);
        using var renderer = new Live3DRenderer(device, catalog, models);
        renderer.WarmModel(models.TryLoad(CampScene3D.CampfireModel));
        Assert.That(renderer.CanDrawCampfire(), Is.True);

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, startInCamp: true);
        var scene = SceneExtractor.Extract(game, null);
        var fire = scene.Campfires.Single();
        Assert.That(renderer.TryRender(scene, game), Is.True, renderer.LastError);
        Assert.That(renderer.DrewCampfire(fire.Id), Is.True);
        Assert.That(renderer.OpaquePixels, Is.GreaterThan(80), "the 3D campfire must shade visible pixels");
    }

    [Test, Explicit("Writes Live 3D Camp proof frames.")]
    public void CaptureCampSleepAndChaseFrames()
    {
        Directory.CreateDirectory("/opt/cursor/artifacts");
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var sleep = new Game(data, startInCamp: true);
        for (var i = 0; i < 8; i++)
            sleep.Tick(default);
        SavePresent(data, sleep, "/opt/cursor/artifacts/camp_sleep_hero_clear_of_campfire.png");

        var chase = new Game(data, startInCamp: true);
        var controller = new CodedController();
        Game best = chase;
        var bestScore = double.NegativeInfinity;
        for (var i = 0; i < 700; i++)
        {
            chase.Tick(controller.Read(chase));
            if (chase.Hero.State is FighterState.Sleeping or FighterState.GettingUp)
                continue;
            var fire = chase.Actors.FirstOrDefault(a => a.Kind == ActorKind.Campfire && !a.IsGone);
            var thieves = chase.Actors.Where(a => a.Kind == ActorKind.Thief && !a.IsGone).ToArray();
            if (fire == null || thieves.Length == 0)
                continue;
            var nearest = thieves.Min(t => Math.Abs(t.X - fire.X) + Math.Abs(t.Z - fire.Z));
            var heroGap = Math.Abs(chase.Hero.X - fire.X) + Math.Abs(chase.Hero.Z - fire.Z);
            // Prefer a woken hero near the fire with a thief beside the logs, not buried in them.
            var score = (nearest is > 22 and < 70 ? 40 : 0) + (heroGap < 90 ? 20 : 0) + Math.Min(i, 400) / 40.0;
            if (score > bestScore)
            {
                bestScore = score;
                best = chase;
            }
            if (score >= 60 && i > 200)
                break;
        }
        SavePresent(data, best, "/opt/cursor/artifacts/camp_awake_thieves_around_campfire.png");
        Assert.That(File.Exists("/opt/cursor/artifacts/camp_sleep_hero_clear_of_campfire.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/camp_awake_thieves_around_campfire.png"), Is.True);
    }

    private static Assets3DCatalog Catalog() =>
        new([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);

    private static void SavePresent(ArcadeData data, Game game, string path)
    {
        var hd = HdPresenter.CreateDefault();
        using var presenter = new Live3DPresenter(hd);
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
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
        if (!presenter.DrewWorld)
            effects.Composite(dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        SaveBgra(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        System.Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        using var img = SKImage.FromBitmap(bmp);
        using var dataPng = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        dataPng.SaveTo(fs);
    }
}
