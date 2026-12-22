using System;
using System.Collections.Generic;
using System.Numerics;
using SharpGLTF.Runtime;
using SharpGLTF.Transforms;

namespace GoldenAxe;

/// <summary>Poses Mixamo / Meshy rigs from embedded walk/run clips plus procedural combat offsets.</summary>
internal static class MixamoAnimator
{
    public static void Pose(SceneInstance instance, GltfModel model, ActorSnapshot actor, Live3DClip clip,
        float normalized, string previousClip, float previousWeight, int tick)
    {
        var armature = instance.Armature;
        tick = Live3DDefeat.PoseTick(actor, tick);
        normalized = Live3DDefeat.PoseTime(actor, normalized);
        previousWeight = Live3DDefeat.IsLying(actor) ? 0f : previousWeight;
        if (model.Dragon)
        {
            armature.SetPoseTransforms();
            ApplyDragon(armature, clip, normalized, tick);
            return;
        }

        var walk = Resolve(model, "Walking", "walk");
        var run = Resolve(model, "Running", "run");
        if (!actor.Mounted && clip is Live3DClip.Walk or Live3DClip.Run)
        {
            var name = clip == Live3DClip.Run ? run : walk;
            var duration = model.ClipDuration.GetValueOrDefault(name, 1f);
            var time = Wrap(normalized, duration, tick, clip == Live3DClip.Run ? 0.63f : 1.03f);
            if (previousWeight > 0.001f && !string.IsNullOrEmpty(previousClip))
            {
                var prev = previousClip is "run" or "Running" ? run : walk;
                var prevDuration = model.ClipDuration.GetValueOrDefault(prev, 1f);
                armature.SetAnimationFrame(
                [
                    (Track(model, prev), Wrap(normalized, prevDuration, tick, 1f), previousWeight),
                    (Track(model, name), time, 1f - previousWeight)
                ]);
            }
            else
                armature.SetAnimationFrame(Track(model, name), time, looped: true);
        }
        else
        {
            armature.SetPoseTransforms();
            ApplyBiped(armature, actor, clip, normalized, tick);
        }
    }

    public static IReadOnlyList<Matrix4x4> SkinMatrices(SceneInstance instance)
    {
        for (var d = 0; d < instance.Count; d++)
        {
            if (instance[d].Transform is SkinnedTransform skin)
                return skin.SkinMatrices;
        }
        return Array.Empty<Matrix4x4>();
    }

    public static Matrix4x4? JointWorld(SceneInstance instance, string name)
    {
        foreach (var node in instance.Armature.LogicalNodes)
        {
            if (string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase))
                return node.ModelMatrix;
        }
        return null;
    }

    private static void ApplyBiped(ArmatureInstance armature, ActorSnapshot actor, Live3DClip clip, float t, int tick)
    {
        var lying = Live3DDefeat.IsLying(actor) || clip == Live3DClip.Knockdown && actor.State is FighterState.Down or FighterState.Dying or FighterState.Petrified;
        var breath = lying ? 0f : MathF.Sin(tick * 0.11f) * 0.035f;
        AddRotation(armature, "mixamorig:Spine", breath, 0, 0);
        AddRotation(armature, "mixamorig:Spine1", breath * 0.6f, 0, 0);
        if (actor.Mounted)
            ApplyRide(armature, tick);
        else
        {
            AddRotation(armature, "mixamorig:RightArm", 0.22f, 0.08f, -0.28f);
            AddRotation(armature, "mixamorig:LeftArm", 0.12f, 0, 0.18f);
            AddRotation(armature, "mixamorig:RightForeArm", 0.42f, 0.06f, 0);
            AddRotation(armature, "mixamorig:LeftForeArm", 0.18f, 0, 0);
            AddRotation(armature, "mixamorig:RightHand", 0.12f, 0.18f, -0.08f);
        }

        switch (clip)
        {
            case Live3DClip.Slash:
                SlashPose(ContactAlignedTime(actor, t), out var wind, out var slash, out var follow);
                AddRotation(armature, "mixamorig:Spine", 0.06f * slash, -0.28f * wind + 0.22f * slash + 0.10f * follow, 0);
                AddRotation(armature, "mixamorig:Spine1", 0, -0.12f * wind + 0.10f * slash, 0);
                AddRotation(armature, "mixamorig:Spine2", 0.04f * slash, -0.08f * wind + 0.08f * slash + 0.04f * follow, 0);
                AddRotation(armature, "mixamorig:RightShoulder", -0.15f * wind, -0.20f * wind + 0.18f * slash, -0.12f * slash);
                AddRotation(armature, "mixamorig:RightArm",
                    -0.45f * wind + 0.05f * slash + 0.15f * follow,
                    -0.35f * wind - 0.85f * slash + 0.10f * follow,
                    -0.20f * wind - 0.55f * slash);
                AddRotation(armature, "mixamorig:RightForeArm",
                    -0.20f * wind + 0.15f * slash,
                    -0.35f * slash,
                    0);
                AddRotation(armature, "mixamorig:RightHand", -0.20f * slash, -0.40f * slash, 0.10f * slash);
                AddRotation(armature, "mixamorig:LeftArm", -0.35f, -0.20f, -0.15f);
                AddRotation(armature, "mixamorig:LeftForeArm", 1.35f, 0, 0);
                AddRotation(armature, "mixamorig:LeftHand", 0.10f, 0.12f, 0);
                break;
            case Live3DClip.Jump:
                AddRotation(armature, "mixamorig:LeftUpLeg", -0.55f, 0, 0);
                AddRotation(armature, "mixamorig:RightUpLeg", -0.35f, 0, 0);
                AddRotation(armature, "mixamorig:LeftLeg", 0.7f, 0, 0);
                AddRotation(armature, "mixamorig:RightLeg", 0.45f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", -0.4f, 0, 0.4f);
                AddRotation(armature, "mixamorig:RightArm", -0.5f, 0, -0.3f);
                break;
            case Live3DClip.Hurt:
                AddRotation(armature, "mixamorig:Spine", -0.25f, 0.2f, 0);
                AddRotation(armature, "mixamorig:Head", -0.2f, 0, 0);
                AddRotation(armature, "mixamorig:RightArm", 0.4f, 0, -0.5f);
                break;
            case Live3DClip.Knockdown:
                // Pitch onto the back, then yaw so the body lies left/right across the screen.
                // Pitch alone aims the head at the camera; roll alone leaves the corpse on its side.
                AddRotation(armature, "mixamorig:Hips", -1.57f, 1.57f, 0);
                AddRotation(armature, "mixamorig:Spine", 0.02f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.2f, 0, 0.15f);
                AddRotation(armature, "mixamorig:RightArm", 0.2f, 0, -0.15f);
                break;
            case Live3DClip.Magic:
                AddRotation(armature, "mixamorig:LeftArm", -1.3f, 0, 0.4f);
                AddRotation(armature, "mixamorig:RightArm", -1.3f, 0, -0.4f);
                AddRotation(armature, "mixamorig:LeftForeArm", -0.4f, 0, 0);
                AddRotation(armature, "mixamorig:RightForeArm", -0.4f, 0, 0);
                AddRotation(armature, "mixamorig:Head", -0.15f, 0, 0);
                break;
        }
    }

    private static void ApplyRide(ArmatureInstance armature, int tick)
    {
        var bob = MathF.Sin(tick * 0.18f) * 0.03f;
        AddRotation(armature, "mixamorig:Hips", 0.06f + bob, 0, 0);
        AddRotation(armature, "mixamorig:Spine", -0.18f, 0, 0);
        AddRotation(armature, "mixamorig:Spine1", -0.06f, 0, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", -1.22f, 0, 0.32f);
        AddRotation(armature, "mixamorig:RightUpLeg", -1.22f, 0, -0.32f);
        AddRotation(armature, "mixamorig:LeftLeg", 1.38f, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 1.38f, 0, 0);
        AddRotation(armature, "mixamorig:LeftFoot", -0.12f, 0, 0);
        AddRotation(armature, "mixamorig:RightFoot", -0.12f, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", 0.22f, 0, 0.28f);
        AddRotation(armature, "mixamorig:RightArm", 0.28f, 0, -0.32f);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.42f, 0, 0);
        AddRotation(armature, "mixamorig:RightForeArm", 0.48f, 0, 0);
        AddRotation(armature, "mixamorig:Head", 0.04f, 0, 0);
    }

    private static float ContactAlignedTime(ActorSnapshot actor, float normalized)
    {
        if (actor.AttackContactStep < 0 || actor.StepDurations == null || actor.StepDurations.Length == 0)
            return Math.Clamp(normalized, 0, 1);
        var contactTicks = 0;
        var last = Math.Min(actor.AttackContactStep, actor.StepDurations.Length);
        for (var i = 0; i < last; i++)
            contactTicks += actor.StepDurations[i];
        var duration = Math.Max(1, actor.ScriptTicks);
        var contactT = Math.Clamp(contactTicks / (float)duration, 0.18f, 0.92f);
        var t = Math.Clamp(AnimationDriver.ClipTicks(actor) / (float)duration, 0, 1);
        if (t <= contactT)
            return 0.5f * (t / contactT);
        return 0.5f + 0.5f * ((t - contactT) / Math.Max(0.001f, 1f - contactT));
    }

    private static void SlashPose(float t, out float wind, out float slash, out float follow)
    {
        if (t < 0.22f)
        {
            wind = t / 0.22f;
            slash = 0;
            follow = 0;
            return;
        }
        if (t < 0.50f)
        {
            var u = (t - 0.22f) / 0.28f;
            wind = 1f - u;
            slash = u;
            follow = 0;
            return;
        }
        var v = (t - 0.50f) / 0.50f;
        wind = 0;
        slash = 1f - v;
        follow = v;
    }

    private static void ApplyDragon(ArmatureInstance armature, Live3DClip clip, float t, int tick)
    {
        var gait = clip is Live3DClip.Walk or Live3DClip.Run ? 1f : clip == Live3DClip.Knockdown ? 0f : 0.35f;
        var speed = clip == Live3DClip.Run ? 0.28f : 0.18f;
        var phase = tick * speed;
        Swing(armature, "joint_06", MathF.Sin(phase) * 0.35f * gait);
        Swing(armature, "joint_07", MathF.Sin(phase + 0.6f) * 0.28f * gait);
        Swing(armature, "joint_11", MathF.Sin(phase + MathF.PI) * 0.35f * gait);
        Swing(armature, "joint_12", MathF.Sin(phase + MathF.PI + 0.6f) * 0.28f * gait);
        Swing(armature, "joint_30", MathF.Sin(phase + MathF.PI) * 0.32f * gait);
        Swing(armature, "joint_31", MathF.Sin(phase + MathF.PI + 0.5f) * 0.26f * gait);
        Swing(armature, "joint_35", MathF.Sin(phase) * 0.32f * gait);
        Swing(armature, "joint_36", MathF.Sin(phase + 0.5f) * 0.26f * gait);
        for (var i = 16; i <= 24; i++)
            Swing(armature, "joint_" + i.ToString("00"), MathF.Sin(phase * 0.7f + i * 0.35f) * 0.12f);
        Swing(armature, "joint_25", MathF.Sin(phase * 0.5f) * 0.08f);
        Swing(armature, "joint_26", MathF.Sin(phase * 0.5f + 0.4f) * 0.1f);
        Swing(armature, "joint_27", 0.06f + MathF.Sin(tick * 0.09f) * 0.05f);
        if (clip == Live3DClip.Slash)
            Swing(armature, "joint_28", -0.35f - MathF.Sin(t * MathF.PI) * 0.4f);
        if (clip == Live3DClip.Hurt)
            Swing(armature, "joint_03", -0.2f);
        if (clip == Live3DClip.Knockdown)
        {
            Swing(armature, "joint_01", 0.8f);
            Swing(armature, "joint_02", 0.4f);
        }
    }

    private static void Swing(ArmatureInstance armature, string name, float radians) =>
        AddRotation(armature, name, radians, 0, 0);

    private static void AddRotation(ArmatureInstance armature, string name, float x, float y, float z)
    {
        NodeInstance node = null;
        foreach (var candidate in armature.LogicalNodes)
        {
            if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                node = candidate;
                break;
            }
        }
        if (node == null)
            return;
        var extra = Matrix4x4.CreateFromYawPitchRoll(y, x, z);
        node.LocalMatrix = extra * node.LocalMatrix;
    }

    private static string Resolve(GltfModel model, string preferred, string fallback) =>
        model.ClipIndex.ContainsKey(preferred) ? preferred : fallback;

    private static int Track(GltfModel model, string clip) =>
        model.ClipIndex.TryGetValue(clip ?? "", out var index) ? index : 0;

    private static float Wrap(float normalized, float duration, int tick, float cycle)
    {
        var loop = cycle <= 0 ? 1f : cycle;
        var time = (tick / 60f) % loop;
        if (duration > 0)
            time %= duration;
        return time;
    }
}
