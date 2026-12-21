using System;
using System.Collections.Generic;
using System.Numerics;
using SharpGLTF.Transforms;

namespace GoldenAxe;

/// <summary>
/// CPU skinned-mesh rasterizer used when the GPU OpenGL path is missing or draws an empty frame.
/// Uses the same GLB rigs, skeletal clips, oblique camera, Z-buffer, sun/rim lighting and contact blobs.
/// </summary>
internal sealed class Software3DRasterizer
{
    public const int Width = ArcadeData.Width * HdAssetKeys.Scale;
    public const int Height = ArcadeData.Height * HdAssetKeys.Scale;

    private readonly Assets3DCatalog m_catalog;
    private readonly GltfModelCache m_models;
    private readonly AnimationDriver m_driver = new();
    private readonly int[] m_readback = new int[Width * Height];
    private readonly float[] m_depth = new float[Width * Height];
    private float[] m_positions = new float[4096];
    private float[] m_normals = new float[4096];
    private LightingRig m_lighting;

    public Software3DRasterizer(Assets3DCatalog catalog, GltfModelCache models)
    {
        m_catalog = catalog;
        m_models = models;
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
        foreach (var actor in snapshot.Actors)
        {
            var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
            var binding = m_catalog.TryBind(actor.Kind, actor.Palette, hero);
            if (binding == null)
                continue;
            var model = m_models.TryLoad(binding.Model);
            if (model == null)
                continue;
            var moves = MovesFor(actor, game);
            var driven = m_driver.Drive(actor, moves);
            var clip = AnimationDriver.ClipName(driven.Clip);
            var previous = driven.WeightFromPrevious > 0 ? AnimationDriver.ClipName(m_driver.PreviousClip(actor.Id)) : null;
            DrawActor(actor, model, clip, previous, driven.WeightFromPrevious, AnimationDriver.NormalizedTime(actor),
                m_catalog.TintFor(binding, actor.Palette), snapshot);
        }
    }

    private void DrawActor(ActorSnapshot actor, GltfModel model, string clip, string previous, float previousWeight,
        float time, float[] tint, SceneSnapshot snapshot)
    {
        var instance = model.Template.CreateInstance();
        GltfModelCache.Pose(instance, model, clip, time, previous, previousWeight);
        IReadOnlyList<Matrix4x4> bones = Array.Empty<Matrix4x4>();
        for (var d = 0; d < instance.Count; d++)
        {
            if (instance[d].Transform is SkinnedTransform skin)
            {
                bones = skin.SkinMatrices;
                break;
            }
        }

        var yaw = ObliqueCamera.ArtisticYaw(actor.Facing);
        var facing = actor.Facing < 0 ? -1f : 1f;
        var cos = MathF.Cos(yaw);
        var sin = MathF.Sin(yaw);
        foreach (var primitive in model.Primitives)
        {
            var vertCount = primitive.Positions.Length;
            EnsureScratch(vertCount);
            GltfModelCache.Skin(primitive, bones, m_positions.AsSpan(0, vertCount), m_normals.AsSpan(0, primitive.Normals.Length));
            var albedoR = primitive.BaseColor.X * tint[0];
            var albedoG = primitive.BaseColor.Y * tint[1];
            var albedoB = primitive.BaseColor.Z * tint[2];
            for (var i = 0; i < primitive.Indices.Length; i += 3)
            {
                var i0 = (int)primitive.Indices[i];
                var i1 = (int)primitive.Indices[i + 1];
                var i2 = (int)primitive.Indices[i + 2];
                var v0 = Project(actor, snapshot, i0, cos, sin, facing);
                var v1 = Project(actor, snapshot, i1, cos, sin, facing);
                var v2 = Project(actor, snapshot, i2, cos, sin, facing);
                Rasterize(v0, v1, v2, albedoR, albedoG, albedoB, actor.Flash > 0);
            }
        }

        DrawContactBlob(actor, snapshot);
    }

    private Vertex Project(ActorSnapshot actor, SceneSnapshot snapshot, int index, float cos, float sin, float facing)
    {
        var px = m_positions[index * 3];
        var py = m_positions[index * 3 + 1];
        var pz = m_positions[index * 3 + 2];
        var nx = m_normals[index * 3];
        var ny = m_normals[index * 3 + 1];
        var nz = m_normals[index * 3 + 2];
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
        return new Vertex(sx * HdAssetKeys.Scale, sy * HdAssetKeys.Scale, depth, nnx, nny, nnz, wx, wy, wz);
    }

    private void Rasterize(Vertex a, Vertex b, Vertex c, float albedoR, float albedoG, float albedoB, bool flash)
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
                Shade(nx, ny, nz, wx, wy, wz, albedoR, albedoG, albedoB, flash, out var r, out var g, out var bcol);
                m_depth[i] = depth;
                m_readback[i] = Pack(r, g, bcol, 255);
            }
        }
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
            litR = albedoR * (0.38f + 1.05f * ndotl) + rim;
            litG = albedoG * (0.40f + 0.96f * ndotl) + rim;
            litB = albedoB * (0.46f + 0.82f * ndotl) + rim;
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

    private void EnsureScratch(int floats)
    {
        if (m_positions.Length < floats)
            m_positions = new float[floats];
        if (m_normals.Length < floats)
            m_normals = new float[floats];
    }

    private static float Edge(Vertex a, Vertex b, float x, float y) => (x - a.X) * (b.Y - a.Y) - (y - a.Y) * (b.X - a.X);

    private static int ToByte(float value) => Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

    private static int Pack(int r, int g, int b, int a) => b | (g << 8) | (r << 16) | (a << 24);

    private static Moves MovesFor(ActorSnapshot actor, Game game)
    {
        if (actor.Kind == ActorKind.Hero)
            return game.Character.Moves;
        foreach (var live in game.Actors)
        {
            if (live.Id == actor.Id)
                return live.Moves;
        }
        return actor.Kind == ActorKind.Heninger ? Moves.Heninger : null;
    }

    private readonly record struct Vertex(float X, float Y, float Z, float Nx, float Ny, float Nz, float Wx, float Wy, float Wz);
}
