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
/// Tiles keep native proportions; leftover spans are clipped, never stretched.
/// </summary>
internal static class Stage2CliffDressing
{
    public const float HangingTileArcade = 96f;
    public const float WallTileArcade = Stage1CliffRocks.WallTileArcade;
    public const float EndTileArcade = Stage1CliffRocks.EndTileArcade;
    public const string HangingModel = "environment/stage2/stage2_hanging_roots_cliff.glb";
    public const string WallModel = Stage1CliffRocks.WallModel;
    public const string EndModel = Stage1CliffRocks.EndModel;
    public const float HangingScale = 0.68f;
    public const float RockScale = 0.78f;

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

    private static Stage2CliffProp[] Build()
    {
        var list = new List<Stage2CliffProp>(64);
        const int cell = Stage2HeightField.Cell;
        for (var row = 0; row < 64; row++)
        {
            var z0 = Stage2HeightField.CellZ0(row);
            var z1 = z0 + cell;
            AddWallRuns(list, z0, z1, front: true);
            AddWallRuns(list, z0, z1, front: false);
        }
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage2HeightField.CellX0(column);
            var x1 = x0 + cell;
            AddEndRuns(list, x0, x1, left: true);
            AddEndRuns(list, x0, x1, left: false);
        }
        return list.ToArray();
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

    private static void AddWallRuns(List<Stage2CliffProp> list, int z0, int z1, bool front)
    {
        const int cell = Stage2HeightField.Cell;
        var row = Stage2HeightField.Row(z0 + 0.5);
        var runStart = int.MinValue;
        var runEnd = int.MinValue;
        var ground = Stage2HeightField.PlateauY;
        for (var column = 0; column <= 256; column++)
        {
            var exposed = column < 256 && ExposedWalkable(column, row, 0, front ? 1 : -1);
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
                TileWall(list, runStart, runEnd, front ? z1 : z0, front ? 0f : MathF.PI, ground);
                runStart = int.MinValue;
            }
        }
    }

    private static void TileWall(List<Stage2CliffProp> list, int runStart, int runEnd, float planeZ, float yaw, int ground)
    {
        var length = runEnd - runStart;
        if (length < 24)
            return;
        var y = ground;
        var hanging = ground <= Stage2HeightField.PlateauY + 8;
        var tile = hanging ? HangingTileArcade : WallTileArcade;
        var model = hanging ? HangingModel : WallModel;
        var scale = hanging ? HangingScale : RockScale;
        var tiles = Math.Max(1, (int)Math.Ceiling(length / tile));
        for (var k = 0; k < tiles; k++)
        {
            var x = runStart + (k + 0.5f) * (length / tiles);
            list.Add(new Stage2CliffProp(
                model, x, planeZ, y, yaw, scale,
                runStart, runEnd, planeZ - 28f, planeZ + 28f));
        }
        if (hanging && length >= WallTileArcade)
        {
            var rockTiles = Math.Max(1, (int)Math.Ceiling(length / WallTileArcade));
            for (var k = 0; k < rockTiles; k++)
            {
                var x = runStart + (k + 0.5f) * (length / rockTiles);
                list.Add(new Stage2CliffProp(
                    WallModel, x, planeZ + (yaw == 0f ? 6f : -6f), y, yaw, RockScale,
                    runStart, runEnd, planeZ - 28f, planeZ + 28f));
            }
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
                TileEnd(list, left ? x0 : x1, runStart, runEnd, left ? MathF.PI * 0.5f : -MathF.PI * 0.5f, ground);
                runStart = int.MinValue;
            }
        }
    }

    private static void TileEnd(List<Stage2CliffProp> list, float planeX, int runStart, int runEnd, float yaw, int ground)
    {
        var length = runEnd - runStart;
        if (length < 24)
            return;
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
                planeX - 28f, planeX + 28f, runStart, runEnd));
        }
        if (length >= EndTileArcade)
        {
            list.Add(new Stage2CliffProp(
                EndModel, planeX, (runStart + runEnd) * 0.5f, ground, yaw, RockScale,
                planeX - 28f, planeX + 28f, runStart, runEnd));
        }
    }
}
