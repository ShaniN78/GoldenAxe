using System;
using System.Collections.Generic;

namespace GoldenAxe;

internal enum Stage2PropKind : byte
{
    Sign,
    Boulder,
    GnarledTree,
    RootsTree,
    BushyTree,
    HutSmall,
    HutPorch,
    VillageHall
}

internal readonly record struct Stage2Instance(
    Stage2PropKind Kind,
    float X, float Z, float Y,
    float Scale,
    int Id);

/// <summary>
/// Stage 2 Turtle Village (AreaIndex 1) full-3D layout in arcade world units.
/// Placement follows the original backdrop silhouettes and never writes gameplay.
/// </summary>
internal static class Stage2Environment3D
{
    public const float ArcadeUnitsPerMeter = Stage1Environment3D.ArcadeUnitsPerMeter;
    public const float FloorY = Stage2HeightField.FloorY;
    public const float TurtleY = Stage2HeightField.TurtleY;
    public const float LaneZ = 4240f;
    public const float CullMargin = 240f;
    public const int MaxInstances = 192;
    public const int BossProgress = 5312;
    public const string SignModel = Stage1Environment3D.TurtleVillageSignModel;
    public const string BoulderModel = "environment/stage1/stage1_boulder_cluster.glb";
    public const string GnarledTreeModel = "environment/stage1/stage1_tree_gnarled.glb";
    public const string RootsTreeModel = "environment/stage2/stage2_turtle_roots_tree.glb";
    public const string BushyTreeModel = "environment/stage2/stage2_bushy_tree.glb";
    public const string HutSmallModel = "environment/stage2/stage2_hut_small.glb";
    public const string HutPorchModel = "environment/stage2/stage2_hut_porch.glb";
    public const string VillageHallModel = "environment/stage2/stage2_village_hall.glb";
    public const string HangingCliffModel = Stage2CliffDressing.HangingModel;

    public static bool Enabled { get; set; } = true;

    public static readonly StageLighting DayMood = new(
        0.42f, 0.50f, 0.68f, 1.16f, 1.12f, 1.02f, -0.38f, 0.78f, -0.48f,
        0.78f, 0.86f, 1.04f, 0.30f, 1.00f, 1.02f, 1.08f, 0.12f, false, true);

    public static readonly StageLighting BossMood = new(
        0.52f, 0.42f, 0.24f, 1.38f, 1.12f, 0.58f, -0.30f, 0.72f, -0.52f,
        1.08f, 0.86f, 0.42f, 0.36f, 1.14f, 1.02f, 0.74f, 0.18f, false, true);

    private static readonly Stage2Instance[] s_instances = BuildLayout();

    public static IReadOnlyList<Stage2Instance> Instances => s_instances;

    public static IEnumerable<string> ModelPaths()
    {
        yield return SignModel;
        yield return BoulderModel;
        yield return GnarledTreeModel;
        yield return RootsTreeModel;
        yield return BushyTreeModel;
        yield return HutSmallModel;
        yield return HutPorchModel;
        yield return VillageHallModel;
        yield return HangingCliffModel;
        yield return Stage2CliffDressing.WallModel;
        yield return Stage2CliffDressing.EndModel;
    }

    public static bool IsStage2(int areaIndex, bool isCamp) => areaIndex == 1 && !isCamp;

    public static bool IsActive(SceneSnapshot snapshot) =>
        Enabled && snapshot != null && IsStage2(snapshot.AreaIndex, snapshot.IsCamp);

    public static bool IsActive(Game game) =>
        Enabled && game != null && IsStage2(game.AreaIndex, game.IsCamp);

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

    public static string ModelPath(Stage2PropKind kind) => kind switch
    {
        Stage2PropKind.Sign => SignModel,
        Stage2PropKind.Boulder => BoulderModel,
        Stage2PropKind.GnarledTree => GnarledTreeModel,
        Stage2PropKind.RootsTree => RootsTreeModel,
        Stage2PropKind.BushyTree => BushyTreeModel,
        Stage2PropKind.HutSmall => HutSmallModel,
        Stage2PropKind.HutPorch => HutPorchModel,
        Stage2PropKind.VillageHall => VillageHallModel,
        _ => null
    };

    public static float HalfWidth(in Stage2Instance instance)
    {
        var meters = instance.Kind switch
        {
            Stage2PropKind.Sign => 1.05f,
            Stage2PropKind.Boulder => 2.0f,
            Stage2PropKind.GnarledTree => 2.4f,
            Stage2PropKind.RootsTree => 2.87f,
            Stage2PropKind.BushyTree => 2.29f,
            Stage2PropKind.HutSmall => 1.75f,
            Stage2PropKind.HutPorch => 2.33f,
            Stage2PropKind.VillageHall => 2.80f,
            _ => 2f
        };
        return meters * ArcadeUnitsPerMeter * instance.Scale;
    }

    public static bool Visible(in Stage2Instance instance, double progress)
    {
        var half = HalfWidth(instance);
        var left = progress - 1f - CullMargin;
        var right = progress + ArcadeData.Width + CullMargin;
        return instance.X + half >= left && instance.X - half <= right;
    }

    public static int CollectVisible(double progress, Span<Stage2Instance> destination)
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

    public static float PropYaw(in Stage2Instance instance) => instance.Kind switch
    {
        Stage2PropKind.GnarledTree or Stage2PropKind.BushyTree or Stage2PropKind.RootsTree =>
            (instance.Id * 1.9f) % MathF.Tau,
        Stage2PropKind.Boulder => (instance.Id * 1.37f) % MathF.Tau,
        Stage2PropKind.HutSmall or Stage2PropKind.HutPorch or Stage2PropKind.VillageHall =>
            (instance.Id % 3 - 1) * 0.06f,
        _ => 0f
    };

    public static bool IsFoliage(Stage2PropKind kind) =>
        kind is Stage2PropKind.BushyTree or Stage2PropKind.RootsTree or Stage2PropKind.GnarledTree;

    public static bool IsForeground(in Stage2Instance instance) =>
        instance.Z >= LaneZ + 40f;

    private static Stage2Instance[] BuildLayout()
    {
        var list = new List<Stage2Instance>(MaxInstances);
        var id = 0;

        list.Add(Prop(Stage2PropKind.Sign, 4236, 4128, Stage2HeightField.PlateauY, 0.90f, id++));
        float[] ridgeX = [4128, 4168, 4212, 4260, 4308, 4356, 4404, 4452, 4496];
        for (var i = 0; i < ridgeX.Length; i++)
        {
            list.Add(Prop(Stage2PropKind.Boulder, ridgeX[i], 4144 + (i % 3) * 3, Stage2HeightField.PlateauY,
                0.22f + (i % 3) * 0.03f, id++));
            list.Add(Prop(Stage2PropKind.GnarledTree, ridgeX[i] + 18, 4126 + (i % 2) * 4, Stage2HeightField.PlateauY,
                0.17f + (i % 3) * 0.012f, id++));
        }

        float[] rootX = [4548, 4616, 4688, 4760, 4832];
        float[] rootZ = [4164, 4180, 4202, 4228, 4256];
        for (var i = 0; i < rootX.Length; i++)
            list.Add(Prop(Stage2PropKind.RootsTree, rootX[i], rootZ[i], GroundY(rootX[i], rootZ[i]), 0.31f + (i % 2) * 0.02f, id++));

        float[] bushX =
        [
            4520, 4576, 4636, 4696, 4756, 4816,
            4888, 4936, 4988, 5044, 5100, 5156, 5212, 5268, 5324, 5380, 5436, 5492, 5548, 5600
        ];
        for (var i = 0; i < bushX.Length; i++)
        {
            var z = ScenicZ(bushX[i], 4168 - (i % 3) * 6);
            list.Add(Prop(Stage2PropKind.BushyTree, bushX[i], z, GroundY(bushX[i], z),
                0.30f + (i % 3) * 0.014f, id++));
            if (bushX[i] >= 4870)
            {
                var back = ScenicZ(bushX[i] + 22, 4148);
                list.Add(Prop(Stage2PropKind.BushyTree, bushX[i] + 22, back, GroundY(bushX[i] + 22, back),
                    0.27f + (i % 2) * 0.02f, id++));
            }
        }

        list.Add(Hut(Stage2PropKind.HutSmall, 4904, 0.34f, id++));
        list.Add(Hut(Stage2PropKind.HutPorch, 5008, 0.33f, id++));
        list.Add(Hut(Stage2PropKind.HutPorch, 5112, 0.33f, id++));
        list.Add(Hut(Stage2PropKind.HutPorch, 5216, 0.33f, id++));
        list.Add(Hut(Stage2PropKind.VillageHall, 5368, 0.31f, id++));
        list.Add(Hut(Stage2PropKind.HutSmall, 5528, 0.33f, id++));

        return list.ToArray();
    }

    private static Stage2Instance Hut(Stage2PropKind kind, float x, float scale, int id)
    {
        var z = ScenicZ(x, 4188);
        return Prop(kind, x, z, GroundY(x, z), scale, id);
    }

    private static float ScenicZ(float x, float preferred)
    {
        var column = Math.Clamp(Stage2HeightField.Column(x), 0, 255);
        var back = Stage2HeightField.BackWalkableZ(column);
        var scenic = back - 28f;
        return Math.Min(preferred, scenic);
    }

    private static float GroundY(float x, float z)
    {
        var ground = Stage2HeightField.Ground(x, z);
        if (Stage2HeightField.IsWalkable(ground))
            return ground;
        var column = Math.Clamp(Stage2HeightField.Column(x), 0, 255);
        for (var row = 0; row < 64; row++)
        {
            var cell = Stage2HeightField.GroundAt(column, row);
            if (Stage2HeightField.IsWalkable(cell))
                return cell;
        }
        return x < 4528 ? Stage2HeightField.PlateauY : Stage2HeightField.TurtleY;
    }

    private static Stage2Instance Prop(Stage2PropKind kind, float x, float z, float y, float scale, int id) =>
        new(kind, x, z, y, scale, id);
}
