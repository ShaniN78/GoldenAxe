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

    public static bool DiagonalRootsFaceTheChasm()
    {
        var sideways = 0;
        foreach (var prop in s_instances)
        {
            if (prop.Model != HangingModel || prop.X < 4420f || prop.X > 4540f)
                continue;
            var degrees = MathF.Abs(prop.Yaw) * 180f / MathF.PI;
            if (degrees < 50f || degrees > 100f)
                return false;
            sideways++;
        }
        return sideways >= 2;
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
        var plateauStart = -1;
        var plateauEnd = -1;
        for (var column = start; column <= end; column++)
        {
            if (!TryFrontEdge(column, out _, out var ground) || !Stage2HeightField.IsPlateau(ground))
                continue;
            if (plateauStart < 0)
                plateauStart = column;
            plateauEnd = column;
        }
        if (plateauStart < 0 || plateauEnd - plateauStart < 2)
            return;

        if (!TryDiagonalEdge(plateauStart, plateauEnd, out var x0, out var z0, out var x1, out var z1,
                out var groundY))
            return;

        var dx = x1 - x0;
        var dz = z1 - z0;
        var length = MathF.Sqrt(dx * dx + dz * dz);
        if (length < 48f)
            return;

        // Outward normal points into the pit, to the right of the descending diagonal.
        var nx = -dz;
        var nz = dx;
        var inv = 1f / MathF.Sqrt(nx * nx + nz * nz);
        nx *= inv;
        nz *= inv;
        if (nx < 0f)
        {
            nx = -nx;
            nz = -nz;
        }
        var yaw = MathF.Atan2(nx, nz);
        var tiles = Math.Max(2, (int)Math.Ceiling(length / HangingTileArcade));
        var minX = Math.Min(x0, x1) - 96f;
        var maxX = Math.Max(x0, x1) + 96f;
        var minZ = Math.Min(z0, z1) - 96f;
        var maxZ = Math.Max(z0, z1) + 96f;
        for (var k = 0; k < tiles; k++)
        {
            var t = (k + 0.5f) / tiles;
            var x = x0 + dx * t;
            var z = z0 + dz * t;
            list.Add(new Stage2CliffProp(
                HangingModel, x, z, groundY, yaw, HangingScale,
                minX, maxX, minZ, maxZ));
            list.Add(new Stage2CliffProp(
                WallModel, x - nx * 4f, z - nz * 4f, groundY, yaw, RockScale,
                minX, maxX, minZ, maxZ));
        }
    }

    private static bool TryDiagonalEdge(int start, int end, out float x0, out float z0, out float x1, out float z1,
        out int ground)
    {
        x0 = z0 = x1 = z1 = 0f;
        ground = Stage2HeightField.PlateauY;
        var found = false;
        for (var column = start; column <= end; column++)
        {
            if (!TryFrontEdge(column, out var row, out var cellGround) ||
                !Stage2HeightField.IsPlateau(cellGround))
                continue;
            var edgeX = Stage2HeightField.CellX0(column) + Stage2HeightField.Cell;
            var edgeZ = Stage2HeightField.CellZ0(row) + Stage2HeightField.Cell;
            if (!found)
            {
                x0 = edgeX;
                z0 = edgeZ;
                ground = cellGround;
                found = true;
            }
            x1 = edgeX;
            z1 = Stage2HeightField.CellZ0(row);
        }
        return found && (MathF.Abs(x1 - x0) > 8f || MathF.Abs(z1 - z0) > 8f);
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
