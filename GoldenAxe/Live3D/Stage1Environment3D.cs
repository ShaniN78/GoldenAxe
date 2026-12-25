using System;
using System.Collections.Generic;
using System.Numerics;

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
    FirePile,
    TurtleVillageSign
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
    public const float VillageWalkMeshZ = 1.10f;
    public const float RuinsWalkMeshZ = 1.35f;
    public const float VillageWallLocalZ = -1.98f;
    public const float VillageWallLipLocalZ = -1.18f;
    public const float VillageFrontLocalZ = 3.0f;
    public const float LedgeScaleZ = 0.42f;
    public const float LedgeFrontZ = 4223f;
    public const float RuinsLedgeFrontZ = 4190f;
    public const float CottageScale = 0.22f;
    public const float CottageCenterZ = 4182f;
    public const float PlateauEndX = 5207f;
    public const float RidgeCottageScale = 0.18f;
    public const float RidgeCottageCenterZ = 4118f;
    public const float TurtleVillageSignX = 5444f;
    public const float TurtleVillageSignZ = 4134f;
    public const float TurtleVillageSignScale = 0.92f;
    public const float PickupDepthBias = 3.5f;
    public const float PotionHeightArcade = 20f;
    public const float FoodHeightArcade = 12f;
    public const string PotionModel = "props/magic_potion.glb";
    public const string FoodModel = "props/roast_meat.glb";
    public const string TurtleVillageSignModel = "environment/stage1/turtle_village_sign.glb";
    public const float FirePileScale = 0.42f;
    public const float TreeScale = 0.17f;
    public const float BoulderScale = 0.22f;
    public const float HeroHeightArcade = 46f;
    public const float ActorDepthBias = 22f;
    public const float WorldXMin = 4000f;
    public const float WorldXMax = 5700f;
    public const float VillageStartX = 4800f;
    public const float CullMargin = 220f;
    public const int MaxInstances = 96;

    public static bool Enabled { get; set; } = true;

    public static readonly StageLighting WildernessMood = new(
        0.36f, 0.46f, 0.64f, 1.18f, 1.16f, 1.04f, -0.42f, 0.74f, -0.46f,
        0.70f, 0.84f, 1.06f, 0.34f, 1.00f, 1.02f, 1.08f, 0.16f, false, true);

    public static readonly StageLighting VillageMood = new(
        0.48f, 0.34f, 0.30f, 1.42f, 0.96f, 0.52f, -0.28f, 0.70f, -0.54f,
        1.06f, 0.74f, 0.56f, 0.36f, 1.10f, 0.96f, 0.82f, 0.18f, true, false);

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
            if (instance.Kind is not (Stage1PropKind.CottageBurning or Stage1PropKind.FirePile or Stage1PropKind.CottageIntact or Stage1PropKind.TurtleVillageSign))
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
                Y = instance.Y - 2.2f * ArcadeUnitsPerMeter * instance.Scale + 0.6f * MathF.Sin(tick * 0.41f + instance.LightId),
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
                Y = instance.Y - 0.6f * ArcadeUnitsPerMeter * instance.Scale,
                Z = instance.Z + jitterZ * 0.6f,
                R = 1f, G = 0.55f, B = 0.18f,
                Radius = 160f,
                Intensity = 1.35f * flicker,
                Kind = PointLightKind.Torch
            };
        }
        if (instance.Kind == Stage1PropKind.TurtleVillageSign)
        {
            return new PointLight
            {
                X = instance.X,
                Y = instance.Y - 0.72f * ArcadeUnitsPerMeter,
                Z = instance.Z + 22f,
                R = 1f, G = 0.86f, B = 0.62f,
                Radius = 96f,
                Intensity = 1.15f,
                Kind = PointLightKind.Torch
            };
        }
        return new PointLight
        {
            X = instance.X,
            Y = instance.Y - 1.6f * ArcadeUnitsPerMeter * instance.Scale,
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
        Stage1PropKind.TurtleVillageSign => TurtleVillageSignModel,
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
        Stage1PropKind.TurtleVillageSign => 0.38f,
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
            Stage1PropKind.TurtleVillageSign => 1.05f,
            _ => 2f
        };
        return meters * ArcadeUnitsPerMeter * instance.Scale;
    }

    // Light-space coordinates use the floor as Y=0. Pitch is only a view transform.
    internal static Matrix4x4 ShadowTransform(double cameraX, StageLighting stage)
    {
        var sunY = Math.Max(0.25f, stage.SunY);
        return new Matrix4x4(
            1f / 448f, 0, 0, 0,
            -stage.SunX / sunY / 448f, stage.SunZ / sunY / 384f, -1f / 256f, 0,
            0, 1f / 384f, 0, 0,
            (float)((cameraX - 4096 + 8 + 64) / 448), -4000f / 384f, 240f / 256f, 1);
    }

    public static void ShadowCoord(float arcadeX, float arcadeZ, float heightArcade, double cameraX,
        out float u, out float v, out float depth)
    {
        var point = Vector3.Transform(new Vector3(arcadeX, heightArcade, arcadeZ), ShadowTransform(cameraX, WildernessMood));
        (u, v, depth) = (point.X, point.Y, point.Z);
    }

    // Fixed rotations break up repeated meshes without moving ground seams or gameplay landmarks.
    internal static float PropYaw(in Stage1Instance instance) => instance.Kind switch
    {
        Stage1PropKind.Tree => (instance.LightId * 2.4f) % MathF.Tau,
        Stage1PropKind.Boulder => (instance.LightId * 1.73f) % MathF.Tau,
        Stage1PropKind.CottageIntact or Stage1PropKind.CottageBurning => (instance.LightId % 3 - 1) * 0.115f,
        Stage1PropKind.FirePile => (instance.LightId % 5 - 2) * 0.17f,
        _ => 0
    };

    private static Stage1Instance[] BuildLayout()
    {
        var list = new List<Stage1Instance>(MaxInstances);
        var originY = InstanceOriginY(FloorY);
        var tile = GroundTileArcade;
        var first = WorldXMin + tile * 0.5f;
        for (var x = first; x <= WorldXMax; x += tile)
        {
            var village = x >= VillageStartX;
            var walkMeshZ = !village ? WildernessWalkMeshZ
                : x > PlateauEndX ? RuinsWalkMeshZ
                : VillageWalkMeshZ;
            var groundZ = LaneZ - walkMeshZ * ArcadeUnitsPerMeter;
            list.Add(new Stage1Instance(
                village ? Stage1PropKind.VillageGround : Stage1PropKind.WildernessGround,
                x, groundZ, originY, 1f, 1f, 0));
        }

        float[] treeX = [4128, 4210, 4295, 4388, 4460, 4555, 4610, 4705, 4740];
        float[] treeZ = [4142, 4136, 4140, 4146, 4138, 4134, 4144, 4148, 4140];
        for (var i = 0; i < treeX.Length; i++)
            list.Add(Prop(Stage1PropKind.Tree, treeX[i], treeZ[i], FloorY, TreeScale + (i % 3) * 0.008f, i));

        float[] boulderX = [4188, 4368, 4524, 4688, 4290, 4475, 4640];
        float[] boulderZ = [4166, 4158, 4164, 4160, 4304, 4308, 4302];
        for (var i = 0; i < boulderX.Length; i++)
            list.Add(Prop(Stage1PropKind.Boulder, boulderX[i], boulderZ[i], FloorY, BoulderScale + (i % 2) * 0.015f, i));

        // Plateau cottages sit on the real HeightMap cliff. After the cliff drops,
        // cottages stay behind the walkable 4864 lane so the boss arena stays flat.
        list.Add(Prop(Stage1PropKind.CottageIntact, 4860, CottageCenterZ, LedgeY, CottageScale, 1));
        list.Add(Prop(Stage1PropKind.CottageBurning, 5010, CottageCenterZ - 2f, LedgeY, CottageScale, 2));
        list.Add(Prop(Stage1PropKind.CottageIntact, 5160, CottageCenterZ + 2f, LedgeY, CottageScale, 3));
        list.Add(Prop(Stage1PropKind.CottageBurning, 5310, RidgeCottageCenterZ - 2f, FloorY, RidgeCottageScale, 4));
        list.Add(Prop(Stage1PropKind.CottageIntact, 5528, RidgeCottageCenterZ, FloorY, RidgeCottageScale, 5));
        list.Add(Prop(Stage1PropKind.CottageBurning, 5600, RidgeCottageCenterZ - 2f, FloorY, RidgeCottageScale, 6));
        list.Add(Prop(Stage1PropKind.TurtleVillageSign, TurtleVillageSignX, TurtleVillageSignZ, FloorY, TurtleVillageSignScale, 0));

        list.Add(Prop(Stage1PropKind.FirePile, 4935, 4190, LedgeY, FirePileScale, 7));
        list.Add(Prop(Stage1PropKind.FirePile, 5120, 4188, LedgeY, FirePileScale, 8));
        list.Add(Prop(Stage1PropKind.FirePile, 5288, 4122, FloorY, FirePileScale, 9));
        list.Add(Prop(Stage1PropKind.FirePile, 5350, 4254, FloorY, FirePileScale, 10));
        list.Add(Prop(Stage1PropKind.FirePile, 5535, 4250, FloorY, FirePileScale - 0.02f, 11));

        var fenceStep = 3.5f * ArcadeUnitsPerMeter;
        var fenceId = 12;
        for (var x = 4840f; x <= 5560f; x += fenceStep)
            list.Add(Prop(Stage1PropKind.Fence, x, 4324f, originY, 1f, fenceId++));

        return list.ToArray();
    }

    public static bool IsPickup(ActorKind kind) =>
        kind is ActorKind.Potion or ActorKind.CampPotion or ActorKind.Food;

    public static string PickupModel(ActorKind kind) =>
        kind == ActorKind.Food ? FoodModel : PotionModel;

    public static float PickupHeight(ActorKind kind) =>
        kind == ActorKind.Food ? FoodHeightArcade : PotionHeightArcade;

    /// <summary>Arcade Y (down) of a pickup so the mesh sits on the HeightMap floor.</summary>
    public static float PickupDrawY(double actorY, double groundY, ActorKind kind)
    {
        var floor = groundY > 3840 && groundY < 5248 ? groundY : FloorY;
        var y = Math.Min(actorY, floor);
        return (float)(y - PickupHeight(kind) - PickupDepthBias);
    }

    private static Stage1Instance Prop(Stage1PropKind kind, float x, float z, float y, float scale, int lightId) =>
        new(kind, x, z, y, scale, 1f, lightId);
}
