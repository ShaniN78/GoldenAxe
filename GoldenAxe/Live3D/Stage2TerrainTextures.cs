using System;

namespace GoldenAxe;

/// <summary>Tileable 512px Stage 2 albedo and normal maps synthesized in C#.</summary>
internal static class Stage2TerrainTextures
{
    public const int Size = 512;

    public static GltfTexture PlateauAlbedo { get; } = BuildPlateau(false);
    public static GltfTexture PlateauNormal { get; } = BuildPlateau(true);
    public static GltfTexture CliffAlbedo { get; } = BuildCliff(false);
    public static GltfTexture CliffNormal { get; } = BuildCliff(true);
    public static GltfTexture ShellAlbedo { get; } = BuildShell(false);
    public static GltfTexture ShellNormal { get; } = BuildShell(true);
    public static GltfTexture VillageAlbedo { get; } = BuildVillage(false);
    public static GltfTexture VillageNormal { get; } = BuildVillage(true);
    public static GltfTexture LedgeAlbedo { get; } = BuildLedge(false);
    public static GltfTexture LedgeNormal { get; } = BuildLedge(true);
    public static GltfTexture LowerShellAlbedo { get; } = BuildLowerShell(false);
    public static GltfTexture LowerShellNormal { get; } = BuildLowerShell(true);
    public static GltfTexture WaterAlbedo { get; } = BuildWater(false);
    public static GltfTexture WaterNormal { get; } = BuildWater(true);

    public static bool AllReady =>
        PlateauAlbedo.Width == Size && CliffAlbedo.Width == Size && ShellAlbedo.Width == Size &&
        VillageAlbedo.Width == Size && LedgeAlbedo.Width == Size && WaterAlbedo.Width == Size &&
        PlateauAlbedo.Rgba.Length == Size * Size * 4;

    private static GltfTexture BuildPlateau(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var crack = Crack(x, y, 22f, 0.11f);
            var fissure = Crack(x + 40, y - 18, 11f, 0.055f);
            var grit = Fbm(x * 0.11f, y * 0.11f, 5);
            var blotch = Fbm(x * 0.021f + 9f, y * 0.021f, 4);
            var pebble = Hash(x * 0.31f, y * 0.29f) > 0.86f ? 1f : 0f;
            var r = 0.58f + grit * 0.12f + blotch * 0.08f;
            var g = 0.40f + grit * 0.08f + blotch * 0.05f;
            var b = 0.20f + grit * 0.04f;
            r = Mix(r, 0.22f, Math.Max(crack, fissure * 0.75f));
            g = Mix(g, 0.13f, Math.Max(crack, fissure * 0.75f));
            b = Mix(b, 0.07f, Math.Max(crack, fissure * 0.75f));
            r = Mix(r, 0.48f, pebble);
            g = Mix(g, 0.40f, pebble);
            b = Mix(b, 0.28f, pebble);
            var height = grit * 0.28f + blotch * 0.18f - crack * 0.95f - fissure * 0.4f + pebble * 0.35f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildCliff(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var warp = Fbm(x * 0.025f, y * 0.018f, 3) * 18f;
            var strata = 0.5f + 0.5f * MathF.Sin((y + warp) * 0.11f);
            var band = MathF.Abs(strata - 0.5f) * 2f;
            var grit = Fbm(x * 0.10f, y * 0.06f, 5);
            var crack = Crack(x, y, 16f, 0.08f);
            var r = 0.38f + strata * 0.16f + grit * 0.08f;
            var g = 0.24f + strata * 0.10f + grit * 0.05f;
            var b = 0.13f + strata * 0.05f;
            r = Mix(r, 0.18f, crack * 0.8f + (1f - band) * 0.18f);
            g = Mix(g, 0.11f, crack * 0.8f + (1f - band) * 0.18f);
            b = Mix(b, 0.07f, crack * 0.7f);
            var height = strata * 0.55f + grit * 0.28f - crack * 0.6f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildShell(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var grain = Fbm(x * 0.085f, y * 0.085f, 5);
            var crack = Crack(x, y, 13f, 0.065f);
            var fine = Crack(x + 27, y - 14, 6.5f, 0.04f);
            var groove = 0f;
            for (var i = 0; i < 4; i++)
            {
                var gy = 58f + i * 128f + MathF.Sin(x * 0.018f + i * 0.7f) * 11f;
                var d = MathF.Abs(Wrap(y - gy));
                groove = Math.Max(groove, d < 6.5f ? 1f - d / 6.5f : 0f);
            }
            var r = 0.50f + grain * 0.055f;
            var g = 0.575f + grain * 0.045f;
            var b = 0.595f + grain * 0.04f;
            var wear = Math.Max(crack, fine * 0.7f);
            r = Mix(r, 0.30f, wear);
            g = Mix(g, 0.36f, wear);
            b = Mix(b, 0.38f, wear);
            r = Mix(r, 0.24f, groove);
            g = Mix(g, 0.30f, groove);
            b = Mix(b, 0.32f, groove);
            var height = grain * 0.22f - wear * 0.55f - groove * 0.7f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildVillage(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var sand = Fbm(x * 0.035f, y * 0.035f, 5);
            var ripple = 0.5f + 0.5f * MathF.Sin(x * 0.07f + Fbm(x * 0.02f, y * 0.02f, 3) * 6f);
            var pebbleN = Hash(MathF.Floor(x / 7f), MathF.Floor(y / 7f));
            var pebble = pebbleN > 0.72f ? (pebbleN - 0.72f) / 0.28f : 0f;
            var dirt = Fbm(x * 0.016f + 4f, y * 0.016f, 3);
            var r = 0.62f + sand * 0.16f + ripple * 0.06f - dirt * 0.12f;
            var g = 0.46f + sand * 0.12f + ripple * 0.04f - dirt * 0.09f;
            var b = 0.24f + sand * 0.06f - dirt * 0.04f;
            r = Mix(r, 0.38f + pebbleN * 0.16f, pebble);
            g = Mix(g, 0.34f + pebbleN * 0.12f, pebble);
            b = Mix(b, 0.26f + pebbleN * 0.10f, pebble);
            var height = sand * 0.22f + ripple * 0.08f + pebble * 0.7f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildLedge(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            Scute(x, y, 72f, out var seam, out var plate, out _);
            var crack = Crack(x, y, 20f, 0.07f);
            var barnacle = Hash(MathF.Floor(x / 11f) + 3f, MathF.Floor(y / 11f)) > 0.78f ? 1f : 0f;
            var r = 0.52f + plate * 0.08f;
            var g = 0.62f + plate * 0.06f;
            var b = 0.66f + plate * 0.05f;
            r = Mix(r, 0.26f, Math.Max(crack, seam));
            g = Mix(g, 0.32f, Math.Max(crack, seam));
            b = Mix(b, 0.34f, Math.Max(crack, seam));
            r = Mix(r, 0.74f, barnacle);
            g = Mix(g, 0.72f, barnacle);
            b = Mix(b, 0.64f, barnacle);
            var height = (1f - seam) * 0.4f - crack * 0.45f + barnacle * 0.75f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildLowerShell(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var grit = Fbm(x * 0.07f, y * 0.07f, 5);
            var crack = Crack(x, y, 15f, 0.07f);
            var strata = 0.5f + 0.5f * MathF.Sin(y * 0.045f + Fbm(x * 0.02f, y * 0.02f, 3) * 4f);
            var r = 0.34f + grit * 0.07f + strata * 0.04f;
            var g = 0.22f + grit * 0.04f + strata * 0.02f;
            var b = 0.12f + grit * 0.02f;
            r = Mix(r, 0.16f, crack);
            g = Mix(g, 0.10f, crack);
            b = Mix(b, 0.06f, crack);
            var height = grit * 0.28f + strata * 0.18f - crack * 0.55f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildWater(bool normal) =>
        Build(normal, (x, y, _) =>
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

    private static GltfTexture Build(bool normal, Func<int, int, float, (float R, float G, float B, float H)> shade)
    {
        var height = new float[Size * Size];
        var albedo = new byte[Size * Size * 4];
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var sample = shade(x, y, 0f);
            height[y * Size + x] = sample.H;
            if (normal)
                continue;
            var i = (y * Size + x) * 4;
            albedo[i] = ToByte(sample.R);
            albedo[i + 1] = ToByte(sample.G);
            albedo[i + 2] = ToByte(sample.B);
            albedo[i + 3] = 255;
        }

        if (!normal)
            return new GltfTexture { Width = Size, Height = Size, Rgba = albedo };

        var rgba = new byte[Size * Size * 4];
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var dx = height[y * Size + (x + 1) % Size] - height[y * Size + (x + Size - 1) % Size];
            var dy = height[((y + 1) % Size) * Size + x] - height[((y + Size - 1) % Size) * Size + x];
            var nx = -dx * 2.8f;
            var ny = -dy * 2.8f;
            var nz = 1f;
            var inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            var i = (y * Size + x) * 4;
            rgba[i] = ToByte(nx * inv * 0.5f + 0.5f);
            rgba[i + 1] = ToByte(ny * inv * 0.5f + 0.5f);
            rgba[i + 2] = ToByte(nz * inv * 0.5f + 0.5f);
            rgba[i + 3] = 255;
        }
        return new GltfTexture { Width = Size, Height = Size, Rgba = rgba };
    }

    private static void Scute(int x, int y, float size, out float seam, out float plate, out float ridge) =>
        Plate(x, y, size, size * 0.78f, out seam, out plate, out ridge);

    private static void Plate(int x, int y, float width, float height, out float seam, out float plate, out float ridge)
    {
        var row = MathF.Floor(y / height);
        var col = MathF.Floor(x / width + (row % 2) * 0.5f);
        var jx = (Hash(col, row) - 0.5f) * width * 0.08f;
        var jy = (Hash(col + 11f, row - 5f) - 0.5f) * height * 0.08f;
        var cx = (col + 0.5f - (row % 2) * 0.5f) * width + jx;
        var cy = (row + 0.5f) * height + jy;
        var dx = MathF.Abs(Wrap(x - cx)) / (width * 0.48f);
        var dy = MathF.Abs(Wrap(y - cy)) / (height * 0.48f);
        var d = MathF.Pow(MathF.Pow(dx, 3.2f) + MathF.Pow(dy, 3.2f), 1f / 3.2f);
        seam = d > 0.80f ? Math.Clamp((d - 0.80f) / 0.20f, 0f, 1f) : 0f;
        plate = Hash(col, row);
        ridge = Math.Clamp(1f - MathF.Abs(d - 0.42f) / 0.16f, 0f, 1f) * (1f - seam);
    }

    private static float Crack(int x, int y, float scale, float width)
    {
        var n = MathF.Abs(Fbm(x / scale, y / scale, 4) - 0.5f);
        return n < width ? 1f - n / width : 0f;
    }

    private static float Wrap(float d)
    {
        if (d > Size * 0.5f) d -= Size;
        if (d < -Size * 0.5f) d += Size;
        return d;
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
