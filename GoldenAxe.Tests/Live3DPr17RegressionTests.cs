using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

/// <summary>
/// PR #17 moved standing bodies onto GPU skinning and reused pose scratch.
/// A later CPU skin of a lying/sleeping actor must not clobber the shared bind-pose mesh,
/// or weapons vanish, 3D bodies disappear, and 2D corpse sprites bleed through.
/// </summary>
public class Live3DPr17RegressionTests
{
    [SetUp]
    public void ResetCamera() => Live3DCameraTuner.Reset();

    [Test]
    public void GpuStandingPoseThenCpuLyingPoseMustNotMutateSharedBindMesh()
    {
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(models);
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var heninger = Place(game, ActorKind.Heninger, Moves.Heninger, 0x1a, 16, game.Hero.X + 52, game.Hero.Z, -1);
        game.Tick(default);
        heninger.Facing = -1;

        var binding = catalog.TryBind(ActorKind.Heninger, heninger.Palette);
        var model = models.TryLoad(binding.Model);
        var bind = (float[])model.Primitives[0].Positions.Clone();
        var standing = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == heninger.Id);
        draw.Pose(model, binding, standing, Live3DClip.Walk, 0, null, 0, game.TickCount, false, skinOnCpu: false);

        heninger.SetState(FighterState.Down, Moves.Heninger.Collapse);
        game.Tick(default);
        var lying = SceneExtractor.Extract(game, null).Actors.First(a => a.Id == heninger.Id);
        Assert.That(Live3DDefeat.IsLying(lying), Is.True);
        draw.Pose(model, binding, lying, Live3DClip.Knockdown, 1, null, 0, game.TickCount, false, skinOnCpu: false);

        Assert.That(model.Primitives[0].Positions, Is.EqualTo(bind),
            "CPU skinning a grounded body must write scratch buffers, never the cached bind-pose vertices");
    }

    [Test]
    public void GpuWeaponMeshesDrawPixelsForStage1AndArmouredCast()
    {
        var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("OpenGL context unavailable");
        try
        {
            var catalog = Catalog();
            var models = new GltfModelCache(catalog);
            Warm(models);
            var gpu = new Live3DRenderer(device, catalog, models);
            gpu.WarmLoadedModels();

            AssertWeaponPixels(gpu, ActorKind.Heninger, Moves.Heninger, 0x1a, "Heninger");
            AssertWeaponPixels(gpu, ActorKind.Longmoan, Moves.Longmoan, 0x7b, "Longmoan");
            AssertWeaponPixels(gpu, ActorKind.Amazon, Moves.Amazon, 0x63, "Amazon");
            AssertWeaponPixels(gpu, ActorKind.Knight, Moves.Knight, 0x86, "Knight");
            gpu.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    [Test]
    public void StandingAndDefeatedCopiesOfTheSameEnemyKeepBodyPixelsAboveTheirShadows()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Hero.Facing = 1;
        var standing = Place(game, ActorKind.Heninger, Moves.Heninger, 0x1a, 16, game.Hero.X + 58, game.Hero.Z + 6, -1);
        var fallen = Place(game, ActorKind.Heninger, Moves.Heninger, 0x1b, 16, game.Hero.X + 108, game.Hero.Z - 8, -1);
        var longmoan = Place(game, ActorKind.Longmoan, Moves.Longmoan, 0x7b, 16, game.Hero.X + 86, game.Hero.Z + 14, -1);
        game.Tick(default);
        standing.Facing = -1;
        fallen.Facing = -1;
        longmoan.Facing = -1;

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        Warm(models);
        var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("OpenGL context unavailable");
        try
        {
            var gpu = new Live3DRenderer(device, catalog, models);
            gpu.WarmLoadedModels();
            var live = SceneExtractor.Extract(game, null);
            Assert.That(gpu.TryRender(live, game), Is.True);
            AssertActorBody(gpu.Readback, live, standing.Id, "standing Heninger before knockdown");
            AssertActorBody(gpu.Readback, live, fallen.Id, "second Heninger before knockdown");
            AssertActorBody(gpu.Readback, live, longmoan.Id, "Longmoan before knockdown");
            AssertWeaponNearHand(gpu.Readback, live, game, catalog, models, standing.Id, "standing Heninger club");
            AssertWeaponNearHand(gpu.Readback, live, game, catalog, models, longmoan.Id, "Longmoan sword");

            fallen.SetState(FighterState.Down, Moves.Heninger.Collapse);
            longmoan.SetState(FighterState.Down, Moves.Longmoan.Collapse);
            game.Tick(default);
            fallen.Facing = -1;
            standing.Facing = -1;
            var after = SceneExtractor.Extract(game, null);
            Assert.That(gpu.TryRender(after, game), Is.True);
            AssertActorBody(gpu.Readback, after, standing.Id, "standing Heninger after a twin is defeated");
            AssertActorBody(gpu.Readback, after, fallen.Id, "defeated Heninger");
            AssertActorBody(gpu.Readback, after, longmoan.Id, "defeated Longmoan");
            AssertWeaponNearHand(gpu.Readback, after, game, catalog, models, standing.Id,
                "standing Heninger must keep his club after another Heninger lies down");
            AssertPixelsAboveShadow(gpu.Readback, after, fallen.Id, "defeated Heninger");
            AssertPixelsAboveShadow(gpu.Readback, after, longmoan.Id, "defeated Longmoan");
            gpu.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    [Test]
    public void DefeatedEnemiesIncludingNearTheLeftEdgeStay3DWithoutSpriteFallback()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Hero.Facing = 1;
        var edge = Place(game, ActorKind.Heninger, Moves.Heninger, 0x1a, 0, game.Hero.X - 78, game.Hero.Z + 4, 1);
        var inner = Place(game, ActorKind.Longmoan, Moves.Longmoan, 0x7b, 0, game.Hero.X + 46, game.Hero.Z - 6, -1);
        game.Tick(default);
        game.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);
        edge.Facing = 1;
        inner.Facing = -1;

        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        if (presenter.BackendName is null ||
            !(presenter.BackendName.Contains("OpenGL") || presenter.BackendName.Contains("GLES")))
            Assert.Ignore("OpenGL context unavailable");
        PresentLikeGame(data, game, presenter);

        edge.SetState(FighterState.Down, Moves.Heninger.Collapse);
        inner.SetState(FighterState.Down, Moves.Longmoan.Collapse);
        game.Tick(default);
        edge.Facing = 1;
        inner.Facing = -1;
        PresentLikeGame(data, game, presenter);
        Assert.That(presenter.BackendName, Does.Contain("OpenGL").Or.Contain("GLES"),
            "this regression is on the GPU path that PR #17 optimized");

        var snapshot = SceneExtractor.Extract(game, null);
        foreach (var id in new[] { edge.Id, inner.Id })
        {
            var actor = game.Actors.First(a => a.Id == id);
            var snap = snapshot.Actors.First(a => a.Id == id);
            Assert.That(Live3DCoverage.ActorOnScreen(snap, snapshot), Is.True, actor.Kind + " corpse must be on screen");
            Assert.That(presenter.ShouldSuppressSprite(actor, game), Is.True,
                actor.Kind + " corpse must keep a 3D body so the 2D sprite stays hidden");
        }
        Assert.That(presenter.NeedsSpriteRestore(game), Is.False,
            "defeated enemies must not force the 2D sprite restore path");
        presenter.Dispose();
    }

    [Test]
    public void WriteStage1CombatAndDefeatedBodiesVerificationScreenshot()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Hero.Facing = 1;
        var heninger = Place(game, ActorKind.Heninger, Moves.Heninger, 0x1a, 16, game.Hero.X + 54, game.Hero.Z + 2, -1);
        var longmoan = Place(game, ActorKind.Longmoan, Moves.Longmoan, 0x7b, 16, game.Hero.X + 98, game.Hero.Z - 8, -1);
        var fallenHeninger = Place(game, ActorKind.Heninger, Moves.Heninger, 0x1b, 0, game.Hero.X - 78, game.Hero.Z + 10, 1);
        var fallenLongmoan = Place(game, ActorKind.Longmoan, Moves.Longmoan, 0x79, 0, game.Hero.X + 36, game.Hero.Z + 16, -1);
        game.Tick(default);
        game.Hero.Facing = 1;
        heninger.Facing = -1;
        longmoan.Facing = -1;
        fallenHeninger.Facing = 1;
        fallenLongmoan.Facing = -1;
        game.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);

        var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        PresentLikeGame(data, game, presenter);

        fallenHeninger.SetState(FighterState.Down, Moves.Heninger.Collapse);
        fallenLongmoan.SetState(FighterState.Down, Moves.Longmoan.Collapse);
        game.Tick(default);
        game.Hero.Facing = 1;
        heninger.Facing = -1;
        longmoan.Facing = -1;
        var dest = PresentLikeGame(data, game, presenter);
        SaveBgra(TestArtifacts.Output("pr17_regression_fix_verify.png"), dest, GlDevice.Width, GlDevice.Height);

        var snapshot = SceneExtractor.Extract(game, null);
        Assert.That(presenter.ShouldSuppressSprite(game.Hero, game), Is.True, "Ido must stay 3D");
        Assert.That(presenter.ShouldSuppressSprite(heninger, game), Is.True, "standing Heninger must stay 3D");
        Assert.That(presenter.ShouldSuppressSprite(longmoan, game), Is.True, "standing Longmoan must stay 3D");
        Assert.That(presenter.ShouldSuppressSprite(fallenHeninger, game), Is.True, "left-edge defeated Heninger must stay 3D");
        Assert.That(presenter.ShouldSuppressSprite(fallenLongmoan, game), Is.True, "defeated Longmoan must stay 3D");
        Assert.That(presenter.NeedsSpriteRestore(game), Is.False);

        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        Warm(models);
        var device = GlDevice.TryCreate();
        if (device != null)
        {
            try
            {
                var gpu = new Live3DRenderer(device, catalog, models);
                gpu.WarmLoadedModels();
                Assert.That(gpu.TryRender(snapshot, game), Is.True);
                AssertWeaponNearHand(gpu.Readback, snapshot, game, catalog, models, heninger.Id, "verify Heninger club");
                AssertWeaponNearHand(gpu.Readback, snapshot, game, catalog, models, longmoan.Id, "verify Longmoan weapon");
                AssertPixelsAboveShadow(gpu.Readback, snapshot, fallenHeninger.Id, "verify left-edge Heninger corpse");
                AssertPixelsAboveShadow(gpu.Readback, snapshot, fallenLongmoan.Id, "verify Longmoan corpse");
                gpu.Dispose();
            }
            finally
            {
                device.Dispose();
            }
        }
        presenter.Dispose();
    }

    private static void AssertWeaponPixels(Live3DRenderer gpu, ActorKind kind, Moves moves, int palette, string label)
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Hero.Facing = 1;
        var enemy = Place(game, kind, moves, palette, 16, game.Hero.X + 60, game.Hero.Z, -1);
        game.Tick(default);
        enemy.Facing = -1;
        game.Actors.RemoveAll(a => a.Kind == ActorKind.Villager);
        var snapshot = SceneExtractor.Extract(game, null);
        Assert.That(gpu.TryRender(snapshot, game), Is.True, label);
        AssertActorBody(gpu.Readback, snapshot, enemy.Id, label + " body");
        var catalog = Catalog();
        var models = new GltfModelCache(catalog);
        AssertWeaponNearHand(gpu.Readback, snapshot, game, catalog, models, enemy.Id, label + " weapon");
    }

    private static void AssertWeaponNearHand(int[] pixels, SceneSnapshot snapshot, Game game, Assets3DCatalog catalog,
        GltfModelCache models, int actorId, string label)
    {
        var actor = snapshot.Actors.First(a => a.Id == actorId);
        var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
        var binding = catalog.TryBind(actor.Kind, actor.Palette, hero);
        Assert.That(binding?.Weapon, Is.Not.Null.And.Not.Empty, label + " binding");
        var model = models.TryLoad(binding.Model);
        var draw = new Live3DActorDraw(models);
        var clip = Live3DDefeat.IsLying(actor) ? Live3DClip.Knockdown : Live3DClip.Idle;
        var posed = draw.Pose(model, binding, actor, clip, Live3DDefeat.PoseTime(actor, 0), null, 0, snapshot.TickCount, false);
        var weapon = posed.Last(p => p.Metal && !p.Trail);
        double cx = 0, cy = 0, cz = 0;
        var n = weapon.Positions.Length / 3;
        for (var i = 0; i < n; i++)
        {
            cx += weapon.Positions[i * 3];
            cy += weapon.Positions[i * 3 + 1];
            cz += weapon.Positions[i * 3 + 2];
        }
        cx /= n;
        cy /= n;
        cz /= n;
        var yaw = ObliqueCamera.ArtisticYaw(actor.Facing, model.FacesPlusZ);
        var (sx, sy) = ObliqueCamera.ProjectHero(actor.X, actor.Z, actor.Y, actor.Facing,
            (float)cx, (float)cy, (float)cz, yaw, snapshot.CameraX, snapshot.CameraY, 0, 0);
        var scale = HdAssetKeys.Scale;
        var px = (int)Math.Round(sx * scale);
        var py = (int)Math.Round(sy * scale);
        var opaque = 0;
        var width = GlDevice.Width;
        for (var y = py - 18; y <= py + 18; y++)
        for (var x = px - 18; x <= px + 18; x++)
        {
            if ((uint)x >= (uint)width || (uint)y >= (uint)GlDevice.Height)
                continue;
            if (((pixels[y * width + x] >> 24) & 255) >= 250)
                opaque++;
        }
        Assert.That(opaque, Is.GreaterThan(12),
            label + $" must shade weapon pixels near the projected grip ({px},{py}), opaque={opaque}");
    }

    private static void AssertActorBody(int[] pixels, SceneSnapshot snapshot, int actorId, string label)
    {
        var actor = snapshot.Actors.First(a => a.Id == actorId);
        Assert.That(Live3DCoverage.ActorHasPixels(pixels, GlDevice.Width, GlDevice.Height, actor, snapshot), Is.True,
            label + " must produce shaded 3D pixels");
    }

    private static void AssertPixelsAboveShadow(int[] pixels, SceneSnapshot snapshot, int actorId, string label)
    {
        var actor = snapshot.Actors.First(a => a.Id == actorId);
        var scale = HdAssetKeys.Scale;
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Ground, snapshot.CameraX, snapshot.CameraY);
        var cx = (int)Math.Round(sx * scale);
        var shadowY = (int)Math.Round(sy * scale);
        var opaque = 0;
        var width = GlDevice.Width;
        for (var y = shadowY - 70; y <= shadowY - 8; y++)
        for (var x = cx - 50; x <= cx + 50; x++)
        {
            if ((uint)x >= (uint)width || (uint)y >= (uint)GlDevice.Height)
                continue;
            if (((pixels[y * width + x] >> 24) & 255) >= 250)
                opaque++;
        }
        Assert.That(opaque, Is.GreaterThan(40),
            label + " must draw a 3D body above the contact shadow, not leave an empty oval");
    }

    private static int[] PresentLikeGame(ArcadeData data, Game game, Live3DPresenter presenter)
    {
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
        var dest = new int[GlDevice.Width * GlDevice.Height];
        Assert.That(presenter.Present(classic, log, game, dest), Is.True, presenter.FallbackReason);
        if (presenter.NeedsSpriteRestore(game))
        {
            renderer.HideLive3DActor = actor => presenter.ShouldSuppressSprite(actor, game);
            renderer.Draw(screen, game, effects: true);
            screen.CopyToBgra(classic);
            Assert.That(presenter.Present(classic, log, game, dest), Is.True, presenter.FallbackReason);
        }
        return dest;
    }

    private static Fighter Place(Game game, ActorKind kind, Moves moves, int palette, int hp, double x, double z, int facing)
    {
        var actor = game.Add(kind, moves, palette, hp, x, z);
        actor.Y = game.Ground(actor.X, actor.Z);
        actor.Facing = facing;
        return actor;
    }

    private static void Warm(GltfModelCache models)
    {
        foreach (var name in new[]
                 {
                     "characters/ido.glb", "characters/heninger.glb", "characters/longmoan.glb",
                     "characters/amazon.glb", "characters/knight.glb",
                     "weapons/ido_sword.glb", "weapons/heninger_club.glb", "weapons/enemy_sword.glb",
                     "weapons/enemy_shield.glb"
                 })
            models.TryLoad(name);
    }

    private static Assets3DCatalog Catalog() =>
        new([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);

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
