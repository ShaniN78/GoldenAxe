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
    public GltfTexture EmissiveTexture;
    public Vector3 EmissiveFactor;
    public float EmissiveStrength = 1f;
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
    public bool GpuSkin;
}

/// <summary>Poses one actor, skins the mesh, and attaches weapons into reusable scratch buffers.</summary>
internal sealed class Live3DActorDraw
{
    private readonly GltfModelCache m_models;
    private readonly Dictionary<int, SceneInstance> m_instances = new();
    private readonly Dictionary<int, ActorScratch> m_scratch = new();
    private readonly Dictionary<int, Matrix4x4[]> m_bones = new();

    public Live3DActorDraw(GltfModelCache models) => m_models = models;

    public IReadOnlyList<Matrix4x4> Bones(int actorId) =>
        m_bones.TryGetValue(actorId, out var bones) ? bones : Array.Empty<Matrix4x4>();

    public List<PosedPrimitive> Pose(GltfModel model, Actor3DBinding binding, ActorSnapshot actor, Live3DClip clip,
        float time, string previous, float previousWeight, int tick, bool stone, bool skinOnCpu = true)
    {
        var scratch = ScratchFor(actor.Id);
        scratch.Posed.Clear();
        var instance = Instance(actor.Id, model);
        MixamoAnimator.Pose(instance, model, actor, clip, time, previous, previousWeight, tick);
        var bones = MixamoAnimator.SkinMatrices(instance);
        StoreBones(actor.Id, bones);

        var lying = Live3DDefeat.IsLying(actor);
        var sleeping = actor.State == FighterState.Sleeping || clip == Live3DClip.Sleep;
        var grounded = lying || sleeping;
        var cpuSkin = skinOnCpu || grounded;

        foreach (var primitive in model.Primitives)
        {
            var item = BodyScratch(scratch, primitive, stone, cpuSkin);
            if (cpuSkin)
                GltfModelCache.Skin(primitive, bones, item.Positions, item.Normals, model.Scale);
            scratch.Posed.Add(item);
        }

        if (!string.IsNullOrEmpty(binding?.Weapon))
        {
            if (grounded)
                Drop(scratch, binding.Weapon, model.Scale, false, stone, actor.Facing);
            else
                Attach(scratch, binding.Weapon, MixamoAnimator.JointWorld(instance, "mixamorig:RightHand"),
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
                Drop(scratch, binding.Shield, model.Scale, true, stone, actor.Facing);
            else
            {
                var socket = MixamoAnimator.JointWorld(instance, "mixamorig:LeftForeArm")
                    ?? MixamoAnimator.JointWorld(instance, "mixamorig:LeftHand");
                Attach(scratch, binding.Shield, socket,
                    MixamoAnimator.PalmWorld(model, instance, "mixamorig:LeftHand", "mixamorig:LeftHandMiddle4"),
                    Vector3.UnitY, model.Scale, true, stone, false);
            }
        }
        if (grounded)
            SettleOnGround(scratch.Posed);
        else
            AppendSlashTrail(scratch, model, binding, actor, clip, time, previous, previousWeight, tick, instance);
        return scratch.Posed;
    }

    private void AppendSlashTrail(ActorScratch scratch, GltfModel model, Actor3DBinding binding, ActorSnapshot actor,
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
        StoreBones(actor.Id, MixamoAnimator.SkinMatrices(instance));
        var trail = SlashTrail.Build(inners, tips, actor.Kind == ActorKind.Hero && actor.Palette == 0x15);
        if (trail != null)
            scratch.Posed.Add(trail);
    }

    private void Attach(ActorScratch scratch, string relative, Matrix4x4? socket, Vector3 palm, Vector3 bladeDir,
        float scale, bool shield, bool stone, bool handLocal = false)
    {
        if (socket == null)
            return;
        var weapon = m_models.TryLoad(relative);
        if (weapon == null)
            return;
        foreach (var primitive in weapon.Primitives)
        {
            var item = ExtraScratch(scratch, primitive, stone);
            item.Metal = true;
            WeaponBinder.Transform(primitive, socket.Value, palm, bladeDir, scale, shield, item.Positions, item.Normals, handLocal);
            scratch.Posed.Add(item);
        }
    }

    private void Drop(ActorScratch scratch, string relative, float scale, bool shield, bool stone, int facing)
    {
        var weapon = m_models.TryLoad(relative);
        if (weapon == null)
            return;
        foreach (var primitive in weapon.Primitives)
        {
            var item = ExtraScratch(scratch, primitive, stone);
            item.Metal = true;
            WeaponBinder.DropBeside(primitive, scale, shield, facing, item.Positions, item.Normals);
            scratch.Posed.Add(item);
        }
    }

    private static void SettleOnGround(List<PosedPrimitive> posed)
    {
        var minY = float.PositiveInfinity;
        foreach (var primitive in posed)
        {
            if (primitive.Positions == null)
                continue;
            for (var i = 1; i < primitive.Positions.Length; i += 3)
                minY = Math.Min(minY, primitive.Positions[i]);
        }
        if (!float.IsFinite(minY) || Math.Abs(minY) < 0.01f)
            return;
        foreach (var primitive in posed)
        {
            if (primitive.Positions == null)
                continue;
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

    private ActorScratch ScratchFor(int actorId)
    {
        if (m_scratch.TryGetValue(actorId, out var existing))
            return existing;
        var created = new ActorScratch();
        m_scratch[actorId] = created;
        return created;
    }

    private void StoreBones(int actorId, IReadOnlyList<Matrix4x4> bones)
    {
        if (!m_bones.TryGetValue(actorId, out var stored) || stored.Length != bones.Count)
        {
            stored = new Matrix4x4[bones.Count];
            m_bones[actorId] = stored;
        }
        for (var i = 0; i < bones.Count; i++)
            stored[i] = bones[i];
    }

    private static PosedPrimitive BodyScratch(ActorScratch scratch, GltfPrimitive primitive, bool stone, bool cpuSkin)
    {
        if (!scratch.Body.TryGetValue(primitive, out var item))
        {
            item = new PosedPrimitive { Source = primitive };
            scratch.Body[primitive] = item;
        }
        FillCommon(item, primitive, stone);
        item.Metal = false;
        item.Trail = false;
        item.GpuSkin = !cpuSkin;
        // Always keep a private scratch copy. Aliasing the cached bind-pose arrays
        // lets a later grounded CPU skin overwrite the shared mesh, which drops
        // weapons, collapses standing twins, and hides 3D corpses.
        EnsureBuffers(item, primitive);
        return item;
    }

    private static PosedPrimitive ExtraScratch(ActorScratch scratch, GltfPrimitive primitive, bool stone)
    {
        if (!scratch.Extra.TryGetValue(primitive, out var item))
        {
            item = new PosedPrimitive { Source = primitive };
            scratch.Extra[primitive] = item;
        }
        FillCommon(item, primitive, stone);
        item.GpuSkin = false;
        item.Trail = false;
        EnsureBuffers(item, primitive);
        return item;
    }

    private static void FillCommon(PosedPrimitive item, GltfPrimitive primitive, bool stone)
    {
        item.Source = primitive;
        item.Texture = primitive.BaseColorTexture ?? GltfTexture.White;
        item.NormalTexture = primitive.NormalTexture ?? GltfTexture.FlatNormal;
        item.MetallicRoughnessTexture = primitive.MetallicRoughnessTexture ?? GltfTexture.DefaultMetalRough;
        item.EmissiveTexture = primitive.EmissiveTexture;
        item.EmissiveFactor = primitive.EmissiveFactor;
        item.EmissiveStrength = primitive.EmissiveStrength;
        item.Uvs = primitive.Uvs;
        item.BaseColor = primitive.BaseColor;
        item.NormalScale = primitive.NormalScale;
        item.MetallicFactor = primitive.MetallicFactor;
        item.RoughnessFactor = primitive.RoughnessFactor;
        item.Stone = stone;
    }

    private static void EnsureBuffers(PosedPrimitive item, GltfPrimitive primitive)
    {
        if (item.Positions == null || item.Positions.Length != primitive.Positions.Length)
            item.Positions = new float[primitive.Positions.Length];
        if (item.Normals == null || item.Normals.Length != primitive.Normals.Length)
            item.Normals = new float[primitive.Normals.Length];
    }

    private sealed class ActorScratch
    {
        public readonly List<PosedPrimitive> Posed = [];
        public readonly Dictionary<GltfPrimitive, PosedPrimitive> Body = new();
        public readonly Dictionary<GltfPrimitive, PosedPrimitive> Extra = new();
    }
}
