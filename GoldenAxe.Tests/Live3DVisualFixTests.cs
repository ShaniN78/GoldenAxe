using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class Live3DVisualFixTests
{
    [Test]
    public void GroundPlaneCloserPointsProjectLowerOnScreen()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var ground = game.Ground(game.Hero.X, game.Hero.Z);
        var farther = ObliqueCamera.ProjectGround(game.Hero.X, game.Hero.Z - 24, ground, game.ViewCamera.X, game.ViewCamera.Y);
        var closer = ObliqueCamera.ProjectGround(game.Hero.X, game.Hero.Z + 24, ground, game.ViewCamera.X, game.ViewCamera.Y);
        Assert.That(closer.Y, Is.GreaterThan(farther.Y),
            "a ground point closer to the camera (+Z) must project lower on screen");

        var yaw = ObliqueCamera.ArtisticYaw(1, true);
        var pitch = 18f * MathF.PI / 180f;
        ObliqueCamera.TransformModel(0, 0, 8, yaw, pitch, 1f, out _, out _, out var cpuNearZ);
        ObliqueCamera.TransformModel(0, 0, -8, yaw, pitch, 1f, out _, out _, out var cpuFarZ);
        var cpuNear = ObliqueCamera.Project(game.Hero.X, game.Hero.Z + cpuNearZ, ground, game.ViewCamera.X, game.ViewCamera.Y);
        var cpuFar = ObliqueCamera.Project(game.Hero.X, game.Hero.Z + cpuFarZ, ground, game.ViewCamera.X, game.ViewCamera.Y);
        Assert.That(cpuNear.Y, Is.GreaterThan(cpuFar.Y),
            "CPU projection: the camera-facing ground point must land lower on screen");

        GpuGroundZ(0, 0, 8, yaw, pitch, out var gpuNearZ);
        GpuGroundZ(0, 0, -8, yaw, pitch, out var gpuFarZ);
        var gpuNear = ObliqueCamera.Project(game.Hero.X, game.Hero.Z + gpuNearZ, ground, game.ViewCamera.X, game.ViewCamera.Y);
        var gpuFar = ObliqueCamera.Project(game.Hero.X, game.Hero.Z + gpuFarZ, ground, game.ViewCamera.X, game.ViewCamera.Y);
        Assert.That(gpuNear.Y, Is.GreaterThan(gpuFar.Y),
            "GPU projection: the camera-facing ground point must land lower on screen");
        Assert.That(gpuNearZ, Is.EqualTo(cpuNearZ).Within(1e-4f));
        Assert.That(gpuFarZ, Is.EqualTo(cpuFarZ).Within(1e-4f));
    }

    /// <summary>Same yaw/pitch/project steps as the OpenGL vertex shader.</summary>
    private static void GpuGroundZ(float mx, float myUp, float mz, float yaw, float pitch, out float rz)
    {
        var c = MathF.Cos(yaw);
        var s = MathF.Sin(yaw);
        var z1 = -mx * s + mz * c;
        var cp = MathF.Cos(pitch);
        var sp = MathF.Sin(pitch);
        rz = myUp * sp + z1 * cp;
    }

    [Test]
    public void FacingYawPutsTheChestTowardTheCameraForBothDirections()
    {
        foreach (var facing in new[] { 1, -1 })
        {
            var (fx, fz) = ObliqueCamera.ArcadeForward(facing, mixamoOrDragon: true);
            var toward = ObliqueCamera.TowardCamera;
            var dot = fx * toward.X + fz * toward.Z;
            Assert.That(dot, Is.GreaterThan(0f),
                $"facing {facing} must turn the Mixamo +Z chest toward the camera, dot={dot}");
            Assert.That(Math.Sign(fx), Is.EqualTo(facing < 0 ? -1 : 1),
                $"facing {facing} must still look along the arcade left/right axis");
            var yawDeg = MathF.Acos(Math.Clamp(dot / (MathF.Sqrt(fx * fx + fz * fz) * MathF.Sqrt(toward.X * toward.X + toward.Z * toward.Z)), -1f, 1f)) * 180f / MathF.PI;
            Assert.That(yawDeg, Is.LessThan(70f), "3/4 view should keep the face readable, not edge-on");
        }

        Assert.That(ObliqueCamera.ArtisticYaw(1, mixamoOrDragon: true),
            Is.EqualTo(ObliqueCamera.ArtisticYaw(-1, mixamoOrDragon: true)),
            "left/right facing share one model yaw; X mirroring creates the opposite heading");
    }

    [Test]
    public void OpaqueCharacterPixelsCompositeAtFullAlpha()
    {
        var (game, snapshot, software, _) = Stage1();
        Assert.That(software.TryRender(snapshot, game), Is.True);
        var heninger = snapshot.Actors.First(a => a.Kind == ActorKind.Heninger);
        var ido = snapshot.Actors.First(a => a.Kind == ActorKind.Hero);
        AssertOpaqueBody(software.Readback, ido, snapshot, "Ido software");
        AssertOpaqueBody(software.Readback, heninger, snapshot, "Heninger software");

        var dest = new int[software.Readback.Length];
        Array.Fill(dest, 0x00305070);
        new Live3DCompositor().OverlayActors(dest, software.Readback, Software3DRasterizer.Width, Software3DRasterizer.Height);
        AssertOpaqueBody(dest, heninger, snapshot, "Heninger composited");
        AssertOpaqueBody(dest, ido, snapshot, "Ido composited");

        var device = GlDevice.TryCreate();
        if (device == null)
            return;
        try
        {
            var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
            var models = new GltfModelCache(catalog);
            var gpu = new Live3DRenderer(device, catalog, models);
            Assert.That(gpu.TryRender(snapshot, game), Is.True);
            AssertOpaqueBody(gpu.Readback, ido, snapshot, "Ido GPU");
            AssertOpaqueBody(gpu.Readback, heninger, snapshot, "Heninger GPU");
            gpu.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    [Test]
    public void IdoAttackMovesTheRightHandAndSwordComparedWithIdle()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Tick(default);
        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        var models = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(models);
        var binding = catalog.TryBind(ActorKind.Hero, game.Hero.Palette, game.Character.MagicKey);
        var model = models.TryLoad(binding.Model);

        var idle = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        var idlePose = draw.Pose(model, binding, idle, Live3DClip.Idle, 0, null, 0, game.TickCount, false);
        var idleSword = WeaponCentroid(idlePose);

        game.Hero.SetState(FighterState.Attacking, Moves.Ax.Attacks[0], attack: true);
        game.TryGetAttack(Moves.Ax.Attacks[0], out var attack);
        while (game.Hero.Animation.Index < attack[2])
            game.Hero.Animation.Tick();
        var slash = SceneExtractor.Extract(game, null).Actors.First(a => a.Kind == ActorKind.Hero);
        Assert.That(AnimationDriver.SelectClip(slash, Moves.Ax), Is.EqualTo(Live3DClip.Slash));
        var slashPose = draw.Pose(model, binding, slash, Live3DClip.Slash, AnimationDriver.NormalizedTime(slash), null, 0, game.TickCount, false);
        var slashSword = WeaponCentroid(slashPose);

        var dx = slashSword.X - idleSword.X;
        var dy = slashSword.Y - idleSword.Y;
        var dz = slashSword.Z - idleSword.Z;
        var dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        Assert.That(dist, Is.GreaterThan(1.2f), $"slash must move the sword, idle={idleSword} slash={slashSword} dist={dist}");
        Assert.That(slashSword.X, Is.GreaterThan(idleSword.X - 1f), "a right-facing slash should carry the blade forward/right");
    }

    [Test]
    public void LitCharactersHaveSculptedLuminanceRange()
    {
        var (game, snapshot, software, _) = Stage1();
        Assert.That(software.TryRender(snapshot, game), Is.True);
        AssertContrast(software.Readback, snapshot.Actors.First(a => a.Kind == ActorKind.Hero), snapshot, "Ido");
        AssertContrast(software.Readback, snapshot.Actors.First(a => a.Kind == ActorKind.Heninger), snapshot, "Heninger");
    }

    private static (Game Game, SceneSnapshot Snapshot, Software3DRasterizer Software, GltfModelCache Models) Stage1()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var heninger = game.Add(ActorKind.Heninger, Moves.Heninger, 0x1a, 16, game.Hero.X + 56, game.Hero.Z);
        heninger.Y = game.Ground(heninger.X, heninger.Z);
        heninger.Facing = -1;
        game.Tick(default);
        heninger.Facing = -1;
        game.Hero.Facing = 1;
        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        var models = new GltfModelCache(catalog);
        return (game, SceneExtractor.Extract(game, null), new Software3DRasterizer(catalog, models), models);
    }

    private static (float X, float Y, float Z) WeaponCentroid(System.Collections.Generic.List<PosedPrimitive> posed)
    {
        var weapon = posed.Last(p => !p.Trail);
        double x = 0, y = 0, z = 0;
        var n = weapon.Positions.Length / 3;
        for (var i = 0; i < n; i++)
        {
            x += weapon.Positions[i * 3];
            y += weapon.Positions[i * 3 + 1];
            z += weapon.Positions[i * 3 + 2];
        }
        return ((float)(x / n), (float)(y / n), (float)(z / n));
    }

    private static void AssertOpaqueBody(int[] pixels, ActorSnapshot actor, SceneSnapshot snapshot, string label)
    {
        var scale = HdAssetKeys.Scale;
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, snapshot.CameraX, snapshot.CameraY);
        var cx = (int)Math.Round(sx * scale);
        var cy = (int)Math.Round((sy - 20) * scale);
        var opaque = 0;
        var partial = 0;
        var width = Software3DRasterizer.Width;
        for (var y = cy - 28; y <= cy + 20; y++)
        for (var x = cx - 22; x <= cx + 22; x++)
        {
            if ((uint)x >= (uint)width || (uint)y >= (uint)Software3DRasterizer.Height)
                continue;
            var alpha = (pixels[y * width + x] >> 24) & 255;
            if (alpha >= 250) opaque++;
            else if (alpha > 0) partial++;
        }
        Assert.That(opaque, Is.GreaterThan(40), label + " must keep a solid opaque body");
        Assert.That(partial, Is.LessThan(opaque / 3), label + " must not look translucent");
    }

    private static void AssertContrast(int[] pixels, ActorSnapshot actor, SceneSnapshot snapshot, string label)
    {
        var scale = HdAssetKeys.Scale;
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, snapshot.CameraX, snapshot.CameraY);
        var cx = (int)Math.Round(sx * scale);
        var cy = (int)Math.Round((sy - 20) * scale);
        var luma = new System.Collections.Generic.List<int>();
        var width = Software3DRasterizer.Width;
        for (var y = cy - 28; y <= cy + 20; y++)
        for (var x = cx - 22; x <= cx + 22; x++)
        {
            if ((uint)x >= (uint)width || (uint)y >= (uint)Software3DRasterizer.Height)
                continue;
            var pixel = pixels[y * width + x];
            if (((pixel >> 24) & 255) < 250)
                continue;
            luma.Add((pixel & 255) + ((pixel >> 8) & 255) + ((pixel >> 16) & 255));
        }
        Assert.That(luma.Count, Is.GreaterThan(40), label);
        luma.Sort();
        var lo = luma[luma.Count / 10];
        var hi = luma[luma.Count * 9 / 10];
        Assert.That(hi - lo, Is.GreaterThan(40), label + " lighting must not be flat uniform grey");
    }
}
