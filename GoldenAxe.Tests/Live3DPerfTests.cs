using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DPerfTests
{
    [TestCase(false)]
    [TestCase(true, Explicit = true, Category = "HardwareTiming")]
    public void PalmCacheKeepsWeaponSocketsCheap(bool checkTiming)
    {
        var catalog = Assets3DCatalog.CreateDefault();
        var models = new GltfModelCache(catalog);
        var ido = models.TryLoad("characters/ido.glb");
        Assert.That(ido, Is.Not.Null);
        Assert.That(ido.JointPalmVerts.Length, Is.GreaterThanOrEqualTo(ido.JointCount));
        Assert.That(ido.JointPalmVerts.Any(v => v.Length > 0), Is.True);

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Tick(default);
        var snapshot = SceneExtractor.Extract(game, null);
        var actor = snapshot.Actors.First(a => a.Kind == ActorKind.Hero);
        var draw = new Live3DActorDraw(models);
        var binding = catalog.TryBind(actor.Kind, actor.Palette, game.Character.MagicKey);
        draw.Pose(ido, binding, actor, Live3DClip.Idle, 0, null, 0, snapshot.TickCount, false, skinOnCpu: false);

        var instanceField = typeof(Live3DActorDraw).GetField("m_instances",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var instances = (System.Collections.Generic.Dictionary<int, SharpGLTF.Runtime.SceneInstance>)instanceField.GetValue(draw);
        var instance = instances[actor.Id];
        MixamoAnimator.Pose(instance, ido, actor, Live3DClip.Idle, 0, null, 0, snapshot.TickCount);

        var palm = MixamoAnimator.PalmWorld(ido, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4");
        Assert.That(float.IsFinite(palm.LengthSquared()), Is.True);
        if (!checkTiming)
            return;
        var watch = Stopwatch.StartNew();
        const int iters = 40;
        for (var i = 0; i < iters; i++)
            MixamoAnimator.PalmWorld(ido, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4");
        watch.Stop();
        Assert.That(watch.Elapsed.TotalMilliseconds / iters, Is.LessThan(1.5),
            "cached palm centroids must stay well under a millisecond so slash trails cannot stall audio");
    }

    [TestCase(false)]
    [TestCase(true, Explicit = true, Category = "HardwareTiming")]
    public void GpuPoseSkipsCpuSkinningAndReusesScratch(bool checkTiming)
    {
        var catalog = Assets3DCatalog.CreateDefault();
        var models = new GltfModelCache(catalog);
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = BusyCombat(data);
        var snapshot = SceneExtractor.Extract(game, null);
        var draw = new Live3DActorDraw(models);
        var driver = new AnimationDriver();

        void PoseAll(bool skinOnCpu)
        {
            foreach (var actor in snapshot.Actors)
            {
                var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
                var binding = catalog.TryBind(actor.Kind, actor.Palette, hero);
                if (binding == null)
                    continue;
                var model = models.TryLoad(binding.Model);
                if (model == null)
                    continue;
                var driven = driver.Drive(actor, Live3DRenderer.MovesFor(actor, game));
                var posed = draw.Pose(model, binding, actor, driven.Clip, AnimationDriver.NormalizedTime(actor),
                    null, 0, snapshot.TickCount, false, skinOnCpu);
                if (!skinOnCpu && actor.Kind is ActorKind.Hero or ActorKind.Heninger)
                    Assert.That(posed.Any(p => p.GpuSkin), Is.True, actor.Kind + " should keep bind-pose buffers for GPU skinning");
            }
        }

        PoseAll(false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        const int frames = 30;
        for (var f = 0; f < frames; f++)
            PoseAll(false);
        watch.Stop();
        var alloc = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
        if (checkTiming)
            Assert.That(watch.Elapsed.TotalMilliseconds / frames, Is.LessThan(20),
                "GPU-path posing time exceeded the reference-machine budget");
        Assert.That(alloc, Is.LessThan(4_000_000),
            "reusable pose scratch must keep per-frame allocations far below the old 7 MB skinning spike");
    }

    [Test]
    public void Live3DPresentStillDrawsBusyCombatAfterOptimization()
    {
        var hd = HdPresenter.CreateDefault();
        var presenter = new Live3DPresenter(hd);
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = BusyCombat(data);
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
        var dest = new int[GlDevice.Width * GlDevice.Height];
        Assert.That(presenter.Present(classic, log, game, dest), Is.True, presenter.FallbackReason);
        Assert.That(presenter.FrameHasActorPixels, Is.True);
        SaveBgra(TestArtifacts.Output("live3d_perf_verify.png"), dest, GlDevice.Width, GlDevice.Height);
        presenter.Dispose();
    }

    private static Game BusyCombat(ArcadeData data)
    {
        var game = new Game(data);
        game.Hero.Facing = 1;
        Place(game, ActorKind.Heninger, Moves.Heninger, 0x1a, 16, game.Hero.X + 48, game.Hero.Z + 4, -1);
        Place(game, ActorKind.Heninger, Moves.Heninger, 0x1b, 16, game.Hero.X + 78, game.Hero.Z - 10, -1);
        Place(game, ActorKind.Longmoan, Moves.Longmoan, 0x7b, 16, game.Hero.X + 110, game.Hero.Z + 12, -1);
        Place(game, ActorKind.Amazon, Moves.Amazon, 0x63, 16, game.Hero.X - 52, game.Hero.Z + 8, 1);
        Place(game, ActorKind.Chicken, Moves.Chicken, 0x23, 16, game.Hero.X + 20, game.Hero.Z + 28, -1);
        game.Tick(default);
        return game;
    }

    private static void Place(Game game, ActorKind kind, Moves moves, int palette, int hp, double x, double z, int facing)
    {
        var actor = game.Add(kind, moves, palette, hp, x, z);
        actor.Y = game.Ground(actor.X, actor.Z);
        actor.Facing = facing;
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }
}
