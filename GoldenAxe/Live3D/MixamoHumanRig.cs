using System;
using System.Numerics;
using SharpGLTF.Runtime;
using SharpGLTF.Transforms;

namespace GoldenAxe;

internal static partial class MixamoAnimator
{
    // ido.glb rest-pose probes: limb local +Y is axial twist (child does not
    // translate). Elbow and knee flexion is local +X. Elbow +X swings the hand
    // toward +Z (forward). Knee +X swings the foot toward -Z (backward).
    private const float ElbowFlexMin = 0.09f;
    private const float ElbowFlexMax = 2.27f;
    private const float KneeFlexMin = 0.02f;
    private const float KneeFlexMax = 2.35f;

    public static float SignedElbowFlex(SceneInstance instance, string arm, string forearm, string hand)
    {
        var upper = JointPosition(instance, forearm) - JointPosition(instance, arm);
        var lower = JointPosition(instance, hand) - JointPosition(instance, forearm);
        var axis = LocalAxis(instance, forearm, Vector3.UnitX);
        return SignedBend(upper, lower, axis);
    }

    public static float SignedKneeFlex(SceneInstance instance, string upLeg, string leg, string foot)
    {
        var thigh = JointPosition(instance, leg) - JointPosition(instance, upLeg);
        var shin = JointPosition(instance, foot) - JointPosition(instance, leg);
        var axis = LocalAxis(instance, leg, Vector3.UnitX);
        return SignedBend(thigh, shin, axis);
    }

    private static Vector3 LocalAxis(SceneInstance instance, string name, Vector3 local)
    {
        var matrix = JointWorld(instance, name);
        if (matrix == null)
            return local;
        var axis = Vector3.TransformNormal(local, matrix.Value);
        return axis.LengthSquared() < 1e-8f ? local : Vector3.Normalize(axis);
    }

    private static float SignedBend(Vector3 proximal, Vector3 distal, Vector3 axis)
    {
        if (proximal.LengthSquared() < 1e-8f || distal.LengthSquared() < 1e-8f)
            return 0f;
        proximal = Vector3.Normalize(proximal);
        distal = Vector3.Normalize(distal);
        var cross = Vector3.Cross(proximal, distal);
        var sin = Vector3.Dot(cross, axis);
        var cos = Vector3.Dot(proximal, distal);
        return MathF.Atan2(sin, cos);
    }

    private static void FlexHinge(ArmatureInstance armature, string bone, float radians) =>
        AddRotation(armature, bone, radians, 0f, 0f);

    private static void TwistBone(ArmatureInstance armature, string bone, float radians) =>
        AddRotation(armature, bone, 0f, radians, 0f);

    private static void SolveHand(ArmatureInstance armature, string arm, string forearm, string hand,
        Vector3 target, Vector3 pole)
    {
        var armNode = FindNode(armature, arm);
        var foreNode = FindNode(armature, forearm);
        var handNode = FindNode(armature, hand);
        if (armNode == null || foreNode == null || handNode == null)
            return;

        KeepShoulderOutside(armature, arm);
        for (var i = 0; i < 24; i++)
        {
            RotateToward(armNode, WorldPos(handNode) - WorldPos(armNode), target - WorldPos(armNode));
            FlexElbowToward(armature, forearm, hand, target);
            ClampElbowHinge(armature, forearm, arm, hand);
            if (Vector3.Distance(WorldPos(handNode), target) < 0.025f)
                break;
        }
        KeepShoulderOutside(armature, arm);
        for (var i = 0; i < 12; i++)
        {
            RotateToward(armNode, WorldPos(handNode) - WorldPos(armNode), target - WorldPos(armNode));
            FlexElbowToward(armature, forearm, hand, target);
            if (Vector3.Distance(WorldPos(handNode), target) < 0.025f)
                break;
        }
        _ = pole;
    }

    private static Vector3 TwoBoneElbow(Vector3 shoulder, Vector3 target, Vector3 pole, float upperLen, float lowerLen)
    {
        var toTarget = target - shoulder;
        var dist = Math.Clamp(toTarget.Length(), MathF.Abs(upperLen - lowerLen) + 0.02f, upperLen + lowerLen - 0.02f);
        var dir = toTarget.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(toTarget);
        var cosA = Math.Clamp((upperLen * upperLen + dist * dist - lowerLen * lowerLen) / (2f * upperLen * dist), -1f, 1f);
        var sinA = MathF.Sqrt(Math.Max(0f, 1f - cosA * cosA));
        var poleDir = pole - shoulder;
        var bend = Vector3.Cross(Vector3.Cross(dir, poleDir), dir);
        if (bend.LengthSquared() < 1e-8f)
            bend = Vector3.Cross(dir, Vector3.UnitY);
        bend = Vector3.Normalize(bend);
        return shoulder + dir * (cosA * upperLen) + bend * (sinA * upperLen);
    }

    private static void AimUpperArm(NodeInstance armNode, NodeInstance foreNode, Vector3 target, Vector3 pole)
    {
        var shoulder = WorldPos(armNode);
        var elbow = WorldPos(foreNode);
        var current = elbow - shoulder;
        var toTarget = target - shoulder;
        if (current.LengthSquared() < 1e-8f || toTarget.LengthSquared() < 1e-8f)
            return;
        var desired = Vector3.Normalize(toTarget);
        var poleDir = pole - shoulder;
        if (poleDir.LengthSquared() > 1e-8f)
        {
            var lifted = Vector3.Normalize(desired + Vector3.Normalize(poleDir) * 0.18f);
            desired = lifted;
        }
        RotateToward(armNode, current, desired);
    }

    private static void FlexElbowToward(ArmatureInstance armature, string forearm, string hand, Vector3 target)
    {
        var foreNode = FindNode(armature, forearm);
        var handNode = FindNode(armature, hand);
        if (foreNode == null || handNode == null)
            return;
        var best = Vector3.Distance(WorldPos(handNode), target);
        var applied = 0f;
        for (var step = 0; step < 14; step++)
        {
            FlexHinge(armature, forearm, 0.08f);
            applied += 0.08f;
            var plus = Vector3.Distance(WorldPos(handNode), target);
            if (plus + 0.001f < best)
            {
                best = plus;
                continue;
            }
            FlexHinge(armature, forearm, -0.08f);
            applied -= 0.08f;
            FlexHinge(armature, forearm, -0.06f);
            applied -= 0.06f;
            var minus = Vector3.Distance(WorldPos(handNode), target);
            if (minus + 0.001f < best && CurrentElbowFlex(armature, forearm) > 0.40f)
            {
                best = minus;
                continue;
            }
            FlexHinge(armature, forearm, 0.06f);
            applied += 0.06f;
            break;
        }
        _ = applied;
    }

    private static float CurrentElbowFlex(ArmatureInstance armature, string forearm)
    {
        var arm = forearm.Replace("ForeArm", "Arm");
        var hand = forearm.Replace("ForeArm", "Hand");
        var upper = WorldPos(FindNode(armature, forearm)) - WorldPos(FindNode(armature, arm));
        var lower = WorldPos(FindNode(armature, hand)) - WorldPos(FindNode(armature, forearm));
        var axis = LocalAxis(armature, forearm, Vector3.UnitX);
        return SignedBend(upper, lower, axis);
    }

    private static Vector3 LocalAxis(ArmatureInstance armature, string name, Vector3 local)
    {
        var node = FindNode(armature, name);
        if (node == null)
            return local;
        RefreshChain(node);
        var axis = Vector3.TransformNormal(local, node.ModelMatrix);
        return axis.LengthSquared() < 1e-8f ? local : Vector3.Normalize(axis);
    }

    private static void ClampElbowHinge(ArmatureInstance armature, string forearm, string arm, string hand)
    {
        for (var i = 0; i < 16; i++)
        {
            var flex = CurrentElbowFlex(armature, forearm);
            if (flex < ElbowFlexMin)
                FlexHinge(armature, forearm, 0.08f);
            else if (flex > ElbowFlexMax)
                FlexHinge(armature, forearm, -0.08f);
            else
                break;
        }
        _ = arm;
        _ = hand;
    }

    private static void KeepShoulderOutside(ArmatureInstance armature, string arm)
    {
        var spine = WorldPos(FindNode(armature, "mixamorig:Spine2") ?? FindNode(armature, "mixamorig:Spine"));
        var armNode = FindNode(armature, arm);
        if (armNode == null)
            return;
        var left = arm.Contains("Left", StringComparison.Ordinal);
        for (var i = 0; i < 10; i++)
        {
            var pos = WorldPos(armNode);
            var outside = left ? pos.X > spine.X + 0.10f : pos.X < spine.X - 0.10f;
            var inFront = pos.Z > spine.Z - 0.16f;
            if (outside && inFront)
                return;
            var shoulder = FindNode(armature, left ? "mixamorig:LeftShoulder" : "mixamorig:RightShoulder");
            var outward = left ? new Vector3(0.22f, 0.02f, 0.10f) : new Vector3(-0.22f, 0.02f, 0.10f);
            if (shoulder != null)
                RotateToward(shoulder, pos - WorldPos(shoulder), WorldPos(shoulder) + outward);
            RotateToward(armNode, WorldPos(FindNode(armature, arm.Replace("Arm", "ForeArm"))) - pos,
                pos + outward - WorldPos(armNode) + outward);
        }
    }

    private static void TwistKnucklesOut(ArmatureInstance armature, string forearm, string hand, string tip, Vector3 outward)
    {
        var handNode = FindNode(armature, hand);
        var tipNode = FindNode(armature, tip);
        if (handNode == null || tipNode == null || outward.LengthSquared() < 1e-8f)
            return;
        outward = Vector3.Normalize(outward);
        var best = float.NegativeInfinity;
        var bestTwist = 0f;
        for (var i = -8; i <= 8; i++)
        {
            var twist = i * 0.20f;
            TwistBone(armature, forearm, twist);
            var knuckles = WorldPos(tipNode) - WorldPos(handNode);
            var score = knuckles.LengthSquared() < 1e-8f ? -1f : Vector3.Dot(Vector3.Normalize(knuckles), outward);
            TwistBone(armature, forearm, -twist);
            if (score > best)
            {
                best = score;
                bestTwist = twist;
            }
        }
        TwistBone(armature, forearm, bestTwist);
    }

    private static void AimWrist(ArmatureInstance armature, string hand, string tip, Vector3 direction)
    {
        var handNode = FindNode(armature, hand);
        var tipNode = FindNode(armature, tip) ?? handNode;
        if (handNode == null || tipNode == null || direction.LengthSquared() < 1e-6f)
            return;
        direction = Vector3.Normalize(direction);
        var forearm = hand.Replace("Hand", "ForeArm");
        var best = float.NegativeInfinity;
        var bestTwist = 0f;
        for (var i = -10; i <= 10; i++)
        {
            var twist = i * 0.16f;
            TwistBone(armature, forearm, twist);
            var knuckles = WorldPos(tipNode) - WorldPos(handNode);
            var score = knuckles.LengthSquared() < 1e-8f ? -1f : Vector3.Dot(Vector3.Normalize(knuckles), direction);
            TwistBone(armature, forearm, -twist);
            if (score > best)
            {
                best = score;
                bestTwist = twist;
            }
        }
        TwistBone(armature, forearm, bestTwist);
        for (var i = 0; i < 12; i++)
        {
            RotateToward(handNode, WorldPos(tipNode) - WorldPos(handNode), direction);
            if (Vector3.Dot(Vector3.Normalize(WorldPos(tipNode) - WorldPos(handNode)), direction) > 0.94f)
                break;
        }
    }

    private static void SolveFoot(ArmatureInstance armature, string upLeg, string leg, string foot, Vector3 target)
    {
        var upNode = FindNode(armature, upLeg);
        var legNode = FindNode(armature, leg);
        var footNode = FindNode(armature, foot);
        if (upNode == null || legNode == null || footNode == null)
            return;
        var pole = WorldPos(upNode) + new Vector3(0f, -0.05f, 0.28f);
        for (var i = 0; i < 16; i++)
        {
            AimUpperArm(upNode, legNode, target, pole);
            FlexKneeToward(armature, leg, foot, target);
            if (Vector3.Distance(WorldPos(footNode), target) < 0.025f)
                break;
        }
        ClampKneeHinge(armature, leg);
    }

    private static void FlexKneeToward(ArmatureInstance armature, string leg, string foot, Vector3 target)
    {
        var footNode = FindNode(armature, foot);
        if (footNode == null)
            return;
        var best = Vector3.Distance(WorldPos(footNode), target);
        for (var step = 0; step < 14; step++)
        {
            FlexHinge(armature, leg, 0.07f);
            var plus = Vector3.Distance(WorldPos(footNode), target);
            if (plus + 0.001f < best)
            {
                best = plus;
                continue;
            }
            FlexHinge(armature, leg, -0.07f);
            FlexHinge(armature, leg, -0.05f);
            var minus = Vector3.Distance(WorldPos(footNode), target);
            if (minus + 0.001f < best && CurrentKneeFlex(armature, leg) > KneeFlexMin)
            {
                best = minus;
                continue;
            }
            FlexHinge(armature, leg, 0.05f);
            break;
        }
    }

    private static float CurrentKneeFlex(ArmatureInstance armature, string leg)
    {
        var up = leg.Replace("Leg", "UpLeg");
        var foot = leg.Replace("Leg", "Foot");
        var thigh = WorldPos(FindNode(armature, leg)) - WorldPos(FindNode(armature, up));
        var shin = WorldPos(FindNode(armature, foot)) - WorldPos(FindNode(armature, leg));
        return SignedBend(thigh, shin, LocalAxis(armature, leg, Vector3.UnitX));
    }

    private static void ClampKneeHinge(ArmatureInstance armature, string leg)
    {
        for (var i = 0; i < 16; i++)
        {
            var flex = CurrentKneeFlex(armature, leg);
            if (flex < KneeFlexMin)
                FlexHinge(armature, leg, 0.07f);
            else if (flex > KneeFlexMax)
                FlexHinge(armature, leg, -0.07f);
            else
                break;
        }
    }

    private static void PlantWideStance(ArmatureInstance armature, float halfWidth, float groundY)
    {
        var hips = WorldPos(FindNode(armature, "mixamorig:Hips"));
        // Athletic warrior base: feet spread on model X, both soles on the same
        // ground plane, knees tracking forward over the toes.
        var left = new Vector3(hips.X + halfWidth, groundY, hips.Z + 0.08f);
        var right = new Vector3(hips.X - halfWidth, groundY, hips.Z + 0.02f);
        SolveFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot", left);
        SolveFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot", right);
        FlattenFoot(armature, "mixamorig:LeftFoot", "mixamorig:LeftToeBase");
        FlattenFoot(armature, "mixamorig:RightFoot", "mixamorig:RightToeBase");
        SolveFoot(armature, "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot", left);
        SolveFoot(armature, "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot", right);
        ClampKneeHinge(armature, "mixamorig:LeftLeg");
        ClampKneeHinge(armature, "mixamorig:RightLeg");
    }

    private static void ReadyElbows(ArmatureInstance armature, float flex)
    {
        FlexHinge(armature, "mixamorig:LeftForeArm", flex);
        FlexHinge(armature, "mixamorig:RightForeArm", flex);
    }

    private static void EnforceIdoAnatomy(ArmatureInstance armature)
    {
        ClampElbowHinge(armature, "mixamorig:LeftForeArm", "mixamorig:LeftArm", "mixamorig:LeftHand");
        ClampElbowHinge(armature, "mixamorig:RightForeArm", "mixamorig:RightArm", "mixamorig:RightHand");
        ClampKneeHinge(armature, "mixamorig:LeftLeg");
        ClampKneeHinge(armature, "mixamorig:RightLeg");
        KeepShoulderOutside(armature, "mixamorig:LeftArm");
        KeepShoulderOutside(armature, "mixamorig:RightArm");
    }
}
