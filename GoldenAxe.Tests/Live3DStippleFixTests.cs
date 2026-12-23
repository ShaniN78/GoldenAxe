using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class Live3DStippleFixTests
{
    [Test]
    public void PerturbNormalZeroUvGradientKeepsTheGeometricNormalFinite()
    {
        Live3DShading.PerturbNormal(
            0f, 1f, 0f,
            0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f,
            0.25f, 0.25f, 0.25f, 0.25f, 0.25f, 0.25f,
            0.5f, 0.5f, 1f, 1f,
            out var ox, out var oy, out var oz);
        Assert.That(float.IsFinite(ox) && float.IsFinite(oy) && float.IsFinite(oz), Is.True);
        Assert.That(ox, Is.EqualTo(0f).Within(1e-5f));
        Assert.That(oy, Is.EqualTo(1f).Within(1e-5f));
        Assert.That(oz, Is.EqualTo(0f).Within(1e-5f));

        var source = Live3DRenderer.FragmentSource;
        Assert.That(source, Does.Contain("float len2 = max(dot(T, T), dot(B, B));"));
        Assert.That(source, Does.Contain("if (len2 < 1e-8) return N;"));
        Assert.That(source, Does.Contain("if (dot(r, r) < 1e-8) return N;"));
        Assert.That(source, Does.Contain("SafeNormalize(vNrm"));
        Assert.That(source, Does.Contain("isnan(lit)"));
        Assert.That(source, Does.Contain("pow(max(1.0 - vdoth, 0.0), 5.0)"));
        Assert.That(source, Does.Not.Contain("inversesqrt(max(dot(T, T), dot(B, B)))"));
    }

    [Test]
    public void DepthBandsStayInsideTheSafeNdcMargin()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 4);
        var game = new Game(data);
        game.Tick(default);
        var brother = game.Add(ActorKind.BadBrother, Moves.Brother, 0x38, 32, game.Hero.X + 56, game.Hero.Z);
        brother.Y = game.Ground(brother.X, brother.Z);
        var snapshot = SceneExtractor.Extract(game, null);
        var bands = Live3DDepth.AssignBands(snapshot.Actors);
        Assert.That(bands, Is.Not.Empty);
        foreach (var band in bands)
        {
            Assert.That(band.FarNdc, Is.InRange(-Live3DDepth.NdcMargin, Live3DDepth.NdcMargin), "far NDC");
            Assert.That(band.NearNdc, Is.InRange(-Live3DDepth.NdcMargin, Live3DDepth.NdcMargin), "near NDC");
            Assert.That(band.NearNdc, Is.LessThan(band.FarNdc));
        }
        Assert.That(Live3DDepth.NdcMargin, Is.EqualTo(0.98f));
        var missing = Live3DDepth.BandFor(bands, -1);
        Assert.That(missing.FarNdc, Is.EqualTo(Live3DDepth.NdcMargin));
        Assert.That(missing.NearNdc, Is.EqualTo(-Live3DDepth.NdcMargin));
    }

    [Test]
    public void Stage5Live3DActorsKeepOpaqueInteriorsWithoutStippleHoles()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 4);
        var game = new Game(data);
        game.Tick(default);
        var brother = game.Add(ActorKind.BadBrother, Moves.Brother, 0x38, 32, game.Hero.X + 52, game.Hero.Z);
        brother.Y = game.Ground(brother.X, brother.Z);
        game.Tick(default);

        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        var models = new GltfModelCache(catalog);
        var snapshot = SceneExtractor.Extract(game, null);
        var lighting = new LightingRig();
        lighting.Begin(StageLighting.For(4, camp: false));
        lighting.TryAdd(new PointLight
        {
            X = (float)game.Hero.X,
            Y = (float)game.Hero.Z,
            Z = (float)game.Hero.Y + 18f,
            R = 1f,
            G = 0.72f,
            B = 0.38f,
            Radius = 48f,
            Intensity = 1.1f
        });

        var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("OpenGL context unavailable");
        try
        {
            var renderer = new Live3DRenderer(device, catalog, models);
            Assert.That(renderer.TryRender(snapshot, game, lighting), Is.True);
            Assert.That(renderer.TryRender(snapshot, game, lighting), Is.True,
                "a second frame must survive the shadow-map unbind");

            foreach (var actor in snapshot.Actors.Where(a => a.Kind is ActorKind.Hero or ActorKind.BadBrother))
            {
                Assert.That(Live3DCoverage.ActorHasPixels(renderer.Readback, GlDevice.Width, GlDevice.Height,
                    actor, snapshot), Is.True, actor.Kind + " must shade pixels");
                AssertInteriorOpaque(renderer.Readback, actor, snapshot, actor.Kind.ToString());
            }
            renderer.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    private static void AssertInteriorOpaque(int[] pixels, ActorSnapshot actor, SceneSnapshot snapshot, string label)
    {
        var scale = HdAssetKeys.Scale;
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Y, snapshot.CameraX, snapshot.CameraY);
        var width = GlDevice.Width;
        var height = GlDevice.Height;
        var left = Math.Clamp((int)Math.Floor((sx - 18) * scale), 0, width - 1);
        var right = Math.Clamp((int)Math.Ceiling((sx + 18) * scale), 0, width - 1);
        var top = Math.Clamp((int)Math.Floor((sy - 48) * scale), 0, height - 1);
        var bottom = Math.Clamp((int)Math.Ceiling((sy - 8) * scale), 0, height - 1);
        var interior = 0;
        var holes = 0;
        for (var y = top; y <= bottom; y++)
        for (var x = left; x <= right; x++)
        {
            var pixel = pixels[y * width + x];
            var alpha = (pixel >> 24) & 255;
            if (alpha >= 250)
                interior++;
            else if (SurroundedByOpaque(pixels, width, height, x, y))
                holes++;
        }
        Assert.That(interior, Is.GreaterThan(40), label + " must shade a solid interior, interior=" + interior);
        Assert.That(holes, Is.EqualTo(0), label + " interior must not punch stippled holes through the body, holes=" + holes);
    }

    private static bool SurroundedByOpaque(int[] pixels, int width, int height, int x, int y)
    {
        for (var oy = -1; oy <= 1; oy++)
        for (var ox = -1; ox <= 1; ox++)
        {
            if (ox == 0 && oy == 0)
                continue;
            var nx = x + ox;
            var ny = y + oy;
            if ((uint)nx >= (uint)width || (uint)ny >= (uint)height)
                return false;
            if (((pixels[ny * width + nx] >> 24) & 255) < 250)
                return false;
        }
        return true;
    }
}
