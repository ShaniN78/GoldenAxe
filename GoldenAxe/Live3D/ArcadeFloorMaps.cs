using System;
using System.IO;

namespace GoldenAxe;

/// <summary>Arcade-derived Stage 1 and Stage 2 floor maps, decoded once from the bundled PNGs.</summary>
internal static class ArcadeFloorMaps
{
    public const int Size = 1024;
    /// <summary>One 1024 map covers 256 arcade pixels, matching the 4x Scale2x of a 256-pixel native tile.</summary>
    public const float WorldTile = 256f;

    public static GltfTexture WildernessAlbedo { get; } = Load("environment/stage1/textures/wilderness_ground_albedo.png");
    public static GltfTexture WildernessNormal { get; } = Load("environment/stage1/textures/wilderness_ground_normal.png");
    public static GltfTexture WildernessRoughness { get; } = Load("environment/stage1/textures/wilderness_ground_roughness.png");
    public static GltfTexture VillageAlbedo { get; } = Load("environment/stage1/textures/village_ground_albedo.png");
    public static GltfTexture VillageNormal { get; } = Load("environment/stage1/textures/village_ground_normal.png");
    public static GltfTexture VillageRoughness { get; } = Load("environment/stage1/textures/village_ground_roughness.png");
    public static GltfTexture BridgeAlbedo { get; } = Load("environment/stage1/textures/bridge_albedo.png");
    public static GltfTexture BridgeNormal { get; } = Load("environment/stage1/textures/bridge_normal.png");
    public static GltfTexture BridgeRoughness { get; } = Load("environment/stage1/textures/bridge_roughness.png");
    public static GltfTexture CliffAlbedo { get; } = Load("environment/stage1/textures/cliff_albedo.png");
    public static GltfTexture CliffNormal { get; } = Load("environment/stage1/textures/cliff_normal.png");
    public static GltfTexture CliffRoughness { get; } = Load("environment/stage1/textures/cliff_roughness.png");

    public static GltfTexture Stage2PlateauAlbedo { get; } = Load("environment/stage2/textures/plateau_albedo.png");
    public static GltfTexture Stage2PlateauNormal { get; } = Load("environment/stage2/textures/plateau_normal.png");
    public static GltfTexture Stage2PlateauRoughness { get; } = Load("environment/stage2/textures/plateau_roughness.png");
    public static GltfTexture Stage2VillageAlbedo { get; } = Load("environment/stage2/textures/village_albedo.png");
    public static GltfTexture Stage2VillageNormal { get; } = Load("environment/stage2/textures/village_normal.png");
    public static GltfTexture Stage2VillageRoughness { get; } = Load("environment/stage2/textures/village_roughness.png");
    public static GltfTexture Stage2ShellAlbedo { get; } = Load("environment/stage2/textures/shell_albedo.png");
    public static GltfTexture Stage2ShellNormal { get; } = Load("environment/stage2/textures/shell_normal.png");
    public static GltfTexture Stage2ShellRoughness { get; } = Load("environment/stage2/textures/shell_roughness.png");
    public static GltfTexture Stage2RimAlbedo { get; } = Load("environment/stage2/textures/rim_albedo.png");
    public static GltfTexture Stage2RimNormal { get; } = Load("environment/stage2/textures/rim_normal.png");
    public static GltfTexture Stage2RimRoughness { get; } = Load("environment/stage2/textures/rim_roughness.png");
    public static GltfTexture Stage2LedgeAlbedo { get; } = Load("environment/stage2/textures/ledge_albedo.png");
    public static GltfTexture Stage2LedgeNormal { get; } = Load("environment/stage2/textures/ledge_normal.png");
    public static GltfTexture Stage2LedgeRoughness { get; } = Load("environment/stage2/textures/ledge_roughness.png");
    public static GltfTexture Stage2CliffAlbedo { get; } = Load("environment/stage2/textures/cliff_albedo.png");
    public static GltfTexture Stage2CliffNormal { get; } = Load("environment/stage2/textures/cliff_normal.png");
    public static GltfTexture Stage2CliffRoughness { get; } = Load("environment/stage2/textures/cliff_roughness.png");
    public static GltfTexture Stage2LowerAlbedo { get; } = Load("environment/stage2/textures/lower_albedo.png");
    public static GltfTexture Stage2LowerNormal { get; } = Load("environment/stage2/textures/lower_normal.png");
    public static GltfTexture Stage2LowerRoughness { get; } = Load("environment/stage2/textures/lower_roughness.png");

    public static bool Stage1Ready =>
        Ready(WildernessAlbedo) && Ready(VillageAlbedo) && Ready(BridgeAlbedo) && Ready(CliffAlbedo);

    public static bool Stage2Ready =>
        Ready(Stage2PlateauAlbedo) && Ready(Stage2VillageAlbedo) && Ready(Stage2ShellAlbedo) &&
        Ready(Stage2CliffAlbedo) && Ready(Stage2LedgeAlbedo) && Ready(Stage2LowerAlbedo);

    public static void ApplyGroundOverride(GltfModel model)
    {
        if (model?.Primitives == null || model.Primitives.Count == 0 || string.IsNullOrEmpty(model.Path))
            return;
        if (model.Path.Contains("stage1_ground_wilderness", StringComparison.OrdinalIgnoreCase))
            Paint(model.Primitives[0], WildernessAlbedo, WildernessNormal, WildernessRoughness);
        else if (model.Path.Contains("stage1_ground_village", StringComparison.OrdinalIgnoreCase))
            Paint(model.Primitives[0], VillageAlbedo, VillageNormal, VillageRoughness);
    }

    private static void Paint(GltfPrimitive primitive, GltfTexture albedo, GltfTexture normal, GltfTexture roughness)
    {
        if (!Ready(albedo) || !Ready(normal) || !Ready(roughness))
            return;
        primitive.BaseColorTexture = albedo;
        primitive.NormalTexture = normal;
        primitive.MetallicRoughnessTexture = roughness;
        primitive.MetallicFactor = 0f;
        primitive.RoughnessFactor = 1f;
        primitive.NormalScale = 0.85f;
        MatchArcadeUvScale(primitive);
    }

    private static void MatchArcadeUvScale(GltfPrimitive primitive)
    {
        if (primitive.Uvs == null || primitive.Uvs.Length < 2)
            return;
        var authored = Stage1Environment3D.GroundTileArcade * 0.5f;
        var factor = authored / WorldTile;
        for (var i = 0; i < primitive.Uvs.Length; i += 2)
            primitive.Uvs[i] *= factor;
    }

    private static bool Ready(GltfTexture texture) =>
        texture != null && texture.Width == Size && texture.Height == Size &&
        texture.Rgba != null && texture.Rgba.Length == Size * Size * 4;

    private static GltfTexture Load(string relative)
    {
        foreach (var root in Roots())
        {
            var path = Path.Combine(root, relative);
            if (!File.Exists(path))
                continue;
            try
            {
                var texture = GltfTexture.TryDecode(File.ReadAllBytes(path));
                if (texture != null)
                    return texture;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return GltfTexture.White;
    }

    private static string[] Roots()
    {
        var roots = new System.Collections.Generic.List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "Assets", "3D")
        };
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "GoldenAxe", "Assets", "3D");
            if (Directory.Exists(candidate))
                roots.Add(candidate);
        }
        return roots.ToArray();
    }
}
