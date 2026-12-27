using System;
using System.Collections.Generic;

namespace GoldenAxe;

internal readonly record struct Stage2CliffProp(
    string Model,
    float X, float Z, float Y,
    float Yaw,
    float Scale,
    float ClipMinX, float ClipMaxX,
    float ClipMinZ, float ClipMaxZ);

/// <summary>
/// Places hanging-root cliff slabs and Stage 1 rock walls on Stage 2 pit boundaries.
/// Diagonal 8-unit stairs are grouped into long runs so tiles keep native size.
/// </summary>
internal static class Stage2CliffDressing
{
    public const float HangingTileArcade = 92f;
    public const float WallTileArcade = Stage1CliffRocks.WallTileArcade;
    public const float EndTileArcade = Stage1CliffRocks.EndTileArcade;
    public const string HangingModel = "environment/stage2/stage2_hanging_roots_cliff.glb";
    public const string WallModel = Stage1CliffRocks.WallModel;
    public const string EndModel = Stage1CliffRocks.EndModel;
    public const float HangingScale = 0.70f;
    public const float RockScale = 0.82f;

    private static readonly Stage2CliffProp[] s_instances = Build();

    public static IReadOnlyList<Stage2CliffProp> Instances => s_instances;

    public static bool CoversPitBoundaries()
    {
        if (s_instances.Length == 0)
            return false;
        foreach (var prop in s_instances)
        {
            if (prop.ClipMaxX < prop.ClipMinX || prop.ClipMaxZ < prop.ClipMinZ)
                return false;
        }
        return true;
    }

    public static bool DiagonalRootsKeepNativeSpan()
    {
        var wide = 0;
        foreach (var prop in s_instances)
        {
            if (prop.Model != HangingModel)
                continue;
            if (prop.X >= 4420f && prop.X <= 4540f &&
                (prop.ClipMaxX - prop.ClipMinX >= 48f || prop.ClipMaxZ - prop.ClipMinZ >= 48f))
                wide++;
        }
        return wide >= 2;
    }

    private static Stage2CliffProp[] Build()
    {
        var list = new List<Stage2CliffProp>(96);
        AddHorizontalRuns(list, front: true);
        AddHorizontalRuns(list, front: false);
        AddStairRuns(list);
        AddSideRuns(list);
        return list.ToArray();
    }

    private static void AddHorizontalRuns(List<Stage2CliffProp> list, bool front)
    {
        const int cell = Stage2HeightField.Cell;
        for (var row = 0; row < 64; row++)
        {
            var z0 = Stage2HeightField.CellZ0(row);
            var z1 = z0 + cell;
            var runStart = int.MinValue;
            var runEnd = int.MinValue;
            var ground = Stage2HeightField.PlateauY;
            for (var column = 0; column <= 256; column++)
            {
                var exposed = column < 256 && ExposedWalkable(column, row, 0, front ? 1 : -1);
                if (exposed && front && IsStairColumn(column))
                    exposed = false;
                if (exposed)
                {
                    if (runStart == int.MinValue)
                    {
                        runStart = Stage2HeightField.CellX0(column);
                        ground = Stage2HeightField.GroundAt(column, row);
                    }
                    runEnd = Stage2HeightField.CellX0(column) + cell;
                    continue;
                }
                if (runStart != int.MinValue)
                {
                    if (runEnd - runStart >= 40)
                        TileWall(list, runStart, runEnd, front ? z1 : z0, front ? 0f : MathF.PI, ground);
                    runStart = int.MinValue;
                }
            }
        }
    }

    private static bool IsStairColumn(int column)
    {
        if (!TryFrontEdge(column, out var row, out _))
            return false;
        var prev = column > 0 && TryFrontEdge(column - 1, out var prevRow, out _) && prevRow != row;
        var next = column < 255 && TryFrontEdge(column + 1, out var nextRow, out _) && nextRow != row;
        return prev || next;
    }

    private static void AddStairRuns(List<Stage2CliffProp> list)
    {
        var column = 1;
        while (column < 255)
        {
            if (!IsStairColumn(column) || !TryFrontEdge(column, out _, out _))
            {
                column++;
                continue;
            }
            var start = column;
            while (column < 255 && IsStairColumn(column))
                column++;
            var end = column - 1;
            if (end - start >= 2)
                TileStair(list, start, end);
        }
    }

    private static void TileStair(List<Stage2CliffProp> list, int start, int end)
    {
        var x0 = Stage2HeightField.CellX0(start);
        var x1 = Stage2HeightField.CellX0(end) + Stage2HeightField.Cell;
        var minZ = float.MaxValue;
        var maxZ = float.MinValue;
        for (var column = start; column <= end; column++)
        {
            if (!TryFrontEdge(column, out var row, out _))
                continue;
            var z = Stage2HeightField.CellZ0(row) + Stage2HeightField.Cell;
            minZ = Math.Min(minZ, z);
            maxZ = Math.Max(maxZ, z);
        }
        if (minZ > maxZ)
            return;

        var length = x1 - x0;
        var tiles = Math.Max(2, (int)Math.Ceiling(length / HangingTileArcade));
        for (var k = 0; k < tiles; k++)
        {
            var x = x0 + (k + 0.5f) * (length / tiles);
            var column = Math.Clamp(Stage2HeightField.Column(x), start, end);
            if (!TryFrontEdge(column, out var row, out var ground))
                continue;
            var z = Stage2HeightField.CellZ0(row) + Stage2HeightField.Cell;
            var hanging = ground <= Stage2HeightField.TurtleY;
            list.Add(new Stage2CliffProp(
                hanging ? HangingModel : WallModel,
                x, z, ground, 0f, hanging ? HangingScale : RockScale,
                x0 - 24f, x1 + 24f, minZ - 40f, maxZ + 40f));
            list.Add(new Stage2CliffProp(
                WallModel, x, z + 8f, ground, 0f, RockScale,
                x0 - 24f, x1 + 24f, minZ - 40f, maxZ + 40f));
        }
    }

    private static bool TryFrontEdge(int column, out int row, out int ground)
    {
        row = -1;
        ground = Stage2HeightField.PlateauY;
        for (var r = 63; r >= 0; r--)
        {
            if (!ExposedWalkable(column, r, 0, 1))
                continue;
            row = r;
            ground = Stage2HeightField.GroundAt(column, r);
            return true;
        }
        return false;
    }

    private static void TileWall(List<Stage2CliffProp> list, int runStart, int runEnd, float planeZ, float yaw, int ground)
    {
        var length = runEnd - runStart;
        var hanging = ground <= Stage2HeightField.PlateauY + 8;
        var tile = hanging ? HangingTileArcade : WallTileArcade;
        var model = hanging ? HangingModel : WallModel;
        var scale = hanging ? HangingScale : RockScale;
        var tiles = Math.Max(1, (int)Math.Ceiling(length / tile));
        for (var k = 0; k < tiles; k++)
        {
            var x = runStart + (k + 0.5f) * (length / tiles);
            list.Add(new Stage2CliffProp(
                model, x, planeZ, ground, yaw, scale,
                runStart - 8f, runEnd + 8f, planeZ - 40f, planeZ + 40f));
        }
        if (hanging)
        {
            var rockTiles = Math.Max(1, (int)Math.Ceiling(length / WallTileArcade));
            for (var k = 0; k < rockTiles; k++)
            {
                var x = runStart + (k + 0.5f) * (length / rockTiles);
                list.Add(new Stage2CliffProp(
                    WallModel, x, planeZ + (yaw == 0f ? 7f : -7f), ground, yaw, RockScale,
                    runStart - 8f, runEnd + 8f, planeZ - 40f, planeZ + 40f));
            }
        }
    }

    private static void AddSideRuns(List<Stage2CliffProp> list)
    {
        const int cell = Stage2HeightField.Cell;
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage2HeightField.CellX0(column);
            var x1 = x0 + cell;
            AddEndRuns(list, x0, x1, left: true);
            AddEndRuns(list, x0, x1, left: false);
        }
    }

    private static void AddEndRuns(List<Stage2CliffProp> list, int x0, int x1, bool left)
    {
        const int cell = Stage2HeightField.Cell;
        var column = Stage2HeightField.Column(x0 + 0.5);
        var runStart = int.MinValue;
        var runEnd = int.MinValue;
        var ground = Stage2HeightField.PlateauY;
        for (var row = 0; row <= 64; row++)
        {
            var exposed = row < 64 && ExposedWalkable(column, row, left ? -1 : 1, 0);
            if (exposed)
            {
                if (runStart == int.MinValue)
                {
                    runStart = Stage2HeightField.CellZ0(row);
                    ground = Stage2HeightField.GroundAt(column, row);
                }
                runEnd = Stage2HeightField.CellZ0(row) + cell;
                continue;
            }
            if (runStart != int.MinValue)
            {
                if (runEnd - runStart >= 40)
                    TileEnd(list, left ? x0 : x1, runStart, runEnd, left ? MathF.PI * 0.5f : -MathF.PI * 0.5f, ground);
                runStart = int.MinValue;
            }
        }
    }

    private static void TileEnd(List<Stage2CliffProp> list, float planeX, int runStart, int runEnd, float yaw, int ground)
    {
        var length = runEnd - runStart;
        var hanging = ground <= Stage2HeightField.PlateauY + 8;
        var tile = hanging ? HangingTileArcade : EndTileArcade;
        var model = hanging ? HangingModel : EndModel;
        var scale = hanging ? HangingScale : RockScale;
        var tiles = Math.Max(1, (int)Math.Ceiling(length / tile));
        for (var k = 0; k < tiles; k++)
        {
            var z = runStart + (k + 0.5f) * (length / tiles);
            list.Add(new Stage2CliffProp(
                model, planeX, z, ground, yaw, scale,
                planeX - 40f, planeX + 40f, runStart - 8f, runEnd + 8f));
        }
    }

    private static bool ExposedWalkable(int column, int row, int dc, int dr)
    {
        if ((uint)column >= 256 || (uint)row >= 64)
            return false;
        if (!Stage2HeightField.IsWalkable(Stage2HeightField.GroundAt(column, row)))
            return false;
        var nc = column + dc;
        var nr = row + dr;
        if ((uint)nc >= 256 || (uint)nr >= 64)
            return true;
        return Stage2HeightField.IsPit(Stage2HeightField.GroundAt(nc, nr));
    }
}
