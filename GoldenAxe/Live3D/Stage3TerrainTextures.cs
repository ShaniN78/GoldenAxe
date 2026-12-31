using System;
using System.IO;

namespace GoldenAxe;

/// <summary>
/// Stage 3 floor maps baked from the original arcade panels, with procedural
/// fallbacks for wood, brick, water, and any missing PNG.
/// </summary>
internal static class Stage3TerrainTextures
{
    public const int Size = 512;

    public static GltfTexture DirtAlbedo { get; } = LoadFloor("dirt_albedo.png", () => BuildDirt(false));
    public static GltfTexture DirtNormal { get; } = LoadFloor("dirt_normal.png", () => BuildDirt(true));
    public static GltfTexture DirtRough { get; } = LoadFloor("dirt_rough.png", () => GltfTexture.DefaultMetalRough);
    public static GltfTexture NeckAlbedo { get; } = LoadFloor("neck_albedo.png", () => BuildNeck(false));
    public static GltfTexture NeckNormal { get; } = LoadFloor("neck_normal.png", () => BuildNeck(true));
    public static GltfTexture NeckRough { get; } = LoadFloor("neck_rough.png", () => GltfTexture.DefaultMetalRough);
    public static GltfTexture CobbleAlbedo { get; } = LoadFloor("cobble_albedo.png", () => BuildCobble(false));
    public static GltfTexture CobbleNormal { get; } = LoadFloor("cobble_normal.png", () => BuildCobble(true));
    public static GltfTexture CobbleRough { get; } = LoadFloor("cobble_rough.png", () => GltfTexture.DefaultMetalRough);
    public static GltfTexture ShellAlbedo { get; } = LoadFloor("shell_albedo.png", () => BuildShell(false));
    public static GltfTexture ShellNormal { get; } = LoadFloor("shell_normal.png", () => BuildShell(true));
    public static GltfTexture ShellRough { get; } = LoadFloor("shell_rough.png", () => GltfTexture.DefaultMetalRough);
    public static GltfTexture CliffAlbedo { get; } = BuildCliff(false);
    public static GltfTexture CliffNormal { get; } = BuildCliff(true);
    public static GltfTexture WoodAlbedo { get; } = BuildWood(false);
    public static GltfTexture WoodNormal { get; } = BuildWood(true);
    public static GltfTexture BrickAlbedo { get; } = BuildBrick(false);
    public static GltfTexture BrickNormal { get; } = BuildBrick(true);
    public static GltfTexture WaterAlbedo { get; } = BuildWater(false);
    public static GltfTexture WaterNormal { get; } = BuildWater(true);
    public static GltfTexture EyeAlbedo { get; } = BuildEye();
    public static GltfTexture DoorAlbedo { get; } = BuildDoor();
    public static GltfTexture ShingleAlbedo { get; } = BuildShingle(false);
    public static GltfTexture ShingleNormal { get; } = BuildShingle(true);
    public static GltfTexture BarrelAlbedo { get; } = BuildBarrel(false);
    public static GltfTexture BarrelNormal { get; } = BuildBarrel(true);
    public static GltfTexture TavernAlbedo { get; } = BuildTavern(false);
    public static GltfTexture TavernNormal { get; } = BuildTavern(true);
    public static GltfTexture RedDoorAlbedo { get; } = BuildRedDoor();
    public static GltfTexture CloudAlbedo { get; } = BuildClouds();
    public static GltfTexture HideAlbedo { get; } = LoadFloor("hide_albedo.png", () => BuildHide(false));
    public static GltfTexture HideNormal { get; } = LoadFloor("hide_normal.png", () => BuildHide(true));
    public static GltfTexture HideRough { get; } = LoadFloor("hide_rough.png", () => GltfTexture.DefaultMetalRough);

    public static bool AllReady =>
        DirtAlbedo.Width == Size && NeckAlbedo.Width == Size && CobbleAlbedo.Width == Size &&
        ShellAlbedo.Width == Size && HideAlbedo.Width == Size && CliffAlbedo.Width == Size &&
        WaterAlbedo.Width == Size && DirtAlbedo.Rgba.Length == Size * Size * 4 &&
        DirtRough.Width == Size && NeckRough.Width == Size && CobbleRough.Width == Size &&
        ShellRough.Width == Size && HideRough.Width == Size;

    private static GltfTexture LoadFloor(string fileName, Func<GltfTexture> fallback)
    {
        foreach (var root in TextureRoots())
        {
            var path = Path.Combine(root, fileName);
            if (!File.Exists(path))
                continue;
            try
            {
                var decoded = GltfTexture.TryDecode(File.ReadAllBytes(path));
                if (decoded != null && decoded.Width == Size && decoded.Height == Size)
                    return decoded;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return fallback();
    }

    private static string[] TextureRoots()
    {
        var roots = new System.Collections.Generic.List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "Assets", "3D", "environment", "stage3", "textures")
        };
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
        {
            roots.Add(Path.Combine(dir.FullName, "GoldenAxe", "Assets", "3D", "environment", "stage3", "textures"));
            roots.Add(Path.Combine(dir.FullName, "Assets", "3D", "environment", "stage3", "textures"));
        }
        return roots.ToArray();
    }

    private static GltfTexture BuildDirt(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var grit = Fbm(x * 0.09f, y * 0.09f, 5);
            var blotch = Fbm(x * 0.018f + 4f, y * 0.018f, 4);
            var grass = Fbm(x * 0.045f + 11f, y * 0.045f, 3);
            var pebble = Hash(x * 0.27f, y * 0.31f) > 0.88f ? 1f : 0f;
            var crack = Crack(x, y, 18f, 0.07f);
            var r = 0.52f + grit * 0.12f + blotch * 0.08f;
            var g = 0.40f + grit * 0.08f + blotch * 0.05f;
            var b = 0.22f + grit * 0.04f;
            var turf = Math.Clamp((grass - 0.52f) * 2.4f, 0f, 1f) * 0.55f;
            r = Mix(r, 0.34f, turf);
            g = Mix(g, 0.46f, turf);
            b = Mix(b, 0.18f, turf);
            r = Mix(r, 0.28f, crack);
            g = Mix(g, 0.20f, crack);
            b = Mix(b, 0.10f, crack);
            r = Mix(r, 0.58f, pebble);
            g = Mix(g, 0.52f, pebble);
            b = Mix(b, 0.40f, pebble);
            var height = grit * 0.26f + blotch * 0.16f + turf * 0.12f - crack * 0.7f + pebble * 0.4f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildNeck(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var grain = Fbm(x * 0.07f, y * 0.11f, 5);
            var plank = 0.5f + 0.5f * MathF.Sin(y * 0.18f + Fbm(x * 0.02f, y * 0.02f, 3) * 3f);
            var crack = Crack(x, y, 14f, 0.06f);
            var scale = Hash(MathF.Floor(x / 9f), MathF.Floor(y / 9f));
            var r = 0.42f + grain * 0.08f + plank * 0.05f;
            var g = 0.36f + grain * 0.06f + plank * 0.03f;
            var b = 0.24f + grain * 0.03f;
            r = Mix(r, 0.30f + scale * 0.08f, 0.35f);
            g = Mix(g, 0.28f + scale * 0.06f, 0.35f);
            b = Mix(b, 0.20f + scale * 0.04f, 0.35f);
            r = Mix(r, 0.22f, crack);
            g = Mix(g, 0.18f, crack);
            b = Mix(b, 0.12f, crack);
            var height = grain * 0.22f + plank * 0.18f - crack * 0.55f + scale * 0.2f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildCobble(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            Plate(x, y, 28f, 22f, out var seam, out var plate, out var ridge);
            var grit = Fbm(x * 0.12f, y * 0.12f, 4);
            var r = 0.46f + plate * 0.10f + grit * 0.06f;
            var g = 0.48f + plate * 0.09f + grit * 0.05f;
            var b = 0.52f + plate * 0.08f + grit * 0.04f;
            r = Mix(r, 0.22f, seam);
            g = Mix(g, 0.23f, seam);
            b = Mix(b, 0.26f, seam);
            r = Mix(r, 0.58f, ridge * 0.35f);
            g = Mix(g, 0.60f, ridge * 0.35f);
            b = Mix(b, 0.64f, ridge * 0.35f);
            var height = (1f - seam) * 0.55f + grit * 0.12f + ridge * 0.2f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildShell(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            Scute(x, y, 64f, out var seam, out var plate, out _);
            var crack = Crack(x, y, 16f, 0.07f);
            var barnacle = Hash(MathF.Floor(x / 10f) + 2f, MathF.Floor(y / 10f)) > 0.80f ? 1f : 0f;
            var r = 0.50f + plate * 0.08f;
            var g = 0.54f + plate * 0.06f;
            var b = 0.52f + plate * 0.05f;
            r = Mix(r, 0.28f, Math.Max(crack, seam));
            g = Mix(g, 0.32f, Math.Max(crack, seam));
            b = Mix(b, 0.30f, Math.Max(crack, seam));
            r = Mix(r, 0.70f, barnacle);
            g = Mix(g, 0.68f, barnacle);
            b = Mix(b, 0.58f, barnacle);
            var height = (1f - seam) * 0.42f - crack * 0.4f + barnacle * 0.7f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildCliff(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var warp = Fbm(x * 0.022f, y * 0.016f, 3) * 16f;
            var strata = 0.5f + 0.5f * MathF.Sin((y + warp) * 0.10f);
            var grit = Fbm(x * 0.09f, y * 0.05f, 5);
            var crack = Crack(x, y, 15f, 0.08f);
            var r = 0.40f + strata * 0.12f + grit * 0.07f;
            var g = 0.36f + strata * 0.09f + grit * 0.05f;
            var b = 0.34f + strata * 0.06f;
            r = Mix(r, 0.20f, crack);
            g = Mix(g, 0.18f, crack);
            b = Mix(b, 0.16f, crack);
            var height = strata * 0.5f + grit * 0.25f - crack * 0.55f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildWood(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var grain = 0.5f + 0.5f * MathF.Sin(x * 0.22f + Fbm(x * 0.03f, y * 0.08f, 3) * 5f);
            var plank = MathF.Abs((y % 48f) - 24f) / 24f;
            var r = 0.40f + grain * 0.10f;
            var g = 0.28f + grain * 0.07f;
            var b = 0.16f + grain * 0.04f;
            r = Mix(r, 0.22f, plank * 0.45f);
            g = Mix(g, 0.14f, plank * 0.45f);
            b = Mix(b, 0.08f, plank * 0.45f);
            var height = grain * 0.3f - plank * 0.4f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildBrick(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var row = MathF.Floor(y / 18f);
            var col = MathF.Floor(x / 36f + (row % 2) * 0.5f);
            var lx = (x / 36f + (row % 2) * 0.5f) - col;
            var ly = y / 18f - row;
            var mortar = lx < 0.08f || lx > 0.92f || ly < 0.12f || ly > 0.88f ? 1f : 0f;
            var tone = Hash(col, row);
            var r = 0.52f + tone * 0.12f;
            var g = 0.30f + tone * 0.06f;
            var b = 0.22f + tone * 0.04f;
            r = Mix(r, 0.62f, mortar);
            g = Mix(g, 0.56f, mortar);
            b = Mix(b, 0.48f, mortar);
            var height = (1f - mortar) * 0.55f + tone * 0.1f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildWater(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var wave = 0.5f + 0.5f * MathF.Sin(x * 0.05f + y * 0.08f) * MathF.Cos(y * 0.035f - x * 0.02f);
            var chop = 0.5f + 0.5f * MathF.Sin(x * 0.12f - y * 0.07f);
            var ripple = Fbm(x * 0.035f, y * 0.035f, 4);
            var r = 0.03f + wave * 0.04f;
            var g = 0.08f + wave * 0.06f + chop * 0.02f;
            var b = 0.22f + wave * 0.18f + ripple * 0.08f;
            var height = wave * 0.55f + chop * 0.2f + ripple * 0.2f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildEye()
    {
        const int n = 128;
        var rgba = new byte[n * n * 4];
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
        {
            var u = (x + 0.5f) / n * 2f - 1f;
            var v = (y + 0.5f) / n * 2f - 1f;
            var d = MathF.Sqrt(u * u + v * v);
            float r, g, b;
            var limb = Math.Clamp((d - 0.35f) / 0.65f, 0f, 1f);
            var shade = 0.58f + 0.42f * (1f - limb) * (0.55f + 0.45f * MathF.Max(0f, -v));
            if (d > 0.94f)
            {
                r = 0.16f; g = 0.10f; b = 0.06f;
            }
            else if (d > 0.62f)
            {
                r = 0.78f * shade; g = 0.50f * shade; b = 0.12f * shade;
            }
            else if (d > 0.28f)
            {
                r = 0.62f * shade; g = 0.36f * shade; b = 0.08f * shade;
            }
            else
            {
                r = 0.05f; g = 0.04f; b = 0.03f;
            }
            var hx = u + 0.28f;
            var hy = v - 0.22f;
            if (hx * hx + hy * hy < 0.035f)
            {
                r = 0.96f; g = 0.90f; b = 0.72f;
            }
            var i = (y * n + x) * 4;
            rgba[i] = ToByte(r);
            rgba[i + 1] = ToByte(g);
            rgba[i + 2] = ToByte(b);
            rgba[i + 3] = 255;
        }
        return new GltfTexture { Width = n, Height = n, Rgba = rgba };
    }

    private static GltfTexture BuildHide(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            Scute(x, y, 28f, out var seam, out var plate, out var ridge);
            var pebble = Hash(MathF.Floor(x / 7f), MathF.Floor(y / 7f));
            var grit = Fbm(x * 0.11f, y * 0.11f, 4);
            var r = 0.28f + plate * 0.08f + grit * 0.05f;
            var g = 0.18f + plate * 0.05f + grit * 0.03f;
            var b = 0.10f + plate * 0.03f;
            r = Mix(r, 0.16f, seam);
            g = Mix(g, 0.10f, seam);
            b = Mix(b, 0.06f, seam);
            r = Mix(r, 0.38f + pebble * 0.08f, ridge * 0.55f);
            g = Mix(g, 0.24f + pebble * 0.05f, ridge * 0.55f);
            b = Mix(b, 0.12f, ridge * 0.55f);
            var height = (1f - seam) * 0.35f + ridge * 0.55f + grit * 0.18f;
            return (r, g, b, height);
        });

    private static GltfTexture BuildClouds()
    {
        const int n = 512;
        var rgba = new byte[n * n * 4];
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
        {
            var warpX = Fbm(x * 0.012f, y * 0.012f, 4) * 28f;
            var warpY = Fbm(x * 0.012f + 8f, y * 0.012f + 3f, 4) * 28f;
            var body = Fbm((x + warpX) * 0.018f, (y + warpY) * 0.022f, 6);
            var detail = Fbm(x * 0.045f + 2f, y * 0.05f, 4);
            var density = body * 0.72f + detail * 0.28f;
            var puff = Math.Clamp((density - 0.42f) / 0.30f, 0f, 1f);
            puff = puff * puff * (3f - 2f * puff);
            puff *= puff;
            var i = (y * n + x) * 4;
            rgba[i] = ToByte(0.90f + 0.10f * puff);
            rgba[i + 1] = ToByte(0.93f + 0.07f * puff);
            rgba[i + 2] = ToByte(0.98f + 0.02f * puff);
            rgba[i + 3] = ToByte(puff);
        }
        return new GltfTexture { Width = n, Height = n, Rgba = rgba };
    }

    private static GltfTexture BuildDoor()
    {
        var rgba = new byte[Size * Size * 4];
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var plank = MathF.Abs((x % 64f) - 32f) / 32f;
            var band = y is > 80 and < 110 or > 240 and < 270 or > 400 and < 430 ? 1f : 0f;
            var r = 0.42f - plank * 0.08f;
            var g = 0.28f - plank * 0.05f;
            var b = 0.16f - plank * 0.03f;
            r = Mix(r, 0.18f, band);
            g = Mix(g, 0.18f, band);
            b = Mix(b, 0.20f, band);
            var i = (y * Size + x) * 4;
            rgba[i] = ToByte(r);
            rgba[i + 1] = ToByte(g);
            rgba[i + 2] = ToByte(b);
            rgba[i + 3] = 255;
        }
        return new GltfTexture { Width = Size, Height = Size, Rgba = rgba };
    }

    private static GltfTexture BuildShingle(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var row = MathF.Floor(y / 22f);
            var col = MathF.Floor(x / 34f + (row % 2) * 0.5f);
            var lx = x / 34f + (row % 2) * 0.5f - col;
            var ly = y / 22f - row;
            var seam = lx < 0.08f || ly < 0.12f || ly > 0.90f ? 1f : 0f;
            var tone = Hash(col, row);
            var r = 0.46f + tone * 0.12f;
            var g = 0.26f + tone * 0.07f;
            var b = 0.16f + tone * 0.04f;
            r = Mix(r, 0.16f, seam);
            g = Mix(g, 0.10f, seam);
            b = Mix(b, 0.06f, seam);
            return (r, g, b, (1f - seam) * 0.45f + tone * 0.1f);
        });

    private static GltfTexture BuildBarrel(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var stave = 0.5f + 0.5f * MathF.Sin(x * 0.28f);
            var hoop = y is > 70 and < 100 or > 400 and < 430 ? 1f : 0f;
            var r = 0.46f + stave * 0.10f;
            var g = 0.30f + stave * 0.06f;
            var b = 0.16f + stave * 0.03f;
            r = Mix(r, 0.16f, hoop);
            g = Mix(g, 0.16f, hoop);
            b = Mix(b, 0.18f, hoop);
            return (r, g, b, stave * 0.25f + hoop * 0.4f);
        });

    private static GltfTexture BuildTavern(bool normal) =>
        Build(normal, (x, y, _) =>
        {
            var plank = MathF.Abs((x % 28f) - 14f) / 14f;
            var grain = Fbm(x * 0.10f, y * 0.035f, 5);
            var knot = Hash(MathF.Floor(x / 28f), MathF.Floor(y / 46f)) > 0.82f ? 1f : 0f;
            var stone = y < 110 ? 1f : 0f;
            var r = 0.62f + grain * 0.12f - plank * 0.22f;
            var g = 0.40f + grain * 0.07f - plank * 0.14f;
            var b = 0.20f + grain * 0.03f - plank * 0.06f;
            r = Mix(r, 0.28f, knot * 0.7f);
            g = Mix(g, 0.18f, knot * 0.7f);
            b = Mix(b, 0.10f, knot * 0.7f);
            r = Mix(r, 0.54f, stone);
            g = Mix(g, 0.50f, stone);
            b = Mix(b, 0.44f, stone);
            return (r, g, b, grain * 0.22f - plank * 0.55f + stone * 0.35f + knot * 0.2f);
        });

    private static GltfTexture BuildRedDoor()
    {
        var rgba = new byte[Size * Size * 4];
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            var plank = MathF.Abs((x % 56f) - 28f) / 28f;
            var band = y is > 90 and < 118 or > 250 and < 278 or > 400 and < 428 ? 1f : 0f;
            var r = 0.62f - plank * 0.10f;
            var g = 0.16f - plank * 0.04f;
            var b = 0.12f - plank * 0.03f;
            r = Mix(r, 0.22f, band);
            g = Mix(g, 0.18f, band);
            b = Mix(b, 0.16f, band);
            var i = (y * Size + x) * 4;
            rgba[i] = ToByte(r);
            rgba[i + 1] = ToByte(g);
            rgba[i + 2] = ToByte(b);
            rgba[i + 3] = 255;
        }
        return new GltfTexture { Width = Size, Height = Size, Rgba = rgba };
    }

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
