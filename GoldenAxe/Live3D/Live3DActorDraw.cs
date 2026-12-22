using System;
using System.Collections.Generic;
using System.Numerics;
using SharpGLTF.Runtime;

namespace GoldenAxe;

internal sealed class PosedPrimitive
{
    public GltfPrimitive Source;
    public GltfTexture Texture;
    public float[] Positions;
    public float[] Normals;
    public float[] Uvs;
    public Vector4 BaseColor;
    public bool Stone;
    public bool Metal;
}

/// <summary>Poses one actor, skins the mesh, and attaches weapons into reusable scratch buffers.</summary>
internal sealed class Live3DActorDraw
{
    private readonly GltfModelCache m_models;
    private readonly Dictionary<int, SceneInstance> m_instances = new();

    public Live3DActorDraw(GltfModelCache models) => m_models = models;

    public List<PosedPrimitive> Pose(GltfModel model, Actor3DBinding binding, ActorSnapshot actor, Live3DClip clip,
        float time, string previous, float previousWeight, int tick, bool stone)
    {
        var posed = new List<PosedPrimitive>();
        var instance = Instance(actor.Id, model);
        MixamoAnimator.Pose(instance, model, actor, clip, time, previous, previousWeight, tick);
        var bones = MixamoAnimator.SkinMatrices(instance);
        foreach (var primitive in model.Primitives)
        {
            var item = Scratch(primitive, model.Texture, primitive.BaseColor, stone);
            GltfModelCache.Skin(primitive, bones, item.Positions, item.Normals, model.Scale);
            posed.Add(item);
        }

        var lying = Live3DDefeat.IsLying(actor);
        var sleeping = actor.State == FighterState.Sleeping || clip == Live3DClip.Sleep;
        var grounded = lying || sleeping;
        if (!string.IsNullOrEmpty(binding?.Weapon))
        {
            if (grounded)
                Drop(posed, binding.Weapon, model.Scale, false, stone, actor.Facing);
            else
                Attach(posed, binding.Weapon, MixamoAnimator.JointWorld(instance, "mixamorig:RightHand"),
                    Palm(instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4"), model.Scale, false, stone);
        }
        if (!string.IsNullOrEmpty(binding?.Shield))
        {
            if (grounded)
                Drop(posed, binding.Shield, model.Scale, true, stone, actor.Facing);
            else
            {
                var socket = MixamoAnimator.JointWorld(instance, "mixamorig:LeftForeArm")
                    ?? MixamoAnimator.JointWorld(instance, "mixamorig:LeftHand");
                Attach(posed, binding.Shield, socket,
                    Palm(instance, "mixamorig:LeftHand", "mixamorig:LeftHandMiddle4"), model.Scale, true, stone);
            }
        }
        if (grounded)
            SettleOnGround(posed);
        return posed;
    }

    private void Attach(List<PosedPrimitive> posed, string relative, Matrix4x4? socket, Vector3 palm, float scale, bool shield, bool stone)
    {
        if (socket == null)
            return;
        var weapon = m_models.TryLoad(relative);
        if (weapon == null)
            return;
        foreach (var primitive in weapon.Primitives)
        {
            var item = Scratch(primitive, weapon.Texture, primitive.BaseColor, stone);
            item.Metal = true;
            WeaponBinder.Transform(primitive, socket.Value, palm, scale, shield, item.Positions, item.Normals);
            posed.Add(item);
        }
    }

    private static Vector3 Palm(SceneInstance instance, string handName, string tipName)
    {
        var hand = MixamoAnimator.JointPosition(instance, handName);
        var tip = MixamoAnimator.JointPosition(instance, tipName);
        if (tip == Vector3.Zero)
            return hand;
        return Vector3.Lerp(hand, tip, 0.28f);
    }

    private void Drop(List<PosedPrimitive> posed, string relative, float scale, bool shield, bool stone, int facing)
    {
        var weapon = m_models.TryLoad(relative);
        if (weapon == null)
            return;
        foreach (var primitive in weapon.Primitives)
        {
            var item = Scratch(primitive, weapon.Texture, primitive.BaseColor, stone);
            item.Metal = true;
            WeaponBinder.DropBeside(primitive, scale, shield, facing, item.Positions, item.Normals);
            posed.Add(item);
        }
    }

    private static void SettleOnGround(List<PosedPrimitive> posed)
    {
        var minY = float.PositiveInfinity;
        foreach (var primitive in posed)
        {
            for (var i = 1; i < primitive.Positions.Length; i += 3)
                minY = Math.Min(minY, primitive.Positions[i]);
        }
        if (!float.IsFinite(minY) || Math.Abs(minY) < 0.01f)
            return;
        foreach (var primitive in posed)
        {
            for (var i = 1; i < primitive.Positions.Length; i += 3)
                primitive.Positions[i] -= minY;
        }
    }

    private SceneInstance Instance(int actorId, GltfModel model)
    {
        if (m_instances.TryGetValue(actorId, out var existing) && existing != null)
            return existing;
        var created = model.Template.CreateInstance();
        m_instances[actorId] = created;
        return created;
    }

    private static PosedPrimitive Scratch(GltfPrimitive primitive, GltfTexture texture, Vector4 color, bool stone)
    {
        return new PosedPrimitive
        {
            Source = primitive,
            Texture = texture,
            Positions = new float[primitive.Positions.Length],
            Normals = new float[primitive.Normals.Length],
            Uvs = primitive.Uvs,
            BaseColor = color,
            Stone = stone
        };
    }
}
