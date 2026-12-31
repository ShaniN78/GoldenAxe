using System;
using System.Collections.Generic;

namespace GoldenAxe;

internal enum Stage3PropKind : byte
{
    Shelter,
    Palisade,
    CreatureHead,
    BrokenBridge,
    TimberHouse,
    StoneGatehouse,
    PlasterFacade,
    Boulder,
    GnarledTree,
    BushyTree,
    Fence,
    CliffRock
}

internal readonly record struct Stage3Instance(
    Stage3PropKind Kind,
    float X, float Z, float Y,
    float Scale,
    float Yaw,
    int Id);

/// <summary>
/// Stage 3 medieval town (AreaIndex 2) full-3D layout in arcade world units.
/// Placement follows the original backdrop silhouettes and never writes gameplay.
/// </summary>
internal static class Stage3Environment3D
{
    public const float ArcadeUnitsPerMeter = Stage1Environment3D.ArcadeUnitsPerMeter;
    public const float FloorY = Stage3HeightField.FloorY;
    public const float LaneZ = 4240f;
    public const float CullMargin = 260f;
    public const int MaxInstances = 220;
    public const int BossProgress = 5312;
    public const int TurtleBlinkCycle = 130;
    public const float PalisadeWidthMeters = 1.71f;
    public const string ShelterModel = "environment/stage3/stage3_opening_shelter.glb";
    public const string PalisadeModel = "environment/stage3/stage3_log_palisade.glb";
    public const string CreatureHeadModel = "environment/stage3/stage3_giant_creature_head.glb";
    public const string BrokenBridgeModel = "environment/stage3/stage3_broken_bridge.glb";
    public const string TimberHouseModel = "environment/stage3/stage3_timber_house.glb";
    public const string StoneGatehouseModel = "environment/stage3/stage3_stone_gatehouse.glb";
    public const string PlasterFacadeModel = "environment/stage3/stage3_plaster_facade.glb";
    public const string BoulderModel = "environment/stage1/stage1_boulder_cluster.glb";
    public const string GnarledTreeModel = "environment/stage1/stage1_tree_gnarled.glb";
    public const string BushyTreeModel = "environment/stage2/stage2_bushy_tree.glb";
    public const string FenceModel = "environment/stage1/stage1_fence_post.glb";
    public const string CliffRockModel = "environment/stage1/cliff_wall_rock.glb";
    public const float HeadScale = 0.50f;
    public const float HeadX = 4768f;
    public const float HeadZ = 4296f;
    public const float HeadOriginY = 4986f;
    public const float EyeLocalX = 1.66f;
    public const float EyeLocalY = 3.67f;
    public const float EyeLocalZ = 0.84f;
    public const float BridgeDeckLocalY = 3.40f;
    public const float LeftBridgeScale = 0.38f;
    public const float RightBridgeScale = 0.42f;
    public const float TownDoorX = 5136f;
    public const float TownDoorZ = 4168f;
    public const float BossDoorX = 5472f;
    public const float BossDoorZ = 4040f;

    public static bool Enabled { get; set; } = true;

    public static readonly StageLighting DayMood = new(
        0.40f, 0.50f, 0.70f, 1.18f, 1.14f, 1.04f, -0.36f, 0.80f, -0.46f,
        0.76f, 0.86f, 1.06f, 0.28f, 1.00f, 1.02f, 1.10f, 0.10f, false, true);

    public static readonly StageLighting BossMood = new(
        0.62f, 0.36f, 0.32f, 1.42f, 0.86f, 0.52f, -0.28f, 0.70f, -0.54f,
        1.16f, 0.62f, 0.48f, 0.40f, 1.18f, 0.88f, 0.78f, 0.20f, false, true);

    private static readonly Stage3Instance[] s_instances = BuildLayout();

    public static IReadOnlyList<Stage3Instance> Instances => s_instances;

    public static IEnumerable<string> ModelPaths()
    {
        yield return ShelterModel;
        yield return PalisadeModel;
        yield return CreatureHeadModel;
        yield return BrokenBridgeModel;
        yield return TimberHouseModel;
        yield return StoneGatehouseModel;
        yield return PlasterFacadeModel;
        yield return BoulderModel;
        yield return GnarledTreeModel;
        yield return BushyTreeModel;
        yield return FenceModel;
        yield return CliffRockModel;
    }

    public static bool IsStage3(int areaIndex, bool isCamp) => areaIndex == 2 && !isCamp;

    public static bool IsActive(SceneSnapshot snapshot) =>
        Enabled && snapshot != null && IsStage3(snapshot.AreaIndex, snapshot.IsCamp);

    public static bool IsActive(Game game) =>
        Enabled && game != null && IsStage3(game.AreaIndex, game.IsCamp);

    public static float BossBlend(Game game)
    {
        if (!IsActive(game))
            return 0f;
        if (game.Progress < BossProgress && game.BossPaletteTick < 0)
            return 0f;
        if (game.BossPaletteTick >= 0)
            return Math.Clamp((game.TickCount - game.BossPaletteTick) / 150f, 0f, 1f);
        return Math.Clamp(((float)game.Progress - (BossProgress - 80f)) / 80f, 0f, 1f);
    }

    public static StageLighting? MoodFor(Game game)
    {
        if (!IsActive(game))
            return null;
        return StageLighting.Lerp(DayMood, BossMood, BossBlend(game));
    }

    public static string ModelPath(Stage3PropKind kind) => kind switch
    {
        Stage3PropKind.Shelter => ShelterModel,
        Stage3PropKind.Palisade => PalisadeModel,
        Stage3PropKind.CreatureHead => CreatureHeadModel,
        Stage3PropKind.BrokenBridge => BrokenBridgeModel,
        Stage3PropKind.TimberHouse => TimberHouseModel,
        Stage3PropKind.StoneGatehouse => StoneGatehouseModel,
        Stage3PropKind.PlasterFacade => PlasterFacadeModel,
        Stage3PropKind.Boulder => BoulderModel,
        Stage3PropKind.GnarledTree => GnarledTreeModel,
        Stage3PropKind.BushyTree => BushyTreeModel,
        Stage3PropKind.Fence => FenceModel,
        Stage3PropKind.CliffRock => CliffRockModel,
        _ => null
    };

    public static float HalfWidth(in Stage3Instance instance)
    {
        var meters = instance.Kind switch
        {
            Stage3PropKind.Shelter => 2.15f,
            Stage3PropKind.Palisade => 0.86f,
            Stage3PropKind.CreatureHead => 3.33f,
            Stage3PropKind.BrokenBridge => 2.77f,
            Stage3PropKind.TimberHouse => 1.69f,
            Stage3PropKind.StoneGatehouse => 2.09f,
            Stage3PropKind.PlasterFacade => 1.88f,
            Stage3PropKind.Boulder => 2.0f,
            Stage3PropKind.GnarledTree => 2.4f,
            Stage3PropKind.BushyTree => 2.29f,
            Stage3PropKind.Fence => 0.4f,
            Stage3PropKind.CliffRock => 1.2f,
            _ => 2f
        };
        return meters * ArcadeUnitsPerMeter * instance.Scale;
    }

    public static bool Visible(in Stage3Instance instance, double progress)
    {
        var half = HalfWidth(instance);
        var left = progress - 1f - CullMargin;
        var right = progress + ArcadeData.Width + CullMargin;
        return instance.X + half >= left && instance.X - half <= right;
    }

    public static int CollectVisible(double progress, Span<Stage3Instance> destination)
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

    public static float PropYaw(in Stage3Instance instance) => instance.Yaw;

    public static bool IsFoliage(Stage3PropKind kind) =>
        kind is Stage3PropKind.BushyTree or Stage3PropKind.GnarledTree;

    public static bool IsForeground(in Stage3Instance instance) =>
        instance.Z >= LaneZ + 48f;

    public static float TurtleBlink(int tick)
    {
        var phase = tick % TurtleBlinkCycle;
        if (phase < 100)
            return 0f;
        if (phase < 110)
            return (phase - 100) / 10f;
        if (phase < 120)
            return 1f;
        return 1f - (phase - 120) / 10f;
    }

    public static float DoorOpen(Game game, float doorX)
    {
        if (game == null)
            return 0f;
        var open = 0f;
        foreach (var actor in game.Actors)
        {
            if (actor.State != FighterState.Entering || actor.EntranceDoor is not { } door)
                continue;
            if (Math.Abs(door.X - doorX) > 8)
                continue;
            open = Math.Max(open, DoorOpenAmount(actor.StateTicks));
        }
        return open;
    }

    public static float DoorOpenAmount(int stateTicks)
    {
        if (stateTicks < Game.StageFiveDoorOpeningTicks)
            return stateTicks / (float)Game.StageFiveDoorOpeningTicks;
        if (stateTicks < Game.DoorCloseStart)
            return 1f;
        if (stateTicks < Game.DoorEntranceDuration)
            return 1f - (stateTicks - Game.DoorCloseStart) / (float)Game.StageFiveDoorOpeningTicks;
        return 0f;
    }

    public static float PalisadeSpacing(float scale) =>
        PalisadeWidthMeters * ArcadeUnitsPerMeter * scale;

    public static float BridgeOriginY(float scale) =>
        Stage3HeightField.BridgeY + BridgeDeckLocalY * ArcadeUnitsPerMeter * scale;

    private static Stage3Instance[] BuildLayout()
    {
        var list = new List<Stage3Instance>(MaxInstances);
        var id = 0;

        list.Add(Prop(Stage3PropKind.Shelter, 4268, ScenicZ(4268, 4144), GroundY(4268, 4144), 0.50f, 0.04f, id++));

        var openingScale = 0.40f;
        var openingStep = PalisadeSpacing(openingScale);
        for (var x = 4116f; x <= 4424f; x += openingStep)
        {
            if (x is >= 4204f and <= 4272f)
                continue;
            list.Add(Prop(Stage3PropKind.Palisade, x, ScenicZ(x, 4136), GroundY(x, 4136), openingScale, 0f, id++));
        }

        float[] rockX = [4148, 4196, 4288, 4360, 4412, 4468];
        for (var i = 0; i < rockX.Length; i++)
        {
            list.Add(Prop(Stage3PropKind.Boulder, rockX[i], 4160 + (i % 3) * 4, GroundY(rockX[i], 4160),
                0.20f + (i % 3) * 0.02f, (i * 1.3f) % MathF.Tau, id++));
            list.Add(Prop(Stage3PropKind.CliffRock, rockX[i] + 16, 4318, GroundY(rockX[i], 4288) - 8f,
                0.18f, 0.2f, id++));
        }

        float[] treeX = [4128, 4180, 4272, 4348, 4416, 4472];
        for (var i = 0; i < treeX.Length; i++)
        {
            list.Add(Prop(Stage3PropKind.GnarledTree, treeX[i], 4118, GroundY(treeX[i], 4136),
                0.18f + (i % 2) * 0.015f, (i * 1.7f) % MathF.Tau, id++));
            list.Add(Prop(Stage3PropKind.BushyTree, treeX[i] + 22, 4126, GroundY(treeX[i] + 22, 4136),
                0.26f, (i * 1.1f) % MathF.Tau, id++));
        }

        for (var x = 4124f; x <= 4280f; x += 28f)
            list.Add(Prop(Stage3PropKind.Fence, x, 4156, GroundY(x, 4156), 0.55f, 0f, id++));

        var towerScale = 0.52f;
        var towerStep = PalisadeSpacing(towerScale);
        for (var x = 4588f; x <= 4720f; x += towerStep)
            list.Add(Prop(Stage3PropKind.Palisade, x, ScenicZ(x, 4148), GroundY(x, 4168), towerScale, 0f, id++));

        list.Add(Prop(Stage3PropKind.CreatureHead, HeadX, HeadZ, HeadOriginY, HeadScale, 0f, id++));
        list.Add(Prop(Stage3PropKind.BrokenBridge, 4756, 4196, BridgeOriginY(LeftBridgeScale), LeftBridgeScale, 0f, id++));
        list.Add(Prop(Stage3PropKind.BrokenBridge, 4888, 4196, BridgeOriginY(RightBridgeScale), RightBridgeScale, MathF.PI, id++));

        list.Add(Prop(Stage3PropKind.TimberHouse, 5016, ScenicZ(5016, 4144), GroundY(5016, 4168), 0.50f, 0.02f, id++));
        list.Add(Prop(Stage3PropKind.StoneGatehouse, TownDoorX, TownDoorZ, GroundY(TownDoorX, TownDoorZ), 0.52f, 0f, id++));
        list.Add(Prop(Stage3PropKind.StoneGatehouse, BossDoorX, BossDoorZ, GroundY(BossDoorX, BossDoorZ), 0.52f, 0f, id++));
        list.Add(Prop(Stage3PropKind.PlasterFacade, 5568, ScenicZ(5568, 4064), GroundY(5568, 4080), 0.54f, 0f, id++));
        list.Add(Prop(Stage3PropKind.TimberHouse, 5278, ScenicZ(5278, 4128), GroundY(5278, 4168), 0.28f, -0.04f, id++));

        return list.ToArray();
    }

    private static float ScenicZ(float x, float preferred)
    {
        var column = Math.Clamp(Stage3HeightField.Column(x), 0, 255);
        var back = Stage3HeightField.BackWalkableZ(column);
        var scenic = back - 20f;
        return Math.Min(preferred, scenic);
    }

    private static float GroundY(float x, float z)
    {
        var ground = Stage3HeightField.Ground(x, z);
        if (Stage3HeightField.IsWalkable(ground))
            return ground;
        var column = Math.Clamp(Stage3HeightField.Column(x), 0, 255);
        for (var row = 0; row < 64; row++)
        {
            var cell = Stage3HeightField.GroundAt(column, row);
            if (Stage3HeightField.IsWalkable(cell))
                return cell;
        }
        return x >= 4728 && x <= 4943 ? Stage3HeightField.BridgeY :
            x >= 4552 && x < 4728 ? Stage3HeightField.NeckY : Stage3HeightField.ClearingY;
    }

    private static Stage3Instance Prop(Stage3PropKind kind, float x, float z, float y, float scale, float yaw, int id) =>
        new(kind, x, z, y, scale, yaw, id);
}
