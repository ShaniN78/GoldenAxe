using System;
using System.Collections.Generic;

namespace GoldenAxe;

internal readonly record struct Stage1CliffRock(
    string Model,
    float X, float Z, float Y,
    float Yaw,
    float ClipMinX, float ClipMaxX,
    float ClipMinZ, float ClipMaxZ);

/// <summary>
/// Places sculpted cliff-wall and end-cap GLBs on HeightMap==4816 boundaries.
/// Tiles stay at native rock proportions; partial ends are clipped, never stretched.
/// </summary>
internal static class Stage1CliffRocks
{
    public const float WallTileArcade = 82f;
    public const float EndTileArcade = 56f;
    public const string WallModel = "environment/stage1/cliff_wall_rock.glb";
    public const string EndModel = "environment/stage1/cliff_end_rock.glb";

    private static readonly Stage1CliffRock[] s_instances = Build();

    public static IReadOnlyList<Stage1CliffRock> Instances => s_instances;

    public static bool CoversOnlyCliffBounds()
    {
        Stage1HeightField.CliffBounds(out var minX, out var maxX, out var minZ, out var maxZ);
        if (minX > maxX || s_instances.Length == 0)
            return false;
        foreach (var rock in s_instances)
        {
            if (rock.X < minX - WallTileArcade || rock.X > maxX + WallTileArcade)
                return false;
            if (rock.Z < minZ - EndTileArcade || rock.Z > maxZ + EndTileArcade + 8f)
                return false;
            if (rock.Y != Stage1Environment3D.FloorY)
                return false;
        }
        return true;
    }

    public static bool BossArenaHasNoRocks()
    {
        foreach (var rock in s_instances)
        {
            if (rock.ClipMinX > 5208.05f || rock.X > 5208.05f + WallTileArcade)
                return false;
        }
        return Stage1HeightField.BossArenaIsFlat();
    }

    private static Stage1CliffRock[] Build()
    {
        var list = new List<Stage1CliffRock>(32);
        const int cell = Stage1HeightField.Cell;
        var floor = Stage1Environment3D.FloorY;

        for (var row = 0; row < 64; row++)
        {
            var z0 = 3968 + row * cell;
            var z1 = z0 + cell;
            AddWallRuns(list, z0, z1, front: true, floor);
            AddWallRuns(list, z0, z1, front: false, floor);
        }

        for (var column = 0; column < 256; column++)
        {
            var x0 = 4096 + column * cell;
            var x1 = x0 + cell;
            AddEndRuns(list, x0, x1, left: true, floor);
            AddEndRuns(list, x0, x1, left: false, floor);
        }

        return list.ToArray();
    }

    private static void AddWallRuns(List<Stage1CliffRock> list, int z0, int z1, bool front, float floor)
    {
        const int cell = Stage1HeightField.Cell;
        var runStart = int.MinValue;
        var runEnd = int.MinValue;
        for (var column = 0; column <= 256; column++)
        {
            var exposed = false;
            var x0 = 0;
            var x1 = 0;
            if (column < 256)
            {
                x0 = 4096 + column * cell;
                x1 = x0 + cell;
                if (Stage1HeightField.IsCliff(x0 + 0.5, z0 + 0.5))
                {
                    exposed = front
                        ? !Stage1HeightField.IsCliff(x0 + 0.5, z1 + 0.5)
                        : !Stage1HeightField.IsCliff(x0 + 0.5, z0 - 0.5);
                }
            }

            if (exposed)
            {
                if (runStart == int.MinValue)
                    runStart = x0;
                runEnd = x1;
                continue;
            }

            if (runStart != int.MinValue)
            {
                var planeZ = front ? z1 : z0;
                TileWall(list, runStart, runEnd, planeZ, front ? 0f : MathF.PI, floor);
                runStart = int.MinValue;
            }
        }
    }

    private static void TileWall(List<Stage1CliffRock> list, int runStart, int runEnd, float planeZ, float yaw, float floor)
    {
        var length = runEnd - runStart;
        if (length <= 0)
            return;
        // HeightMap cliff ends step every 8 arcade units. A clipped 82-unit wall
        // on those short faces reads as a detached fin, so the solid step mesh
        // stays in charge there and GLB walls cover only the long cliff runs.
        if (length < WallTileArcade)
            return;
        if (length <= WallTileArcade)
        {
            list.Add(new Stage1CliffRock(
                WallModel, (runStart + runEnd) * 0.5f, planeZ, floor, yaw,
                runStart, runEnd, planeZ - 24f, planeZ + 24f));
            return;
        }

        var tiles = (int)Math.Ceiling(length / WallTileArcade);
        for (var k = 0; k < tiles; k++)
        {
            var x = runStart + (k + 0.5f) * WallTileArcade;
            list.Add(new Stage1CliffRock(
                WallModel, x, planeZ, floor, yaw,
                runStart, runEnd, planeZ - 24f, planeZ + 24f));
        }
    }

    private static void AddEndRuns(List<Stage1CliffRock> list, int x0, int x1, bool left, float floor)
    {
        const int cell = Stage1HeightField.Cell;
        var runStart = int.MinValue;
        var runEnd = int.MinValue;
        for (var row = 0; row <= 64; row++)
        {
            var exposed = false;
            var z0 = 0;
            var z1 = 0;
            if (row < 64)
            {
                z0 = 3968 + row * cell;
                z1 = z0 + cell;
                if (Stage1HeightField.IsCliff(x0 + 0.5, z0 + 0.5))
                {
                    exposed = left
                        ? !Stage1HeightField.IsCliff(x0 - 0.5, z0 + 0.5)
                        : !Stage1HeightField.IsCliff(x1 + 0.5, z0 + 0.5);
                }
            }

            if (exposed)
            {
                if (runStart == int.MinValue)
                    runStart = z0;
                runEnd = z1;
                continue;
            }

            if (runStart != int.MinValue)
            {
                TileEnd(list, left ? x0 : x1, runStart, runEnd, left ? 0f : MathF.PI, floor);
                runStart = int.MinValue;
            }
        }
    }

    private static void TileEnd(List<Stage1CliffRock> list, float planeX, int runStart, int runEnd, float yaw, float floor)
    {
        var length = runEnd - runStart;
        if (length <= 0)
            return;
        // The end-cap GLB is authored for a 56-unit straight side. Stage 1's
        // HeightMap steps are 8–16 units deep, so short sides keep the solid
        // procedural step faces instead of thin clipped caps.
        if (length < EndTileArcade)
            return;
        if (length <= EndTileArcade)
        {
            list.Add(new Stage1CliffRock(
                EndModel, planeX, (runStart + runEnd) * 0.5f, floor, yaw,
                planeX - 24f, planeX + 24f, runStart, runEnd));
            return;
        }

        var tiles = (int)Math.Ceiling(length / EndTileArcade);
        for (var k = 0; k < tiles; k++)
        {
            var z = runStart + (k + 0.5f) * EndTileArcade;
            list.Add(new Stage1CliffRock(
                EndModel, planeX, z, floor, yaw,
                planeX - 24f, planeX + 24f, runStart, runEnd));
        }
    }
}
