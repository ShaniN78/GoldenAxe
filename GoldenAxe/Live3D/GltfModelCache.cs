using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using SharpGLTF.Runtime;
using SharpGLTF.Schema2;
using SharpGLTF.Transforms;

namespace GoldenAxe;

internal sealed class GltfPrimitive
{
    public float[] Positions;
    public float[] Normals;
    public int[] Joints;
    public float[] Weights;
    public uint[] Indices;
    public Vector4 BaseColor;
}

internal sealed class GltfModel
{
    public string Path;
    public SceneTemplate Template;
    public List<GltfPrimitive> Primitives = [];
    public Dictionary<string, int> ClipIndex = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> ClipDuration = new(StringComparer.OrdinalIgnoreCase);
    public int JointCount;
}

/// <summary>Loads rigged GLB files once and keeps CPU mesh + runtime templates in memory.</summary>
internal sealed class GltfModelCache
{
    private readonly Assets3DCatalog m_catalog;
    private readonly Dictionary<string, GltfModel> m_models = new(StringComparer.OrdinalIgnoreCase);

    public GltfModelCache(Assets3DCatalog catalog) => m_catalog = catalog;

    public GltfModel TryLoad(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
            return null;
        if (m_models.TryGetValue(relative, out var cached))
            return cached;
        var bytes = m_catalog.TryReadModel(relative);
        if (bytes == null)
            return null;
        using var stream = new MemoryStream(bytes, writable: false);
        var root = ModelRoot.ReadGLB(stream);
        var model = Decode(relative, root);
        m_models[relative] = model;
        return model;
    }

    internal static GltfModel Decode(string path, ModelRoot root)
    {
        var model = new GltfModel { Path = path, Template = SceneTemplate.Create(root.DefaultScene) };
        foreach (var animation in root.LogicalAnimations)
        {
            if (string.IsNullOrEmpty(animation.Name))
                continue;
            model.ClipIndex[animation.Name] = animation.LogicalIndex;
            model.ClipDuration[animation.Name] = animation.Duration;
        }
        foreach (var mesh in root.LogicalMeshes)
        {
            foreach (var primitive in mesh.Primitives)
            {
                var positions = primitive.GetVertexAccessor("POSITION")?.AsVector3Array();
                if (positions == null)
                    continue;
                var normals = primitive.GetVertexAccessor("NORMAL")?.AsVector3Array();
                var joints = primitive.GetVertexAccessor("JOINTS_0")?.AsVector4Array();
                var weights = primitive.GetVertexAccessor("WEIGHTS_0")?.AsVector4Array();
                var decoded = new GltfPrimitive
                {
                    Positions = new float[positions.Count * 3],
                    Normals = new float[positions.Count * 3],
                    Joints = new int[positions.Count * 4],
                    Weights = new float[positions.Count * 4],
                    BaseColor = ReadColor(primitive.Material)
                };
                for (var i = 0; i < positions.Count; i++)
                {
                    decoded.Positions[i * 3] = positions[i].X;
                    decoded.Positions[i * 3 + 1] = positions[i].Y;
                    decoded.Positions[i * 3 + 2] = positions[i].Z;
                    var n = normals != null && i < normals.Count ? normals[i] : Vector3.UnitY;
                    decoded.Normals[i * 3] = n.X;
                    decoded.Normals[i * 3 + 1] = n.Y;
                    decoded.Normals[i * 3 + 2] = n.Z;
                    if (joints != null && weights != null)
                    {
                        decoded.Joints[i * 4] = (int)joints[i].X;
                        decoded.Joints[i * 4 + 1] = (int)joints[i].Y;
                        decoded.Joints[i * 4 + 2] = (int)joints[i].Z;
                        decoded.Joints[i * 4 + 3] = (int)joints[i].W;
                        decoded.Weights[i * 4] = weights[i].X;
                        decoded.Weights[i * 4 + 1] = weights[i].Y;
                        decoded.Weights[i * 4 + 2] = weights[i].Z;
                        decoded.Weights[i * 4 + 3] = weights[i].W;
                    }
                    else
                    {
                        decoded.Weights[i * 4] = 1;
                    }
                    model.JointCount = Math.Max(model.JointCount, decoded.Joints[i * 4] + 1);
                }
                var indices = new List<uint>();
                foreach (var (a, b, c) in primitive.GetTriangleIndices())
                {
                    indices.Add((uint)a);
                    indices.Add((uint)b);
                    indices.Add((uint)c);
                }
                decoded.Indices = indices.ToArray();
                model.Primitives.Add(decoded);
            }
        }
        return model;
    }

    public static void Pose(SceneInstance instance, GltfModel model, string clip, float normalized, string previous, float previousWeight)
    {
        var armature = instance.Armature;
        var track = Track(model, clip);
        var duration = model.ClipDuration.GetValueOrDefault(clip, 1f);
        var time = Math.Clamp(normalized, 0, 1) * Math.Max(0.0001f, duration);
        if (previousWeight > 0.001f && !string.IsNullOrEmpty(previous))
        {
            var prevTrack = Track(model, previous);
            var prevDuration = model.ClipDuration.GetValueOrDefault(previous, 1f);
            armature.SetAnimationFrame(
            [
                (prevTrack, normalized * prevDuration, previousWeight),
                (track, time, 1f - previousWeight)
            ]);
        }
        else
            armature.SetAnimationFrame(track, time, looped: clip is "idle" or "walk" or "run");
    }

    public static void Skin(GltfPrimitive primitive, IReadOnlyList<Matrix4x4> bones, Span<float> outPositions, Span<float> outNormals)
    {
        var count = primitive.Positions.Length / 3;
        for (var i = 0; i < count; i++)
        {
            var src = new Vector3(primitive.Positions[i * 3], primitive.Positions[i * 3 + 1], primitive.Positions[i * 3 + 2]);
            var nrm = new Vector3(primitive.Normals[i * 3], primitive.Normals[i * 3 + 1], primitive.Normals[i * 3 + 2]);
            var skinned = Vector3.Zero;
            var sn = Vector3.Zero;
            var wsum = 0f;
            for (var k = 0; k < 4; k++)
            {
                var w = primitive.Weights[i * 4 + k];
                if (w <= 0)
                    continue;
                var joint = primitive.Joints[i * 4 + k];
                var m = joint >= 0 && joint < bones.Count ? bones[joint] : Matrix4x4.Identity;
                skinned += Vector3.Transform(src, m) * w;
                sn += Vector3.TransformNormal(nrm, m) * w;
                wsum += w;
            }
            if (wsum <= 0)
            {
                skinned = src;
                sn = nrm;
            }
            outPositions[i * 3] = skinned.X;
            outPositions[i * 3 + 1] = skinned.Y;
            outPositions[i * 3 + 2] = skinned.Z;
            if (sn.LengthSquared() > 1e-8f)
                sn = Vector3.Normalize(sn);
            outNormals[i * 3] = sn.X;
            outNormals[i * 3 + 1] = sn.Y;
            outNormals[i * 3 + 2] = sn.Z;
        }
    }

    private static int Track(GltfModel model, string clip) =>
        model.ClipIndex.TryGetValue(clip ?? "idle", out var index) ? index : 0;

    private static Vector4 ReadColor(SharpGLTF.Schema2.Material material)
    {
        var channel = material?.FindChannel("BaseColor");
        if (channel == null)
            return Vector4.One;
        var parameters = channel.Value.Parameters;
        if (parameters == null || parameters.Count == 0)
            return Vector4.One;
        return parameters[0].Value is Vector4 color ? color : Vector4.One;
    }
}
