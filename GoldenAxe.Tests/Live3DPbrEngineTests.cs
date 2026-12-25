using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DPbrEngineTests
{
    [SetUp]
    public void ResetCamera() => Live3DCameraTuner.Reset();

    [Test]
    public void CharacterAndWeaponGlbsLoadNormalAndMetallicRoughnessChannels()
    {
        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        foreach (var name in new[] { "characters/ido.glb", "characters/heninger.glb", "weapons/ido_sword.glb" })
        {
            var bytes = catalog.TryReadModel(name);
            Assert.That(bytes, Is.Not.Null.And.Not.Empty, name);
            using var stream = new MemoryStream(bytes);
            var model = GltfModelCache.Decode(name, ModelRoot.ReadGLB(stream));
            Assert.That(model.Primitives, Is.Not.Empty, name);
            foreach (var primitive in model.Primitives)
            {
                Assert.That(primitive.BaseColorTexture, Is.Not.Null, name + " missing BaseColor");
                Assert.That(primitive.NormalTexture, Is.Not.Null, name + " missing Normal");
                Assert.That(primitive.MetallicRoughnessTexture, Is.Not.Null, name + " missing MetallicRoughness");
                var ido = name.Contains("ido.glb") && !name.Contains("sword");
                Assert.That(primitive.BaseColorTexture.Width, Is.EqualTo(ido ? 4096 : 1024), name + " BaseColor");
                Assert.That(primitive.NormalTexture.Width, Is.EqualTo(ido ? 4096 : 1024), name + " Normal");
                Assert.That(primitive.MetallicRoughnessTexture.Width, Is.EqualTo(ido ? 2048 : 1024), name + " MetallicRoughness");
                Assert.That(primitive.NormalScale, Is.EqualTo(1f).Within(0.001f), name);
                Assert.That(primitive.MetallicFactor, Is.EqualTo(1f).Within(0.001f), name);
                Assert.That(primitive.RoughnessFactor, Is.EqualTo(1f).Within(0.001f), name);
            }
            Assert.That(model.Texture, Is.Not.Null, name + " keeps a baseColorTexture on the model");
        }
    }

    [Test]
    public void MissingPbrChannelsUseFlatNormalAndDefaultMetalRoughFallbacks()
    {
        Assert.That(GltfTexture.FlatNormal.Width, Is.EqualTo(1));
        Assert.That(GltfTexture.FlatNormal.Height, Is.EqualTo(1));
        Assert.That(GltfTexture.FlatNormal.Rgba[0], Is.EqualTo(128));
        Assert.That(GltfTexture.FlatNormal.Rgba[1], Is.EqualTo(128));
        Assert.That(GltfTexture.FlatNormal.Rgba[2], Is.EqualTo(255));

        Assert.That(GltfTexture.DefaultMetalRough.Width, Is.EqualTo(1));
        Assert.That(GltfTexture.DefaultMetalRough.Rgba[1], Is.EqualTo(255), "G stores roughness");
        Assert.That(GltfTexture.DefaultMetalRough.Rgba[2], Is.EqualTo(255), "B stores metallic");

        var material = new MaterialBuilder("plain")
            .WithMetallicRoughnessShader()
            .WithBaseColor(new System.Numerics.Vector4(1, 1, 1, 1));
        var mesh = new MeshBuilder<VertexPositionNormal, VertexTexture1, VertexEmpty>("tri");
        var prim = mesh.UsePrimitive(material);
        prim.AddTriangle(
            (new VertexPositionNormal(0, 0, 0, 0, 1, 0), new VertexTexture1(new System.Numerics.Vector2(0, 0))),
            (new VertexPositionNormal(1, 0, 0, 0, 1, 0), new VertexTexture1(new System.Numerics.Vector2(1, 0))),
            (new VertexPositionNormal(0, 1, 0, 0, 1, 0), new VertexTexture1(new System.Numerics.Vector2(0, 1))));
        var scene = new SceneBuilder();
        scene.AddRigidMesh(mesh, System.Numerics.Matrix4x4.Identity);
        var stripped = GltfModelCache.Decode("plain", scene.ToGltf2());
        foreach (var primitive in stripped.Primitives)
        {
            Assert.That(primitive.NormalTexture, Is.SameAs(GltfTexture.FlatNormal));
            Assert.That(primitive.MetallicRoughnessTexture, Is.SameAs(GltfTexture.DefaultMetalRough));
        }
    }

    [Test]
    public void AcesToneMappingCompressesHdrHighlightsWithoutHardClippingToWhite()
    {
        Live3DShading.ToneMap(0.18f, 0.18f, 0.18f, out var midR, out var midG, out var midB);
        Assert.That(midR, Is.GreaterThan(0.15f).And.LessThan(0.55f));
        Assert.That(midG, Is.EqualTo(midR).Within(0.001f));
        Assert.That(midB, Is.EqualTo(midR).Within(0.001f));

        Live3DShading.ToneMap(4.5f, 4.2f, 3.8f, out var hiR, out var hiG, out var hiB);
        Assert.That(hiR, Is.LessThan(0.995f), "ACES must roll HDR highlights instead of clipping to 1");
        Assert.That(hiG, Is.LessThan(0.995f));
        Assert.That(hiB, Is.LessThan(0.995f));
        Assert.That(hiR, Is.GreaterThan(0.85f));

        Live3DShading.Shade(Live3DShading.Fallback, null, 0,
            0f, 1f, 0.2f, 0f, 0f, 0f,
            0.86f, 0.68f, 0.50f, false, 0f, 0.55f,
            out var skinR, out var skinG, out var skinB);
        Assert.That(skinR, Is.LessThan(0.98f), "tanned skin must not blow out to white");
        Assert.That(skinR, Is.GreaterThan(skinB), "hero lighting must keep warm tanned skin");
        Assert.That(skinG, Is.GreaterThan(skinB));
    }

    [Test]
    public void FragmentShaderBindsShadowMapAndUsesCookTorranceGgx()
    {
        var source = Live3DRenderer.FragmentSource;
        Assert.That(source, Does.Contain("uShadowMap"));
        Assert.That(source, Does.Contain("uNormalMap"));
        Assert.That(source, Does.Contain("uMetalRough"));
        Assert.That(source, Does.Contain("dFdx"));
        Assert.That(source, Does.Contain("ACES").Or.Contain("Aces"));
        Assert.That(source, Does.Contain("DistributionGGX").Or.Contain("ggx"));
        Assert.That(source, Does.Not.Contain("pow(ndoth, 18.0)"));
        Assert.That(source, Does.Not.Contain("pow(max(dot(n, h), 0.0), specPower)"));
        Assert.That(source, Does.Contain("reflect("));
        Assert.That(source, Does.Contain("SpecularIbl").Or.Contain("specularIbl"));
    }

    [Test]
    public void SpecularIblBrightensPolishedSteelWithoutBlowingOutMatteSkin()
    {
        Live3DShading.Shade(Live3DShading.Fallback, null, 0,
            0f, 1f, 0.2f, 0f, 0f, 0f,
            0.78f, 0.80f, 0.84f, false, 0.92f, 0.18f,
            out var steelR, out var steelG, out var steelB);
        var steelLuma = steelR * 0.30f + steelG * 0.50f + steelB * 0.20f;
        Assert.That(steelLuma, Is.GreaterThan(0.52f),
            $"polished steel must gleam from specular IBL, luma={steelLuma:0.000} rgb=({steelR:0.000},{steelG:0.000},{steelB:0.000})");
        Assert.That(steelB, Is.GreaterThan(0.48f), "steel should read as cool polished silver");

        Live3DShading.Shade(Live3DShading.Fallback, null, 0,
            0f, 1f, 0.2f, 0f, 0f, 0f,
            0.86f, 0.68f, 0.50f, false, 0.04f, 0.55f,
            out var skinR, out var skinG, out var skinB);
        Assert.That(skinR, Is.LessThan(0.98f), "matte skin must stay below clipped white");
        Assert.That(skinR, Is.GreaterThan(skinB), "skin must stay warm after specular IBL");
        var skinLuma = skinR * 0.30f + skinG * 0.50f + skinB * 0.20f;
        Assert.That(steelLuma, Is.GreaterThan(skinLuma * 0.72f),
            "polished steel should not read darker than matte tanned skin");
    }

    [Test]
    public void EyeLevelHeroProjectionKeepsFeetOnTheArcadeAnchorAndIgnoresBodyDepthShear()
    {
        Assert.That(Live3DCameraTuner.DefaultPitchDegrees, Is.InRange(8f, 10f));
        Assert.That(Live3DCameraTuner.DefaultYawDegrees, Is.InRange(20f, 30f));
        Assert.That(Live3DCameraTuner.DefaultFootY, Is.EqualTo(0f));

        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var actorX = game.Hero.X;
        var actorZ = game.Hero.Z;
        var actorY = game.Hero.Y;
        var arcade = game.ProjectView(actorX, actorZ, actorY);
        var (footX, footY) = ObliqueCamera.ProjectHero(actorX, actorZ, actorY, 1,
            0, 0, 0, ObliqueCamera.ArtisticYaw(1, true),
            game.ViewCamera.X, game.ViewCamera.Y, 0, 0);
        Assert.That(Math.Abs(footX - arcade.X), Is.LessThanOrEqualTo(1), "feet X must stay on the arcade sprite anchor");
        Assert.That(Math.Abs(footY - arcade.Y), Is.LessThanOrEqualTo(1), "feet Y must stay on the arcade sprite anchor");

        var yaw = ObliqueCamera.ArtisticYaw(1, true);
        var pitch = Live3DCameraTuner.PitchRadians;
        var (_, headY) = ObliqueCamera.ProjectHero(actorX, actorZ, actorY, 1,
            0, 20, 0, yaw, game.ViewCamera.X, game.ViewCamera.Y, 0, 0);
        var (_, nearY) = ObliqueCamera.ProjectHero(actorX, actorZ, actorY, 1,
            0, 20, 8, yaw, game.ViewCamera.X, game.ViewCamera.Y, 0, 0);
        var (_, farY) = ObliqueCamera.ProjectHero(actorX, actorZ, actorY, 1,
            0, 20, -8, yaw, game.ViewCamera.X, game.ViewCamera.Y, 0, 0);
        Assert.That(headY, Is.LessThan(arcade.Y - 8), "a raised body vertex must sit above the feet at eye level");
        Assert.That(Math.Abs(nearY - farY), Is.LessThan(6),
            "local body depth must not apply the 37° arcade ground shear");

        Live3DCameraTuner.Visible = true;
        Live3DCameraTuner.TryHandle(Avalonia.Input.Key.I);
        Assert.That(Live3DCameraTuner.PitchDegrees, Is.EqualTo(Live3DCameraTuner.DefaultPitchDegrees + 1f));
        Live3DCameraTuner.TryHandle(Avalonia.Input.Key.R);
        Assert.That(Live3DCameraTuner.PitchDegrees, Is.EqualTo(Live3DCameraTuner.DefaultPitchDegrees));
        Assert.That(Live3DCameraTuner.YawDegrees, Is.EqualTo(Live3DCameraTuner.DefaultYawDegrees));
        Live3DCameraTuner.Visible = false;
        _ = pitch;
    }

    [Test]
    public void LeftAndRightFacingRotateTheMeshInsteadOfMirroringX()
    {
        var rightYaw = ObliqueCamera.ArtisticYaw(1, mixamoOrDragon: true);
        var leftYaw = ObliqueCamera.ArtisticYaw(-1, mixamoOrDragon: true);
        Assert.That(rightYaw, Is.GreaterThan(0f));
        Assert.That(leftYaw, Is.LessThan(0f));
        Assert.That(rightYaw, Is.EqualTo(-leftYaw).Within(1e-5f));

        ObliqueCamera.TransformModel(4f, 10f, 2f, rightYaw, Live3DCameraTuner.PitchRadians, 1f,
            out var rightX, out var rightY, out var rightZ);
        ObliqueCamera.TransformModel(4f, 10f, 2f, leftYaw, Live3DCameraTuner.PitchRadians, 1f,
            out var leftX, out var leftY, out var leftZ);
        Assert.That(Math.Abs(leftX + rightX), Is.GreaterThan(0.2f),
            "left facing must rotate the anatomical right side, not copy a mirrored X");
        Assert.That(leftX, Is.Not.EqualTo(-rightX).Within(0.05f),
            "a pure X mirror would negate every X; a yaw turn must not");
        Assert.That(leftZ, Is.Not.EqualTo(rightZ).Within(0.05f),
            "opposite yaw must change local depth, which a mirror would leave untouched");
        _ = leftY;
        _ = rightY;

        foreach (var facing in new[] { 1, -1 })
        {
            var (fx, fz) = ObliqueCamera.ArcadeForward(facing, mixamoOrDragon: true);
            Assert.That(Math.Sign(fx), Is.EqualTo(facing < 0 ? -1 : 1),
                $"facing {facing} must look along arcade {(facing < 0 ? "left" : "right")}");
            Assert.That(fz, Is.GreaterThan(0.35f),
                $"facing {facing} must keep a readable camera-side 3/4 chest, not a pure back view");
        }
    }

    [Test]
    public void Live3DOffscreenTargetUsesMsaaWhenTheDriverAllowsIt()
    {
        var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("OpenGL context unavailable");
        try
        {
            Assert.That(device.MaxSamples, Is.GreaterThanOrEqualTo(1));
            if (device.MaxSamples >= 4)
            {
                Assert.That(device.SampleCount, Is.EqualTo(4));
                Assert.That(device.MsaaFramebuffer, Is.Not.EqualTo(0u));
            }
            else
            {
                Assert.That(device.SampleCount, Is.EqualTo(1));
            }
            Assert.That(device.ShadowFramebuffer, Is.Not.EqualTo(0u));
            Assert.That(device.ShadowTexture, Is.Not.EqualTo(0u));
        }
        finally
        {
            device.Dispose();
        }
    }

    [Test]
    public void GpuLive3DLeavesAntiAliasedEdgeAlphaInsteadOfSnappingToOneBit()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Tick(default);
        var catalog = new Assets3DCatalog([Path.Combine(AppContext.BaseDirectory, "Assets", "3D")]);
        var models = new GltfModelCache(catalog);
        var snapshot = SceneExtractor.Extract(game, null);
        var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("OpenGL context unavailable");
        try
        {
            var renderer = new Live3DRenderer(device, catalog, models);
            Assert.That(renderer.TryRender(snapshot, game), Is.True);
            var partial = 0;
            var opaque = 0;
            foreach (var pixel in renderer.Readback)
            {
                var alpha = (pixel >> 24) & 255;
                if (alpha >= 250) opaque++;
                else if (alpha > 8) partial++;
            }
            Assert.That(opaque, Is.GreaterThan(200), "Ido must still shade a solid body");
            if (device.SampleCount >= 4)
                Assert.That(partial, Is.GreaterThan(20), "4x MSAA must leave partial-coverage edge pixels");
            renderer.Dispose();
        }
        finally
        {
            device.Dispose();
        }
    }

    [Test]
    public void CompositorBlendsPartialAlphaWithoutForcingOpaqueSnap()
    {
        var dest = new int[4];
        Array.Fill(dest, Pack(40, 80, 120, 255));
        var live = new[]
        {
            Pack(200, 40, 20, 255),
            Pack(100, 20, 10, 128),
            Pack(0, 0, 0, 0),
            Pack(10, 10, 10, 64)
        };
        new Live3DCompositor().OverlayActors(dest, live, 2, 2);
        Assert.That(dest[0], Is.EqualTo(Pack(200, 40, 20, 255)));
        var blended = dest[1];
        var alpha = (blended >> 24) & 255;
        Assert.That(alpha, Is.EqualTo(255));
        var r = (blended >> 16) & 255;
        Assert.That(r, Is.GreaterThan(40).And.LessThan(200), "partial coverage must blend with the stage backdrop");
        Assert.That(dest[2], Is.EqualTo(Pack(40, 80, 120, 255)));
    }

    [Test, Explicit("Generate Live 3D screenshot sheets under the NUnit work directory.")]
    public void WritePhase1VisualProof()
    {
        Live3DCameraTuner.Reset();
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);

        var idoGame = new Game(data);
        idoGame.Hero.Facing = 1;
        idoGame.Tick(default);
        var rightAnchor = HeroAnchor(idoGame);
        SavePresent(data, idoGame, TestArtifacts.Output("ido_right.png", "phase1"));

        idoGame.Hero.Facing = -1;
        idoGame.Tick(default);
        var leftAnchor = HeroAnchor(idoGame);
        SavePresent(data, idoGame, TestArtifacts.Output("ido_left.png", "phase1"));

        var stage = new Game(data);
        stage.Hero.Facing = 1;
        stage.Hero.X -= 36;
        Place(stage, ActorKind.Chicken, Moves.Chicken, 0x23, 16, stage.Hero.X + 78, stage.Hero.Z + 6, -1);
        Place(stage, ActorKind.BadBrother, Moves.Brother, 0x38, 48, stage.Hero.X + 138, stage.Hero.Z - 12, -1);
        Place(stage, ActorKind.Villager, Moves.Thief, 0x4d, 1, stage.Hero.X - 78, stage.Hero.Z + 18, 1);
        Place(stage, ActorKind.Villager, Moves.Thief, 0x4e, 1, stage.Hero.X - 18, stage.Hero.Z + 30, -1);
        stage.Tick(default);
        SavePresent(data, stage, TestArtifacts.Output("stage1.png", "phase1"));

        ComposeComparison(rightAnchor, leftAnchor);
        ComposeShowcase();
        Assert.That(File.Exists(TestArtifacts.Output("phase1_ido_3col_comparison.png")), Is.True);
        Assert.That(File.Exists(TestArtifacts.Output("phase1_stage1_showcase.png")), Is.True);
    }

    private static void Place(Game game, ActorKind kind, Moves moves, int palette, int hp, double x, double z, int facing)
    {
        var actor = game.Add(kind, moves, palette, hp, x, z);
        actor.Y = game.Ground(actor.X, actor.Z);
        actor.Facing = facing;
    }

    private static void SavePresent(ArcadeData data, Game game, string path)
    {
        var hd = HdPresenter.CreateDefault();
        var presenter = new Live3DPresenter(hd);
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        var effects = new PresentationEffects();
        effects.Update(game, 1f / 60f);
        presenter.Lighting = effects.Rig;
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
        effects.Composite(dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        SaveBgra(path, dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale);
        presenter.Dispose();
    }

    private static (int X, int Y) HeroAnchor(Game game)
    {
        var (sx, sy) = game.ProjectView(game.Hero.X, game.Hero.Z, game.Hero.Y);
        return ((int)Math.Round(sx * HdAssetKeys.Scale), (int)Math.Round(sy * HdAssetKeys.Scale));
    }

    private static void ComposeComparison((int X, int Y) rightAnchor, (int X, int Y) leftAnchor)
    {
        using var hdSheet = SKBitmap.Decode(Path.Combine(AppContext.BaseDirectory, "Assets", "HD", "heroes", "ido", "ido.png"));
        using var hdIdle = new SKBitmap(288, 320, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(hdIdle))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(hdSheet, new SKRect(0, 0, 288, 320), new SKRect(0, 0, 288, 320));
        }

        using var live = SKBitmap.Decode(TestArtifacts.Output("ido_right.png", "phase1"));
        using var left = SKBitmap.Decode(TestArtifacts.Output("ido_left.png", "phase1"));
        using var full = Crop(live, rightAnchor.X - 150, rightAnchor.Y - 280, 300, 320);
        using var close = Crop(live, rightAnchor.X - 88, rightAnchor.Y - 292, 176, 200);
        using var leftCrop = Crop(left, leftAnchor.X - 150, leftAnchor.Y - 280, 300, 320);

        const int colW = 420, colH = 520, pad = 24, header = 56;
        using var sheet = new SKBitmap(pad * 5 + colW * 4, header + colH + 36, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var sheetCanvas = new SKCanvas(sheet);
        sheetCanvas.Clear(new SKColor(16, 14, 12));
        using var title = new SKPaint { Color = SKColors.White, TextSize = 26, IsAntialias = true };
        using var label = new SKPaint { Color = new SKColor(230, 220, 200), TextSize = 18, IsAntialias = true };
        sheetCanvas.DrawText("Phase 1 Live 3D PBR — HD Ido idle vs upgraded engine", pad, 36, title);
        DrawPanel(sheetCanvas, hdIdle, pad, header, colW, colH, "HD Ido Idle sprite", label);
        DrawPanel(sheetCanvas, full, pad * 2 + colW, header, colW, colH, "Live 3D Ido full body (right)", label);
        DrawPanel(sheetCanvas, close, pad * 3 + colW * 2, header, colW, colH, "Live 3D face / torso close-up", label);
        DrawPanel(sheetCanvas, leftCrop, pad * 4 + colW * 3, header, colW, colH, "Live 3D Ido facing left (yaw)", label);
        SaveBitmap(sheet, TestArtifacts.Output("phase1_ido_3col_comparison.png"));
    }

    private static void ComposeShowcase()
    {
        using var stage = SKBitmap.Decode(TestArtifacts.Output("stage1.png", "phase1"));
        using var sheet = new SKBitmap(stage.Width, stage.Height + 48, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(new SKColor(8, 8, 10));
        using var title = new SKPaint { Color = SKColors.White, TextSize = 22, IsAntialias = true };
        canvas.DrawText("Stage 1 PBR showcase — Ido, villagers, Chicken Leg, Bad Brother", 20, 32, title);
        canvas.DrawBitmap(stage, 0, 48);
        SaveBitmap(sheet, TestArtifacts.Output("phase1_stage1_showcase.png"));
    }

    private static SKBitmap Crop(SKBitmap src, int x, int y, int w, int h)
    {
        x = Math.Clamp(x, 0, Math.Max(0, src.Width - 1));
        y = Math.Clamp(y, 0, Math.Max(0, src.Height - 1));
        w = Math.Min(w, src.Width - x);
        h = Math.Min(h, src.Height - y);
        var dst = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(dst);
        canvas.Clear(new SKColor(18, 16, 14));
        canvas.DrawBitmap(src, new SKRect(x, y, x + w, y + h), new SKRect(0, 0, w, h));
        return dst;
    }

    private static void DrawPanel(SKCanvas canvas, SKBitmap image, int x, int y, int w, int h, string caption, SKPaint label)
    {
        using var bg = new SKPaint { Color = new SKColor(28, 24, 20) };
        canvas.DrawRect(x, y, w, h - 28, bg);
        var scale = Math.Min((w - 16f) / image.Width, (h - 52f) / image.Height);
        var dw = image.Width * scale;
        var dh = image.Height * scale;
        var dx = x + (w - dw) / 2;
        var dy = y + 8 + (h - 52 - dh) / 2;
        canvas.DrawBitmap(image, new SKRect(dx, dy, dx + dw, dy + dh));
        canvas.DrawText(caption, x + 8, y + h - 8, label);
    }

    private static void SaveBitmap(SKBitmap bmp, string path)
    {
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        System.Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        SaveBitmap(bmp, path);
    }

    private static int Pack(int r, int g, int b, int a) => b | (g << 8) | (r << 16) | (a << 24);
}
