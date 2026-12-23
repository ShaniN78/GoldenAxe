using System;
using System.Collections.Generic;
using System.Numerics;
using SharpGLTF.Runtime;

namespace GoldenAxe;

internal sealed class PosedPrimitive
{
    public GltfPrimitive Source;
    public GltfTexture Texture;
    public GltfTexture NormalTexture;
    public GltfTexture MetallicRoughnessTexture;
    public float[] Positions;
    public float[] Normals;
    public float[] Uvs;
    public Vector4 BaseColor;
    public float NormalScale = 1f;
    public float MetallicFactor = 1f;
    public float RoughnessFactor = 1f;
    public bool Stone;
    public bool Metal;
    public bool Trail;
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
            var item = Scratch(primitive, stone);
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
                    MixamoAnimator.PalmWorld(model, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4"),
                    MixamoAnimator.BladeDirection(instance, "mixamorig:RightForeArm", "mixamorig:RightHand", "mixamorig:RightHandMiddle4",
                        clip == Live3DClip.Slash || actor.Kind == ActorKind.Hero && actor.Palette == 0x13 && clip is Live3DClip.Idle or Live3DClip.Jump or Live3DClip.GetUp or Live3DClip.Run or Live3DClip.Hurt or Live3DClip.Walk or Live3DClip.Magic,
                        actor.Kind == ActorKind.Hero && actor.Palette == 0x13 && clip is Live3DClip.Idle or Live3DClip.Jump or Live3DClip.GetUp or Live3DClip.Run or Live3DClip.Hurt or Live3DClip.Walk or Live3DClip.Magic or Live3DClip.Slash),
                    model.Scale, false, stone,
                    actor.Kind == ActorKind.Hero && actor.Palette == 0x13 && MixamoAnimator.HasBakedIdoClips(model));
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
                    MixamoAnimator.PalmWorld(model, instance, "mixamorig:LeftHand", "mixamorig:LeftHandMiddle4"),
                    Vector3.UnitY, model.Scale, true, stone, false);
            }
        }
        if (grounded)
            SettleOnGround(posed);
        else
            AppendSlashTrail(posed, model, binding, actor, clip, time, previous, previousWeight, tick, instance);
        return posed;
    }

    private void AppendSlashTrail(List<PosedPrimitive> posed, GltfModel model, Actor3DBinding binding, ActorSnapshot actor,
        Live3DClip clip, float time, string previous, float previousWeight, int tick, SceneInstance instance)
    {
        if (!SlashTrail.Active(actor, clip, time) || string.IsNullOrEmpty(binding?.Weapon))
            return;
        var weapon = m_models.TryLoad(binding.Weapon);
        if (weapon == null)
            return;
        var length = SlashTrail.BladeLength(weapon, model.Scale);
        var start = Math.Max(0.34f, time - 0.16f);
        const int samples = 8;
        var inners = new Vector3[samples];
        var tips = new Vector3[samples];
        for (var i = 0; i < samples; i++)
        {
            var sampleTime = start + (time - start) * (i / (float)(samples - 1));
            MixamoAnimator.Pose(instance, model, actor, clip, sampleTime, previous, previousWeight, tick);
            var palm = MixamoAnimator.PalmWorld(model, instance, "mixamorig:RightHand", "mixamorig:RightHandMiddle4") * model.Scale;
            var dir = MixamoAnimator.BladeDirection(instance, "mixamorig:RightForeArm", "mixamorig:RightHand",
                "mixamorig:RightHandMiddle4", true);
            inners[i] = palm + dir * (length * 0.72f);
            tips[i] = palm + dir * (length * 1.08f);
        }
        MixamoAnimator.Pose(instance, model, actor, clip, time, previous, previousWeight, tick);
        var trail = SlashTrail.Build(inners, tips, actor.Kind == ActorKind.Hero && actor.Palette == 0x15);
        if (trail != null)
            posed.Add(trail);
    }

    private void Attach(List<PosedPrimitive> posed, string relative, Matrix4x4? socket, Vector3 palm, Vector3 bladeDir,
        float scale, bool shield, bool stone, bool handLocal = false)
    {
        if (socket == null)
            return;
        var weapon = m_models.TryLoad(relative);
        if (weapon == null)
            return;
        foreach (var primitive in weapon.Primitives)
        {
            var item = Scratch(primitive, stone);
            item.Metal = true;
            WeaponBinder.Transform(primitive, socket.Value, palm, bladeDir, scale, shield, item.Positions, item.Normals, handLocal);
            posed.Add(item);
        }
    }

    private void Drop(List<PosedPrimitive> posed, string relative, float scale, bool shield, bool stone, int facing)
    {
        var weapon = m_models.TryLoad(relative);
        if (weapon == null)
            return;
        foreach (var primitive in weapon.Primitives)
        {
            var item = Scratch(primitive, stone);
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

    private static PosedPrimitive Scratch(GltfPrimitive primitive, bool stone)
    {
        return new PosedPrimitive
        {
            Source = primitive,
            Texture = primitive.BaseColorTexture ?? GltfTexture.White,
            NormalTexture = primitive.NormalTexture ?? GltfTexture.FlatNormal,
            MetallicRoughnessTexture = primitive.MetallicRoughnessTexture ?? GltfTexture.DefaultMetalRough,
            Positions = new float[primitive.Positions.Length],
            Normals = new float[primitive.Normals.Length],
            Uvs = primitive.Uvs,
            BaseColor = primitive.BaseColor,
            NormalScale = primitive.NormalScale,
            MetallicFactor = primitive.MetallicFactor,
            RoughnessFactor = primitive.RoughnessFactor,
            Stone = stone
        };
    }
}
