using System;
using System.Collections.Generic;
using System.Numerics;
using SharpGLTF.Runtime;
using SharpGLTF.Transforms;

namespace GoldenAxe;

/// <summary>Poses Mixamo / Meshy / mount rigs from Blender-baked glTF clips, with a procedural fallback only when a clip is missing.</summary>
internal static partial class MixamoAnimator
{
    public static void Pose(SceneInstance instance, GltfModel model, ActorSnapshot actor, Live3DClip clip,
        float normalized, string previousClip, float previousWeight, int tick)
    {
        var armature = instance.Armature;
        tick = Live3DDefeat.PoseTick(actor, tick);
        normalized = Live3DDefeat.PoseTime(actor, normalized);
        previousWeight = Live3DDefeat.IsLying(actor) ? 0f : previousWeight;

        if (actor.Mounted)
        {
            armature.SetPoseTransforms();
            ApplyBiped(armature, actor, clip, normalized, tick);
            RefreshArmature(armature);
            return;
        }

        if (HasBakedClips(model) && TryPlayBaked(armature, model, actor, clip, normalized, previousClip, previousWeight, tick))
        {
            if (clip is Live3DClip.Idle or Live3DClip.Walk && Math.Abs(actor.Y - actor.Ground) < 0.01)
                SettleBoots(instance, model);
            return;
        }

        if (model.Dragon)
        {
            armature.SetPoseTransforms();
            ApplyDragon(armature, clip, normalized, tick);
            return;
        }

        var walk = Resolve(model, "Walk", "Walking", "walk");
        var run = Resolve(model, "Run", "Running", "run");
        if (clip is Live3DClip.Walk or Live3DClip.Run)
        {
            var name = clip == Live3DClip.Run ? run : walk;
            var duration = model.ClipDuration.GetValueOrDefault(name, 1f);
            var time = Wrap(normalized, duration, tick, clip == Live3DClip.Run ? 0.63f : 1.03f);
            if (previousWeight > 0.001f && !string.IsNullOrEmpty(previousClip))
            {
                var prev = previousClip is "run" or "Running" or "Run" ? run : walk;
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
            RefreshArmature(armature);
        }
    }

    // Anchor only the supporting boot. Preserve the lifted foot, the authored
    // stride and all airborne poses. A small cap keeps unusual rigs safe.
    private static void SettleBoots(SceneInstance instance, GltfModel model)
    {
        if (model.SoleVertices.Length == 0)
            return;
        var bones = SkinMatrices(instance);
        var low = float.PositiveInfinity;
        foreach (var (p, index) in model.SoleVertices)
        {
            var pos = index * 3;
            var height = 0f;
            for (var i = index * 4; i < index * 4 + 4; i++)
            {
                var weight = p.Weights[i];
                if (weight <= 0 || (uint)p.Joints[i] >= (uint)bones.Count)
                    continue;
                var bone = bones[p.Joints[i]];
                height += weight * (p.Positions[pos] * bone.M12 + p.Positions[pos + 1] * bone.M22
                    + p.Positions[pos + 2] * bone.M32 + bone.M42);
            }
            low = Math.Min(low, height);
        }
        if (!float.IsFinite(low) || Math.Abs(low) < 0.0001f)
            return;
        var hips = FindNode(instance.Armature, "mixamorig:Hips");
        if (hips == null)
            return;
        var limit = model.Height * 0.02f;
        var delta = Vector3.UnitY * Math.Clamp(-low, -limit, limit);
        if (hips.VisualParent != null && Matrix4x4.Invert(hips.VisualParent.ModelMatrix, out var inverse))
            delta = Vector3.TransformNormal(delta, inverse);
        hips.LocalMatrix *= Matrix4x4.CreateTranslation(delta);
        RefreshArmature(instance.Armature);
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
            {
                RefreshChain(node);
                return node.ModelMatrix;
            }
        }
        return null;
    }

    public static Vector3 JointPosition(SceneInstance instance, string name)
    {
        var matrix = JointWorld(instance, name);
        return matrix == null ? Vector3.Zero : new Vector3(matrix.Value.M41, matrix.Value.M42, matrix.Value.M43);
    }

    /// <summary>World-space centroid of the skinned palm vertices for a Mixamo hand.</summary>
    public static Vector3 PalmWorld(GltfModel model, SceneInstance instance, string handName, string tipName)
    {
        var hand = JointPosition(instance, handName);
        var tip = JointPosition(instance, tipName);
        var mid = tip == Vector3.Zero ? hand : Vector3.Lerp(hand, tip, 0.5f);
        var bones = SkinMatrices(instance);
        if (model?.Primitives == null || bones.Count == 0)
            return mid;

        var bestJoint = -1;
        var best = float.PositiveInfinity;
        var bestCentroid = mid;
        for (var joint = 0; joint < bones.Count; joint++)
        {
            var centroid = JointCentroid(model, bones, joint);
            if (centroid == Vector3.Zero)
                continue;
            var dist = Vector3.DistanceSquared(centroid, mid);
            if (dist >= best)
                continue;
            best = dist;
            bestJoint = joint;
            bestCentroid = centroid;
        }
        return bestJoint < 0 ? mid : bestCentroid;
    }

    /// <summary>
    /// Blade / hammer axis: out through the knuckles, biased forward when the arm hangs
    /// so idle weapons stay ready instead of stabbing the dirt.
    /// Combat swings keep the true arm axis so a back-cocked wind-up can sit behind the torso.
    /// </summary>
    public static Vector3 BladeDirection(SceneInstance instance, string forearmName, string handName, string tipName,
        bool combatSwing = false, bool throughKnuckles = false)
    {
        var forearm = JointPosition(instance, forearmName);
        var hand = JointPosition(instance, handName);
        var tip = JointPosition(instance, tipName);
        var along = throughKnuckles && tip != Vector3.Zero ? tip - hand : tip != Vector3.Zero ? tip - forearm : hand - forearm;
        if (along.LengthSquared() < 1e-8f)
            along = Vector3.UnitZ;
        along = Vector3.Normalize(along);
        if (combatSwing || along.Y >= -0.12f)
            return along;
        // A hanging idle arm would otherwise aim the blade into the dirt.
        var ready = Vector3.Normalize(new Vector3(along.X * 0.22f, 0.28f, 1f));
        var hang = Math.Clamp((-along.Y - 0.12f) / 0.55f, 0f, 1f);
        return Vector3.Normalize(Vector3.Lerp(along, ready, hang));
    }

    private static Vector3 JointCentroid(GltfModel model, IReadOnlyList<Matrix4x4> bones, int joint)
    {
        if ((uint)joint < (uint)model.JointCentroids.Length)
        {
            var sum = Vector4.Zero;
            foreach (var (bone, contribution) in model.JointCentroids[joint])
                sum += Vector4.Transform(contribution, (uint)bone < (uint)bones.Count ? bones[bone] : Matrix4x4.Identity);
            return new Vector3(sum.X, sum.Y, sum.Z);
        }
        double x = 0, y = 0, z = 0;
        var n = 0;
        var packed = model.JointPalmVerts != null && (uint)joint < (uint)model.JointPalmVerts.Length
            ? model.JointPalmVerts[joint]
            : null;
        if (packed != null)
        {
            for (var i = 0; i < packed.Length; i += 2)
            {
                var prim = model.Primitives[packed[i]];
                AccumulatePalmVertex(prim, packed[i + 1], bones, ref x, ref y, ref z, ref n);
            }
            return n == 0 ? Vector3.Zero : new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
        }

        foreach (var prim in model.Primitives)
        {
            if (prim.Joints == null || prim.Weights == null)
                continue;
            var count = prim.Positions.Length / 3;
            for (var i = 0; i < count; i++)
            {
                var influence = 0f;
                for (var k = 0; k < 4; k++)
                {
                    if (prim.Joints[i * 4 + k] == joint)
                        influence += prim.Weights[i * 4 + k];
                }
                if (influence < 0.45f)
                    continue;
                AccumulatePalmVertex(prim, i, bones, ref x, ref y, ref z, ref n);
            }
        }
        return n == 0 ? Vector3.Zero : new Vector3((float)(x / n), (float)(y / n), (float)(z / n));
    }

    private static void AccumulatePalmVertex(GltfPrimitive prim, int i, IReadOnlyList<Matrix4x4> bones,
        ref double x, ref double y, ref double z, ref int n)
    {
        var src = new Vector3(prim.Positions[i * 3], prim.Positions[i * 3 + 1], prim.Positions[i * 3 + 2]);
        var skinned = Vector3.Zero;
        var wsum = 0f;
        for (var k = 0; k < 4; k++)
        {
            var w = prim.Weights[i * 4 + k];
            if (w <= 0)
                continue;
            var j = prim.Joints[i * 4 + k];
            var m = j >= 0 && j < bones.Count ? bones[j] : Matrix4x4.Identity;
            skinned += Vector3.Transform(src, m) * w;
            wsum += w;
        }
        if (wsum > 0)
            skinned /= wsum;
        x += skinned.X;
        y += skinned.Y;
        z += skinned.Z;
        n++;
    }

    private static void ApplyBiped(ArmatureInstance armature, ActorSnapshot actor, Live3DClip clip, float t, int tick)
    {
        var lying = Live3DDefeat.IsLying(actor) || clip == Live3DClip.Knockdown && actor.State is FighterState.Down or FighterState.Dying or FighterState.Petrified;
        if (actor.Mounted)
        {
            ApplyRide(armature, tick);
            if (clip == Live3DClip.Magic)
                ApplyMagic(armature, actor, tick);
            else if (clip == Live3DClip.Slash)
                ApplyAttack(armature, actor, t, tick);
            return;
        }

        if (clip == Live3DClip.Sleep || actor.State == FighterState.Sleeping)
        {
            ApplySleep(armature, actor, tick, 1f);
            return;
        }

        if (clip == Live3DClip.GetUp)
        {
            if (IsIdo(actor))
                ApplyIdoGetUp(armature, actor, t, tick);
            else
                ApplyGetUp(armature, actor, t, tick);
            return;
        }

        if (IsCryingVillager(actor) || (clip == Live3DClip.Knockdown && actor.Kind is ActorKind.Villager or ActorKind.King or ActorKind.Princess && actor.AnimationAddress == 0xa1ae))
        {
            ApplyVillagerCry(armature, tick);
            return;
        }

        if (lying || clip == Live3DClip.Knockdown)
        {
            ApplyKnockdown(armature);
            return;
        }

        switch (clip)
        {
            case Live3DClip.Laugh:
                ApplyLaugh(armature, actor, tick);
                break;
            case Live3DClip.Slash:
                if (actor.Kind == ActorKind.Chicken)
                    ApplyChickenSpin(armature, t, tick);
                else if (IsIdo(actor) && AttackStyleFor(actor) == AttackStyle.DashLunge)
                    ApplyIdoDash(armature, tick);
                else if (IsIdo(actor) && AttackStyleFor(actor) == AttackStyle.JumpSlash)
                    ApplyIdoJumpAttack(armature, actor, t);
                else if (IsIdo(actor))
                    ApplyIdoSlash(armature, actor, t, tick);
                else
                    ApplyAttack(armature, actor, t, tick);
                break;
            case Live3DClip.Plunge:
                if (IsIdo(actor))
                    ApplyIdoPlunge(armature, actor, t);
                else
                    ApplyPlunge(armature, actor, t, tick);
                break;
            case Live3DClip.Jump:
                if (IsIdo(actor))
                    ApplyIdoJump(armature, actor, t, tick);
                else if (actor.Kind == ActorKind.Chicken)
                    ApplyChickenJump(armature, t, tick);
                else
                {
                    ApplyPersonalityIdle(armature, actor, tick);
                    ApplyJump(armature, actor, t);
                }
                break;
            case Live3DClip.Hurt:
                if (IsIdo(actor))
                    ApplyIdoHurt(armature, tick);
                else
                {
                    ApplyPersonalityIdle(armature, actor, tick);
                    ApplyHurt(armature, actor, tick);
                }
                break;
            case Live3DClip.Magic:
                if (IsIdo(actor))
                    ApplyIdoMagic(armature, tick);
                else
                    ApplyMagic(armature, actor, tick);
                break;
            case Live3DClip.Walk:
                if (IsIdo(actor))
                    ApplyIdoWalk(armature, tick);
                else if (actor.Kind == ActorKind.Chicken)
                    ApplyChickenGait(armature, tick, false);
                else
                    ApplyPersonalityIdle(armature, actor, tick);
                break;
            case Live3DClip.Run:
                if (IsIdo(actor))
                    ApplyIdoRun(armature, tick);
                else if (actor.Kind == ActorKind.Chicken)
                    ApplyChickenGait(armature, tick, true);
                else if (actor.Kind == ActorKind.Villager)
                    ApplyVillagerFlee(armature, tick);
                else
                    ApplyPersonalityIdle(armature, actor, tick);
                break;
            default:
                if (IsIdo(actor))
                    ApplyIdoIdle(armature, tick);
                else if (IsPleadingVillager(actor))
                    ApplyVillagerPlead(armature, actor, tick);
                else
                    ApplyPersonalityIdle(armature, actor, tick);
                break;
        }

        var idoAimedGrip = IsIdo(actor) && clip is Live3DClip.Idle or Live3DClip.Jump or Live3DClip.GetUp or Live3DClip.Magic or Live3DClip.Run or Live3DClip.Walk or Live3DClip.Slash or Live3DClip.Hurt or Live3DClip.Plunge;
        if (!idoAimedGrip && clip != Live3DClip.Sleep && actor.Kind is not (ActorKind.Thief or ActorKind.Chicken or ActorKind.Villager or ActorKind.King or ActorKind.Princess))
            AddRotation(armature, "mixamorig:RightHand", 0.28f, 0.04f, 0);

        if (IsIdo(actor) && !actor.Mounted && clip != Live3DClip.Sleep && clip != Live3DClip.Knockdown)
        {
            EnforceIdoAnatomy(armature);
            if (clip is Live3DClip.Idle or Live3DClip.Jump or Live3DClip.GetUp)
                ApplyIdoIdleArms(armature);
            else if (clip == Live3DClip.Slash && AttackStyleFor(actor) is not (AttackStyle.JumpSlash or AttackStyle.DashLunge or AttackStyle.Kick))
                SeatIdoSlashGrip(armature, actor, t);
            EnforceIdoAnatomy(armature);
            if (clip == Live3DClip.Slash && AttackStyleFor(actor) is not (AttackStyle.JumpSlash or AttackStyle.DashLunge or AttackStyle.Kick))
                SeatIdoSlashGrip(armature, actor, t);
            if (clip == Live3DClip.Magic)
            {
                var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
                PlaceHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
                    hips + ChestFront(armature) * 0.16f - ScreenRight() * 0.24f + new Vector3(0f, 0.02f, 0f));
                ClampElbowHinge(armature, "mixamorig:RightForeArm", "mixamorig:RightArm", "mixamorig:RightHand");
            }
        }
        else if (clip == Live3DClip.Slash && actor.Kind == ActorKind.Hero && !actor.Mounted)
            ApplyHeroWarriorConstraints(armature, actor);
    }

    private static bool IsIdo(ActorSnapshot actor) =>
        actor.Kind == ActorKind.Hero && actor.Palette == 0x13;

    internal static bool HasBakedClips(GltfModel model) =>
        model?.ClipIndex != null && model.ClipIndex.ContainsKey("Idle");

    internal static bool HasBakedIdoClips(GltfModel model) =>
        HasBakedClips(model)
        && model.ClipIndex.ContainsKey("Attack")
        && model.ClipIndex.ContainsKey("Walk");

    internal static string BakedIdoClipName(ActorSnapshot actor, Live3DClip clip) =>
        BakedClipName(null, actor, clip);

    internal static string BakedClipName(GltfModel model, ActorSnapshot actor, Live3DClip clip)
    {
        foreach (var candidate in BakedClipCandidates(actor, clip))
        {
            if (model == null || model.ClipIndex.ContainsKey(candidate))
                return candidate;
        }
        return "Idle";
    }

    private static IEnumerable<string> BakedClipCandidates(ActorSnapshot actor, Live3DClip clip)
    {
        if (clip == Live3DClip.Sleep || actor.State == FighterState.Sleeping)
            return ["Sleep", "Idle"];
        if (clip == Live3DClip.GetUp || clip == Live3DClip.Laugh)
            return ["Idle"];
        if (IsCryingVillager(actor) || clip == Live3DClip.Knockdown && actor.Kind is ActorKind.Villager or ActorKind.King or ActorKind.Princess && actor.AnimationAddress == 0xa1ae)
            return ["Cry", "Sleep", "Idle"];
        if (Live3DDefeat.IsLying(actor) || clip == Live3DClip.Knockdown)
            return ["Sleep", "Hurt", "Idle"];
        if (clip == Live3DClip.Plunge || AnimationDriver.IsHeroPlunge(actor))
            return ["Plunge", "JumpAttack", "Jump"];
        if (clip == Live3DClip.Slash)
        {
            var style = AttackStyleFor(actor);
            if (style == AttackStyle.JumpSlash)
                return AnimationDriver.IsHeroPlunge(actor)
                    ? ["Plunge", "JumpAttack", "Attack", "Idle"]
                    : ["JumpAttack", "Attack", "Idle"];
            if (style == AttackStyle.DashLunge)
                return ["Dash", "Attack", "Run", "Idle"];
            return ["Attack", "Idle"];
        }
        return clip switch
        {
            Live3DClip.Walk => ["Walk", "Idle"],
            Live3DClip.Run => ["Run", "Walk", "Idle"],
            Live3DClip.Jump => ["Jump", "Idle"],
            Live3DClip.Magic => ["Magic", "Idle"],
            Live3DClip.Hurt => ["Hurt", "Idle"],
            _ => ["Idle"]
        };
    }

    private static bool TryPlayBaked(ArmatureInstance armature, GltfModel model, ActorSnapshot actor, Live3DClip clip,
        float normalized, string previousClip, float previousWeight, int tick)
    {
        // A missing Plunge clip must not play Idle or the forward JumpAttack; the
        // procedural downward-stab pose is the safe fallback until v2 GLBs arrive.
        if ((clip == Live3DClip.Plunge || AnimationDriver.IsHeroPlunge(actor)) && !model.ClipIndex.ContainsKey("Plunge"))
            return false;

        var name = BakedClipName(model, actor, clip);
        if (!model.ClipIndex.ContainsKey(name))
            return false;

        var duration = Math.Max(0.0001f, model.ClipDuration.GetValueOrDefault(name, 1f));
        var loop = IsLoopingBakedClip(name);
        var time = BakedClipTime(name, clip, normalized, tick, duration, loop);
        if (previousWeight > 0.001f && !string.IsNullOrEmpty(previousClip) && AnimationDriver.IsLocomotion(clip))
        {
            var prevName = PreviousBakedClip(model, previousClip);
            if (prevName != null)
            {
                var prevDuration = Math.Max(0.0001f, model.ClipDuration.GetValueOrDefault(prevName, 1f));
                var prevLoop = IsLoopingBakedClip(prevName);
                var prevTime = BakedClipTime(prevName, clip, normalized, tick, prevDuration, prevLoop);
                armature.SetAnimationFrame(
                [
                    (Track(model, prevName), prevTime, previousWeight),
                    (Track(model, name), time, 1f - previousWeight)
                ]);
                RefreshArmature(armature);
                return true;
            }
        }

        armature.SetAnimationFrame(Track(model, name), time, looped: loop);
        RefreshArmature(armature);
        return true;
    }

    private static string PreviousBakedClip(GltfModel model, string previousClip)
    {
        var mapped = previousClip switch
        {
            "walk" or "Walking" or "Walk" => "Walk",
            "run" or "Running" or "Run" => "Run",
            "idle" or "Idle" => "Idle",
            _ => previousClip
        };
        return model.ClipIndex.ContainsKey(mapped) ? mapped : model.ClipIndex.ContainsKey("Idle") ? "Idle" : null;
    }

    private static bool IsLoopingBakedClip(string name) =>
        name is "Idle" or "Walk" or "Run" or "Jump" or "Dash" or "Magic" or "Sleep" or "Cry" or "Plunge";

    private static float BakedClipTime(string name, Live3DClip clip, float normalized, int tick, float duration, bool loop)
    {
        if (loop && (clip is Live3DClip.Idle or Live3DClip.Walk or Live3DClip.Run or Live3DClip.Sleep or Live3DClip.GetUp
                or Live3DClip.Magic or Live3DClip.Laugh or Live3DClip.Knockdown
            || name is "Dash" or "Cry" or "Jump" or "Plunge"))
            return (tick / 60f) % duration;
        return Math.Clamp(normalized, 0f, 1f) * duration;
    }

    internal static bool IsCryingVillager(ActorSnapshot actor) =>
        actor.Kind == ActorKind.Villager && actor.AnimationAddress == 0xa1ae;

    private static bool IsPleadingVillager(ActorSnapshot actor) =>
        actor.Kind == ActorKind.Villager && actor.AnimationAddress is 0xa342 or 0xa35c;

    private static void ApplyPersonalityIdle(ArmatureInstance armature, ActorSnapshot actor, int tick)
    {
        var breath = MathF.Sin(tick * 0.11f);
        var sway = MathF.Sin(tick * 0.07f);
        AddRotation(armature, "mixamorig:Spine", breath * 0.04f, sway * 0.03f, 0);
        AddRotation(armature, "mixamorig:Spine1", breath * 0.03f, 0, 0);
        AddRotation(armature, "mixamorig:Spine2", breath * 0.025f, 0, 0);

        switch (actor.Kind)
        {
            case ActorKind.Hero:
                ApplyHeroIdle(armature, actor, breath);
                break;
            case ActorKind.Heninger:
            case ActorKind.Longmoan:
                AddRotation(armature, "mixamorig:Spine", 0.10f, 0.08f * sway, 0.06f);
                AddRotation(armature, "mixamorig:RightArm", 0.55f, 0.18f, -0.72f);
                AddRotation(armature, "mixamorig:RightForeArm", 0.85f, 0, 0);
                AddRotation(armature, "mixamorig:RightShoulder", 0.22f, 0, -0.18f);
                AddRotation(armature, "mixamorig:LeftArm", 0.18f, -0.12f, 0.42f);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.55f, 0, 0);
                AddRotation(armature, "mixamorig:Head", 0.08f, 0.10f * sway, 0);
                AddRotation(armature, "mixamorig:LeftUpLeg", -0.12f, 0, 0.10f);
                AddRotation(armature, "mixamorig:RightUpLeg", 0.08f, 0, -0.16f);
                break;
            case ActorKind.Amazon:
                AddRotation(armature, "mixamorig:Spine", 0.08f, -0.06f, 0);
                AddRotation(armature, "mixamorig:LeftUpLeg", -0.28f, 0, 0.16f);
                AddRotation(armature, "mixamorig:RightUpLeg", -0.18f, 0, -0.12f);
                AddRotation(armature, "mixamorig:LeftLeg", 0.32f, 0, 0);
                AddRotation(armature, "mixamorig:RightLeg", 0.22f, 0, 0);
                AddRotation(armature, "mixamorig:RightArm", 0.42f, 0.22f, -0.55f);
                AddRotation(armature, "mixamorig:RightForeArm", 0.70f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.28f, 0.10f, 0.48f);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.82f, 0, 0);
                AddRotation(armature, "mixamorig:Head", -0.04f, 0.08f, 0);
                break;
            case ActorKind.Skeleton:
                var rattle = MathF.Sin(tick * 0.55f);
                var snap = MathF.Sin(tick * 1.15f);
                AddRotation(armature, "mixamorig:Spine", 0.06f + rattle * 0.05f, snap * 0.08f, rattle * 0.06f);
                AddRotation(armature, "mixamorig:Head", snap * 0.10f, rattle * 0.12f, snap * 0.08f);
                AddRotation(armature, "mixamorig:RightArm", 0.30f + rattle * 0.08f, 0.10f, -0.40f);
                AddRotation(armature, "mixamorig:RightForeArm", 0.62f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.22f, 0, 0.55f);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.95f, 0, 0);
                AddRotation(armature, "mixamorig:LeftShoulder", 0.12f, 0.18f, 0);
                break;
            case ActorKind.Knight:
                AddRotation(armature, "mixamorig:Spine", -0.04f, 0, 0);
                AddRotation(armature, "mixamorig:LeftUpLeg", -0.08f, 0, 0.18f);
                AddRotation(armature, "mixamorig:RightUpLeg", -0.08f, 0, -0.18f);
                AddRotation(armature, "mixamorig:RightArm", 0.18f, 0.06f, -0.22f);
                AddRotation(armature, "mixamorig:RightForeArm", 0.38f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.10f, 0.22f, 0.62f);
                AddRotation(armature, "mixamorig:LeftForeArm", 1.15f, 0, 0);
                AddRotation(armature, "mixamorig:LeftShoulder", 0.08f, 0.20f, 0.10f);
                AddRotation(armature, "mixamorig:Head", 0.06f, 0, 0);
                break;
            case ActorKind.BadBrother:
                AddRotation(armature, "mixamorig:Spine", -0.08f + breath * 0.05f, 0.04f * sway, 0);
                AddRotation(armature, "mixamorig:Spine2", breath * 0.04f, 0, 0);
                AddRotation(armature, "mixamorig:RightArm", 0.35f, 0.12f, -0.48f);
                AddRotation(armature, "mixamorig:RightForeArm", 0.55f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.28f, -0.08f, 0.42f);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.48f, 0, 0);
                AddRotation(armature, "mixamorig:Head", -0.10f, 0.06f * sway, 0);
                AddRotation(armature, "mixamorig:LeftUpLeg", -0.06f, 0, 0.14f);
                AddRotation(armature, "mixamorig:RightUpLeg", -0.06f, 0, -0.14f);
                break;
            case ActorKind.DeathAdder:
                AddRotation(armature, "mixamorig:Spine", -0.12f, 0.04f * sway, 0);
                AddRotation(armature, "mixamorig:Head", -0.16f, 0, 0);
                AddRotation(armature, "mixamorig:Neck", -0.08f, 0, 0);
                AddRotation(armature, "mixamorig:RightArm", 0.22f, 0.10f, -0.38f);
                AddRotation(armature, "mixamorig:RightForeArm", 0.40f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.08f, -0.18f, 0.28f);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.32f, 0, 0);
                AddRotation(armature, "mixamorig:LeftUpLeg", -0.04f, 0, 0.12f);
                AddRotation(armature, "mixamorig:RightUpLeg", -0.04f, 0, -0.12f);
                break;
            case ActorKind.Thief:
                var sneak = MathF.Sin(tick * 0.22f);
                AddRotation(armature, "mixamorig:Spine", 0.28f, 0.06f * sneak, 0);
                AddRotation(armature, "mixamorig:Spine1", 0.12f, 0, 0);
                AddRotation(armature, "mixamorig:Head", 0.18f, 0.16f * sneak, 0);
                AddRotation(armature, "mixamorig:LeftUpLeg", -0.22f, 0, 0.08f);
                AddRotation(armature, "mixamorig:RightUpLeg", -0.10f, 0, -0.08f);
                AddRotation(armature, "mixamorig:LeftLeg", 0.28f, 0, 0);
                AddRotation(armature, "mixamorig:RightFoot", -0.18f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.55f, 0.35f, 0.55f);
                AddRotation(armature, "mixamorig:RightArm", 0.50f, -0.28f, -0.50f);
                AddRotation(armature, "mixamorig:LeftForeArm", 1.05f, 0, 0);
                AddRotation(armature, "mixamorig:RightForeArm", 1.00f, 0, 0);
                break;
            case ActorKind.Chicken:
                var bob = MathF.Sin(tick * 0.20f);
                AddRotation(armature, "mixamorig:Neck", 0.12f + bob * 0.10f, 0, 0);
                AddRotation(armature, "mixamorig:Head", 0.08f + bob * 0.14f, MathF.Sin(tick * 0.13f) * 0.08f, 0);
                AddRotation(armature, "mixamorig:Spine", breath * 0.05f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.15f, 0, 0.35f);
                AddRotation(armature, "mixamorig:RightArm", 0.15f, 0, -0.35f);
                break;
            case ActorKind.King:
                AddRotation(armature, "mixamorig:Spine", -0.06f, 0, 0);
                AddRotation(armature, "mixamorig:Head", -0.08f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.12f, 0, 0.22f);
                AddRotation(armature, "mixamorig:RightArm", 0.12f, 0, -0.22f);
                break;
            case ActorKind.Princess:
                AddRotation(armature, "mixamorig:Spine", 0.04f, 0.04f * sway, 0);
                AddRotation(armature, "mixamorig:Head", 0.06f, 0.08f * sway, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.20f, 0.10f, 0.28f);
                AddRotation(armature, "mixamorig:RightArm", 0.20f, -0.10f, -0.28f);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.45f, 0, 0);
                AddRotation(armature, "mixamorig:RightForeArm", 0.45f, 0, 0);
                break;
            default:
                AddRotation(armature, "mixamorig:RightArm", 0.22f, 0.08f, -0.28f);
                AddRotation(armature, "mixamorig:LeftArm", 0.12f, 0, 0.18f);
                AddRotation(armature, "mixamorig:RightForeArm", 0.42f, 0.06f, 0);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.18f, 0, 0);
                AddRotation(armature, "mixamorig:RightHand", 0.12f, 0.18f, -0.08f);
                break;
        }
    }

    private static void ApplyHeroIdle(ArmatureInstance armature, ActorSnapshot actor, float breath)
    {
        var dwarf = actor.Palette == 0x15;
        AddRotation(armature, "mixamorig:Spine", dwarf ? 0.08f : 0.04f, 0, 0);
        AddRotation(armature, "mixamorig:RightArm", 0.28f, 0.12f, -0.38f);
        AddRotation(armature, "mixamorig:LeftArm", 0.16f, -0.08f, 0.28f);
        AddRotation(armature, "mixamorig:RightForeArm", 0.52f, 0.04f, 0);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.28f, 0, 0);
        AddRotation(armature, "mixamorig:RightHand", 0.32f, 0.08f, -0.04f);
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.10f, 0, dwarf ? 0.16f : 0.10f);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.06f, 0, dwarf ? -0.16f : -0.10f);
        AddRotation(armature, "mixamorig:Head", breath * 0.03f, 0, 0);
        if (actor.Palette == 0x14)
            AddRotation(armature, "mixamorig:Spine1", 0.04f, -0.04f, 0);
    }

    private static void ApplyLaugh(ArmatureInstance armature, ActorSnapshot actor, int tick)
    {
        var heave = MathF.Sin(tick * 0.46f);
        var rock = MathF.Sin(tick * 0.23f);
        AddRotation(armature, "mixamorig:Hips", -0.10f + rock * 0.08f, rock * 0.06f, 0);
        AddRotation(armature, "mixamorig:Spine", -0.38f + heave * 0.22f, rock * 0.10f, 0);
        AddRotation(armature, "mixamorig:Spine1", -0.22f + heave * 0.20f, 0, 0);
        AddRotation(armature, "mixamorig:Spine2", -0.16f + heave * 0.24f, 0, 0);
        AddRotation(armature, "mixamorig:Neck", -0.48f + heave * 0.08f, 0, 0);
        AddRotation(armature, "mixamorig:Head", -0.88f + heave * 0.10f, rock * 0.12f, 0);
        AddRotation(armature, "mixamorig:RightShoulder", 0.55f + heave * 0.10f, -0.18f, -0.22f);
        AddRotation(armature, "mixamorig:RightArm", 0.35f + heave * 0.08f, 0.55f, -0.85f);
        AddRotation(armature, "mixamorig:RightForeArm", 0.55f, 0, 0);
        AddRotation(armature, "mixamorig:RightHand", 0.32f, 0.08f, 0);
        AddRotation(armature, "mixamorig:LeftShoulder", 0.08f, 0.12f, 0.18f);
        AddRotation(armature, "mixamorig:LeftArm", 0.15f, -0.55f, 0.35f);
        AddRotation(armature, "mixamorig:LeftForeArm", 1.25f, 0, 0);
        AddRotation(armature, "mixamorig:LeftHand", 0.20f, 0.15f, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.08f, 0, 0.18f);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.08f, 0, -0.18f);
        _ = actor;
    }

    private static void ApplySleep(ArmatureInstance armature, ActorSnapshot actor, int tick, float amount)
    {
        var breath = MathF.Sin(tick * 0.07f) * 0.025f * amount;
        var lie = amount;
        // Negative hip pitch lays the hero on his back, chest up, boots and head on the dirt.
        AddRotation(armature, "mixamorig:Hips", -1.52f * lie, 0, 0.04f * lie);
        AddRotation(armature, "mixamorig:Spine", (0.02f + breath) * lie, 0, 0);
        AddRotation(armature, "mixamorig:Spine1", breath * 0.6f * lie, 0, 0);
        AddRotation(armature, "mixamorig:Neck", 0.06f * lie, 0.08f * lie, 0);
        AddRotation(armature, "mixamorig:Head", 0.04f * lie, 0.10f * lie, 0);
        // Rest arms already hang; after the hip pitch the left arm lies along the side.
        // The right rest pose stays high, so drop that arm onto the dirt beside the hip.
        AddRotation(armature, "mixamorig:LeftArm", 0.02f * lie, 0.04f * lie, 0.06f * lie);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.10f * lie, 0, 0);
        AddRotation(armature, "mixamorig:RightShoulder", -0.08f * lie, 0.24f * lie, -0.16f * lie);
        AddRotation(armature, "mixamorig:RightArm", -0.20f * lie, 0.60f * lie, -0.40f * lie);
        AddRotation(armature, "mixamorig:RightForeArm", 0.10f * lie, 0, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", 0, 0, 0.02f * lie);
        AddRotation(armature, "mixamorig:RightUpLeg", 0, 0, -0.02f * lie);
        AddRotation(armature, "mixamorig:LeftLeg", 0.02f * lie, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 0.02f * lie, 0, 0);
        AddRotation(armature, "mixamorig:LeftFoot", 0.02f * lie, 0, 0);
        AddRotation(armature, "mixamorig:RightFoot", 0.02f * lie, 0, 0);
        if (actor.Kind == ActorKind.Hero && actor.Palette == 0x15)
            AddRotation(armature, "mixamorig:Spine", 0.08f * lie, 0, 0);
    }

    private static void ApplyGetUp(ArmatureInstance armature, ActorSnapshot actor, float t, int tick)
    {
        t = Math.Clamp(t, 0f, 1f);
        if (t < 0.55f)
        {
            ApplySleep(armature, actor, tick, 1f - t / 0.55f * 0.35f);
            AddRotation(armature, "mixamorig:Hips", -0.55f * (t / 0.55f), 0, 0);
            AddRotation(armature, "mixamorig:LeftUpLeg", -0.35f, 0, 0);
            AddRotation(armature, "mixamorig:RightUpLeg", -0.25f, 0, 0);
            return;
        }

        var rise = (t - 0.55f) / 0.45f;
        ApplyPersonalityIdle(armature, actor, tick);
        AddRotation(armature, "mixamorig:Hips", 0.35f * (1f - rise), 0, 0);
        AddRotation(armature, "mixamorig:Spine", 0.28f * (1f - rise), 0, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.55f * (1f - rise), 0, 0.10f);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.45f * (1f - rise), 0, -0.10f);
        AddRotation(armature, "mixamorig:LeftLeg", 0.70f * (1f - rise), 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 0.60f * (1f - rise), 0, 0);
    }

    private static void ApplyKnockdown(ArmatureInstance armature)
    {
        AddRotation(armature, "mixamorig:Hips", -1.57f, 1.57f, 0);
        AddRotation(armature, "mixamorig:Spine", 0.02f, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", 0.2f, 0, 0.15f);
        AddRotation(armature, "mixamorig:RightArm", 0.2f, 0, -0.15f);
    }

    private static void ApplyJump(ArmatureInstance armature, ActorSnapshot actor, float t)
    {
        var tuck = actor.State == FighterState.Crouching ? 0.55f : 1f;
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.75f * tuck, 0, 0.08f);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.55f * tuck, 0, -0.08f);
        AddRotation(armature, "mixamorig:LeftLeg", 0.95f * tuck, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 0.70f * tuck, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", -0.55f, 0, 0.55f);
        AddRotation(armature, "mixamorig:RightArm", -0.35f, 0.15f, -0.45f);
        AddRotation(armature, "mixamorig:Spine", 0.12f, 0, 0);
        if (actor.Kind == ActorKind.Thief)
        {
            AddRotation(armature, "mixamorig:LeftArm", 0.35f, 0.25f, 0.40f);
            AddRotation(armature, "mixamorig:RightArm", 0.35f, -0.25f, -0.40f);
        }
        _ = t;
    }

    private static void ApplyHurt(ArmatureInstance armature, ActorSnapshot actor, int tick)
    {
        var snap = actor.Kind == ActorKind.Skeleton ? MathF.Sin(tick * 0.8f) * 0.12f : 0f;
        AddRotation(armature, "mixamorig:Spine", -0.38f, 0.28f + snap, 0.10f);
        AddRotation(armature, "mixamorig:Spine1", -0.16f, 0.12f, 0);
        AddRotation(armature, "mixamorig:Head", -0.28f, 0.18f, 0);
        AddRotation(armature, "mixamorig:RightArm", 0.55f, 0.10f, -0.70f);
        AddRotation(armature, "mixamorig:LeftArm", 0.45f, -0.08f, 0.62f);
        AddRotation(armature, "mixamorig:Hips", -0.08f, 0.10f, 0);
        if (actor.Kind is ActorKind.Knight or ActorKind.Skeleton)
            AddRotation(armature, "mixamorig:LeftForeArm", 0.35f, 0, 0);
        if (actor.State == FighterState.Held)
        {
            AddRotation(armature, "mixamorig:LeftArm", -0.40f, 0, 0.70f);
            AddRotation(armature, "mixamorig:RightArm", -0.35f, 0, -0.70f);
        }
    }

    private static void ApplyMagic(ArmatureInstance armature, ActorSnapshot actor, int tick)
    {
        var pulse = MathF.Sin(tick * 0.18f) * 0.06f;
        AddRotation(armature, "mixamorig:Spine", -0.18f + pulse, 0, 0);
        AddRotation(armature, "mixamorig:Head", -0.28f, 0, 0);
        AddRotation(armature, "mixamorig:LeftShoulder", 0.45f, 0, 0.12f);
        AddRotation(armature, "mixamorig:RightShoulder", 0.45f, 0, -0.12f);
        AddRotation(armature, "mixamorig:LeftArm", 1.35f, 0.10f, 0.55f);
        AddRotation(armature, "mixamorig:RightArm", 1.35f, -0.10f, -0.55f);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.25f, 0, 0);
        AddRotation(armature, "mixamorig:RightForeArm", 0.25f, 0, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.12f, 0, 0.14f);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.12f, 0, -0.14f);
        if (actor.Kind is ActorKind.King or ActorKind.Princess)
        {
            AddRotation(armature, "mixamorig:LeftArm", 0.20f, 0, 0.15f);
            AddRotation(armature, "mixamorig:RightArm", 0.85f, 0, -0.35f);
        }
    }

    private static void ApplyAttack(ArmatureInstance armature, ActorSnapshot actor, float normalized, int tick)
    {
        var style = AttackStyleFor(actor);
        var t = ContactAlignedTime(actor, normalized);
        SlashPose(t, out var wind, out var mid, out var slash, out var follow);
        AddRotation(armature, "mixamorig:RightArm", 0.22f, 0.10f, -0.32f);
        AddRotation(armature, "mixamorig:RightForeArm", 0.40f, 0, 0);
        AddRotation(armature, "mixamorig:RightHand", 0.35f, 0.08f, -0.04f);
        AddRotation(armature, "mixamorig:LeftArm", 0.16f, 0, 0.28f);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.30f, 0, 0);
        ApplyAttackStance(armature, actor, wind, slash, follow);
        switch (style)
        {
            case AttackStyle.Backhand:
                ApplyBackhand(armature, wind, mid, slash, follow);
                break;
            case AttackStyle.Overhead:
            case AttackStyle.HammerSmash:
                ApplyOverhead(armature, wind, slash, follow, style == AttackStyle.HammerSmash, actor.Kind == ActorKind.Hero);
                break;
            case AttackStyle.JumpSlash:
                ApplyJumpSlash(armature, wind, slash, follow);
                break;
            case AttackStyle.DashLunge:
                ApplyDashLunge(armature, wind, slash, follow);
                break;
            case AttackStyle.Kick:
                ApplyKick(armature, wind, slash, follow);
                break;
            case AttackStyle.Throw:
                ApplyThrow(armature, wind, slash, follow);
                break;
            case AttackStyle.HammerSweep:
            case AttackStyle.AxeCleave:
            case AttackStyle.ClubBash:
                ApplyHeavySweep(armature, wind, slash, follow, style);
                break;
            default:
                ApplyForehand(armature, wind, mid, slash, follow, actor);
                break;
        }
        _ = tick;
    }

    private static void ApplyAttackStance(ArmatureInstance armature, ActorSnapshot actor, float wind, float slash, float follow)
    {
        if (actor.Kind == ActorKind.Hero)
        {
            // Wide grounded warrior stance: dropped pelvis, bent knees, strike lunge.
            AddRotation(armature, "mixamorig:LeftUpLeg", -0.42f - 0.10f * slash - 0.04f * follow, 0.10f * slash, 0.78f);
            AddRotation(armature, "mixamorig:RightUpLeg", -0.30f - 0.36f * slash - 0.12f * follow, -0.08f * slash, -0.74f);
            AddRotation(armature, "mixamorig:LeftLeg", 0.48f + 0.08f * slash, 0, 0);
            AddRotation(armature, "mixamorig:RightLeg", 0.46f + 0.28f * slash + 0.08f * follow, 0, 0);
            AddRotation(armature, "mixamorig:Hips", 0.10f + 0.12f * slash + 0.06f * follow, -0.28f * wind + 0.08f * slash + 0.04f * follow, 0);
            AddTranslation(armature, "mixamorig:Hips", 0, -0.06f - 0.025f * slash, 0.03f * slash);
            return;
        }

        AddRotation(armature, "mixamorig:LeftUpLeg", -0.22f * wind - 0.08f * slash, 0, 0.16f + 0.08f * wind);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.10f * wind - 0.28f * slash - 0.12f * follow, 0, -0.14f);
        AddRotation(armature, "mixamorig:LeftLeg", 0.28f * wind + 0.12f * slash, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 0.18f * wind + 0.32f * slash, 0, 0);
        AddRotation(armature, "mixamorig:Hips", 0.04f * slash, -0.40f * wind + 0.42f * slash + 0.14f * follow, 0);
    }

    private static void ApplyForehand(ArmatureInstance armature, float wind, float mid, float slash, float follow, ActorSnapshot actor)
    {
        // Keep the pelvis in a 3/4 profile. Twist lives in the chest: ~40° back on the
        // wind-up, then ~30° past neutral on the follow-through.
        AddRotation(armature, "mixamorig:Spine",
            0.06f * slash + 0.10f * follow,
            -0.42f * wind - 0.10f * mid + 0.24f * slash + 0.10f * follow,
            0.04f * wind);
        AddRotation(armature, "mixamorig:Spine1", 0.03f * slash, -0.28f * wind + 0.14f * slash, 0);
        AddRotation(armature, "mixamorig:Spine2", 0.04f * slash + 0.06f * follow, -0.22f * wind + 0.12f * slash, 0);
        AddRotation(armature, "mixamorig:RightShoulder",
            0.18f * wind + 0.16f * mid + 0.06f * slash,
            -0.42f * wind - 0.08f * mid + 0.38f * slash + 0.10f * follow,
            -0.42f * wind + 0.22f * slash);
        AddRotation(armature, "mixamorig:RightArm",
            0.48f * wind + 0.38f * mid + 0.26f * slash + 0.18f * follow,
            -0.48f * wind - 0.10f * mid + 0.18f * slash + 0.06f * follow,
            -0.92f * wind - 0.16f * mid + 0.88f * slash + 0.18f * follow);
        AddRotation(armature, "mixamorig:RightForeArm", 0.22f * wind + 0.08f * mid - 0.18f * slash - 0.08f * follow, 0, 0);
        AddRotation(armature, "mixamorig:RightHand", -1.12f * wind - 0.38f * slash - 0.18f * follow, 0.08f * wind, -0.70f * wind + 0.04f * slash);
        AddRotation(armature, "mixamorig:LeftArm",
            0.22f * wind + 0.58f * mid + 0.72f * slash + 0.44f * follow,
            -0.78f * wind - 0.52f * mid - 0.62f * slash - 0.32f * follow,
            -0.95f * wind - 0.62f * mid - 0.70f * slash - 0.34f * follow);
        AddRotation(armature, "mixamorig:LeftForeArm", 1.05f * wind + 0.38f * mid + 0.32f * slash, 0, 0);
        AddRotation(armature, "mixamorig:LeftShoulder", 0.10f * wind + 0.18f * slash, -0.12f * wind - 0.16f * slash, -0.08f * wind);
        AddRotation(armature, "mixamorig:Head", -0.04f * wind + 0.06f * slash, -0.08f * wind + 0.10f * slash, 0);
        if (actor.Kind is ActorKind.Skeleton or ActorKind.Knight)
            AddRotation(armature, "mixamorig:LeftForeArm", 0.25f, 0, 0);
    }

    private static void ApplyBackhand(ArmatureInstance armature, float wind, float mid, float slash, float follow)
    {
        AddRotation(armature, "mixamorig:Spine", 0.06f * slash + 0.10f * follow, 0.42f * wind + 0.08f * mid - 0.55f * slash - 0.16f * follow, -0.08f * wind);
        AddRotation(armature, "mixamorig:Spine1", 0, 0.22f * wind - 0.26f * slash, 0);
        AddRotation(armature, "mixamorig:Spine2", 0.04f * follow, 0.18f * wind - 0.22f * slash, 0);
        AddRotation(armature, "mixamorig:RightShoulder",
            0.04f * wind + 0.02f * mid,
            0.28f * wind - 0.32f * slash,
            0.18f * wind - 0.28f * slash);
        AddRotation(armature, "mixamorig:RightArm",
            0.10f * wind + 0.06f * mid + 0.08f * slash,
            0.42f * wind - 0.22f * slash,
            0.55f * wind + 0.06f * mid - 0.82f * slash - 0.12f * follow);
        AddRotation(armature, "mixamorig:RightForeArm", 0.22f * wind + 0.10f * mid + 0.08f * slash, 0, 0);
        AddRotation(armature, "mixamorig:RightHand", -0.22f * slash, 0.06f * wind, 0.40f * wind - 0.20f * slash);
        AddRotation(armature, "mixamorig:LeftArm", 0.30f * wind + 0.36f * slash, -0.40f * wind - 0.28f * slash, -0.55f * wind - 0.32f * slash);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.85f * wind + 0.40f * slash, 0, 0);
        AddRotation(armature, "mixamorig:Head", 0, 0.16f * wind - 0.18f * slash, 0);
    }

    private static void ApplyOverhead(ArmatureInstance armature, float wind, float slash, float follow, bool twoHanded, bool heroChop = false)
    {
        var lift = heroChop ? 1.12f : 1f;
        AddRotation(armature, "mixamorig:Spine", -0.22f * wind * lift + 0.16f * slash + 0.10f * follow, heroChop ? -0.18f * wind + 0.16f * slash : 0, 0);
        AddRotation(armature, "mixamorig:Spine1", -0.10f * wind + 0.08f * slash, 0, 0);
        AddRotation(armature, "mixamorig:Spine2", -0.08f * wind + 0.06f * slash, 0, 0);
        // Windup lifts the weapon overhead / behind; the strike drives it forward in front of the chest.
        AddRotation(armature, "mixamorig:RightShoulder", 1.15f * wind * lift + 0.05f * slash - 0.30f * follow, 0.22f * wind + 0.32f * slash, -0.08f * slash);
        AddRotation(armature, "mixamorig:RightArm",
            1.25f * wind * lift + 0.12f * slash - 0.28f * follow,
            (heroChop ? -0.28f : 0.12f) * wind + 0.18f * slash,
            -0.32f * wind + 0.30f * slash);
        AddRotation(armature, "mixamorig:RightForeArm", 0.28f * wind + 0.16f * slash, 0, 0);
        AddRotation(armature, "mixamorig:RightHand", 0.34f, 0.06f, 0);
        AddRotation(armature, "mixamorig:LeftArm",
            twoHanded ? 0.95f * wind + 0.45f * slash - 0.10f * follow : 0.32f,
            twoHanded ? -0.16f * wind : 0.12f,
            twoHanded ? 0.32f * wind : 0.30f);
        AddRotation(armature, "mixamorig:LeftForeArm", twoHanded ? 0.28f * wind + 0.16f * slash : 0.55f, 0, 0);
        AddRotation(armature, "mixamorig:LeftShoulder", twoHanded ? 0.70f * wind + 0.20f * slash : 0.08f, 0, 0);
        AddRotation(armature, "mixamorig:Head", -0.16f * wind + 0.08f * slash, 0, 0);
        AddRotation(armature, "mixamorig:Hips", -0.06f * wind + 0.08f * slash, heroChop ? -0.16f * wind + 0.20f * slash : 0, 0);
    }

    private static void ApplyJumpSlash(ArmatureInstance armature, float wind, float slash, float follow)
    {
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.65f, 0, 0.10f);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.45f, 0, -0.10f);
        AddRotation(armature, "mixamorig:LeftLeg", 0.80f, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 0.55f, 0, 0);
        ApplyOverhead(armature, Math.Max(wind, 0.70f), slash, follow, true, true);
        AddRotation(armature, "mixamorig:Spine", 0.22f * slash, 0, 0);
    }

    private static void ApplyDashLunge(ArmatureInstance armature, float wind, float slash, float follow)
    {
        AddRotation(armature, "mixamorig:Spine", 0.30f + 0.12f * slash, -0.28f * wind + 0.36f * slash, 0);
        AddRotation(armature, "mixamorig:Hips", 0.12f, -0.12f * wind + 0.16f * slash, 0);
        AddRotation(armature, "mixamorig:RightShoulder", 0.18f * wind, -0.30f * wind + 0.40f * slash, -0.16f * wind + 0.22f * slash);
        AddRotation(armature, "mixamorig:RightArm",
            0.35f * wind + 0.20f * slash,
            -0.45f * wind + 0.30f * slash,
            -1.05f * wind + 0.55f * slash);
        AddRotation(armature, "mixamorig:RightForeArm", 0.28f * wind + 0.12f * slash, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", 0.25f, -0.35f, 0.55f);
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.55f, 0, 0.08f);
        AddRotation(armature, "mixamorig:RightUpLeg", 0.35f, 0, -0.08f);
        AddRotation(armature, "mixamorig:LeftLeg", 0.40f, 0, 0);
        AddRotation(armature, "mixamorig:Head", 0.12f, 0, 0);
        _ = follow;
    }

    private static void ApplyKick(ArmatureInstance armature, float wind, float slash, float follow)
    {
        AddRotation(armature, "mixamorig:Spine", -0.10f * wind + 0.18f * slash, 0.12f, 0);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.35f * wind - 1.15f * slash - 0.40f * follow, 0, -0.10f);
        AddRotation(armature, "mixamorig:RightLeg", 0.85f * wind - 0.55f * slash, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", 0.35f, 0, 0.45f);
        AddRotation(armature, "mixamorig:RightArm", 0.25f, 0, -0.35f);
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.12f, 0, 0.12f);
    }

    private static void ApplyThrow(ArmatureInstance armature, float wind, float slash, float follow)
    {
        AddRotation(armature, "mixamorig:Spine", -0.12f * wind + 0.28f * slash, -0.35f * wind + 0.55f * slash, 0);
        AddRotation(armature, "mixamorig:RightArm", 0.85f * wind + 0.25f * slash, 0.35f * wind, -0.55f * wind + 0.40f * slash);
        AddRotation(armature, "mixamorig:LeftArm", 0.75f * wind + 0.20f * slash, -0.30f * wind, 0.50f);
        AddRotation(armature, "mixamorig:RightForeArm", 0.55f * wind, 0, 0);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.55f * wind, 0, 0);
        AddRotation(armature, "mixamorig:Hips", 0.08f * slash, 0.20f * slash, 0);
        _ = follow;
    }

    private static void ApplyHeavySweep(ArmatureInstance armature, float wind, float slash, float follow, AttackStyle style)
    {
        var reach = style == AttackStyle.ClubBash ? 1.05f : 1.20f;
        AddRotation(armature, "mixamorig:Spine", 0.08f * slash + 0.10f * follow, -0.55f * wind + 0.62f * slash + 0.18f * follow, 0.06f * wind);
        AddRotation(armature, "mixamorig:Spine1", 0.04f * slash, -0.24f * wind + 0.30f * slash, 0);
        AddRotation(armature, "mixamorig:Spine2", 0.05f * follow, -0.18f * wind + 0.24f * slash, 0);
        AddRotation(armature, "mixamorig:RightShoulder", 0.28f * wind + 0.10f * slash, -0.40f * wind + 0.38f * slash, -0.36f * wind + 0.58f * slash);
        AddRotation(armature, "mixamorig:RightArm",
            0.55f * wind + 0.35f * slash,
            -0.25f * wind + 0.18f * slash,
            -1.15f * wind + reach * 0.95f * slash + 0.20f * follow);
        AddRotation(armature, "mixamorig:RightForeArm", 0.48f * wind + 0.32f * slash, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", 0.40f * wind, 0.25f, 0.50f);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.70f, 0, 0);
        AddRotation(armature, "mixamorig:Head", -0.06f * wind + 0.12f * slash, -0.10f * wind + 0.14f * slash, 0);
        if (style == AttackStyle.AxeCleave)
            AddRotation(armature, "mixamorig:RightShoulder", 0.25f * wind, 0, 0);
    }

    private static AttackStyle AttackStyleFor(ActorSnapshot actor)
    {
        if (actor.State == FighterState.Dashing || actor.AnimationAddress is Moves.BrotherAttackRun or Moves.BrotherChargeImpact)
            return AttackStyle.DashLunge;
        if (actor.State == FighterState.Grabbing)
            return AttackStyle.Kick;
        if (actor.State == FighterState.Throwing || actor.AnimationAddress == Moves.KnightThrow)
            return AttackStyle.Throw;
        if (actor.Kind == ActorKind.Hero)
        {
            var hero = HeroFor(actor.Palette);
            if (hero != null)
            {
                if (actor.AnimationAddress == hero.Plunge || actor.AnimationAddress == hero.Moves.JumpAttack)
                    return AttackStyle.JumpSlash;
                if (actor.AnimationAddress == hero.Dash)
                    return AttackStyle.DashLunge;
                if (actor.AnimationAddress == hero.Knee)
                    return AttackStyle.Kick;
                if (actor.AnimationAddress == hero.Throw)
                    return AttackStyle.Throw;
                if (actor.AnimationAddress == hero.Back)
                    return AttackStyle.Backhand;
                var combo = Array.IndexOf(hero.Moves.Attacks ?? [], actor.AnimationAddress);
                return combo switch
                {
                    1 => AttackStyle.Backhand,
                    2 => AttackStyle.Overhead,
                    3 => AttackStyle.Kick,
                    _ => AttackStyle.Forehand
                };
            }
        }

        if (actor.Kind == ActorKind.BadBrother)
        {
            var swing = Array.IndexOf(Moves.Brother.Attacks, actor.AnimationAddress);
            return swing == 1 ? AttackStyle.HammerSweep : AttackStyle.HammerSmash;
        }
        if (actor.Kind == ActorKind.DeathAdder)
            return AttackStyle.AxeCleave;
        if (actor.Kind is ActorKind.Heninger or ActorKind.Longmoan)
            return AttackStyle.ClubBash;
        if (actor.Kind == ActorKind.Knight && actor.AnimationAddress == Moves.KnightOverheadSwing)
            return AttackStyle.Overhead;
        if (actor.AnimationAddress != 0 && (actor.Kind is ActorKind.Amazon or ActorKind.Skeleton or ActorKind.Knight or ActorKind.Longmoan))
            return AttackStyle.Forehand;
        return AttackStyle.Forehand;
    }

    private static HeroDefinition HeroFor(int palette)
    {
        foreach (var hero in HeroDefinition.All)
        {
            if (hero.Palette == palette)
                return hero;
        }
        return null;
    }

    private static void ApplyLocomotionFlavor(ArmatureInstance armature, ActorSnapshot actor, Live3DClip clip, int tick)
    {
        var run = clip == Live3DClip.Run;
        switch (actor.Kind)
        {
            case ActorKind.Heninger:
            case ActorKind.Longmoan:
                AddRotation(armature, "mixamorig:Spine", 0.08f, MathF.Sin(tick * 0.16f) * 0.08f, 0.06f);
                AddRotation(armature, "mixamorig:RightArm", 0.22f, 0.08f, -0.28f);
                AddRotation(armature, "mixamorig:RightForeArm", 0.35f, 0, 0);
                break;
            case ActorKind.Skeleton:
                var rattle = MathF.Sin(tick * (run ? 0.7f : 0.45f));
                AddRotation(armature, "mixamorig:Spine", rattle * 0.06f, rattle * 0.08f, 0);
                AddRotation(armature, "mixamorig:Head", rattle * 0.10f, 0, rattle * 0.06f);
                break;
            case ActorKind.Amazon:
                AddRotation(armature, "mixamorig:Spine", 0.06f, 0, 0);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.25f, 0, 0);
                break;
            case ActorKind.Knight:
                AddRotation(armature, "mixamorig:Spine", -0.04f, 0, 0);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.45f, 0, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.08f, 0.10f, 0.22f);
                break;
            case ActorKind.BadBrother:
                AddRotation(armature, "mixamorig:Spine", -0.06f, MathF.Sin(tick * 0.12f) * 0.05f, 0);
                AddRotation(armature, "mixamorig:Head", -0.08f, 0, 0);
                break;
            case ActorKind.DeathAdder:
                AddRotation(armature, "mixamorig:Spine", -0.08f, 0, 0);
                AddRotation(armature, "mixamorig:Head", -0.10f, 0, 0);
                break;
            case ActorKind.Thief:
                AddRotation(armature, "mixamorig:Spine", run ? 0.38f : 0.26f, 0, 0);
                AddRotation(armature, "mixamorig:Head", 0.16f, MathF.Sin(tick * 0.3f) * 0.10f, 0);
                AddRotation(armature, "mixamorig:LeftArm", 0.35f, 0.20f, 0.30f);
                AddRotation(armature, "mixamorig:RightArm", 0.35f, -0.20f, -0.30f);
                AddRotation(armature, "mixamorig:LeftForeArm", 0.70f, 0, 0);
                AddRotation(armature, "mixamorig:RightForeArm", 0.70f, 0, 0);
                break;
            case ActorKind.Villager:
                var panic = MathF.Sin(tick * (run ? 0.55f : 0.32f));
                AddRotation(armature, "mixamorig:Spine", run ? 0.38f : 0.18f, panic * 0.10f, 0);
                AddRotation(armature, "mixamorig:Head", run ? 0.16f : 0.08f, panic * 0.18f, 0);
                if (run)
                {
                    AddRotation(armature, "mixamorig:LeftArm", -0.70f, 0.28f, 0.85f);
                    AddRotation(armature, "mixamorig:RightArm", -0.45f, -0.22f, -0.80f);
                    AddRotation(armature, "mixamorig:LeftForeArm", 0.95f, 0, 0);
                    AddRotation(armature, "mixamorig:RightForeArm", 0.80f, 0, 0);
                }
                break;
            case ActorKind.Chicken:
                var bob = MathF.Sin(tick * (run ? 0.32f : 0.22f));
                AddRotation(armature, "mixamorig:Neck", 0.10f + bob * 0.12f, 0, 0);
                AddRotation(armature, "mixamorig:Head", bob * 0.16f, 0, 0);
                AddRotation(armature, "mixamorig:Spine", MathF.Sin(tick * 0.11f) * 0.04f, 0, 0);
                break;
            case ActorKind.Hero when actor.Palette == 0x15:
                AddRotation(armature, "mixamorig:Spine", 0.06f, 0, 0);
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
        var skip = AnimationDriver.SkippedAttackSetupTicks(actor);
        var contactTicks = 0;
        var last = Math.Min(actor.AttackContactStep, actor.StepDurations.Length);
        for (var i = 0; i < last; i++)
            contactTicks += actor.StepDurations[i];
        contactTicks = Math.Max(0, contactTicks - skip);
        var duration = Math.Max(1, actor.ScriptTicks - skip);
        var contactT = Math.Clamp(contactTicks / (float)duration, 0.18f, 0.92f);
        var t = Math.Clamp(normalized, 0, 1);
        if (t <= contactT)
            return 0.5f * (t / contactT);
        return 0.5f + 0.5f * ((t - contactT) / Math.Max(0.001f, 1f - contactT));
    }

    private static void SlashPose(float t, out float wind, out float mid, out float slash, out float follow)
    {
        wind = 0;
        mid = 0;
        slash = 0;
        follow = 0;
        // Combo 1 holds HD frames 15-16 cocked behind the back, then explodes into the
        // frame-17 forward strike. ContactAlignedTime lands that hit at t=0.50.
        if (t < 0.34f)
        {
            wind = 1f;
            return;
        }
        if (t < 0.44f)
        {
            var u = Smooth((t - 0.34f) / 0.10f);
            wind = 1f - u;
            mid = u;
            return;
        }
        if (t < 0.50f)
        {
            var u = Whip((t - 0.44f) / 0.06f);
            mid = 1f - u;
            slash = u;
            return;
        }
        if (t < 0.58f)
        {
            slash = 1f;
            return;
        }
        var v = Cushion((t - 0.58f) / 0.42f);
        slash = 1f - v;
        follow = v;
    }

    private static void ApplyDragon(ArmatureInstance armature, Live3DClip clip, float t, int tick)
    {
        var gait = clip is Live3DClip.Walk or Live3DClip.Run ? 1f : clip == Live3DClip.Knockdown ? 0f : 0.55f;
        var speed = clip == Live3DClip.Run ? 0.28f : 0.18f;
        var phase = tick * speed;
        var jump = clip == Live3DClip.Jump ? 1f : 0f;
        Swing(armature, "joint_06", MathF.Sin(phase) * 0.42f * gait - 0.35f * jump);
        Swing(armature, "joint_07", MathF.Sin(phase + 0.6f) * 0.32f * gait + 0.45f * jump);
        Swing(armature, "joint_11", MathF.Sin(phase + MathF.PI) * 0.42f * gait - 0.35f * jump);
        Swing(armature, "joint_12", MathF.Sin(phase + MathF.PI + 0.6f) * 0.32f * gait + 0.45f * jump);
        Swing(armature, "joint_30", MathF.Sin(phase + MathF.PI) * 0.38f * gait - 0.28f * jump);
        Swing(armature, "joint_31", MathF.Sin(phase + MathF.PI + 0.5f) * 0.30f * gait + 0.40f * jump);
        Swing(armature, "joint_35", MathF.Sin(phase) * 0.38f * gait - 0.28f * jump);
        Swing(armature, "joint_36", MathF.Sin(phase + 0.5f) * 0.30f * gait + 0.40f * jump);
        for (var i = 16; i <= 24; i++)
            Swing(armature, "joint_" + i.ToString("00"), MathF.Sin(phase * 0.7f + i * 0.35f) * (clip == Live3DClip.Slash ? 0.22f : 0.14f));
        Swing(armature, "joint_25", MathF.Sin(phase * 0.5f) * 0.10f);
        Swing(armature, "joint_26", MathF.Sin(phase * 0.5f + 0.4f) * 0.12f);
        Swing(armature, "joint_27", 0.06f + MathF.Sin(tick * 0.09f) * 0.05f);
        if (clip == Live3DClip.Jump)
            AddTranslation(armature, "joint_01", 0, 0.08f + MathF.Sin(t * MathF.PI) * 0.06f, 0);
        if (clip == Live3DClip.Slash)
        {
            // Arcade fire-breath: rear the head on the wind-up, then lunge the neck and open the jaw.
            var wind = t < 0.32f ? 1f : MathF.Max(0f, 1f - (t - 0.32f) / 0.16f);
            var lunge = t < 0.32f ? 0f : Math.Clamp((t - 0.32f) / 0.18f, 0f, 1f);
            if (t > 0.92f)
                lunge *= 1f - (t - 0.92f) / 0.08f;
            AddRotation(armature, "joint_26", -0.18f * wind + 0.12f * lunge, 0, 0);
            AddRotation(armature, "joint_27", -0.32f * wind + 0.18f * lunge, 0, 0);
            AddRotation(armature, "joint_28", -0.48f * wind + 0.22f * lunge, 0, 0);
            AddRotation(armature, "joint_25", -0.22f * wind + 0.10f * lunge, 0, 0);
            AddRotation(armature, "joint_03", -0.30f * wind + 0.16f * lunge, 0, 0);
            AddRotation(armature, "joint_29", 0.18f * wind + 0.28f * lunge, 0, 0);
            AddRotation(armature, "joint_52", 0.22f * wind + 0.70f * lunge, 0, 0);
            AddRotation(armature, "joint_53", 0.14f * wind + 0.42f * lunge, 0, 0);
            AddTranslation(armature, "joint_03", 0, 0.08f * wind, -0.12f * wind + 0.06f * lunge);
            AddTranslation(armature, "joint_25", 0, 0.18f * wind + 0.12f * lunge, -0.22f * wind + 0.34f * lunge);
            AddTranslation(armature, "joint_01", 0, 0.02f * wind, 0.05f * lunge);
        }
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

    private static void ApplyHeroWarriorConstraints(ArmatureInstance armature, ActorSnapshot actor)
    {
        var style = AttackStyleFor(actor);
        if (style is AttackStyle.Kick or AttackStyle.Throw or AttackStyle.JumpSlash)
            return;
        PlantHeroFeet(armature);
        if (style is AttackStyle.Forehand or AttackStyle.Backhand or AttackStyle.Overhead or AttackStyle.DashLunge)
            LockOffHandToHilt(armature);
    }

    private static void PlantHeroFeet(ArmatureInstance armature)
    {
        const float groundY = 0.15f;
        var leftFoot = FindNode(armature, "mixamorig:LeftFoot");
        var rightFoot = FindNode(armature, "mixamorig:RightFoot");
        var hips = FindNode(armature, "mixamorig:Hips");
        if (leftFoot == null || rightFoot == null || hips == null)
            return;

        var minFoot = Math.Min(WorldPos(leftFoot).Y, WorldPos(rightFoot).Y);
        if (minFoot > groundY + 0.005f)
            AddTranslation(armature, "mixamorig:Hips", 0, groundY - minFoot, 0);

        PlantFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot", groundY);
        PlantFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot", groundY);
        var maxFoot = Math.Max(WorldPos(leftFoot).Y, WorldPos(rightFoot).Y);
        if (maxFoot > groundY + 0.012f)
        {
            AddTranslation(armature, "mixamorig:Hips", 0, groundY - maxFoot, 0);
            PlantFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot", groundY);
            PlantFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot", groundY);
        }
        FlattenFoot(armature, "mixamorig:LeftFoot", "mixamorig:LeftToeBase");
        FlattenFoot(armature, "mixamorig:RightFoot", "mixamorig:RightToeBase");
        PlantFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot", groundY);
        PlantFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot", groundY);
    }

    private static void PlantFoot(ArmatureInstance armature, string upLeg, string leg, string foot, float groundY)
    {
        var footNode = FindNode(armature, foot);
        var upNode = FindNode(armature, upLeg);
        var legNode = FindNode(armature, leg);
        if (footNode == null || upNode == null || legNode == null)
            return;
        var pos = WorldPos(footNode);
        if (MathF.Abs(pos.Y - groundY) < 0.008f)
            return;
        var target = new Vector3(pos.X, groundY, pos.Z);
        for (var i = 0; i < 12; i++)
        {
            RotateToward(legNode, WorldPos(footNode) - WorldPos(legNode), target - WorldPos(legNode));
            RotateToward(upNode, WorldPos(footNode) - WorldPos(upNode), target - WorldPos(upNode));
            if (MathF.Abs(WorldPos(footNode).Y - groundY) < 0.01f)
                break;
        }
    }

    private static void FlattenFoot(ArmatureInstance armature, string footName, string toeName)
    {
        var foot = FindNode(armature, footName);
        var toe = FindNode(armature, toeName);
        if (foot == null || toe == null)
            return;
        var footPos = WorldPos(foot);
        var toePos = WorldPos(toe);
        var current = toePos - footPos;
        var planar = new Vector3(current.X, 0f, current.Z);
        if (planar.LengthSquared() < 1e-8f)
            planar = new Vector3(0f, 0f, 0.08f);
        var desired = Vector3.Normalize(planar) * Math.Max(0.08f, planar.Length()) + new Vector3(0f, -0.09f, 0f);
        RotateToward(foot, current, desired);
    }

    private static void PlaceHand(ArmatureInstance armature, string arm, string forearm, string hand, Vector3 target)
    {
        var armNode = FindNode(armature, arm);
        var foreNode = FindNode(armature, forearm);
        var handNode = FindNode(armature, hand);
        if (armNode == null || foreNode == null || handNode == null)
            return;
        for (var i = 0; i < 28; i++)
        {
            RotateToward(foreNode, WorldPos(handNode) - WorldPos(foreNode), target - WorldPos(foreNode));
            RotateToward(armNode, WorldPos(handNode) - WorldPos(armNode), target - WorldPos(armNode));
            if (Vector3.Distance(WorldPos(handNode), target) < 0.025f)
                break;
        }
    }

    private static void AimBladeFromHand(ArmatureInstance armature, Vector3 direction)
    {
        var hand = FindNode(armature, "mixamorig:RightHand");
        var tip = FindNode(armature, "mixamorig:RightHandMiddle4") ?? hand;
        if (hand == null || tip == null || direction.LengthSquared() < 1e-6f)
            return;
        direction = Vector3.Normalize(direction);
        for (var i = 0; i < 8; i++)
        {
            RotateToward(hand, WorldPos(tip) - WorldPos(hand), direction);
            if (Vector3.Dot(Vector3.Normalize(WorldPos(tip) - WorldPos(hand)), direction) > 0.96f)
                break;
        }
    }

    private static void AimBlade(ArmatureInstance armature, Vector3 direction)
    {
        var forearm = FindNode(armature, "mixamorig:RightForeArm");
        var hand = FindNode(armature, "mixamorig:RightHand");
        var tip = FindNode(armature, "mixamorig:RightHandMiddle4") ?? hand;
        if (forearm == null || hand == null || tip == null || direction.LengthSquared() < 1e-6f)
            return;
        direction = Vector3.Normalize(direction);
        for (var i = 0; i < 10; i++)
        {
            RotateToward(hand, WorldPos(tip) - WorldPos(hand), direction);
            RotateToward(forearm, WorldPos(tip) - WorldPos(forearm), direction);
            if (Vector3.Dot(Vector3.Normalize(WorldPos(tip) - WorldPos(forearm)), direction) > 0.96f)
                break;
        }
    }

    private static void LockOffHandToHilt(ArmatureInstance armature)
    {
        var rightHand = FindNode(armature, "mixamorig:RightHand");
        var leftArm = FindNode(armature, "mixamorig:LeftArm");
        var leftForeArm = FindNode(armature, "mixamorig:LeftForeArm");
        if (rightHand == null || leftArm == null || leftForeArm == null)
            return;
        var hilt = WorldPos(rightHand);
        var blade = hilt - WorldPos(FindNode(armature, "mixamorig:RightForeArm") ?? rightHand);
        if (blade.LengthSquared() > 1e-6f)
            hilt -= Vector3.Normalize(blade) * 0.045f;
        var leftShoulder = FindNode(armature, "mixamorig:LeftShoulder");
        var leftHand = FindNode(armature, "mixamorig:LeftHand");
        if (leftShoulder != null)
            RotateToward(leftShoulder, WorldPos(leftArm) - WorldPos(leftShoulder), hilt - WorldPos(leftShoulder));
        if (leftHand == null)
            return;
        for (var i = 0; i < 16; i++)
        {
            RotateToward(leftForeArm, WorldPos(leftHand) - WorldPos(leftForeArm), hilt - WorldPos(leftForeArm));
            RotateToward(leftArm, WorldPos(leftHand) - WorldPos(leftArm), hilt - WorldPos(leftArm));
            if (Vector3.Distance(WorldPos(leftHand), hilt) < 0.03f)
                break;
        }
    }

    private static void RotateToward(NodeInstance node, Vector3 current, Vector3 desired)
    {
        if (current.LengthSquared() < 1e-8f || desired.LengthSquared() < 1e-8f)
            return;
        current = Vector3.Normalize(current);
        desired = Vector3.Normalize(desired);
        var axis = Vector3.Cross(current, desired);
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(current, desired), -1f, 1f));
        if (axis.LengthSquared() < 1e-8f || angle < 1e-4f)
            return;
        RotateNodeWorld(node, Vector3.Normalize(axis), angle);
    }

    private static void RotateNodeWorld(NodeInstance node, Vector3 axis, float radians)
    {
        if (node == null || MathF.Abs(radians) < 1e-5f)
            return;
        RefreshChain(node);
        var world = node.ModelMatrix;
        if (!Matrix4x4.Decompose(world, out var scale, out var rot, out var trans))
            return;
        var next = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, radians) * rot);
        var newWorld = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(next) * Matrix4x4.CreateTranslation(trans);
        var parent = node.VisualParent;
        if (parent == null)
        {
            node.LocalMatrix = newWorld;
            return;
        }
        RefreshChain(parent);
        if (!Matrix4x4.Invert(parent.ModelMatrix, out var invParent))
            return;
        node.LocalMatrix = newWorld * invParent;
    }

    private static Vector3 WorldPos(NodeInstance node)
    {
        if (node == null)
            return Vector3.Zero;
        RefreshChain(node);
        var m = node.ModelMatrix;
        return new Vector3(m.M41, m.M42, m.M43);
    }

    private static void RefreshArmature(ArmatureInstance armature)
    {
        foreach (var node in armature.LogicalNodes)
            RefreshChain(node);
    }

    private static void RefreshChain(NodeInstance node)
    {
        if (node == null)
            return;
        if (node.VisualParent != null)
            RefreshChain(node.VisualParent);
        node.LocalMatrix = node.LocalMatrix;
    }

    private static float Smooth(float u)
    {
        u = Math.Clamp(u, 0f, 1f);
        return u * u * (3f - 2f * u);
    }

    private static float Whip(float u)
    {
        u = Math.Clamp(u, 0f, 1f);
        return u * u * (3f - 2f * u) * 0.35f + u * 0.65f;
    }

    private static float Cushion(float v)
    {
        v = Math.Clamp(v, 0f, 1f);
        return 1f - (1f - v) * (1f - v);
    }

    private static void AddRotation(ArmatureInstance armature, string name, float x, float y, float z)
    {
        var node = FindNode(armature, name);
        if (node == null)
            return;
        var extra = Matrix4x4.CreateFromYawPitchRoll(y, x, z);
        node.LocalMatrix = extra * node.LocalMatrix;
    }

    private static void AddTranslation(ArmatureInstance armature, string name, float x, float y, float z)
    {
        var node = FindNode(armature, name);
        if (node == null)
            return;
        node.LocalMatrix = Matrix4x4.CreateTranslation(x, y, z) * node.LocalMatrix;
    }

    private static NodeInstance FindNode(ArmatureInstance armature, string name)
    {
        foreach (var candidate in armature.LogicalNodes)
        {
            if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        return null;
    }

    private static string Resolve(GltfModel model, string preferred, string fallback) =>
        model.ClipIndex.ContainsKey(preferred) ? preferred : fallback;

    private static string Resolve(GltfModel model, string preferred, string alternate, string fallback)
    {
        if (model.ClipIndex.ContainsKey(preferred))
            return preferred;
        if (model.ClipIndex.ContainsKey(alternate))
            return alternate;
        return fallback;
    }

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

    private static void ApplyIdoIdle(ArmatureInstance armature, int tick)
    {
        var breath = MathF.Sin(tick * 0.11f);
        // HD idle f14: chest open to the camera, wide left-right stance, both hands in front of the chest.
        AddTranslation(armature, "mixamorig:Hips", 0, -0.10f, 0);
        AddRotation(armature, "mixamorig:Spine", -0.04f + breath * 0.02f, 0, 0);
        AddRotation(armature, "mixamorig:Spine1", -0.02f, 0, 0);
        AddRotation(armature, "mixamorig:Spine2", -0.02f, 0, 0);
        OpenIdoChest(armature, -0.62f);
        AddRotation(armature, "mixamorig:Head", -0.28f + breath * 0.015f, 0.02f, 0);
        PlantWideStance(armature, 0.38f, 0.15f);
        ReadyElbows(armature, 1.05f);
        ApplyIdoIdleArms(armature);
    }

    private static void ApplyIdoIdleArms(ArmatureInstance armature)
    {
        var chest = WorldPos(FindNode(armature, "mixamorig:Spine2") ?? FindNode(armature, "mixamorig:Spine"));
        var hilt = chest + ChestFront(armature) * 0.20f + ScreenRight() * 0.06f + new Vector3(0f, -0.02f, 0f);
        SeatIdleGrip(armature, hilt, BladeUpOut(armature));
    }

    private static void SeatIdleGrip(ArmatureInstance armature, Vector3 hilt, Vector3 blade)
    {
        var rightPole = WorldPos(FindNode(armature, "mixamorig:RightShoulder")) + new Vector3(-0.18f, -0.04f, 0.16f);
        var leftPole = WorldPos(FindNode(armature, "mixamorig:LeftShoulder")) + new Vector3(0.18f, -0.04f, 0.16f);
        SolveHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand", hilt, rightPole);
        TwistKnucklesOut(armature, "mixamorig:RightForeArm", "mixamorig:RightHand", "mixamorig:RightHandMiddle4",
            Vector3.Normalize(ScreenRight() + ChestFront(armature) * 0.35f));
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", blade);
        SolveHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand", hilt, rightPole);
        var lower = LowerHiltTarget(armature, blade);
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand", lower, leftPole);
        TwistKnucklesOut(armature, "mixamorig:LeftForeArm", "mixamorig:LeftHand", "mixamorig:LeftHandMiddle4",
            Vector3.Normalize(ScreenRight() + ChestFront(armature) * 0.25f));
        AimWrist(armature, "mixamorig:LeftHand", "mixamorig:LeftHandMiddle4", blade);
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand", lower, leftPole);
        SolveHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand", hilt, rightPole);
        lower = LowerHiltTarget(armature, blade);
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand", lower, leftPole);
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", blade);
        lower = LowerHiltTarget(armature, blade);
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand", lower, leftPole);
        AimWrist(armature, "mixamorig:LeftHand", "mixamorig:LeftHandMiddle4", blade);
    }

    private static Vector3 LowerHiltTarget(ArmatureInstance armature, Vector3 blade)
    {
        var hand = FindNode(armature, "mixamorig:RightHand");
        var tip = FindNode(armature, "mixamorig:RightHandMiddle4") ?? hand;
        var palm = Vector3.Lerp(WorldPos(hand), WorldPos(tip), 0.45f);
        if (blade.LengthSquared() < 1e-6f)
            blade = Vector3.UnitY;
        var leftHand = FindNode(armature, "mixamorig:LeftHand");
        var leftTip = FindNode(armature, "mixamorig:LeftHandMiddle4") ?? leftHand;
        var leftPalm = Vector3.Lerp(WorldPos(leftHand), WorldPos(leftTip), 0.45f);
        var leftBone = WorldPos(leftHand);
        // Leather handle is ~0.39 mesh units; after the 0.70 weapon scale the
        // left fist sits about 0.16 model units down the handle from the right fist.
        var lowerPalm = palm - Vector3.Normalize(blade) * 0.16f;
        return lowerPalm - (leftPalm - leftBone);
    }

    private static void OpenIdoChest(ArmatureInstance armature, float yaw)
    {
        AddRotation(armature, "mixamorig:Hips", 0, yaw, 0);
        AddRotation(armature, "mixamorig:Spine", 0, yaw * 0.22f, 0);
        AddRotation(armature, "mixamorig:Spine1", 0, yaw * 0.10f, 0);
        AddRotation(armature, "mixamorig:Head", 0, -yaw * 0.78f, 0);
    }

    /// <summary>Model-space direction from the chest toward the foreground camera.</summary>
    private static Vector3 ChestFront(ArmatureInstance armature)
    {
        _ = armature;
        const float yaw = MathF.PI / 3f;
        // Inverse of the 60° view yaw: camera sits toward model (-sin, +cos) in XZ.
        return Vector3.Normalize(new Vector3(-MathF.Sin(yaw), 0.04f, MathF.Cos(yaw)));
    }

    private static Vector3 ScreenRight()
    {
        const float yaw = MathF.PI / 3f;
        return new Vector3(MathF.Cos(yaw), 0f, MathF.Sin(yaw));
    }

    private static Vector3 BladeUpOut(ArmatureInstance armature)
    {
        var front = ChestFront(armature);
        // HD idle/jump blade rises diagonally across the body, in front of the rear shoulder.
        return Vector3.Normalize(new Vector3(0f, 0.68f, 0f) + ScreenRight() * 0.70f + front * 0.05f);
    }

    private static void PlantWalkStride(ArmatureInstance armature, float swing)
    {
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        CameraPlane(hips, out var hipScreen, out var hipDepth);
        var reach = 0.22f + MathF.Abs(swing) * 0.10f;
        var leftLead = swing >= 0f;
        var leftScreen = hipScreen + (leftLead ? reach : -reach);
        var rightScreen = hipScreen + (leftLead ? -reach : reach);
        var leftY = leftLead ? 0.15f : 0.20f;
        var rightY = leftLead ? 0.20f : 0.15f;
        PlaceFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
            ModelFromCamera(leftScreen, hipDepth + 0.02f, leftY));
        PlaceFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot",
            ModelFromCamera(rightScreen, hipDepth + 0.02f, rightY));
        FlattenFoot(armature, "mixamorig:LeftFoot", "mixamorig:LeftToeBase");
        FlattenFoot(armature, "mixamorig:RightFoot", "mixamorig:RightToeBase");
    }

    private static void PlantScreenStance(ArmatureInstance armature, float halfWidth, float depthBias, float groundY)
    {
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        CameraPlane(hips, out var hipScreen, out var hipDepth);
        var leftFoot = WorldPos(FindNode(armature, "mixamorig:LeftFoot"));
        var rightFoot = WorldPos(FindNode(armature, "mixamorig:RightFoot"));
        CameraPlane(leftFoot, out var leftScreen, out _);
        CameraPlane(rightFoot, out var rightScreen, out _);
        var leftTargetScreen = leftScreen <= rightScreen ? hipScreen - halfWidth : hipScreen + halfWidth;
        var rightTargetScreen = leftScreen <= rightScreen ? hipScreen + halfWidth : hipScreen - halfWidth;
        var depth = hipDepth + depthBias;
        PlaceFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
            ModelFromCamera(leftTargetScreen, depth, groundY));
        PlaceFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot",
            ModelFromCamera(rightTargetScreen, depth, groundY));
        FlattenFoot(armature, "mixamorig:LeftFoot", "mixamorig:LeftToeBase");
        FlattenFoot(armature, "mixamorig:RightFoot", "mixamorig:RightToeBase");
        PlaceFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
            ModelFromCamera(leftTargetScreen, depth, groundY));
        PlaceFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot",
            ModelFromCamera(rightTargetScreen, depth, groundY));
    }

    private static void CameraPlane(Vector3 model, out float screenX, out float depth)
    {
        const float yaw = MathF.PI / 3f;
        var cy = MathF.Cos(yaw);
        var sy = MathF.Sin(yaw);
        screenX = model.X * cy + model.Z * sy;
        depth = -model.X * sy + model.Z * cy;
    }

    private static Vector3 ModelFromCamera(float screenX, float depth, float y)
    {
        const float yaw = MathF.PI / 3f;
        var cy = MathF.Cos(yaw);
        var sy = MathF.Sin(yaw);
        return new Vector3(screenX * cy - depth * sy, y, screenX * sy + depth * cy);
    }

    private static void PlaceFoot(ArmatureInstance armature, string upLeg, string leg, string foot, Vector3 target)
    {
        var upNode = FindNode(armature, upLeg);
        var legNode = FindNode(armature, leg);
        var footNode = FindNode(armature, foot);
        if (upNode == null || legNode == null || footNode == null)
            return;
        for (var i = 0; i < 16; i++)
        {
            RotateToward(legNode, WorldPos(footNode) - WorldPos(legNode), target - WorldPos(legNode));
            RotateToward(upNode, WorldPos(footNode) - WorldPos(upNode), target - WorldPos(upNode));
            if (Vector3.Distance(WorldPos(footNode), target) < 0.02f)
                break;
        }
    }

    private static void ApplyIdoReadyArms(ArmatureInstance armature)
    {
        AddRotation(armature, "mixamorig:RightArm", 0.22f, 0.10f, -0.32f);
        AddRotation(armature, "mixamorig:RightForeArm", 0.40f, 0, 0);
        AddRotation(armature, "mixamorig:RightHand", 0.35f, 0.08f, -0.04f);
        AddRotation(armature, "mixamorig:LeftArm", 0.16f, 0, 0.28f);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.30f, 0, 0);
        AddRotation(armature, "mixamorig:RightShoulder", 0.18f, -0.42f, -0.42f);
        AddRotation(armature, "mixamorig:RightArm", -0.42f, -0.48f, -0.92f);
        AddRotation(armature, "mixamorig:RightForeArm", 0.08f, 0, 0);
        AddRotation(armature, "mixamorig:RightHand", -1.45f, 0.08f, -0.35f);
        AddRotation(armature, "mixamorig:LeftArm", 0.22f, -0.78f, -0.95f);
        AddRotation(armature, "mixamorig:LeftForeArm", 1.05f, 0, 0);
        AddRotation(armature, "mixamorig:LeftShoulder", 0.10f, -0.12f, -0.08f);
    }

    private static void ApplyIdoWalk(ArmatureInstance armature, int tick)
    {
        var phase = tick * 0.18f;
        var swing = MathF.Sin(phase);
        OpenIdoChest(armature, -0.46f);
        AddRotation(armature, "mixamorig:Hips", 0.02f, swing * 0.05f, 0);
        AddRotation(armature, "mixamorig:Spine", -0.02f, swing * 0.06f, 0);
        AddTranslation(armature, "mixamorig:Hips", 0, -0.06f + MathF.Abs(swing) * 0.015f, 0);
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        var reach = 0.16f + MathF.Abs(swing) * 0.10f;
        var leftLead = swing >= 0f;
        SolveFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
            new Vector3(hips.X + 0.28f, leftLead ? 0.15f : 0.17f, hips.Z + (leftLead ? reach : -reach * 0.35f)));
        SolveFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot",
            new Vector3(hips.X - 0.28f, leftLead ? 0.17f : 0.15f, hips.Z + (leftLead ? -reach * 0.35f : reach)));
        FlattenFoot(armature, "mixamorig:LeftFoot", "mixamorig:LeftToeBase");
        FlattenFoot(armature, "mixamorig:RightFoot", "mixamorig:RightToeBase");
        var front = ChestFront(armature);
        var stride = ScreenRight();
        var blade = Vector3.Normalize(stride * 0.62f + new Vector3(0f, -0.70f, 0f) + front * 0.08f);
        var rightPole = WorldPos(FindNode(armature, "mixamorig:RightShoulder")) + new Vector3(-0.16f, -0.06f, 0.12f);
        var leftPole = WorldPos(FindNode(armature, "mixamorig:LeftShoulder")) + new Vector3(0.16f, -0.04f, 0.10f);
        SolveHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            hips + front * 0.16f + stride * 0.10f + new Vector3(0f, 0.06f, 0f), rightPole);
        TwistKnucklesOut(armature, "mixamorig:RightForeArm", "mixamorig:RightHand", "mixamorig:RightHandMiddle4", stride);
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", blade);
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand",
            hips + front * 0.18f - stride * 0.10f + new Vector3(0f, 0.18f + swing * 0.04f, 0f), leftPole);
        AddRotation(armature, "mixamorig:Head", -0.28f, 0.02f, 0);
    }

    private static void ApplyIdoRun(ArmatureInstance armature, int tick)
    {
        var phase = tick * 0.32f + 1.15f;
        var swing = MathF.Sin(phase);
        OpenIdoChest(armature, -0.52f);
        AddRotation(armature, "mixamorig:Hips", 0.06f, 0, 0);
        AddRotation(armature, "mixamorig:Spine", 0.34f, swing * 0.05f, 0);
        AddRotation(armature, "mixamorig:Spine1", 0.06f, 0, 0);
        AddRotation(armature, "mixamorig:Head", -0.70f, 0.02f, 0);
        AddTranslation(armature, "mixamorig:Hips", 0, 0, 0.04f);
        AddTranslation(armature, "mixamorig:Hips", 0, -0.04f + MathF.Abs(swing) * 0.025f, 0.02f);
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        CameraPlane(hips, out var hipScreen, out var hipDepth);
        var reach = 0.18f + MathF.Abs(swing) * 0.12f;
        SolveFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
            ModelFromCamera(hipScreen + (swing >= 0f ? reach : -reach), hipDepth + 0.03f, swing >= 0f ? 0.16f : 0.22f));
        SolveFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot",
            ModelFromCamera(hipScreen + (swing >= 0f ? -reach : reach), hipDepth + 0.03f, swing >= 0f ? 0.22f : 0.16f));
        var blade = new Vector3(0.12f, 0.62f, 0.72f);
        var rightPole = WorldPos(FindNode(armature, "mixamorig:RightShoulder")) + new Vector3(-0.16f, 0.02f, 0.14f);
        var leftPole = WorldPos(FindNode(armature, "mixamorig:LeftShoulder")) + new Vector3(0.18f, -0.02f, 0.08f);
        SolveHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            hips + new Vector3(-0.16f, 0.32f, 0.28f), rightPole);
        TwistKnucklesOut(armature, "mixamorig:RightForeArm", "mixamorig:RightHand", "mixamorig:RightHandMiddle4",
            Vector3.Normalize(blade));
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", blade);
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand",
            hips + new Vector3(0.20f, 0.22f - swing * 0.06f, -0.10f + swing * 0.08f), leftPole);
    }

    private static void ApplyIdoJump(ArmatureInstance armature, ActorSnapshot actor, float t, int tick)
    {
        ApplyIdoIdle(armature, tick);
        var tuck = actor.State == FighterState.Crouching ? 0.55f : 1f;
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        CameraPlane(hips, out var hipScreen, out var hipDepth);
        AddTranslation(armature, "mixamorig:Hips", 0, 0.18f * tuck, 0);
        SolveFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
            ModelFromCamera(hipScreen - 0.16f, hipDepth + 0.10f, 0.52f * tuck + 0.15f * (1f - tuck)));
        SolveFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot",
            ModelFromCamera(hipScreen + 0.14f, hipDepth - 0.08f, 0.44f * tuck + 0.15f * (1f - tuck)));
        AddRotation(armature, "mixamorig:Spine", -0.08f, 0, 0);
        AddRotation(armature, "mixamorig:Head", -0.22f, 0.02f, 0);
        ApplyIdoIdleArms(armature);
        _ = t;
    }

    private static void ApplyIdoJumpAttack(ArmatureInstance armature, ActorSnapshot actor, float t)
    {
        var drive = Math.Clamp(t, 0f, 1f);
        AddRotation(armature, "mixamorig:Hips", 0.12f, 0, 0);
        AddRotation(armature, "mixamorig:Spine", 0.22f, 0.08f, 0);
        AddRotation(armature, "mixamorig:Head", 0.06f, 0.04f, 0);
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        CameraPlane(hips, out var hipScreen, out var hipDepth);
        SolveFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
            ModelFromCamera(hipScreen - 0.14f, hipDepth + 0.08f, 0.42f));
        SolveFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot",
            ModelFromCamera(hipScreen + 0.12f, hipDepth - 0.06f, 0.34f));
        var blade = new Vector3(0.08f, 0.48f, 0.86f);
        SeatIdleGrip(armature, hips + new Vector3(-0.08f, 0.38f, 0.24f), blade);
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", blade);
        _ = actor;
        _ = drive;
    }

    private static void ApplyIdoPlunge(ArmatureInstance armature, ActorSnapshot actor, float t)
    {
        ApplyIdoJumpAttack(armature, actor, t);
        AddRotation(armature, "mixamorig:Hips", 0.20f, 0, 0);
        AddRotation(armature, "mixamorig:Spine", 0.42f, 0.04f, 0);
        AddRotation(armature, "mixamorig:Spine1", 0.18f, 0, 0);
        AddRotation(armature, "mixamorig:Head", 0.24f, 0.02f, 0);
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        var blade = Vector3.Normalize(new Vector3(0.06f, -0.90f, 0.28f));
        SeatIdleGrip(armature, hips + new Vector3(-0.06f, 0.08f, 0.20f), blade);
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", blade);
    }

    private static void ApplyPlunge(ArmatureInstance armature, ActorSnapshot actor, float t, int tick)
    {
        ApplyAttack(armature, actor, t, tick);
        AddRotation(armature, "mixamorig:Hips", 0.16f, 0, 0);
        AddRotation(armature, "mixamorig:Spine", 0.40f, 0, 0);
        AddRotation(armature, "mixamorig:Spine1", 0.16f, 0, 0);
        AddRotation(armature, "mixamorig:Head", 0.20f, 0, 0);
        AddRotation(armature, "mixamorig:RightArm", 0.55f, 0.10f, -0.20f);
        AddRotation(armature, "mixamorig:RightForeArm", 0.25f, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", 0.40f, -0.08f, 0.18f);
    }

    private static void ApplyIdoMagic(ArmatureInstance armature, int tick)
    {
        var pulse = MathF.Sin(tick * 0.16f) * 0.04f;
        AddTranslation(armature, "mixamorig:Hips", 0, -0.06f, 0);
        AddRotation(armature, "mixamorig:Spine", -0.02f + pulse, 0, 0);
        OpenIdoChest(armature, -0.74f);
        AddTranslation(armature, "mixamorig:Hips", 0, -0.06f, 0);
        PlantWideStance(armature, 0.40f, 0.15f);
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        var head = WorldPos(FindNode(armature, "mixamorig:Head"));
        var front = ChestFront(armature);
        var stride = ScreenRight();
        var swordHand = hips + front * 0.18f - stride * 0.22f + new Vector3(0f, -0.08f, 0f);
        var blade = Vector3.Normalize(new Vector3(0f, -0.62f, 0f) - stride * 0.55f + front * 0.12f);
        var rightPole = WorldPos(FindNode(armature, "mixamorig:RightShoulder")) + new Vector3(-0.16f, -0.08f, 0.12f);
        var leftPole = WorldPos(FindNode(armature, "mixamorig:LeftShoulder")) + new Vector3(0.16f, 0.10f, 0.10f);
        SolveHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand", swordHand, rightPole);
        SolveHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            new Vector3(swordHand.X, hips.Y + 0.08f, swordHand.Z), rightPole);
        TwistKnucklesOut(armature, "mixamorig:RightForeArm", "mixamorig:RightHand", "mixamorig:RightHandMiddle4", stride);
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", blade);
        PlaceHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            hips + front * 0.16f - stride * 0.24f + new Vector3(0f, 0.02f, 0f));
        PlaceHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            hips + front * 0.16f - stride * 0.24f + new Vector3(0f, 0.02f, 0f));
        ClampElbowHinge(armature, "mixamorig:RightForeArm", "mixamorig:RightArm", "mixamorig:RightHand");
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", blade);
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand",
            head + stride * 0.22f + front * 0.10f + new Vector3(0f, 0.04f, 0f), leftPole);
        AddRotation(armature, "mixamorig:Head", -0.38f, 0.02f, 0);
    }

    private static void ApplyIdoHurt(ArmatureInstance armature, int tick)
    {
        AddRotation(armature, "mixamorig:Hips", -0.04f, 0.12f, 0);
        AddRotation(armature, "mixamorig:Spine", -0.22f, 0.24f, 0.08f);
        AddRotation(armature, "mixamorig:Head", -0.32f, 0.16f, 0);
        OpenIdoChest(armature, -0.62f);
        PlantWideStance(armature, 0.30f, 0.15f);
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        var front = ChestFront(armature);
        var stride = ScreenRight();
        var rightPole = WorldPos(FindNode(armature, "mixamorig:RightShoulder")) + new Vector3(-0.16f, -0.04f, 0.10f);
        var leftPole = WorldPos(FindNode(armature, "mixamorig:LeftShoulder")) + new Vector3(0.22f, 0.08f, 0.04f);
        SolveHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            hips + front * 0.16f - stride * 0.08f + new Vector3(0f, 0.10f, 0f), rightPole);
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4",
            Vector3.Normalize(new Vector3(0f, -0.35f, 0f) - stride * 0.4f));
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand",
            hips + stride * 0.28f + new Vector3(0f, 0.28f, 0f), leftPole);
        _ = tick;
    }

    private static void ApplyIdoDash(ArmatureInstance armature, int tick)
    {
        var swing = MathF.Sin(tick * 0.38f + 1.05f);
        AddRotation(armature, "mixamorig:Hips", 0.12f, 0, 0);
        AddRotation(armature, "mixamorig:Spine", 0.42f, 0.04f, 0);
        AddRotation(armature, "mixamorig:Spine1", 0.08f, 0, 0);
        AddRotation(armature, "mixamorig:Head", -0.48f, 0.02f, 0);
        AddTranslation(armature, "mixamorig:Hips", 0, -0.06f, 0.03f);
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        CameraPlane(hips, out var hipScreen, out var hipDepth);
        SolveFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
            ModelFromCamera(hipScreen + swing * 0.16f, hipDepth + 0.03f, 0.16f));
        SolveFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot",
            ModelFromCamera(hipScreen - swing * 0.16f, hipDepth + 0.03f, 0.16f));
    }

    private static void ApplyIdoDashArms(ArmatureInstance armature)
    {
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        var rightPole = WorldPos(FindNode(armature, "mixamorig:RightShoulder")) + new Vector3(-0.16f, -0.04f, 0.10f);
        var leftPole = WorldPos(FindNode(armature, "mixamorig:LeftShoulder")) + new Vector3(0.16f, 0.02f, 0.12f);
        SolveHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            hips + new Vector3(-0.16f, 0.22f, 0.08f), rightPole);
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", new Vector3(-0.18f, -0.72f, -0.55f));
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand",
            hips + new Vector3(0.12f, 0.34f, 0.18f), leftPole);
    }

    private static void ApplyIdoSlash(ArmatureInstance armature, ActorSnapshot actor, float normalized, int tick)
    {
        var t = ContactAlignedTime(actor, normalized);
        SlashPose(t, out var wind, out _, out var slash, out _);
        AddTranslation(armature, "mixamorig:Hips", 0, -0.08f - 0.02f * slash, 0.02f * slash);
        OpenIdoChest(armature, -0.42f + 0.18f * slash);
        AddRotation(armature, "mixamorig:Spine", 0.04f * slash, -0.28f * wind + 0.22f * slash, 0);
        AddRotation(armature, "mixamorig:Head", -0.12f, 0.06f * slash, 0);
        PlantWideStance(armature, 0.48f + 0.03f * slash, 0.15f);
        ReadyElbows(armature, 0.95f);
        SeatIdoSlashGrip(armature, actor, normalized);
        _ = tick;
    }

    private static void SeatIdoSlashGrip(ArmatureInstance armature, ActorSnapshot actor, float normalized)
    {
        var t = ContactAlignedTime(actor, normalized);
        SlashPose(t, out var wind, out var mid, out var slash, out var follow);
        var chest = WorldPos(FindNode(armature, "mixamorig:Spine2") ?? FindNode(armature, "mixamorig:Spine"));
        var front = ChestFront(armature);
        var stride = ScreenRight();
        var hilt = chest
            + front * (0.08f - 0.38f * wind + 0.22f * slash + 0.10f * follow)
            + new Vector3(0.20f * slash + 0.12f * follow, 0f, 0f)
            + stride * (-0.18f * wind + 0.12f * slash)
            + new Vector3(0f, 0.08f * wind - 0.04f, 0f);
        var blade = wind > 0.45f
            ? Vector3.Normalize(new Vector3(-0.55f, 0.42f, -1.45f))
            : Vector3.Normalize(
                new Vector3(0f, 0.08f * mid + 0.02f * slash, 0f)
                + stride * (0.85f * slash + 0.70f * follow)
                + front * (0.75f * slash + 0.55f * follow)
                + new Vector3(0.05f, 0.00f, 1.15f * Math.Max(slash, follow)));
        SeatIdleGrip(armature, hilt, blade);
        AimWrist(armature, "mixamorig:RightHand", "mixamorig:RightHandMiddle4", blade);
        var lower = LowerHiltTarget(armature, blade);
        var leftPole = WorldPos(FindNode(armature, "mixamorig:LeftShoulder")) + new Vector3(0.16f, -0.02f, 0.12f);
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand", lower, leftPole);
        AimWrist(armature, "mixamorig:LeftHand", "mixamorig:LeftHandMiddle4", blade);
        lower = LowerHiltTarget(armature, blade);
        SolveHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand", lower, leftPole);
    }

    private static void ApplyIdoGetUp(ArmatureInstance armature, ActorSnapshot actor, float t, int tick)
    {
        t = Math.Clamp(t, 0f, 1f);
        if (t < 0.45f)
        {
            ApplySleep(armature, actor, tick, 1f - t / 0.45f * 0.25f);
            AddRotation(armature, "mixamorig:Hips", -0.45f * (t / 0.45f), 0, 0);
            AddRotation(armature, "mixamorig:LeftUpLeg", -0.40f, 0, 0);
            AddRotation(armature, "mixamorig:RightUpLeg", -0.30f, 0, 0);
            return;
        }

        var rise = (t - 0.45f) / 0.55f;
        ApplyIdoIdle(armature, tick);
        AddRotation(armature, "mixamorig:Hips", 0.28f * (1f - rise), 0, 0);
        AddRotation(armature, "mixamorig:Spine", 0.22f * (1f - rise), 0, 0);
        PlantWideStance(armature, 0.32f, 0.15f);
        ApplyIdoIdleArms(armature);
    }

    private static void ApplyVillagerCry(ArmatureInstance armature, int tick)
    {
        var heave = MathF.Sin(tick * 0.28f);
        // Arcade collapse f610: kneel on the dirt, torso hunched, hands covering the face.
        AddTranslation(armature, "mixamorig:Hips", 0, -0.48f, 0.02f);
        AddRotation(armature, "mixamorig:Hips", 0.06f, 0.06f, 0);
        AddRotation(armature, "mixamorig:Spine", 0.08f + heave * 0.04f, 0.03f, 0);
        AddRotation(armature, "mixamorig:Spine1", 0.04f + heave * 0.03f, 0, 0);
        AddRotation(armature, "mixamorig:Spine2", 0.02f + heave * 0.02f, 0, 0);
        AddRotation(armature, "mixamorig:Neck", 0.06f, 0, 0);
        AddRotation(armature, "mixamorig:Head", 0.14f + heave * 0.03f, 0.05f, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", -1.52f, 0.06f, 0.16f);
        AddRotation(armature, "mixamorig:RightUpLeg", -1.46f, -0.04f, -0.14f);
        AddRotation(armature, "mixamorig:LeftLeg", 1.82f, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 1.76f, 0, 0);
        AddRotation(armature, "mixamorig:LeftFoot", -0.12f, 0, 0);
        AddRotation(armature, "mixamorig:RightFoot", -0.10f, 0, 0);
        AddRotation(armature, "mixamorig:LeftShoulder", 0.18f + heave * 0.08f, 0.10f, 0.12f);
        AddRotation(armature, "mixamorig:RightShoulder", 0.18f + heave * 0.08f, -0.10f, -0.12f);
        AddRotation(armature, "mixamorig:LeftArm", 0.20f, 0.35f, 0.28f);
        AddRotation(armature, "mixamorig:RightArm", 0.20f, -0.35f, -0.28f);
        AddRotation(armature, "mixamorig:LeftForeArm", 1.45f, 0.10f, 0);
        AddRotation(armature, "mixamorig:RightForeArm", 1.45f, -0.10f, 0);
        var head = WorldPos(FindNode(armature, "mixamorig:Head"));
        PlaceHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand",
            head + new Vector3(0.10f, -0.06f, 0.08f));
        PlaceHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            head + new Vector3(-0.10f, -0.08f, 0.08f));
        AddRotation(armature, "mixamorig:LeftHand", 0.35f, 0.22f, 0);
        AddRotation(armature, "mixamorig:RightHand", 0.35f, -0.22f, 0);
    }

    private static void ApplyVillagerFlee(ArmatureInstance armature, int tick)
    {
        var phase = tick * 0.46f + 0.85f;
        var swing = MathF.Sin(phase);
        var panic = MathF.Sin(tick * 0.62f);
        AddRotation(armature, "mixamorig:Hips", 0.12f, swing * 0.06f, 0);
        AddRotation(armature, "mixamorig:Spine", 0.40f, panic * 0.06f, 0);
        AddRotation(armature, "mixamorig:Spine1", 0.08f, 0, 0);
        AddRotation(armature, "mixamorig:Head", -0.28f, panic * 0.10f, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.06f + swing * 0.34f, 0, 0.06f);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.02f - swing * 0.34f, 0, -0.06f);
        AddRotation(armature, "mixamorig:LeftLeg", 0.22f + MathF.Max(0f, -swing) * 0.24f, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 0.20f + MathF.Max(0f, swing) * 0.24f, 0, 0);
        AddRotation(armature, "mixamorig:LeftShoulder", 0.04f, 0.04f, 0.06f);
        AddRotation(armature, "mixamorig:RightShoulder", 0.04f, -0.04f, -0.06f);
        AddRotation(armature, "mixamorig:LeftArm", 0.28f, 0.08f, 0.14f);
        AddRotation(armature, "mixamorig:RightArm", 0.26f, -0.08f, -0.14f);
        AddRotation(armature, "mixamorig:LeftForeArm", 1.00f, 0, 0);
        AddRotation(armature, "mixamorig:RightForeArm", 1.02f, 0, 0);
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        PlaceHand(armature, "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand",
            hips + new Vector3(0.18f, 0.26f + swing * 0.05f, 0.28f - swing * 0.08f));
        PlaceHand(armature, "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            hips + new Vector3(-0.16f, 0.16f - swing * 0.05f, 0.34f + swing * 0.08f));
        AddTranslation(armature, "mixamorig:Hips", 0, -0.04f + MathF.Abs(swing) * 0.03f, 0.02f);
    }

    private static void ApplyVillagerPlead(ArmatureInstance armature, ActorSnapshot actor, int tick)
    {
        var sway = MathF.Sin(tick * 0.12f);
        AddTranslation(armature, "mixamorig:Hips", 0, -0.52f, 0.04f);
        AddRotation(armature, "mixamorig:Hips", 0.35f, 0, 0);
        AddRotation(armature, "mixamorig:Spine", 0.28f, sway * 0.06f, 0);
        AddRotation(armature, "mixamorig:Head", 0.18f, 0.10f + sway * 0.05f, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", -1.35f, 0, 0.42f);
        AddRotation(armature, "mixamorig:RightUpLeg", -1.22f, 0, -0.62f);
        AddRotation(armature, "mixamorig:LeftLeg", 1.55f, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 1.42f, 0, 0);
        AddRotation(armature, "mixamorig:RightArm", 0.15f, -0.35f, -1.05f);
        AddRotation(armature, "mixamorig:RightForeArm", 0.18f, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", 0.25f, 0.28f, 0.55f);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.55f, 0, 0);
        _ = actor;
    }

    private static void ApplyChickenGait(ArmatureInstance armature, int tick, bool run)
    {
        var phase = tick * (run ? 0.34f : 0.22f);
        var swing = MathF.Sin(phase);
        var bob = MathF.Abs(swing);
        AddRotation(armature, "mixamorig:Hips", 0.12f, swing * 0.10f, 0);
        AddRotation(armature, "mixamorig:Spine", 0.10f + bob * 0.06f, 0, 0);
        AddRotation(armature, "mixamorig:Neck", 0.18f + bob * 0.12f, 0, 0);
        AddRotation(armature, "mixamorig:Head", bob * 0.16f, swing * 0.08f, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", swing * 0.55f, 0, 0.08f);
        AddRotation(armature, "mixamorig:RightUpLeg", -swing * 0.55f, 0, -0.08f);
        AddRotation(armature, "mixamorig:LeftLeg", MathF.Max(0f, -swing) * 0.45f, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", MathF.Max(0f, swing) * 0.45f, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", 0.20f, 0, 0.45f + swing * 0.12f);
        AddRotation(armature, "mixamorig:RightArm", 0.20f, 0, -0.45f - swing * 0.12f);
        AddTranslation(armature, "mixamorig:Hips", 0, bob * 0.04f, 0);
        AddRotation(armature, "mixamorig:Spine2", 0, -swing * 0.18f, 0);
    }

    private static void ApplyChickenJump(ArmatureInstance armature, float t, int tick)
    {
        ApplyChickenGait(armature, tick, false);
        var tuck = MathF.Sin(Math.Clamp(t, 0f, 1f) * MathF.PI);
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.55f * tuck, 0, 0);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.45f * tuck, 0, 0);
        AddRotation(armature, "mixamorig:LeftLeg", 0.85f * tuck, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 0.75f * tuck, 0, 0);
        AddRotation(armature, "mixamorig:Spine", -0.12f * tuck, 0, 0);
        AddRotation(armature, "mixamorig:Neck", -0.18f * tuck, 0, 0);
        AddTranslation(armature, "mixamorig:Hips", 0, 0.06f * tuck, 0);
    }

    private static void ApplyChickenSpin(ArmatureInstance armature, float t, int tick)
    {
        var whip = MathF.Sin(Math.Clamp(t, 0f, 1f) * MathF.PI);
        var pivot = MathF.Sin(t * MathF.PI * 2f);
        // Body yaw comes from ExtraYaw; this pose leans into the spin and whips the tail feathers.
        AddRotation(armature, "mixamorig:Hips", 0.22f, 0.55f * whip, 0.28f * whip);
        AddRotation(armature, "mixamorig:Spine", 0.28f, 0.85f * whip, 0.32f);
        AddRotation(armature, "mixamorig:Spine1", 0.12f, 0.62f * whip, 0.10f);
        AddRotation(armature, "mixamorig:Spine2", 0.08f, -1.35f * whip, 0.12f);
        AddRotation(armature, "mixamorig:Neck", 0.18f, -0.42f * whip, 0);
        AddRotation(armature, "mixamorig:Head", 0.12f, -0.48f * whip, 0);
        AddRotation(armature, "mixamorig:LeftUpLeg", -0.22f + pivot * 0.18f, 0.28f, 0.28f);
        AddRotation(armature, "mixamorig:RightUpLeg", -0.18f - pivot * 0.18f, -0.32f, -0.26f);
        AddRotation(armature, "mixamorig:LeftLeg", 0.38f, 0, 0);
        AddRotation(armature, "mixamorig:RightLeg", 0.34f, 0, 0);
        AddRotation(armature, "mixamorig:LeftArm", 0.35f, 0.40f, 0.95f);
        AddRotation(armature, "mixamorig:RightArm", 0.35f, -0.40f, -0.95f);
        AddRotation(armature, "mixamorig:LeftForeArm", 0.25f, 0, 0);
        AddRotation(armature, "mixamorig:RightForeArm", 0.25f, 0, 0);
        AddTranslation(armature, "mixamorig:Hips", 0, -0.10f, 0);
        _ = tick;
    }

    private enum AttackStyle
    {
        Forehand, Backhand, Overhead, JumpSlash, DashLunge, Kick, Throw,
        HammerSmash, HammerSweep, ClubBash, AxeCleave
    }
}
