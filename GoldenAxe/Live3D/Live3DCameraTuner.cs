using System;

namespace GoldenAxe;

/// <summary>Live 3D camera defaults and the F7 tuner. Shared by the GPU and CPU paths.</summary>
internal static class Live3DCameraTuner
{
    public const float DefaultPitchDegrees = 9f;
    public const float DefaultYawDegrees = 25f;
    public const float DefaultScale = 1.55f;
    public const float DefaultFootY = 0f;

    public static bool Visible { get; set; }

    public static float PitchDegrees { get; private set; } = DefaultPitchDegrees;
    public static float YawDegrees { get; private set; } = DefaultYawDegrees;
    public static float Scale { get; private set; } = DefaultScale;
    public static float FootY { get; private set; } = DefaultFootY;

    /// <summary>Positive degrees look down from above the ground. The transform applies that sign.</summary>
    public static float PitchRadians => PitchDegrees * MathF.PI / 180f;
    public static float YawRadians => YawDegrees * MathF.PI / 180f;

    public static void SetYawDegrees(float yaw) => YawDegrees = yaw;

    public static void Reset()
    {
        PitchDegrees = DefaultPitchDegrees;
        YawDegrees = DefaultYawDegrees;
        Scale = DefaultScale;
        FootY = DefaultFootY;
    }

    public static bool TryHandle(Avalonia.Input.Key key)
    {
        if (!Visible)
            return false;
        switch (key)
        {
            case Avalonia.Input.Key.I:
                PitchDegrees = Math.Clamp(PitchDegrees + 1f, 0f, 45f);
                return true;
            case Avalonia.Input.Key.K:
                PitchDegrees = Math.Clamp(PitchDegrees - 1f, 0f, 45f);
                return true;
            case Avalonia.Input.Key.J:
                YawDegrees = Math.Clamp(YawDegrees - 2f, 0f, 60f);
                return true;
            case Avalonia.Input.Key.L:
                YawDegrees = Math.Clamp(YawDegrees + 2f, 0f, 60f);
                return true;
            case Avalonia.Input.Key.U:
                Scale = Math.Clamp(Scale + 0.05f, 0.5f, 1.8f);
                return true;
            case Avalonia.Input.Key.O:
                Scale = Math.Clamp(Scale - 0.05f, 0.5f, 1.8f);
                return true;
            case Avalonia.Input.Key.Y:
                FootY = Math.Clamp(FootY + 2f, -24f, 24f);
                return true;
            case Avalonia.Input.Key.H:
                FootY = Math.Clamp(FootY - 2f, -24f, 24f);
                return true;
            case Avalonia.Input.Key.R:
                Reset();
                return true;
            default:
                return false;
        }
    }

    public static string HudText() =>
        $"Camera Tuner (F7 {(Visible ? "on" : "off")}): Pitch {PitchDegrees:0}° [I/K]  Yaw {YawDegrees:0}° [J/L]  Scale {Scale:0.00} [U/O]  FootY {FootY:0} [Y/H]  Reset [R]";
}
