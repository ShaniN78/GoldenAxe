using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DCombatFixTests
{
    [SetUp]
    public void ResetCamera() => Live3DCameraTuner.Reset();

    [Test]
    public void Live3DCameraDefaultsMatchTheDialedInWindowsTunerValues()
    {
        Assert.That(Live3DCameraTuner.DefaultPitchDegrees, Is.EqualTo(9f));
        Assert.That(Live3DCameraTuner.DefaultYawDegrees, Is.EqualTo(25f));
        Assert.That(Live3DCameraTuner.DefaultScale, Is.EqualTo(1.55f));
        Assert.That(Live3DCameraTuner.DefaultFootY, Is.EqualTo(0f));
        Assert.That(Live3DCameraTuner.PitchDegrees, Is.EqualTo(9f));
        Assert.That(Live3DCameraTuner.YawDegrees, Is.EqualTo(25f));
        Assert.That(Live3DCameraTuner.Scale, Is.EqualTo(1.55f));
        Assert.That(Live3DCameraTuner.FootY, Is.EqualTo(0f));

        Live3DCameraTuner.Visible = true;
        Live3DCameraTuner.TryHandle(Avalonia.Input.Key.I);
        Live3DCameraTuner.TryHandle(Avalonia.Input.Key.J);
        Live3DCameraTuner.TryHandle(Avalonia.Input.Key.U);
        Live3DCameraTuner.TryHandle(Avalonia.Input.Key.Y);
        Assert.That(Live3DCameraTuner.PitchDegrees, Is.Not.EqualTo(9f));
        Live3DCameraTuner.TryHandle(Avalonia.Input.Key.R);
        Assert.That(Live3DCameraTuner.PitchDegrees, Is.EqualTo(9f));
        Assert.That(Live3DCameraTuner.YawDegrees, Is.EqualTo(25f));
        Assert.That(Live3DCameraTuner.Scale, Is.EqualTo(1.55f));
        Assert.That(Live3DCameraTuner.FootY, Is.EqualTo(0f));
        Live3DCameraTuner.Visible = false;
    }

    [Test]
    public void PositivePitchKeepsTheCameraFacingGroundPointLowerOnScreen()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var ground = game.Ground(game.Hero.X, game.Hero.Z);
        var yaw = ObliqueCamera.ArtisticYaw(1, true);
        const float pitch = 18f * MathF.PI / 180f;
        ObliqueCamera.TransformModel(0, 0, 8, yaw, pitch, 1f, out _, out _, out var nearZ);
        ObliqueCamera.TransformModel(0, 0, -8, yaw, pitch, 1f, out _, out _, out var farZ);
        Assert.That(nearZ, Is.GreaterThan(farZ),
            "with a positive downward pitch the camera-facing body point must stay closer in depth");
        var near = ObliqueCamera.ProjectHero(game.Hero.X, game.Hero.Z, ground, 1, 0, 0, 8, yaw,
            game.ViewCamera.X, game.ViewCamera.Y, 0, 0);
        var far = ObliqueCamera.ProjectHero(game.Hero.X, game.Hero.Z, ground, 1, 0, 0, -8, yaw,
            game.ViewCamera.X, game.ViewCamera.Y, 0, 0);
        Assert.That(Math.Abs(near.Y - far.Y), Is.LessThan(4),
            "hero body projection must not apply the arcade ground-lane shear");
    }

    [Test]
    public void DefeatedBodyPoseFreezesAndLiesOnTheGround()
    {
        var (game, heninger, catalog, models, draw) = DownedHeninger();
        var binding = catalog.TryBind(ActorKind.Heninger, heninger.Palette);
        var model = models.TryLoad(binding.Model);
        var first = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == heninger.Id);
        var poseA = draw.Pose(model, binding, first, Live3DClip.Knockdown, 0, null, 0, game.TickCount, false);
        for (var i = 0; i < 12; i++)
            game.Tick(default);
        var later = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == heninger.Id);
        var poseB = draw.Pose(model, binding, later, Live3DClip.Knockdown, 1, null, 0, game.TickCount, false);

        Assert.That(later.State, Is.EqualTo(FighterState.Down).Or.EqualTo(FighterState.Petrified).Or.EqualTo(FighterState.Dying));
        Assert.That(MaxVertexDelta(poseA, poseB), Is.LessThan(0.001f),
            "a defeated body lying on the ground must freeze; limbs and weapons must not keep cycling");

        var body = poseA[0];
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        for (var i = 1; i < body.Positions.Length; i += 3)
        {
            minY = Math.Min(minY, body.Positions[i]);
            maxY = Math.Max(maxY, body.Positions[i]);
        }
        Assert.That(minY, Is.GreaterThan(-1.5f).And.LessThan(2.5f),
            "the lying corpse must rest on the dirt plane, not hover at waist height");
        Assert.That(maxY, Is.LessThan(22f), "a frozen knockdown pose must lie flat rather than stand");
    }

    [Test]
    public void DyingBodiesRespectClassicBlinkOffFrames()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var heninger = game.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 16, game.Hero.X + 40, game.Hero.Z);
        heninger.Y = game.Ground(heninger.X, heninger.Z);
        heninger.SetState(FighterState.Dying);
        while (game.TickCount % 4 >= 2)
            game.Tick(default);

        Assert.That(game.TickCount % 4, Is.LessThan(2));
        Assert.That(Live3DDefeat.ArcadeVisible(heninger, game.TickCount), Is.False,
            "classic hides dying character sprites when TickCount % 4 < 2");
        var hidden = SceneExtractor.Extract(game, null);
        Assert.That(hidden.Actors.Any(a => a.Id == heninger.Id), Is.False,
            "Live 3D must hide the corpse on the same blink-off frames as the arcade sprite");

        game.Tick(default);
        game.Tick(default);
        Assert.That(game.TickCount % 4, Is.GreaterThanOrEqualTo(2));
        Assert.That(Live3DDefeat.ArcadeVisible(heninger, game.TickCount), Is.True);
        var shown = SceneExtractor.Extract(game, null);
        Assert.That(shown.Actors.Any(a => a.Id == heninger.Id), Is.True);
    }

    [Test]
    public void PetrifiedBodiesDiscolorGraduallyInsteadOfInstantStone()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var heninger = game.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 0, game.Hero.X + 40, game.Hero.Z);
        heninger.Y = game.Ground(heninger.X, heninger.Z);
        heninger.DownTicks = 1;
        heninger.SetState(FighterState.Down, Moves.Heninger.Collapse);
        game.Tick(default);
        game.Tick(default);
        Assert.That(heninger.State, Is.EqualTo(FighterState.Petrified));
        Assert.That(game.StoneBodies, Does.Contain(heninger));
        var early = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == heninger.Id);
        Assert.That(Live3DDefeat.StoneAmount(early, game.TickCount), Is.LessThan(0.15f),
            "classic stone overlay starts transparent and fades in");

        for (var i = 0; i < 120; i++)
            game.Tick(default);
        var late = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == heninger.Id);
        Assert.That(Live3DDefeat.StoneAmount(late, game.TickCount), Is.GreaterThan(0.95f));
    }

    [Test]
    public void ForegroundActorOccludesBackgroundActorInGpuAndCpuRenderers()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Hero.X = 4180;
        game.Hero.Z = game.Hero.Z + 28;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        game.Hero.Facing = 1;
        var heninger = game.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 16, 4180, game.Hero.Z - 36);
        heninger.Y = game.Ground(heninger.X, heninger.Z);
        heninger.Facing = -1;
        game.Tick(default);
        game.Hero.Facing = 1;
        heninger.Facing = -1;
        game.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);

        var snapshot = SceneExtractor.Extract(game, null);
        var ido = snapshot.Actors.First(a => a.Kind == ActorKind.Hero);
        var back = snapshot.Actors.First(a => a.Id == heninger.Id);
        Assert.That(ido.Z, Is.GreaterThan(back.Z), "Ido must stand on the closer foreground lane");

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var software = new Software3DRasterizer(catalog, models);
        AssertForegroundWins(software.TryRender, software.Readback, snapshot, game, ido, back, "software");

        var device = GlDevice.TryCreate();
        if (device == null)
            return;
        try
        {
            var gpu = new Live3DRenderer(device, catalog, models);
            AssertForegroundWins(gpu.TryRender, gpu.Readback, snapshot, game, ido, back, "GPU");
            gpu.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    [Test]
    public void LyingCorpseSortsBehindAStandingHero()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Hero.X = 4180;
        game.Hero.Z = game.Hero.Z + 8;
        game.Hero.Y = game.Ground(game.Hero.X, game.Hero.Z);
        var heninger = game.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 0, 4180, game.Hero.Z);
        heninger.Y = game.Ground(heninger.X, heninger.Z);
        heninger.SetState(FighterState.Down, Moves.Heninger.Collapse);
        game.Tick(default);
        game.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);

        var snapshot = SceneExtractor.Extract(game, null);
        var ido = snapshot.Actors.First(a => a.Kind == ActorKind.Hero);
        var corpse = snapshot.Actors.First(a => a.Id == heninger.Id);
        Assert.That(Live3DDefeat.IsLying(corpse), Is.True);

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var software = new Software3DRasterizer(catalog, models);
        AssertForegroundWins(software.TryRender, software.Readback, snapshot, game, ido, corpse, "software corpse");

        var device = GlDevice.TryCreate();
        if (device == null)
            return;
        try
        {
            var gpu = new Live3DRenderer(device, catalog, models);
            AssertForegroundWins(gpu.TryRender, gpu.Readback, snapshot, game, ido, corpse, "GPU corpse");
            gpu.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    [Test, Explicit("Generate Live 3D screenshot sheets under the NUnit work directory.")]
    public void WriteStage1VerificationPngsFromTheLive3DPipeline()
    {
        Live3DCameraTuner.Reset();

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var standing = new Game(data);
        var heninger = standing.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 16, standing.Hero.X + 56, standing.Hero.Z);
        heninger.Y = standing.Ground(heninger.X, heninger.Z);
        heninger.Facing = -1;
        standing.Tick(default);
        standing.Hero.Facing = 1;
        heninger.Facing = -1;
        SavePresent(data, standing, TestArtifacts.Output("stage1_new_defaults.png"));

        var zsort = new Game(data);
        zsort.Hero.X = 4180;
        zsort.Hero.Z += 28;
        zsort.Hero.Y = zsort.Ground(zsort.Hero.X, zsort.Hero.Z);
        zsort.Hero.Facing = 1;
        var back = zsort.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 16, 4180, zsort.Hero.Z - 36);
        back.Y = zsort.Ground(back.X, back.Z);
        back.Facing = -1;
        zsort.Tick(default);
        zsort.Hero.Facing = 1;
        back.Facing = -1;
        SavePresent(data, zsort, TestArtifacts.Output("stage1_zsort_foreground_over_background.png"));

        var corpseGame = new Game(data);
        corpseGame.Hero.X = 4218;
        corpseGame.Hero.Z += 12;
        corpseGame.Hero.Y = corpseGame.Ground(corpseGame.Hero.X, corpseGame.Hero.Z);
        var corpse = corpseGame.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 0, 4210, corpseGame.Hero.Z - 4);
        corpse.Y = corpseGame.Ground(corpse.X, corpse.Z);
        corpse.SetState(FighterState.Down, Moves.Heninger.Collapse);
        corpseGame.Tick(default);
        corpseGame.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);
        SavePresent(data, corpseGame, TestArtifacts.Output("stage1_dead_body_behind_ido.png"));

        Assert.That(File.Exists(TestArtifacts.Output("stage1_new_defaults.png")), Is.True);
        Assert.That(File.Exists(TestArtifacts.Output("stage1_zsort_foreground_over_background.png")), Is.True);
        Assert.That(File.Exists(TestArtifacts.Output("stage1_dead_body_behind_ido.png")), Is.True);
    }

    [Test]
    public void DepthBandsKeepCloserActorsInFrontAndShareAMountPair()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var back = game.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 16, game.Hero.X + 20, game.Hero.Z - 24);
        back.Y = game.Ground(back.X, back.Z);
        var snapshot = SceneExtractor.Extract(game, null);
        var ordered = Live3DDepth.AssignBands(snapshot.Actors);
        var idoBand = ordered.First(b => b.Actor.Kind == ActorKind.Hero);
        var backBand = ordered.First(b => b.Actor.Id == back.Id);
        Assert.That(idoBand.Actor.Z, Is.GreaterThan(backBand.Actor.Z));
        Assert.That(idoBand.NearNdc, Is.LessThan(backBand.FarNdc),
            "the closer lane must occupy a nearer, non-overlapping NDC band");
        Assert.That(idoBand.FarNdc, Is.LessThanOrEqualTo(backBand.NearNdc + 1e-5f));

        var chicken = game.Add(ActorKind.Chicken, game.Character.MountedMoves, 0x23, 99, game.Hero.X, game.Hero.Z);
        chicken.Rider = game.Hero;
        game.Hero.Mount = chicken;
        var mounted = Live3DDepth.AssignBands(SceneExtractor.Extract(game, null).Actors);
        var rider = mounted.First(b => b.Actor.Id == game.Hero.Id);
        var beast = mounted.First(b => b.Actor.Id == chicken.Id);
        Assert.That(rider.Group, Is.EqualTo(beast.Group), "a rider shares the mount depth band");
        Assert.That(rider.NearNdc, Is.LessThanOrEqualTo(beast.NearNdc + 1e-4f),
            "the rider sits slightly nearer inside the shared pair band");
    }

    private static void AssertForegroundWins(
        Func<SceneSnapshot, Game, LightingRig, bool> render, int[] pixels, SceneSnapshot snapshot, Game game,
        ActorSnapshot foreground, ActorSnapshot background, string label)
    {
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var soloFg = Solo(snapshot, foreground);
        var soloBg = Solo(snapshot, background);
        var fgPixels = RenderCopy(catalog, models, soloFg, game);
        var bgPixels = RenderCopy(catalog, models, soloBg, game);
        Assert.That(render(snapshot, game, null), Is.True, label);
        var overlap = 0;
        var fgWins = 0;
        for (var i = 0; i < pixels.Length; i++)
        {
            if (!Opaque(fgPixels[i]) || !Opaque(bgPixels[i]))
                continue;
            overlap++;
            if (ColorDistance(pixels[i], fgPixels[i]) <= ColorDistance(pixels[i], bgPixels[i]))
                fgWins++;
        }
        Assert.That(overlap, Is.GreaterThan(40), label + " needs overlapping actor pixels to judge occlusion");
        Assert.That(fgWins, Is.GreaterThan(overlap * 0.72),
            label + $" foreground must occlude background in the overlap ({fgWins}/{overlap})");
    }

    private static int[] RenderCopy(Assets3DCatalog catalog, GltfModelCache models, SceneSnapshot snapshot, Game game)
    {
        var software = new Software3DRasterizer(catalog, models);
        Assert.That(software.TryRender(snapshot, game), Is.True);
        return (int[])software.Readback.Clone();
    }

    private static SceneSnapshot Solo(SceneSnapshot source, ActorSnapshot actor)
    {
        var solo = new SceneSnapshot
        {
            TickCount = source.TickCount,
            CameraX = source.CameraX,
            CameraY = source.CameraY,
            AreaIndex = source.AreaIndex,
            IsCamp = source.IsCamp,
            SceneShake = source.SceneShake
        };
        solo.Actors.Add(actor);
        return solo;
    }

    private static (Game Game, Fighter Heninger, Assets3DCatalog Catalog, GltfModelCache Models, Live3DActorDraw Draw)
        DownedHeninger()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var heninger = game.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 0, game.Hero.X + 48, game.Hero.Z);
        heninger.Y = game.Ground(heninger.X, heninger.Z);
        heninger.SetState(FighterState.Down, Moves.Heninger.Collapse);
        game.Tick(default);
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        return (game, heninger, catalog, models, new Live3DActorDraw(models));
    }

    private static float MaxVertexDelta(System.Collections.Generic.List<PosedPrimitive> a,
        System.Collections.Generic.List<PosedPrimitive> b)
    {
        var max = 0f;
        var count = Math.Min(a.Count, b.Count);
        for (var p = 0; p < count; p++)
        {
            var n = Math.Min(a[p].Positions.Length, b[p].Positions.Length);
            for (var i = 0; i < n; i++)
                max = Math.Max(max, Math.Abs(a[p].Positions[i] - b[p].Positions[i]));
        }
        return max;
    }

    private static bool Opaque(int pixel) => ((pixel >> 24) & 255) >= 250;

    private static int ColorDistance(int a, int b)
    {
        var dr = ((a >> 16) & 255) - ((b >> 16) & 255);
        var dg = ((a >> 8) & 255) - ((b >> 8) & 255);
        var db = (a & 255) - (b & 255);
        return dr * dr + dg * dg + db * db;
    }

    private static Assets3DCatalog Catalog() =>
        new([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);

    private static void SavePresent(ArcadeData data, Game game, string path)
    {
        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True);
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data)
        {
            HideLive3DActor = actor => presenter.ShouldRender3D(actor, game)
        };
        var log = new HdDrawLog { Catalog = HdPresenter.CreateDefault().Catalog };
        renderer.HdLog = log;
        renderer.Draw(screen, game, effects: true);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        Assert.That(presenter.Present(classic, log, game, dest), Is.True);
        SaveBgra(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
        presenter.Dispose();
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        using var img = SKImage.FromBitmap(bmp);
        using var dataPng = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        dataPng.SaveTo(fs);
    }
}
