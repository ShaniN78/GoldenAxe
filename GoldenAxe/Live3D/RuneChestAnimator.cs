using System;
using System.Collections.Generic;
using System.Numerics;
using SharpGLTF.Runtime;
using SharpGLTF.Transforms;

namespace GoldenAxe;

/// <summary>Poses the rune chest armature from the baked Closed / Open / Opened clips.</summary>
internal sealed class RuneChestAnimator
{
    private readonly GltfModel m_model;
    private readonly SceneInstance m_instance;

    public RuneChestAnimator(GltfModel model)
    {
        m_model = model ?? throw new ArgumentNullException(nameof(model));
        m_instance = model.Template.CreateInstance();
    }

    public SceneInstance Instance => m_instance;

    public void Apply(string clip, float time)
    {
        var name = clip ?? RunePuzzleDirector.ClosedClip;
        if (!m_model.ClipIndex.TryGetValue(name, out var track))
            track = m_model.ClipIndex.GetValueOrDefault(RunePuzzleDirector.ClosedClip);
        var duration = Math.Max(0.0001f, m_model.ClipDuration.GetValueOrDefault(name, 0.033f));
        var looped = !string.Equals(name, RunePuzzleDirector.OpenClip, StringComparison.OrdinalIgnoreCase);
        var sample = string.Equals(name, RunePuzzleDirector.OpenClip, StringComparison.OrdinalIgnoreCase)
            ? Math.Clamp(time, 0f, duration)
            : 0f;
        m_instance.Armature.SetAnimationFrame(track, sample, looped);
        Refresh(m_instance.Armature);
    }

    public IReadOnlyList<Matrix4x4> Bones() => MixamoAnimator.SkinMatrices(m_instance);

    public Vector3 LidWorld() => MixamoAnimator.JointPosition(m_instance, "ChestLid");

    private static void Refresh(ArmatureInstance armature)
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
}
