using System;
using System.Collections.Generic;

namespace GoldenAxe;

internal enum Stage1PropKind : byte
{
    WildernessGround,
    VillageGround,
    Ledge,
    Tree,
    Boulder,
    CottageIntact,
    CottageBurning,
    Fence,
    FirePile
}

internal readonly record struct Stage1Instance(
    Stage1PropKind Kind,
    float X, float Z, float Y,
    float Scale,
    float ScaleZ,
    int LightId);

/// <summary>
/// Stage 1 (AreaIndex 0, not camp) full-3D layout in arcade world units.
/// Reads placement from the audited scroll, walk-lane and landmark coordinates.
/// </summary>
internal static class Stage1Environment3D
{
    public const float ArcadeUnitsPerMeter = 40.8f;
    public const float GroundTileMeters = 8f;
    public const float GroundTileArcade = GroundTileMeters * ArcadeUnitsPerMeter;
    public const float WalkSurfaceMeters = 0.1f;
    public const float FloorY = 4864f;
    public const float LedgeY = 4816f;
    public const float LaneZ = 4240f;
    public const float WildernessWalkMeshZ = 0.75f;
    public const float VillageWalkMeshZ = 0.29f;
    public const float VillageWallLocalZ = -1.98f;
    public const float VillageFrontLocalZ = 3.0f;
    public const float LedgeScaleZ = 0.27f;
    public const float LedgeFrontZ = 4223f;
    public const float CottageScale = 0.38f;
    public const float FirePileScale = 0.46f;
    public const float BoulderScale = 0.74f;
    public const float ActorDepthBias = 22f;
    public const float WorldXMin = 4000f;
    public const float WorldXMax = 5700f;
    public const float VillageStartX = 4800f;
    public const float CullMargin = 220f;
    public const int MaxInstances = 96;

    public static bool Enabled { get; set; } = true;

    public static readonly StageLighting WildernessMood = new(
        0.22f, 0.26f, 0.34f, 0.92f, 0.98f, 1.08f, -0.42f, 0.70f, -0.48f,
        0.72f, 0.80f, 0.96f, 0.40f, 0.96f, 1.00f, 1.08f, 0.24f, false, true);

    public static readonly StageLighting VillageMood = new(
        0.30f, 0.20f, 0.14f, 1.34f, 0.86f, 0.48f, -0.30f, 0.66f, -0.56f,
        1.00f, 0.62f, 0.28f, 0.50f, 1.12f, 0.94f, 0.78f, 0.26f, true, false);

    private static readonly Stage1Instance[] s_instances = BuildLayout();

    public static IReadOnlyList<Stage1Instance> Instances => s_instances;

    public static bool IsStage1(int areaIndex, bool isCamp) => areaIndex == 0 && !isCamp;

    public static bool IsActive(SceneSnapshot snapshot) =>
        Enabled && snapshot != null && IsStage1(snapshot.AreaIndex, snapshot.IsCamp);

    public static bool IsActive(Game game) =>
        Enabled && game != null && IsStage1(game.AreaIndex, game.IsCamp);

    public static StageLighting? MoodFor(Game game)
    {
        if (!IsActive(game))
            return null;
        var t = Math.Clamp(((float)game.Progress - 4680f) / 280f, 0f, 1f);
        return StageLighting.Lerp(WildernessMood, VillageMood, t);
    }

    public static float GroundYFor(Stage1PropKind kind) =>
        kind == Stage1PropKind.Ledge ? LedgeY : FloorY;

    /// <summary>Arcade Y of the instance origin so the kit walk surface sits on the lane floor.</summary>
    public static float InstanceOriginY(float groundY) => groundY + WalkSurfaceMeters * ArcadeUnitsPerMeter;

    public static bool Visible(in Stage1Instance instance, double progress)
    {
        var half = HalfWidth(instance);
        var left = progress - 1f - CullMargin;
        var right = progress + ArcadeData.Width + CullMargin;
        return instance.X + half >= left && instance.X - half <= right;
    }

    public static int CollectVisible(double progress, Span<Stage1Instance> destination)
    {
        var count = 0;
        foreach (var instance in s_instances)
        {
            if (!Visible(instance, progress))
                continue;
            if (count >= destination.Length)
                break;
            destination[count++] = instance;
        }
        return count;
    }

    public static void CollectLights(LightingRig rig, Game game)
    {
        if (rig == null || !IsActive(game))
            return;
        var tick = game.TickCount;
        var progress = game.Progress;
        foreach (var instance in s_instances)
        {
            if (instance.Kind is not (Stage1PropKind.CottageBurning or Stage1PropKind.FirePile or Stage1PropKind.CottageIntact))
                continue;
            if (!Visible(instance, progress))
                continue;
            rig.TryAdd(LightFor(instance, tick));
        }
    }

    public static PointLight LightFor(in Stage1Instance instance, int tick)
    {
        var flicker = 0.78f
            + 0.14f * MathF.Sin(tick * 0.37f + instance.LightId * 1.7f)
            + 0.08f * MathF.Sin(tick * 0.91f + instance.LightId * 0.63f);
        var jitterX = 1.6f * MathF.Sin(tick * 0.53f + instance.LightId);
        var jitterZ = 1.1f * MathF.Cos(tick * 0.47f + instance.LightId * 1.3f);
        if (instance.Kind == Stage1PropKind.CottageBurning)
        {
            return new PointLight
            {
                X = instance.X + jitterX,
                Y = instance.Y - 2.2f * ArcadeUnitsPerMeter + 0.6f * MathF.Sin(tick * 0.41f + instance.LightId),
                Z = instance.Z + jitterZ,
                R = 1f, G = 0.48f, B = 0.14f,
                Radius = 260f,
                Intensity = 1.65f * flicker,
                Kind = PointLightKind.Torch
            };
        }
        if (instance.Kind == Stage1PropKind.FirePile)
        {
            return new PointLight
            {
                X = instance.X + jitterX * 0.6f,
                Y = instance.Y - 0.6f * ArcadeUnitsPerMeter,
                Z = instance.Z + jitterZ * 0.6f,
                R = 1f, G = 0.55f, B = 0.18f,
                Radius = 160f,
                Intensity = 1.35f * flicker,
                Kind = PointLightKind.Torch
            };
        }
        return new PointLight
        {
            X = instance.X,
            Y = instance.Y - 1.6f * ArcadeUnitsPerMeter,
            Z = instance.Z,
            R = 1f, G = 0.62f, B = 0.25f,
            Radius = 110f,
            Intensity = 0.55f,
            Kind = PointLightKind.Torch
        };
    }

    public static string ModelPath(Stage1PropKind kind) => kind switch
    {
        Stage1PropKind.WildernessGround => "environment/stage1/stage1_ground_wilderness.glb",
        Stage1PropKind.VillageGround or Stage1PropKind.Ledge => "environment/stage1/stage1_ground_village.glb",
        Stage1PropKind.Tree => "environment/stage1/stage1_tree_gnarled.glb",
        Stage1PropKind.Boulder => "environment/stage1/stage1_boulder_cluster.glb",
        Stage1PropKind.CottageIntact => "environment/stage1/stage1_cottage_intact.glb",
        Stage1PropKind.CottageBurning => "environment/stage1/stage1_cottage_burning.glb",
        Stage1PropKind.Fence => "environment/stage1/stage1_fence_post.glb",
        Stage1PropKind.FirePile => "environment/stage1/stage1_fire_pile.glb",
        _ => null
    };

    public static float FrontLocalZ(Stage1PropKind kind) => kind switch
    {
        Stage1PropKind.WildernessGround or Stage1PropKind.VillageGround or Stage1PropKind.Ledge => VillageFrontLocalZ,
        Stage1PropKind.Tree => 2.55f,
        Stage1PropKind.Boulder => 1.16f,
        Stage1PropKind.CottageIntact => 2.10f,
        Stage1PropKind.CottageBurning => 2.66f,
        Stage1PropKind.Fence => 0.17f,
        Stage1PropKind.FirePile => 1.05f,
        _ => 1f
    };

    public static float FrontZ(in Stage1Instance instance) =>
        instance.Z + FrontLocalZ(instance.Kind) * ArcadeUnitsPerMeter * instance.Scale * instance.ScaleZ;

    public static float HalfWidth(in Stage1Instance instance)
    {
        var meters = instance.Kind switch
        {
            Stage1PropKind.WildernessGround or Stage1PropKind.VillageGround => 4.0f,
            Stage1PropKind.Ledge => 4.0f,
            Stage1PropKind.Tree => 2.6f,
            Stage1PropKind.Boulder => 2.0f,
            Stage1PropKind.CottageIntact or Stage1PropKind.CottageBurning => 2.8f,
            Stage1PropKind.Fence => 1.8f,
            Stage1PropKind.FirePile => 1.1f,
            _ => 2f
        };
        return meters * ArcadeUnitsPerMeter * instance.Scale;
    }

    public static void ShadowCoord(float arcadeX, float arcadeZ, float heightArcade, double cameraX,
        out float u, out float v, out float depth)
    {
        var screenX = arcadeX - 4096.0 + cameraX + 8.0;
        u = (float)((screenX + 40.0) / 400.0);
        v = (arcadeZ - 4088f) / 280f;
        depth = 1f - heightArcade / 140f;
    }

    private static Stage1Instance[] BuildLayout()
    {
        var list = new List<Stage1Instance>(MaxInstances);
        var originY = InstanceOriginY(FloorY);
        var tile = GroundTileArcade;
        var first = WorldXMin + tile * 0.5f;
        for (var x = first; x <= WorldXMax; x += tile)
        {
            var village = x >= VillageStartX;
            var walkMeshZ = village ? VillageWalkMeshZ : WildernessWalkMeshZ;
            var groundZ = LaneZ - walkMeshZ * ArcadeUnitsPerMeter;
            list.Add(new Stage1Instance(
                village ? Stage1PropKind.VillageGround : Stage1PropKind.WildernessGround,
                x, groundZ, originY, 1f, 1f, 0));
        }

        var ledgeY = InstanceOriginY(LedgeY);
        var ledgeZ = LedgeFrontZ - VillageFrontLocalZ * ArcadeUnitsPerMeter * LedgeScaleZ;
        list.Add(new Stage1Instance(Stage1PropKind.Ledge, 4900f, ledgeZ, ledgeY, 1f, LedgeScaleZ, 0));
        list.Add(new Stage1Instance(Stage1PropKind.Ledge, 5140f, ledgeZ, ledgeY, 1f, LedgeScaleZ, 0));

        float[] treeX = [4128, 4210, 4295, 4388, 4460, 4555, 4610, 4705, 4740];
        float[] treeZ = [4118, 4102, 4106, 4120, 4124, 4108, 4110, 4126, 4128];
        for (var i = 0; i < treeX.Length; i++)
            list.Add(Prop(Stage1PropKind.Tree, treeX[i], treeZ[i], originY, 0.98f + (i % 3) * 0.05f, i));

        float[] boulderX = [4190, 4375, 4530, 4695, 4760];
        float[] boulderZ = [4148, 4136, 4152, 4140, 4156];
        for (var i = 0; i < boulderX.Length; i++)
            list.Add(Prop(Stage1PropKind.Boulder, boulderX[i], boulderZ[i], originY, BoulderScale + (i % 2) * 0.06f, i));

        // Sit the houses on the back lip of the lane so the retaining wall does not hide them
        // and the roofs stay inside the 224-line arcade frame.
        const float cottageZ = 4162f;
        list.Add(Prop(Stage1PropKind.CottageIntact, 4840, cottageZ, originY, CottageScale, 1));
        list.Add(Prop(Stage1PropKind.CottageBurning, 5000, cottageZ - 4f, originY, CottageScale, 2));
        list.Add(Prop(Stage1PropKind.CottageIntact, 5160, cottageZ + 2f, originY, CottageScale, 3));
        list.Add(Prop(Stage1PropKind.CottageBurning, 5320, cottageZ - 6f, originY, CottageScale, 4));
        list.Add(Prop(Stage1PropKind.CottageIntact, 5480, cottageZ, originY, CottageScale, 5));
        list.Add(Prop(Stage1PropKind.CottageBurning, 5620, cottageZ - 4f, originY, CottageScale, 6));

        list.Add(Prop(Stage1PropKind.FirePile, 5060, 4190, originY, FirePileScale, 7));
        list.Add(Prop(Stage1PropKind.FirePile, 5195, 4188, originY, FirePileScale + 0.04f, 8));
        list.Add(Prop(Stage1PropKind.FirePile, 5350, 4288, originY, FirePileScale, 9));
        list.Add(Prop(Stage1PropKind.FirePile, 5445, 4176, originY, FirePileScale - 0.04f, 10));

        var fenceStep = 3.5f * ArcadeUnitsPerMeter;
        var fenceId = 11;
        for (var x = 4840f; x <= 5560f; x += fenceStep)
            list.Add(Prop(Stage1PropKind.Fence, x, 4324f, originY, 1f, fenceId++));

        return list.ToArray();
    }

    private static Stage1Instance Prop(Stage1PropKind kind, float x, float z, float y, float scale, int lightId) =>
        new(kind, x, z, y, scale, 1f, lightId);
}
