using System;
using System.Collections.Generic;
using System.Linq;

namespace GoldenAxe;

/// <summary>
/// CPU skinned-mesh rasterizer used when the GPU OpenGL path is missing or draws an empty frame.
/// Samples each GLB baseColorTexture and applies the same oblique camera, lighting and contact blobs.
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
        Array.Fill(m_depth, float.PositiveInfinity);
        var visible = 0;
        foreach (var actor in snapshot.Actors)
        {
            var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
            if (m_catalog.TryBind(actor.Kind, actor.Palette, hero) != null)
                visible++;
        }
        var stride = visible >= 6 ? 3 : visible >= 3 ? 2 : 1;
        foreach (var actor in snapshot.Actors.OrderBy(Live3DMount.DrawOrder))
        {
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
            var stone = m_catalog.IsStone(binding, actor.Palette, actor.State);
            DrawActor(actor, model, binding, driven.Clip, previous, driven.WeightFromPrevious,
                AnimationDriver.NormalizedTime(actor), m_catalog.TintFor(binding, actor.Palette, stone), stone, snapshot, stride);
        }
    }

    private void DrawActor(ActorSnapshot actor, GltfModel model, Actor3DBinding binding, Live3DClip clip, string previous,
        float previousWeight, float time, float[] tint, bool stone, SceneSnapshot snapshot, int stride)
    {
        var posed = m_draw.Pose(model, binding, actor, clip, time, previous, previousWeight, snapshot.TickCount, stone);
        var yaw = ObliqueCamera.ArtisticYaw(actor.Facing, model.Mixamo || model.Dragon);
        var facing = actor.Facing < 0 ? -1f : 1f;
        var cos = MathF.Cos(yaw);
        var sin = MathF.Sin(yaw);
        foreach (var primitive in posed)
        {
            for (var i = 0; i < primitive.Source.Indices.Length; i += 3 * stride)
            {
                var i0 = (int)primitive.Source.Indices[i];
                var i1 = (int)primitive.Source.Indices[i + 1];
                var i2 = (int)primitive.Source.Indices[i + 2];
                var v0 = Project(actor, snapshot, primitive, i0, cos, sin, facing);
                var v1 = Project(actor, snapshot, primitive, i1, cos, sin, facing);
                var v2 = Project(actor, snapshot, primitive, i2, cos, sin, facing);
                Rasterize(v0, v1, v2, primitive, tint, stone, actor.Flash > 0);
            }
        }

        if (!actor.Mounted)
            DrawContactBlob(actor, snapshot);
    }

    private static Vertex Project(ActorSnapshot actor, SceneSnapshot snapshot, PosedPrimitive primitive, int index,
        float cos, float sin, float facing)
    {
        var px = primitive.Positions[index * 3];
        var py = primitive.Positions[index * 3 + 1];
        var pz = primitive.Positions[index * 3 + 2];
        var nx = primitive.Normals[index * 3];
        var ny = primitive.Normals[index * 3 + 1];
        var nz = primitive.Normals[index * 3 + 2];
        var u = primitive.Uvs != null && primitive.Uvs.Length > index * 2 + 1 ? primitive.Uvs[index * 2] : 0;
        var v = primitive.Uvs != null && primitive.Uvs.Length > index * 2 + 1 ? primitive.Uvs[index * 2 + 1] : 0;
        var rx = px * cos + pz * sin;
        var rz = -px * sin + pz * cos;
        var wx = (float)actor.X + rx * facing;
        var wz = (float)actor.Z + rz;
        var wy = (float)actor.Y - py;
        var dz = wz - 4096f;
        var sx = wx - 4096f + (float)snapshot.CameraX + 8f + snapshot.SceneShake.X;
        var sy = dz - MathF.Floor(dz / 4f) + wy - 4096f + (float)snapshot.CameraY + snapshot.SceneShake.Y;
        var depth = wz + 0.15f * Math.Max(0f, (float)actor.Ground - (float)actor.Y);
        var nnx = nx * cos + nz * sin;
        var nny = ny;
        var nnz = -nx * sin + nz * cos;
        nnx *= facing;
        var len = MathF.Sqrt(nnx * nnx + nny * nny + nnz * nnz);
        if (len > 1e-6f)
        {
            nnx /= len;
            nny /= len;
            nnz /= len;
        }
        return new Vertex(sx * HdAssetKeys.Scale, sy * HdAssetKeys.Scale, depth, nnx, nny, nnz, wx, wy, wz, u, v);
    }

    private void Rasterize(Vertex a, Vertex b, Vertex c, PosedPrimitive primitive, float[] tint, bool stone, bool flash)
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
                if (depth >= m_depth[i])
                    continue;
                var nx = a.Nx * w0 + b.Nx * w1 + c.Nx * w2;
                var ny = a.Ny * w0 + b.Ny * w1 + c.Ny * w2;
                var nz = a.Nz * w0 + b.Nz * w1 + c.Nz * w2;
                var wx = a.Wx * w0 + b.Wx * w1 + c.Wx * w2;
                var wy = a.Wy * w0 + b.Wy * w1 + c.Wy * w2;
                var wz = a.Wz * w0 + b.Wz * w1 + c.Wz * w2;
                var u = a.U * w0 + b.U * w1 + c.U * w2;
                var v = a.V * w0 + b.V * w1 + c.V * w2;
                SampleAlbedo(primitive, u, v, tint, stone, out var albedoR, out var albedoG, out var albedoB);
                Shade(nx, ny, nz, wx, wy, wz, albedoR, albedoG, albedoB, flash, out var r, out var g, out var bcol);
                m_depth[i] = depth;
                m_readback[i] = Pack(r, g, bcol, 255);
            }
        }
    }

    private static void SampleAlbedo(PosedPrimitive primitive, float u, float v, float[] tint, bool stone,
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
        r = MathF.Pow(r, 0.85f) * tint[0];
        g = MathF.Pow(g, 0.85f) * tint[1];
        b = MathF.Pow(b, 0.85f) * tint[2];
        if (!stone)
            return;
        var gray = r * 0.30f + g * 0.50f + b * 0.20f;
        r = gray * 0.55f + 0.55f * 0.45f;
        g = gray * 0.55f + 0.53f * 0.45f;
        b = gray * 0.55f + 0.48f * 0.45f;
    }

    private void DrawContactBlob(ActorSnapshot actor, SceneSnapshot snapshot)
    {
        var height = Math.Max(0, actor.Ground - actor.Y);
        var alpha = (int)Math.Clamp(255.0 * (0.38 / (1 + height / 36.0)), 0, 255);
        if (alpha <= 0)
            return;
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Ground, snapshot.CameraX, snapshot.CameraY);
        sx = (sx + snapshot.SceneShake.X) * HdAssetKeys.Scale;
        sy = (sy + snapshot.SceneShake.Y) * HdAssetKeys.Scale;
        var rx = 10.0 * HdAssetKeys.Scale;
        var ry = 3.2 * HdAssetKeys.Scale;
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
                if (nx * nx + ny * ny > 1)
                    continue;
                var i = y * Width + x;
                if (((m_readback[i] >> 24) & 255) >= 250)
                    continue;
                m_readback[i] = Pack(5, 5, 8, alpha);
            }
        }
    }

    private void Shade(float nx, float ny, float nz, float wx, float wy, float wz,
        float albedoR, float albedoG, float albedoB, bool flash,
        out int r, out int g, out int b)
    {
        float litR, litG, litB;
        if (m_lighting != null)
        {
            m_lighting.Shade(nx, ny, nz, wx, wy, wz, albedoR, albedoG, albedoB, flash, out litR, out litG, out litB);
        }
        else
        {
            var len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 1e-6f)
            {
                nx /= len;
                ny /= len;
                nz /= len;
            }
            const float sx = -0.35f, sy = 0.82f, sz = 0.45f;
            var sl = MathF.Sqrt(sx * sx + sy * sy + sz * sz);
            var ndotl = Math.Max((nx * sx + ny * sy + nz * sz) / sl, 0f);
            var rim = MathF.Pow(1f - Math.Max(nz, 0f), 2.2f) * 0.28f;
            litR = albedoR * (0.52f + 1.18f * ndotl) + rim;
            litG = albedoG * (0.52f + 1.08f * ndotl) + rim;
            litB = albedoB * (0.56f + 0.94f * ndotl) + rim;
            if (flash)
            {
                litR = litR * 0.35f + 0.65f;
                litG = litG * 0.35f + 0.65f;
                litB = litB * 0.35f + 0.65f;
            }
        }
        r = ToByte(litR);
        g = ToByte(litG);
        b = ToByte(litB);
    }

    private static float Edge(Vertex a, Vertex b, float x, float y) => (x - a.X) * (b.Y - a.Y) - (y - a.Y) * (b.X - a.X);

    private static int ToByte(float value) => Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

    private static int Pack(int r, int g, int b, int a) => b | (g << 8) | (r << 16) | (a << 24);

    private readonly record struct Vertex(float X, float Y, float Z, float Nx, float Ny, float Nz, float Wx, float Wy, float Wz, float U, float V);
}
