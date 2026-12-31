using System;

namespace GoldenAxe;

/// <summary>Stage 2 terrain maps: arcade floor art for earth and shell, procedural water.</summary>
internal static class Stage2TerrainTextures
{
    public const int Size = ArcadeFloorMaps.Size;

    public static GltfTexture PlateauAlbedo { get; } = ArcadeFloorMaps.Stage2PlateauAlbedo;
    public static GltfTexture PlateauNormal { get; } = ArcadeFloorMaps.Stage2PlateauNormal;
    public static GltfTexture PlateauRoughness { get; } = ArcadeFloorMaps.Stage2PlateauRoughness;
    public static GltfTexture CliffAlbedo { get; } = ArcadeFloorMaps.Stage2CliffAlbedo;
    public static GltfTexture CliffNormal { get; } = ArcadeFloorMaps.Stage2CliffNormal;
    public static GltfTexture CliffRoughness { get; } = ArcadeFloorMaps.Stage2CliffRoughness;
    public static GltfTexture ShellAlbedo { get; } = ArcadeFloorMaps.Stage2ShellAlbedo;
    public static GltfTexture ShellNormal { get; } = ArcadeFloorMaps.Stage2ShellNormal;
    public static GltfTexture ShellRoughness { get; } = ArcadeFloorMaps.Stage2ShellRoughness;
    public static GltfTexture RimAlbedo { get; } = ArcadeFloorMaps.Stage2RimAlbedo;
    public static GltfTexture RimNormal { get; } = ArcadeFloorMaps.Stage2RimNormal;
    public static GltfTexture RimRoughness { get; } = ArcadeFloorMaps.Stage2RimRoughness;
    public static GltfTexture VillageAlbedo { get; } = ArcadeFloorMaps.Stage2VillageAlbedo;
    public static GltfTexture VillageNormal { get; } = ArcadeFloorMaps.Stage2VillageNormal;
    public static GltfTexture VillageRoughness { get; } = ArcadeFloorMaps.Stage2VillageRoughness;
    public static GltfTexture LedgeAlbedo { get; } = ArcadeFloorMaps.Stage2LedgeAlbedo;
    public static GltfTexture LedgeNormal { get; } = ArcadeFloorMaps.Stage2LedgeNormal;
    public static GltfTexture LedgeRoughness { get; } = ArcadeFloorMaps.Stage2LedgeRoughness;
    public static GltfTexture LowerShellAlbedo { get; } = ArcadeFloorMaps.Stage2LowerAlbedo;
    public static GltfTexture LowerShellNormal { get; } = ArcadeFloorMaps.Stage2LowerNormal;
    public static GltfTexture LowerShellRoughness { get; } = ArcadeFloorMaps.Stage2LowerRoughness;
    public static GltfTexture WaterAlbedo { get; } = BuildWater(false);
    public static GltfTexture WaterNormal { get; } = BuildWater(true);

    public static bool AllReady =>
        ArcadeFloorMaps.Stage2Ready &&
        PlateauAlbedo.Width == Size && CliffAlbedo.Width == Size && ShellAlbedo.Width == Size &&
        VillageAlbedo.Width == Size && LedgeAlbedo.Width == Size && WaterAlbedo.Width == WaterSize &&
        PlateauAlbedo.Rgba.Length == Size * Size * 4;

    private const int WaterSize = 512;

    private static GltfTexture BuildWater(bool normal) =>
        Build(WaterSize, normal, (x, y, _) =>
        {
            var wave = 0.5f + 0.5f * MathF.Sin(x * 0.055f + y * 0.09f) * MathF.Cos(y * 0.04f - x * 0.025f);
            var chop = 0.5f + 0.5f * MathF.Sin(x * 0.13f - y * 0.08f);
            var ripple = Fbm(x * 0.04f, y * 0.04f, 4);
            var r = 0.05f + wave * 0.05f + chop * 0.02f;
            var g = 0.04f + wave * 0.04f;
            var b = 0.22f + wave * 0.16f + ripple * 0.08f + chop * 0.05f;
            var height = wave * 0.55f + chop * 0.2f + ripple * 0.2f;
            return (r, g, b, height);
        });

    private static GltfTexture Build(int size, bool normal, Func<int, int, float, (float R, float G, float B, float H)> shade)
    {
        var height = new float[size * size];
        var albedo = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var sample = shade(x, y, 0f);
            height[y * size + x] = sample.H;
            if (normal)
                continue;
            var i = (y * size + x) * 4;
            albedo[i] = ToByte(sample.R);
            albedo[i + 1] = ToByte(sample.G);
            albedo[i + 2] = ToByte(sample.B);
            albedo[i + 3] = 255;
        }

        if (!normal)
            return new GltfTexture { Width = size, Height = size, Rgba = albedo };

        var rgba = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var dx = height[y * size + (x + 1) % size] - height[y * size + (x + size - 1) % size];
            var dy = height[((y + 1) % size) * size + x] - height[((y + size - 1) % size) * size + x];
            var nx = -dx * 2.8f;
            var ny = -dy * 2.8f;
            var nz = 1f;
            var inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            var i = (y * size + x) * 4;
            rgba[i] = ToByte(nx * inv * 0.5f + 0.5f);
            rgba[i + 1] = ToByte(ny * inv * 0.5f + 0.5f);
            rgba[i + 2] = ToByte(nz * inv * 0.5f + 0.5f);
            rgba[i + 3] = 255;
        }
        return new GltfTexture { Width = size, Height = size, Rgba = rgba };
    }

    private static float Fbm(float x, float y, int octaves)
    {
        var sum = 0f;
        var amp = 0.5f;
        var freq = 1f;
        for (var i = 0; i < octaves; i++)
        {
            sum += ValueNoise(x * freq, y * freq) * amp;
            freq *= 2.03f;
            amp *= 0.5f;
        }
        return sum;
    }

    private static float ValueNoise(float x, float y)
    {
        var x0 = MathF.Floor(x);
        var y0 = MathF.Floor(y);
        var tx = Smooth(x - x0);
        var ty = Smooth(y - y0);
        var a = Hash(x0, y0);
        var b = Hash(x0 + 1, y0);
        var c = Hash(x0, y0 + 1);
        var d = Hash(x0 + 1, y0 + 1);
        return Mix(Mix(a, b, tx), Mix(c, d, tx), ty);
    }

    private static float Hash(float x, float y)
    {
        var n = MathF.Sin(x * 127.1f + y * 311.7f) * 43758.5453f;
        return n - MathF.Floor(n);
    }

    private static float Smooth(float t) => t * t * (3f - 2f * t);

    private static float Mix(float a, float b, float t) => a + (b - a) * t;

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}
