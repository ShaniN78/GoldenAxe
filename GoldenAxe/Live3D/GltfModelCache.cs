using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    public float[] Uvs;
    public int[] Joints;
    public float[] Weights;
    public uint[] Indices;
    public Vector4 BaseColor;
    public GltfTexture BaseColorTexture;
    public GltfTexture NormalTexture;
    public GltfTexture MetallicRoughnessTexture;
    public GltfTexture EmissiveTexture;
    public Vector3 EmissiveFactor;
    public float EmissiveStrength = 1f;
    public float NormalScale = 1f;
    public float MetallicFactor = 1f;
    public float RoughnessFactor = 1f;
    public bool AlphaBlend;
    public bool AlphaMask;
    public float AlphaCutoff = 0.5f;
    public Vector3? GripPoint;
    public float? MinX;
}

internal sealed class GltfModel
{
    public string Path;
    public SceneTemplate Template;
    public List<GltfPrimitive> Primitives = [];
    public Dictionary<string, int> ClipIndex = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> ClipDuration = new(StringComparer.OrdinalIgnoreCase);
    public int JointCount;
    public GltfTexture Texture;
    public float Height = 1f;
    public float Scale = 24f;
    public bool Mixamo;
    public bool Dragon;
    public bool Skinned;
    public bool FacesPlusZ => Mixamo || Dragon || Skinned;
    /// <summary>Vertices whose skin weight on each joint is at least 0.45, packed as (primitiveIndex, vertexIndex).</summary>
    public int[][] JointPalmVerts = [];
    public (int Bone, Vector4 WeightedPosition)[][] JointCentroids = [];
    public (GltfPrimitive Primitive, int Index)[] SoleVertices = [];
}

/// <summary>Loads rigged GLB files once and keeps CPU mesh + runtime templates in memory.</summary>
internal sealed class GltfModelCache
{
    private readonly Assets3DCatalog m_catalog;
    private readonly Dictionary<string, GltfModel> m_models = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> m_missing = new(StringComparer.OrdinalIgnoreCase);
    private readonly GltfTextureCache m_images = new();

    public GltfModelCache(Assets3DCatalog catalog) => m_catalog = catalog;

    internal IEnumerable<GltfModel> Loaded => m_models.Values;
    internal bool IsLoaded(string path) => !string.IsNullOrEmpty(path) && m_models.ContainsKey(path);

    public GltfModel TryLoad(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
            return null;
        if (m_models.TryGetValue(relative, out var cached))
            return cached;
        if (m_missing.Contains(relative))
            return null;
        foreach (var path in m_catalog.CandidatePaths(relative))
        {
            try
            {
                using var stream = File.OpenRead(path);
                var root = ModelRoot.ReadGLB(stream);
                var color = root.LogicalMaterials.Count == 1 ? m_images.TryBaseColor(m_catalog, relative) : null;
                var model = Decode(relative, root, m_images, color);
                if (model.Primitives.Count == 0)
                    continue;
                var height = m_catalog.HeightFor(relative);
                if (height > 0 && model.Height > 0.01f)
                    model.Scale = height / model.Height;
                ArcadeFloorMaps.ApplyGroundOverride(model);
                m_models[relative] = model;
                return model;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                // A malformed local GLB must not prevent loading the bundled copy.
                Debug.WriteLine($"Skipping invalid model {path}: {ex.Message}");
            }
        }
        m_missing.Add(relative);
        return null;
    }

    internal static GltfModel Decode(string path, ModelRoot root) =>
        Decode(path, root, new GltfTextureCache(), null);

    private static GltfModel Decode(string path, ModelRoot root, GltfTextureCache images, GltfTexture color)
    {
        var model = new GltfModel { Path = path, Template = SceneTemplate.Create(root.DefaultScene) };
        foreach (var animation in root.LogicalAnimations)
        {
            if (string.IsNullOrEmpty(animation.Name))
                continue;
            model.ClipIndex[animation.Name] = animation.LogicalIndex;
            model.ClipDuration[animation.Name] = animation.Duration;
        }

        foreach (var node in root.LogicalNodes)
        {
            if (node.Name != null && node.Name.StartsWith("mixamorig:", StringComparison.OrdinalIgnoreCase))
                model.Mixamo = true;
            if (node.Name != null && node.Name.StartsWith("joint_", StringComparison.OrdinalIgnoreCase))
                model.Dragon = true;
        }
        foreach (var skin in root.LogicalSkins)
            model.JointCount = Math.Max(model.JointCount, skin.JointsCount);

        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        foreach (var mesh in root.LogicalMeshes)
        {
            foreach (var primitive in mesh.Primitives)
            {
                var positions = primitive.GetVertexAccessor("POSITION")?.AsVector3Array();
                if (positions == null)
                    continue;
                var normals = primitive.GetVertexAccessor("NORMAL")?.AsVector3Array();
                var uvs = primitive.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
                var joints = primitive.GetVertexAccessor("JOINTS_0")?.AsVector4Array();
                var weights = primitive.GetVertexAccessor("WEIGHTS_0")?.AsVector4Array();
                var decoded = new GltfPrimitive
                {
                    Positions = new float[positions.Count * 3],
                    Normals = new float[positions.Count * 3],
                    Uvs = new float[positions.Count * 2],
                    Joints = new int[positions.Count * 4],
                    Weights = new float[positions.Count * 4],
                    BaseColor = ReadColor(primitive.Material),
                    BaseColorTexture = color ?? ReadTexture(images, primitive.Material, "BaseColor") ?? GltfTexture.White,
                    NormalTexture = ReadTexture(images, primitive.Material, "Normal") ?? GltfTexture.FlatNormal,
                    MetallicRoughnessTexture = ReadTexture(images, primitive.Material, "MetallicRoughness") ?? GltfTexture.DefaultMetalRough,
                    EmissiveTexture = ReadTexture(images, primitive.Material, "Emissive"),
                    EmissiveFactor = ReadEmissiveFactor(primitive.Material),
                    EmissiveStrength = ReadFactor(primitive.Material, "Emissive", "EmissiveStrength", 1f),
                    NormalScale = ReadFactor(primitive.Material, "Normal", "NormalScale", 1f),
                    MetallicFactor = ReadFactor(primitive.Material, "MetallicRoughness", "MetallicFactor", 1f),
                    RoughnessFactor = ReadFactor(primitive.Material, "MetallicRoughness", "RoughnessFactor", 1f),
                    AlphaBlend = primitive.Material?.Alpha == AlphaMode.BLEND,
                    AlphaMask = primitive.Material?.Alpha == AlphaMode.MASK,
                    AlphaCutoff = primitive.Material?.AlphaCutoff ?? 0.5f
                };
                if (model.Texture == null && decoded.BaseColorTexture != GltfTexture.White)
                    model.Texture = decoded.BaseColorTexture;
                for (var i = 0; i < positions.Count; i++)
                {
                    decoded.Positions[i * 3] = positions[i].X;
                    decoded.Positions[i * 3 + 1] = positions[i].Y;
                    decoded.Positions[i * 3 + 2] = positions[i].Z;
                    minY = Math.Min(minY, positions[i].Y);
                    maxY = Math.Max(maxY, positions[i].Y);
                    var n = normals != null && i < normals.Count ? normals[i] : Vector3.UnitY;
                    decoded.Normals[i * 3] = n.X;
                    decoded.Normals[i * 3 + 1] = n.Y;
                    decoded.Normals[i * 3 + 2] = n.Z;
                    if (uvs != null && i < uvs.Count)
                    {
                        decoded.Uvs[i * 2] = uvs[i].X;
                        decoded.Uvs[i * 2 + 1] = uvs[i].Y;
                    }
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
                        model.Skinned = true;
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
        if (maxY > minY)
            model.Height = maxY - Math.Min(0, minY);
        if (model.Skinned)
            BuildPalmCache(model);
        if (model.Skinned && model.Mixamo)
        {
            var soles = new List<(GltfPrimitive, int)>();
            foreach (var primitive in model.Primitives)
                for (var i = 1; i < primitive.Positions.Length; i += 3)
                    if (primitive.Positions[i] <= minY + model.Height * 0.02f)
                        soles.Add((primitive, i / 3));
            model.SoleVertices = soles.ToArray();
        }
        return model;
    }

    internal static void BuildPalmCache(GltfModel model)
    {
        var buckets = new List<int>[Math.Max(1, model.JointCount)];
        for (var j = 0; j < buckets.Length; j++)
            buckets[j] = [];
        for (var p = 0; p < model.Primitives.Count; p++)
        {
            var prim = model.Primitives[p];
            if (prim.Joints == null || prim.Weights == null)
                continue;
            var count = prim.Positions.Length / 3;
            for (var i = 0; i < count; i++)
            {
                // Only four joints can influence this vertex. Combine repeated indices once.
                var first = i * 4;
                for (var k = first; k < first + 4; k++)
                {
                    var joint = prim.Joints[k];
                    if ((uint)joint >= (uint)buckets.Length || prim.Joints.AsSpan(first, k - first).Contains(joint))
                        continue;
                    var influence = prim.Weights[k];
                    for (var j = k + 1; j < first + 4; j++)
                        if (prim.Joints[j] == joint)
                            influence += prim.Weights[j];
                    if (influence < 0.45f)
                        continue;
                    buckets[joint].Add(p);
                    buckets[joint].Add(i);
                }
            }
        }
        model.JointPalmVerts = new int[buckets.Length][];
        model.JointCentroids = new (int, Vector4)[buckets.Length][];
        for (var j = 0; j < buckets.Length; j++)
        {
            model.JointPalmVerts[j] = buckets[j].ToArray();
            model.JointCentroids[j] = CentroidWeights(model, buckets[j]);
        }
    }

    // Skinning is linear. Sum each joint's weighted contribution once so a palm
    // query transforms a handful of vectors instead of revisiting all vertices.
    private static (int, Vector4)[] CentroidWeights(GltfModel model, List<int> bucket)
    {
        if (bucket.Count == 0)
            return [];
        var totals = new Dictionary<int, Vector4>();
        for (var i = 0; i < bucket.Count; i += 2)
        {
            var primitive = model.Primitives[bucket[i]];
            var vertex = bucket[i + 1];
            var pos = vertex * 3;
            var source = new Vector4(primitive.Positions[pos], primitive.Positions[pos + 1], primitive.Positions[pos + 2], 1);
            var first = vertex * 4;
            var sum = 0f;
            for (var k = first; k < first + 4; k++)
                sum += Math.Max(0, primitive.Weights[k]);
            for (var k = first; k < first + 4; k++)
            {
                var weight = primitive.Weights[k];
                if (weight <= 0)
                    continue;
                var bone = primitive.Joints[k];
                totals[bone] = totals.GetValueOrDefault(bone) + source * (weight / sum);
            }
        }
        var result = new (int, Vector4)[totals.Count];
        var index = 0;
        foreach (var pair in totals)
            result[index++] = (pair.Key, pair.Value / (bucket.Count / 2));
        return result;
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
            armature.SetAnimationFrame(track, time, looped: clip is "idle" or "walk" or "run" or "Walking" or "Running" or "Idle" or "Walk" or "Run" or "Jump" or "Dash" or "Magic" or "Sleep" or "Cry");
    }

    public static void Skin(GltfPrimitive primitive, IReadOnlyList<Matrix4x4> bones, Span<float> outPositions, Span<float> outNormals, float scale = 1f)
    {
        var count = primitive.Positions.Length / 3;
        for (var i = 0; i < count; i++)
        {
            var src = new Vector3(primitive.Positions[i * 3], primitive.Positions[i * 3 + 1], primitive.Positions[i * 3 + 2]);
            var nrm = new Vector3(primitive.Normals[i * 3], primitive.Normals[i * 3 + 1], primitive.Normals[i * 3 + 2]);
            var skinned = Vector3.Zero;
            var sn = Vector3.Zero;
            var wsum = 0f;
            if (bones != null && bones.Count > 0)
            {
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
            }
            if (wsum <= 0)
            {
                skinned = src;
                sn = nrm;
            }
            outPositions[i * 3] = skinned.X * scale;
            outPositions[i * 3 + 1] = skinned.Y * scale;
            outPositions[i * 3 + 2] = skinned.Z * scale;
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

    internal static Vector3 ReadEmissiveFactor(SharpGLTF.Schema2.Material material)
    {
        var channel = material?.FindChannel("Emissive");
        if (channel == null)
            return Vector3.Zero;
        var parameters = channel.Value.Parameters;
        if (parameters == null || parameters.Count == 0)
            return Vector3.Zero;
        if (parameters[0].Value is Vector3 rgb)
            return rgb;
        if (parameters[0].Value is Vector4 rgba)
            return new Vector3(rgba.X, rgba.Y, rgba.Z);
        return Vector3.Zero;
    }

    private static GltfTexture ReadTexture(GltfTextureCache images, SharpGLTF.Schema2.Material material, string channelName)
    {
        var channel = material?.FindChannel(channelName);
        var image = channel?.Texture?.PrimaryImage;
        if (image == null)
            return null;
        return images.Decode(image.Content.Content.Span);
    }

    private static float ReadFactor(SharpGLTF.Schema2.Material material, string channelName, string parameter, float fallback)
    {
        var channel = material?.FindChannel(channelName);
        if (channel == null)
            return fallback;
        try
        {
            return channel.Value.GetFactor(parameter);
        }
        catch
        {
            return fallback;
        }
    }
}
