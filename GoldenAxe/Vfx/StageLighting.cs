using System;

namespace GoldenAxe;

/// <summary>Stage-aware ambient, key and rim colors for Live 3D and the HD composite.</summary>
internal readonly struct StageLighting
{
    public StageLighting(
        float ambientR, float ambientG, float ambientB,
        float sunR, float sunG, float sunB,
        float sunX, float sunY, float sunZ,
        float rimR, float rimG, float rimB, float rimStrength,
        float gradeR, float gradeG, float gradeB,
        float vignette, bool embers, bool dustMotes)
    {
        AmbientR = ambientR; AmbientG = ambientG; AmbientB = ambientB;
        SunR = sunR; SunG = sunG; SunB = sunB;
        SunX = sunX; SunY = sunY; SunZ = sunZ;
        RimR = rimR; RimG = rimG; RimB = rimB; RimStrength = rimStrength;
        GradeR = gradeR; GradeG = gradeG; GradeB = gradeB;
        Vignette = vignette;
        Embers = embers;
        DustMotes = dustMotes;
    }

    public float AmbientR { get; }
    public float AmbientG { get; }
    public float AmbientB { get; }
    public float SunR { get; }
    public float SunG { get; }
    public float SunB { get; }
    public float SunX { get; }
    public float SunY { get; }
    public float SunZ { get; }
    public float RimR { get; }
    public float RimG { get; }
    public float RimB { get; }
    public float RimStrength { get; }
    public float GradeR { get; }
    public float GradeG { get; }
    public float GradeB { get; }
    public float Vignette { get; }
    public bool Embers { get; }
    public bool DustMotes { get; }

    public static StageLighting Village { get; } = new(
        0.34f, 0.30f, 0.26f, 1.28f, 1.12f, 0.86f, -0.38f, 0.78f, -0.50f,
        1.00f, 0.94f, 0.78f, 0.42f, 1.06f, 1.02f, 0.94f, 0.18f, false, true);

    public static StageLighting Wilderness { get; } = new(
        0.36f, 0.26f, 0.18f, 1.32f, 0.94f, 0.56f, -0.50f, 0.64f, -0.46f,
        1.00f, 0.74f, 0.40f, 0.46f, 1.10f, 0.96f, 0.80f, 0.22f, false, true);

    public static StageLighting Town { get; } = new(
        0.30f, 0.30f, 0.34f, 1.16f, 1.04f, 0.88f, -0.32f, 0.76f, -0.52f,
        0.94f, 0.90f, 0.82f, 0.38f, 1.02f, 1.00f, 0.96f, 0.16f, false, true);

    public static StageLighting Castle { get; } = new(
        0.24f, 0.18f, 0.16f, 1.24f, 0.78f, 0.40f, -0.26f, 0.68f, -0.58f,
        1.00f, 0.64f, 0.30f, 0.48f, 1.08f, 0.92f, 0.76f, 0.28f, true, false);

    public static StageLighting Throne { get; } = new(
        0.26f, 0.12f, 0.24f, 1.04f, 0.42f, 0.68f, -0.22f, 0.70f, -0.54f,
        0.90f, 0.32f, 0.76f, 0.52f, 1.06f, 0.80f, 0.98f, 0.34f, true, false);

    public static StageLighting Camp { get; } = new(
        0.28f, 0.18f, 0.14f, 1.30f, 0.76f, 0.34f, -0.16f, 0.58f, -0.64f,
        1.00f, 0.60f, 0.24f, 0.50f, 1.10f, 0.90f, 0.72f, 0.30f, true, false);

    // Declared after Village so title/attract frames never inherit a zeroed grade.
    public static StageLighting Default => Village;

    public static StageLighting For(int areaIndex, bool camp)
    {
        if (camp)
            return Camp;
        return areaIndex switch
        {
            0 => Village,
            1 => Wilderness,
            2 => Town,
            3 => Castle,
            _ => Throne
        };
    }

    public static StageLighting Lerp(in StageLighting from, in StageLighting to, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new StageLighting(
            Mix(from.AmbientR, to.AmbientR, t), Mix(from.AmbientG, to.AmbientG, t), Mix(from.AmbientB, to.AmbientB, t),
            Mix(from.SunR, to.SunR, t), Mix(from.SunG, to.SunG, t), Mix(from.SunB, to.SunB, t),
            Mix(from.SunX, to.SunX, t), Mix(from.SunY, to.SunY, t), Mix(from.SunZ, to.SunZ, t),
            Mix(from.RimR, to.RimR, t), Mix(from.RimG, to.RimG, t), Mix(from.RimB, to.RimB, t), Mix(from.RimStrength, to.RimStrength, t),
            Mix(from.GradeR, to.GradeR, t), Mix(from.GradeG, to.GradeG, t), Mix(from.GradeB, to.GradeB, t),
            Mix(from.Vignette, to.Vignette, t), t < 0.5f ? from.Embers : to.Embers, t < 0.5f ? from.DustMotes : to.DustMotes);
    }

    private static float Mix(float a, float b, float t) => a + (b - a) * t;
}
