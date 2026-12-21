namespace GoldenAxe;

internal enum PointLightKind : byte
{
    Torch,
    Impact,
    Magic,
    Dragon
}

/// <summary>One dynamic point light in arcade world space (Y increases downward).</summary>
internal struct PointLight
{
    public float X, Y, Z;
    public float R, G, B;
    public float Radius;
    public float Intensity;
    public PointLightKind Kind;
}
