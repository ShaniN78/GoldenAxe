using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>
/// CPU skinned-mesh rasterizer used when the GPU OpenGL path is missing or draws an empty frame.
/// Samples baseColor, normal and metallic-roughness maps and applies the same hero camera and PBR lighting.
/// </summary>
internal sealed class Software3DRasterizer
{
    public const int Width = ArcadeData.Width * HdAssetKeys.Scale;
    public const int Height = ArcadeData.Height * HdAssetKeys.Scale;

    private readonly Assets3DCatalog m_catalog;
    private readonly GltfModelCache m_models;
    private readonly AnimationDriver m_driver = new();
    private readonly Live3DActorDraw m_draw;
    private readonly int[] m_readback = new int[Width * Height];
    private readonly float[] m_depth = new float[Width * Height];
    private LightingRig m_lighting;

    public Software3DRasterizer(Assets3DCatalog catalog, GltfModelCache models)
    {
        m_catalog = catalog;
        m_models = models;
        m_draw = new Live3DActorDraw(models);
    }

    public int[] Readback => m_readback;

    public int OpaquePixels { get; private set; }

    public bool TryRender(SceneSnapshot snapshot, Game game, LightingRig lighting = null)
    {
        m_lighting = lighting;
        try
        {
            Render(snapshot, game);
            OpaquePixels = Live3DRenderer.CountOpaque(m_readback);
            return true;
        }
        catch
        {
            OpaquePixels = 0;
            Array.Clear(m_readback);
            return false;
        }
        finally
        {
            m_lighting = null;
        }
    }

    private void Render(SceneSnapshot snapshot, Game game)
    {
        Array.Clear(m_readback);
        Array.Fill(m_depth, float.NegativeInfinity);
        var visible = 0;
        foreach (var actor in snapshot.Actors)
        {
            var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
            if (m_catalog.TryBind(actor.Kind, actor.Palette, hero) != null)
                visible++;
        }
        var stride = visible >= 6 ? 3 : visible >= 3 ? 2 : 1;
        var bands = Live3DDepth.AssignBands(snapshot.Actors);
        foreach (var band in bands)
        {
            var actor = band.Actor;
            var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
            var binding = m_catalog.TryBind(actor.Kind, actor.Palette, hero);
            if (binding == null)
                continue;
            var model = m_models.TryLoad(binding.Model);
            if (model == null)
                continue;
            var moves = Live3DRenderer.MovesFor(actor, game);
            var driven = m_driver.Drive(actor, moves);
            var previous = driven.WeightFromPrevious > 0 ? AnimationDriver.ClipName(m_driver.PreviousClip(actor.Id)) : null;
            var clay = binding.StonePalettes.Contains(actor.Palette);
            var stoneAmount = clay ? 1f : Live3DDefeat.StoneAmount(actor, snapshot.TickCount);
            DrawActor(actor, model, binding, driven.Clip, previous, driven.WeightFromPrevious,
                Live3DDefeat.PoseTime(actor, AnimationDriver.NormalizedTime(actor)),
                m_catalog.TintFor(binding, actor.Palette, clay), stoneAmount, snapshot, stride, band);
        }
    }

    private void DrawActor(ActorSnapshot actor, GltfModel model, Actor3DBinding binding, Live3DClip clip, string previous,
        float previousWeight, float time, float[] tint, float stoneAmount, SceneSnapshot snapshot, int stride,
        Live3DDepthBand band)
    {
        var posed = m_draw.Pose(model, binding, actor, clip, time, previous, previousWeight, snapshot.TickCount, stoneAmount > 0.5f);
        var yaw = ObliqueCamera.ArtisticYaw(actor.Facing, model.Mixamo || model.Dragon)
            + Live3DMount.ExtraYaw(actor, snapshot);
        foreach (var primitive in posed)
        {
            var step = primitive.Trail ? 3 : 3 * stride;
            for (var i = 0; i < primitive.Source.Indices.Length; i += step)
            {
                var i0 = (int)primitive.Source.Indices[i];
                var i1 = (int)primitive.Source.Indices[i + 1];
                var i2 = (int)primitive.Source.Indices[i + 2];
                var v0 = Project(actor, snapshot, primitive, i0, yaw, band);
                var v1 = Project(actor, snapshot, primitive, i1, yaw, band);
                var v2 = Project(actor, snapshot, primitive, i2, yaw, band);
                Rasterize(v0, v1, v2, primitive, tint, stoneAmount, actor.Flash > 0);
            }
        }

        if (!actor.Mounted)
            DrawContactBlob(actor, snapshot);
    }

    private static Vertex Project(ActorSnapshot actor, SceneSnapshot snapshot, PosedPrimitive primitive, int index,
        float yaw, Live3DDepthBand band)
    {
        var px = primitive.Positions[index * 3];
        var py = primitive.Positions[index * 3 + 1];
        var pz = primitive.Positions[index * 3 + 2];
        var nx = primitive.Normals[index * 3];
        var ny = primitive.Normals[index * 3 + 1];
        var nz = primitive.Normals[index * 3 + 2];
        var u = primitive.Uvs != null && primitive.Uvs.Length > index * 2 + 1 ? primitive.Uvs[index * 2] : 0;
        var v = primitive.Uvs != null && primitive.Uvs.Length > index * 2 + 1 ? primitive.Uvs[index * 2 + 1] : 0;
        ObliqueCamera.TransformModel(px, py, pz, yaw, Live3DCameraTuner.PitchRadians, Live3DCameraTuner.Scale,
            out var rx, out var ryUp, out var rz);
        var wx = (float)actor.X + rx;
        var wz = (float)actor.Z + rz;
        var wy = (float)actor.Y - ryUp + Live3DCameraTuner.FootY;
        var (sx, sy) = ObliqueCamera.ProjectHero(actor.X, actor.Z, actor.Y, actor.Facing, px, py, pz, yaw,
            snapshot.CameraX, snapshot.CameraY, snapshot.SceneShake.X, snapshot.SceneShake.Y);
        var depth = Live3DDepth.CpuDepth(band, wz, (float)actor.Z);
        ObliqueCamera.TransformNormal(nx, ny, nz, yaw, Live3DCameraTuner.PitchRadians, actor.Facing,
            out var nnx, out var nny, out var nnz);
        return new Vertex((float)sx * HdAssetKeys.Scale, (float)sy * HdAssetKeys.Scale, depth, nnx, nny, nnz, wx, wy, wz, rx, ryUp, rz, u, v);
    }

    private void Rasterize(Vertex a, Vertex b, Vertex c, PosedPrimitive primitive, float[] tint, float stoneAmount, bool flash)
    {
        var minX = Math.Max(0, (int)MathF.Floor(Math.Min(a.X, Math.Min(b.X, c.X))));
        var maxX = Math.Min(Width - 1, (int)MathF.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
        var minY = Math.Max(0, (int)MathF.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))));
        var maxY = Math.Min(Height - 1, (int)MathF.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
        if (minX > maxX || minY > maxY)
            return;
        var area = Edge(a, b, c.X, c.Y);
        if (Math.Abs(area) < 1e-5f)
            return;
        var inv = 1f / area;
        for (var y = minY; y <= maxY; y++)
        {
            var py = y + 0.5f;
            for (var x = minX; x <= maxX; x++)
            {
                var px = x + 0.5f;
                var w0 = Edge(b, c, px, py) * inv;
                var w1 = Edge(c, a, px, py) * inv;
                var w2 = Edge(a, b, px, py) * inv;
                if (w0 < 0 || w1 < 0 || w2 < 0)
                    continue;
                var depth = a.Z * w0 + b.Z * w1 + c.Z * w2;
                var i = y * Width + x;
                if (depth <= m_depth[i])
                    continue;
                var nx = a.Nx * w0 + b.Nx * w1 + c.Nx * w2;
                var ny = a.Ny * w0 + b.Ny * w1 + c.Ny * w2;
                var nz = a.Nz * w0 + b.Nz * w1 + c.Nz * w2;
                var wx = a.Wx * w0 + b.Wx * w1 + c.Wx * w2;
                var wy = a.Wy * w0 + b.Wy * w1 + c.Wy * w2;
                var wz = a.Wz * w0 + b.Wz * w1 + c.Wz * w2;
                var u = a.U * w0 + b.U * w1 + c.U * w2;
                var v = a.V * w0 + b.V * w1 + c.V * w2;
                if (primitive.Trail)
                {
                    var fade = 0.06f + 0.88f * Math.Clamp(v, 0f, 1f);
                    var edge = Math.Clamp(u / 0.32f, 0f, 1f) * Math.Clamp((1f - u) / 0.42f, 0f, 1f);
                    var alpha = (int)Math.Clamp(255f * primitive.BaseColor.W * fade * Math.Max(edge, 0.12f), 0, 255);
                    if (alpha <= 8)
                        continue;
                    m_depth[i] = depth;
                    m_readback[i] = BlendTrail(m_readback[i],
                        ToByte(primitive.BaseColor.X), ToByte(primitive.BaseColor.Y), ToByte(primitive.BaseColor.Z), alpha);
                    continue;
                }
                SampleAlbedo(primitive, u, v, tint, stoneAmount, out var albedoR, out var albedoG, out var albedoB);
                SampleMetalRough(primitive, u, v, out var metallic, out var roughness);
                if (primitive.NormalTexture != null)
                {
                    primitive.NormalTexture.Sample(u, v, out var nr, out var ng, out var nb);
                    Live3DShading.PerturbNormal(nx, ny, nz,
                        a.Lx, a.Ly, a.Lz, b.Lx, b.Ly, b.Lz, c.Lx, c.Ly, c.Lz,
                        a.U, a.V, b.U, b.V, c.U, c.V,
                        nr, ng, nb, primitive.NormalScale,
                        out nx, out ny, out nz);
                }
                Shade(nx, ny, nz, wx, wy, wz, albedoR, albedoG, albedoB, flash, metallic, roughness, out var r, out var g, out var bcol);
                m_depth[i] = depth;
                m_readback[i] = Pack(r, g, bcol, 255);
            }
        }
    }

    private static void SampleAlbedo(PosedPrimitive primitive, float u, float v, float[] tint, float stoneAmount,
        out float r, out float g, out float b)
    {
        if (primitive.Texture != null)
            primitive.Texture.Sample(u, v, out r, out g, out b);
        else
        {
            r = primitive.BaseColor.X;
            g = primitive.BaseColor.Y;
            b = primitive.BaseColor.Z;
        }
        r *= tint[0];
        g *= tint[1];
        b *= tint[2];
        if (stoneAmount <= 0.001f)
            return;
        var gray = r * 0.30f + g * 0.50f + b * 0.20f;
        var stoneR = gray * 0.55f + 0.55f * 0.45f;
        var stoneG = gray * 0.55f + 0.53f * 0.45f;
        var stoneB = gray * 0.55f + 0.48f * 0.45f;
        r += (stoneR - r) * stoneAmount;
        g += (stoneG - g) * stoneAmount;
        b += (stoneB - b) * stoneAmount;
    }

    private static void SampleMetalRough(PosedPrimitive primitive, float u, float v, out float metallic, out float roughness)
    {
        metallic = primitive.MetallicFactor;
        roughness = primitive.RoughnessFactor;
        if (primitive.MetallicRoughnessTexture == null)
            return;
        primitive.MetallicRoughnessTexture.Sample(u, v, out _, out var g, out var b);
        roughness *= g;
        metallic *= b;
        if (primitive.Metal)
        {
            metallic = Math.Max(metallic, 0.72f);
            roughness = Math.Min(roughness, 0.38f);
        }
    }

    private void DrawContactBlob(ActorSnapshot actor, SceneSnapshot snapshot)
    {
        var height = Math.Max(0, actor.Ground - actor.Y);
        var alpha = (int)Math.Clamp(255.0 * (0.70 / (1 + height / 36.0)), 0, 255);
        if (alpha <= 0)
            return;
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Ground, snapshot.CameraX, snapshot.CameraY);
        sx = (sx + snapshot.SceneShake.X) * HdAssetKeys.Scale;
        sy = (sy + snapshot.SceneShake.Y) * HdAssetKeys.Scale;
        var rx = 14.5 * HdAssetKeys.Scale;
        var ry = 5.0 * HdAssetKeys.Scale;
        var left = Math.Max(0, (int)Math.Floor(sx - rx));
        var right = Math.Min(Width - 1, (int)Math.Ceiling(sx + rx));
        var top = Math.Max(0, (int)Math.Floor(sy - ry));
        var bottom = Math.Min(Height - 1, (int)Math.Ceiling(sy + ry));
        for (var y = top; y <= bottom; y++)
        {
            var ny = (y + 0.5 - sy) / ry;
            for (var x = left; x <= right; x++)
            {
                var nx = (x + 0.5 - sx) / rx;
                var r2 = nx * nx + ny * ny;
                if (r2 > 1)
                    continue;
                var i = y * Width + x;
                if (((m_readback[i] >> 24) & 255) >= 250)
                    continue;
                var fade = (int)Math.Clamp(alpha * (1.0 - r2) * (1.0 - r2), 0, 255);
                if (fade <= 0)
                    continue;
                m_readback[i] = Pack(4 * fade / 255, 3 * fade / 255, 2 * fade / 255, fade);
            }
        }
    }

    private void Shade(float nx, float ny, float nz, float wx, float wy, float wz,
        float albedoR, float albedoG, float albedoB, bool flash, float metallic, float roughness,
        out int r, out int g, out int b)
    {
        float litR, litG, litB;
        if (m_lighting != null)
            m_lighting.Shade(nx, ny, nz, wx, wy, wz, albedoR, albedoG, albedoB, flash, metallic, roughness,
                out litR, out litG, out litB);
        else
            Live3DShading.Shade(Live3DShading.Fallback, null, 0, nx, ny, nz, wx, wy, wz,
                albedoR, albedoG, albedoB, flash, metallic, roughness, out litR, out litG, out litB);
        r = ToByte(litR);
        g = ToByte(litG);
        b = ToByte(litB);
    }

    private static float Edge(Vertex a, Vertex b, float x, float y) => (x - a.X) * (b.Y - a.Y) - (y - a.Y) * (b.X - a.X);

    private static int ToByte(float value) => Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

    private static int Pack(int r, int g, int b, int a) => b | (g << 8) | (r << 16) | (a << 24);

    private static int BlendTrail(int destination, int r, int g, int b, int alpha)
    {
        var dstA = (destination >> 24) & 255;
        if (dstA <= 0)
            return Pack(r * alpha / 255, g * alpha / 255, b * alpha / 255, alpha);
        var inv = 255 - alpha;
        var db = destination & 255;
        var dg = (destination >> 8) & 255;
        var dr = (destination >> 16) & 255;
        return Pack((r * alpha + dr * inv) / 255, (g * alpha + dg * inv) / 255, (b * alpha + db * inv) / 255,
            Math.Max(dstA, alpha));
    }

    private readonly record struct Vertex(float X, float Y, float Z, float Nx, float Ny, float Nz,
        float Wx, float Wy, float Wz, float Lx, float Ly, float Lz, float U, float V);
}
