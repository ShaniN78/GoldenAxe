using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>
/// HeightMap-driven Stage 3 terrain. Walkable tops sit on the exact arcade cell,
/// pit cells stay open sea, and the blocked 3840 ledge stays visually solid.
/// Positions are arcade X, height above the 4944 floor, arcade Z.
/// </summary>
internal static class Stage3TerrainMesh
{
    public readonly record struct Mesh(float[] Positions, float[] Normals, float[] Uvs, uint[] Indices);

    public const float WaterArcadeY = 5088f;
    public const float WaterHeight = Stage3HeightField.FloorY - WaterArcadeY;
    public const float BlockedDrop = 28f;
    public const int ScenicBackRows = 10;

    public static Mesh DirtTop { get; } = BuildTops(TopKind.Dirt);
    public static Mesh NeckTop { get; } = BuildTops(TopKind.Neck);
    public static Mesh BridgeTop { get; } = BuildTops(TopKind.Bridge);
    public static Mesh TownTop { get; } = BuildTops(TopKind.Town);
    public static Mesh ScenicBack { get; } = BuildScenicBack();
    public static Mesh BlockedLedge { get; } = BuildBlockedLedge();
    public static Mesh CliffFaces { get; } = BuildCliffFaces();
    public static Mesh BridgeStilts { get; } = BuildBridgeStilts();
    public static Mesh StepFaces { get; } = BuildStepFaces();
    public static Mesh ShellRim { get; } = BuildShellRim();
    public static Mesh TownParapet { get; } = BuildTownParapet();
    public static Mesh Water { get; } = BuildWater();
    public static Mesh CastleTowers { get; } = BuildCastleTowers();
    public static Mesh TownDressing { get; } = BuildTownDressing();
    public static Mesh TownWood { get; } = BuildTownWood();
    public static Mesh EyeMesh { get; } = BuildEye();
    public static Mesh EyelidMesh { get; } = BuildEyelid();
    public static Mesh DoorLeaf { get; } = BuildDoorLeaf();

    public static bool HasGeometry =>
        DirtTop.Indices.Length > 0 && NeckTop.Indices.Length > 0 &&
        BridgeTop.Indices.Length > 0 && TownTop.Indices.Length > 0 &&
        CliffFaces.Indices.Length > 0 && Water.Indices.Length > 0;

    public static bool WalkableTopCovers(double x, double z) =>
        Covers(DirtTop, x, z) || Covers(NeckTop, x, z) || Covers(BridgeTop, x, z) || Covers(TownTop, x, z);

    public static bool PitCellIsOpen(int column, int row)
    {
        if (!Stage3HeightField.IsPit(Stage3HeightField.GroundAt(column, row)))
            return false;
        var x = Stage3HeightField.CellX0(column) + 4.0;
        var z = Stage3HeightField.CellZ0(row) + 4.0;
        return !WalkableTopCovers(x, z) && !Covers(BlockedLedge, x, z) && !Covers(ScenicBack, x, z) &&
               !Covers(ShellRim, x, z) && !Covers(TownParapet, x, z);
    }

    public static bool AllPitCellsAreOpen()
    {
        for (var column = 0; column < 256; column++)
        for (var row = 0; row < 64; row++)
        {
            if (!Stage3HeightField.IsPit(Stage3HeightField.GroundAt(column, row)))
                continue;
            if (!PitCellIsOpen(column, row))
                return false;
        }
        return true;
    }

    public static bool JumpGapIsOpenSea()
    {
        for (var x = Stage3HeightField.JumpGapMinX + 2; x <= Stage3HeightField.JumpGapMaxX; x += 4)
        for (var z = 3972; z <= 4472; z += 8)
        {
            if (WalkableTopCovers(x, z) || Covers(BlockedLedge, x, z) || Covers(ScenicBack, x, z) ||
                Covers(BridgeTop, x, z) || Covers(ShellRim, x, z) || Covers(TownParapet, x, z))
                return false;
        }
        return Water.Indices.Length > 0;
    }

    public static bool WalkableCellsMatchHeightMap()
    {
        for (var column = 0; column < 256; column++)
        for (var row = 0; row < 64; row++)
        {
            var ground = Stage3HeightField.GroundAt(column, row);
            if (!Stage3HeightField.IsWalkable(ground))
                continue;
            var x = Stage3HeightField.CellX0(column) + 4.0;
            var z = Stage3HeightField.CellZ0(row) + 4.0;
            if (!WalkableTopCovers(x, z))
                return false;
            var expected = Stage3HeightField.HeightAboveFloor(ground);
            if (!TopHeightNear(x, z, expected))
                return false;
        }
        return true;
    }

    public static bool BlockedLedgeIsCoveredAndDistinctFromPits()
    {
        var any = false;
        for (var column = 0; column < 256; column++)
        for (var row = 0; row < 64; row++)
        {
            if (!Stage3HeightField.IsBlockedLedge(Stage3HeightField.GroundAt(column, row)))
                continue;
            any = true;
            var x = Stage3HeightField.CellX0(column) + 4.0;
            var z = Stage3HeightField.CellZ0(row) + 4.0;
            if (!Covers(BlockedLedge, x, z) || WalkableTopCovers(x, z))
                return false;
        }
        return any;
    }

    private enum TopKind { Dirt, Neck, Bridge, Town }

    private static Mesh BuildTops(TopKind kind)
    {
        var positions = new List<float>(8192);
        var normals = new List<float>(8192);
        var uvs = new List<float>(8192);
        var indices = new List<uint>(8192);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            var x1 = x0 + Stage3HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                var ground = Stage3HeightField.GroundAt(column, row);
                if (!Stage3HeightField.IsWalkable(ground))
                    continue;
                var match = kind switch
                {
                    TopKind.Dirt => Stage3HeightField.IsClearing(ground) && x0 < 4552,
                    TopKind.Neck => Stage3HeightField.IsNeck(ground) ||
                                    (Stage3HeightField.IsClearing(ground) && x0 >= 4552 && x0 < 4728),
                    TopKind.Bridge => Stage3HeightField.IsBridge(ground),
                    _ => Stage3HeightField.IsClearing(ground) && x0 >= 4944
                };
                if (!match)
                    continue;
                var z0 = Stage3HeightField.CellZ0(row);
                var z1 = z0 + Stage3HeightField.Cell;
                var y = Stage3HeightField.HeightAboveFloor(ground);
                var uv = kind == TopKind.Town ? 28f : kind == TopKind.Neck ? 36f : 48f;
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, uv);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildScenicBack()
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            if (x0 >= Stage3HeightField.JumpGapMinX && x0 <= Stage3HeightField.JumpGapMaxX)
                continue;
            var backRow = -1;
            var ground = Stage3HeightField.ClearingY;
            for (var row = 0; row < 64; row++)
            {
                var cell = Stage3HeightField.GroundAt(column, row);
                if (!Stage3HeightField.IsWalkable(cell))
                    continue;
                backRow = row;
                ground = cell;
                break;
            }
            if (backRow <= 0)
                continue;
            var x1 = x0 + Stage3HeightField.Cell;
            var y = Stage3HeightField.HeightAboveFloor(ground);
            var firstRow = Math.Max(0, backRow - ScenicBackRows);
            for (var row = firstRow; row < backRow; row++)
            {
                var cell = Stage3HeightField.GroundAt(column, row);
                if (Stage3HeightField.IsPit(cell) || Stage3HeightField.IsWalkable(cell) ||
                    Stage3HeightField.IsBlockedLedge(cell))
                    continue;
                var z0 = Stage3HeightField.CellZ0(row);
                var z1 = z0 + Stage3HeightField.Cell;
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, 48f);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildBlockedLedge()
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            var x1 = x0 + Stage3HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                if (!Stage3HeightField.IsBlockedLedge(Stage3HeightField.GroundAt(column, row)))
                    continue;
                var z0 = Stage3HeightField.CellZ0(row);
                var z1 = z0 + Stage3HeightField.Cell;
                var walk = Stage3HeightField.NeighborWalkableGround(column, row);
                var y = Stage3HeightField.HeightAboveFloor(walk) - 4f;
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, 36f);

                if (row == 63 || !Stage3HeightField.IsBlockedLedge(Stage3HeightField.GroundAt(column, row + 1)))
                {
                    var drop = y - BlockedDrop;
                    AddQuad(positions, normals, uvs, indices,
                        x0, drop, z1, x1, drop, z1, x1, y, z1, x0, y, z1,
                        0, 0, 1, 36f);
                }
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildCliffFaces()
    {
        var positions = new List<float>(8192);
        var normals = new List<float>(8192);
        var uvs = new List<float>(8192);
        var indices = new List<uint>(8192);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            var x1 = x0 + Stage3HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                var ground = Stage3HeightField.GroundAt(column, row);
                if (!Stage3HeightField.IsWalkable(ground) && !IsScenicBackCell(column, row, out ground))
                    continue;
                var z0 = Stage3HeightField.CellZ0(row);
                var z1 = z0 + Stage3HeightField.Cell;
                var y = Stage3HeightField.HeightAboveFloor(ground);
                TryCliff(positions, normals, uvs, indices, column, row, 0, 1, x0, x1, z1, z1, y, 0, 0, 1);
                TryCliff(positions, normals, uvs, indices, column, row, 0, -1, x1, x0, z0, z0, y, 0, 0, -1);
                TryCliff(positions, normals, uvs, indices, column, row, 1, 0, x1, x1, z1, z0, y, 1, 0, 0);
                TryCliff(positions, normals, uvs, indices, column, row, -1, 0, x0, x0, z0, z1, y, -1, 0, 0);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static void TryCliff(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        int column, int row, int dc, int dr, float xa, float xb, float za, float zb, float y,
        float nx, float ny, float nz)
    {
        var nc = column + dc;
        var nr = row + dr;
        var neighbor = (uint)nc < 256 && (uint)nr < 64
            ? Stage3HeightField.GroundAt(nc, nr)
            : Stage3HeightField.EmptyY;
        if (!Stage3HeightField.IsPit(neighbor) && neighbor > Stage3HeightField.EmptyY)
            return;
        if (!Stage3HeightField.IsPit(neighbor) && Stage3HeightField.IsEmpty(neighbor) &&
            Stage3HeightField.IsWalkable(Stage3HeightField.GroundAt(column, row)))
        {
            // Drop into empty space only when the walkable cell already borders a pit column.
            if (!TouchesPit(column, row))
                return;
        }
        if (!Stage3HeightField.IsPit(neighbor))
            return;
        AddQuad(positions, normals, uvs, indices,
            xa, WaterHeight, za, xb, WaterHeight, zb, xb, y, zb, xa, y, za,
            nx, ny, nz, 40f);
    }

    private static Mesh BuildStepFaces()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            var x1 = x0 + Stage3HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                var ground = Stage3HeightField.GroundAt(column, row);
                if (!Stage3HeightField.IsWalkable(ground))
                    continue;
                var z0 = Stage3HeightField.CellZ0(row);
                var z1 = z0 + Stage3HeightField.Cell;
                var y = Stage3HeightField.HeightAboveFloor(ground);
                TryStep(positions, normals, uvs, indices, column, row, 1, 0, x1, z0, z1, y, ground, 1, 0, 0);
                TryStep(positions, normals, uvs, indices, column, row, -1, 0, x0, z1, z0, y, ground, -1, 0, 0);
                TryStep(positions, normals, uvs, indices, column, row, 0, 1, z1, x1, x0, y, ground, 0, 0, 1);
                TryStep(positions, normals, uvs, indices, column, row, 0, -1, z0, x0, x1, y, ground, 0, 0, -1);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static void TryStep(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        int column, int row, int dc, int dr, float plane, float a, float b, float y, int ground,
        float nx, float ny, float nz)
    {
        var nc = column + dc;
        var nr = row + dr;
        if ((uint)nc >= 256 || (uint)nr >= 64)
            return;
        var neighbor = Stage3HeightField.GroundAt(nc, nr);
        if (!Stage3HeightField.IsWalkable(neighbor) || neighbor == ground)
            return;
        var nyh = Stage3HeightField.HeightAboveFloor(neighbor);
        if (Math.Abs(nyh - y) < 0.1f)
            return;
        var yLo = Math.Min(y, nyh);
        var yHi = Math.Max(y, nyh);
        if (dc != 0)
        {
            AddQuad(positions, normals, uvs, indices,
                plane, yLo, a, plane, yLo, b, plane, yHi, b, plane, yHi, a,
                nx, ny, nz, 40f);
        }
        else
        {
            AddQuad(positions, normals, uvs, indices,
                a, yLo, plane, b, yLo, plane, b, yHi, plane, a, yHi, plane,
                nx, ny, nz, 40f);
        }
    }

    private static Mesh BuildShellRim()
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        for (var column = 0; column < 255; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            if (x0 < 4104 || x0 > 4431)
                continue;
            if (!TryFrontWalk(column, out var front0, out var ground) ||
                !TryFrontWalk(column + 1, out var front1, out _))
                continue;
            var x1 = x0 + Stage3HeightField.Cell;
            var y = Stage3HeightField.HeightAboveFloor(ground);
            var smooth0 = SmoothFront(column);
            var smooth1 = SmoothFront(column + 1);
            var bulge0 = 1.6f + 0.7f * MathF.Sin(x0 * 0.016f);
            var bulge1 = 1.6f + 0.7f * MathF.Sin(x1 * 0.016f);
            AddQuad(positions, normals, uvs, indices,
                x0, y + 0.8f, smooth0 - 48f, x1, y + 0.8f, smooth1 - 48f,
                x1, y + bulge1, smooth1 + 6f, x0, y + bulge0, smooth0 + 6f,
                0, 1, 0, 72f);
            AddQuad(positions, normals, uvs, indices,
                x0, y + bulge0, smooth0 + 6f, x1, y + bulge1, smooth1 + 6f,
                x1, y - 18f, smooth1 + 14f, x0, y - 18f, smooth0 + 14f,
                0, 0, 1, 56f);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildTownParapet()
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        for (var column = 0; column < 255; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            if (x0 < 4944 || x0 > 5623)
                continue;
            if (!TryFrontWalk(column, out var front0, out var ground) ||
                !TryFrontWalk(column + 1, out var front1, out _))
                continue;
            var x1 = x0 + Stage3HeightField.Cell;
            var y = Stage3HeightField.HeightAboveFloor(ground);
            AddQuad(positions, normals, uvs, indices,
                x0, y + 10f, front0 - 6f, x1, y + 10f, front1 - 6f,
                x1, y + 10f, front1 + 8f, x0, y + 10f, front0 + 8f,
                0, 1, 0, 28f);
            AddQuad(positions, normals, uvs, indices,
                x0, y - 22f, front0 + 8f, x1, y - 22f, front1 + 8f,
                x1, y + 10f, front1 + 8f, x0, y + 10f, front0 + 8f,
                0, 0, 1, 28f);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildWater()
    {
        var positions = new List<float>(256);
        var normals = new List<float>(256);
        var uvs = new List<float>(256);
        var indices = new List<uint>(256);
        const float x0 = 4064f, x1 = 5720f, z0 = 3968f, z1 = 4584f;
        const int nx = 32, nz = 18;
        for (var iz = 0; iz < nz; iz++)
        {
            var za = z0 + (z1 - z0) * iz / nz;
            var zb = z0 + (z1 - z0) * (iz + 1) / nz;
            for (var ix = 0; ix < nx; ix++)
            {
                var xa = x0 + (x1 - x0) * ix / nx;
                var xb = x0 + (x1 - x0) * (ix + 1) / nx;
                AddQuad(positions, normals, uvs, indices,
                    xa, WaterHeight, za, xb, WaterHeight, za, xb, WaterHeight, zb, xa, WaterHeight, zb,
                    0, 1, 0, 64f);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildBridgeStilts()
    {
        var positions = new List<float>(1024);
        var normals = new List<float>(1024);
        var uvs = new List<float>(1024);
        var indices = new List<uint>(1024);
        var deck = Stage3HeightField.HeightAboveFloor(Stage3HeightField.BridgeY);
        float[] left = [4736, 4756, 4776, 4792];
        float[] right = [4840, 4864, 4888, 4912, 4932];
        foreach (var x in left)
        {
            AddStilt(positions, normals, uvs, indices, x, 4176, deck);
            AddStilt(positions, normals, uvs, indices, x, 4212, deck);
        }
        foreach (var x in right)
        {
            AddStilt(positions, normals, uvs, indices, x, 4176, deck);
            AddStilt(positions, normals, uvs, indices, x, 4212, deck);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static void AddStilt(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x, float z, float deck)
    {
        AddBox(positions, normals, uvs, indices, x - 3.2f, WaterHeight + 4f, z - 3.2f, x + 3.2f, deck, z + 3.2f, 16f);
    }

    private static Mesh BuildCastleTowers()
    {
        var positions = new List<float>(1024);
        var normals = new List<float>(1024);
        var uvs = new List<float>(1024);
        var indices = new List<uint>(1024);
        float[] xs = [4996, 5088, 5184, 5288, 5392, 5496];
        float[] hs = [108, 142, 96, 156, 118, 88];
        for (var i = 0; i < xs.Length; i++)
        {
            var x = xs[i];
            var z = 4028f;
            var y0 = 18f;
            var y1 = y0 + hs[i];
            var w = 7.5f + (i % 2) * 1.5f;
            AddBox(positions, normals, uvs, indices, x - w, y0, z - 6f, x + w, y1, z + 6f, 20f);
            AddBox(positions, normals, uvs, indices, x - w - 2.5f, y1, z - 8f, x + w + 2.5f, y1 + 8f, z + 8f, 14f);
            AddQuad(positions, normals, uvs, indices,
                x - w - 1f, y1 + 8f, z + 7f, x + w + 1f, y1 + 8f, z + 7f, x + 0.4f, y1 + 26f, z, x - 0.4f, y1 + 26f, z,
                0, 0.4f, 0.9f, 12f);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildTownDressing()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        AddBox(positions, normals, uvs, indices, 5064, 0, 4132, 5128, 72, 4166, 18f);
        AddBox(positions, normals, uvs, indices, 5072, 28, 4164, 5092, 46, 4168, 10f);
        AddBox(positions, normals, uvs, indices, 5388, 0, 4056, 5456, 78, 4100, 18f);
        AddBox(positions, normals, uvs, indices, 5384, 74, 4052, 5460, 82, 4104, 14f);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildTownWood()
    {
        var positions = new List<float>(1024);
        var normals = new List<float>(1024);
        var uvs = new List<float>(1024);
        var indices = new List<uint>(1024);
        AddBox(positions, normals, uvs, indices, 5410, 0, 4098, 5434, 50, 4106, 10f);
        AddQuad(positions, normals, uvs, indices,
            5328, 58, 4088, 5416, 44, 4088, 5416, 44, 4152, 5328, 58, 4152,
            0, 0.8f, 0.4f, 20f);
        AddBox(positions, normals, uvs, indices, 5324, 0, 4084, 5334, 58, 4096, 10f);
        AddBox(positions, normals, uvs, indices, 5410, 0, 4084, 5420, 44, 4096, 10f);
        float[] barrels = [5344, 5362, 5380, 5398];
        foreach (var x in barrels)
            AddBarrel(positions, normals, uvs, indices, x, 0, 4184);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildEye()
    {
        var positions = new List<float>(256);
        var normals = new List<float>(256);
        var uvs = new List<float>(256);
        var indices = new List<uint>(256);
        const int segs = 16;
        const float radius = 0.40f;
        const float cx = 1.78f, cy = 3.72f, cz = 1.42f;
        var baseIndex = 0u;
        positions.Add(cx); positions.Add(cy); positions.Add(cz + 0.04f);
        normals.Add(0); normals.Add(0); normals.Add(1);
        uvs.Add(0.5f); uvs.Add(0.5f);
        for (var i = 0; i <= segs; i++)
        {
            var a = i / (float)segs * MathF.Tau;
            var x = cx + MathF.Cos(a) * radius;
            var y = cy + MathF.Sin(a) * radius;
            positions.Add(x); positions.Add(y); positions.Add(cz + 0.02f);
            normals.Add(0); normals.Add(0); normals.Add(1);
            uvs.Add(0.5f + 0.5f * MathF.Cos(a));
            uvs.Add(0.5f + 0.5f * MathF.Sin(a));
        }
        for (var i = 0; i < segs; i++)
        {
            indices.Add(0);
            indices.Add((uint)(i + 1));
            indices.Add((uint)(i + 2));
        }
        _ = baseIndex;
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildEyelid()
    {
        var positions = new List<float>(64);
        var normals = new List<float>(64);
        var uvs = new List<float>(64);
        var indices = new List<uint>(64);
        AddQuad(positions, normals, uvs, indices,
            1.34f, 4.02f, 1.46f, 2.22f, 4.02f, 1.46f, 2.22f, 4.38f, 1.44f, 1.34f, 4.38f, 1.44f,
            0, 0, 1, 8f);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildDoorLeaf()
    {
        var positions = new List<float>(64);
        var normals = new List<float>(64);
        var uvs = new List<float>(64);
        var indices = new List<uint>(64);
        AddQuad(positions, normals, uvs, indices,
            0f, 0f, 0f, 0.72f, 0f, 0f, 0.72f, 1.55f, 0f, 0f, 1.55f, 0f,
            0, 0, 1, 8f);
        return Finish(positions, normals, uvs, indices);
    }

    private static void AddBarrel(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x, float y, float z)
    {
        AddBox(positions, normals, uvs, indices, x - 6f, y, z - 6f, x + 6f, y + 16f, z + 6f, 12f);
        AddBox(positions, normals, uvs, indices, x - 6.6f, y + 3f, z - 6.6f, x + 6.6f, y + 5f, z + 6.6f, 10f);
        AddBox(positions, normals, uvs, indices, x - 6.6f, y + 11f, z - 6.6f, x + 6.6f, y + 13f, z + 6.6f, 10f);
    }

    private static void AddBox(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x0, float y0, float z0, float x1, float y1, float z1, float uv)
    {
        AddQuad(positions, normals, uvs, indices, x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1, 0, 0, 1, uv);
        AddQuad(positions, normals, uvs, indices, x1, y0, z0, x0, y0, z0, x0, y1, z0, x1, y1, z0, 0, 0, -1, uv);
        AddQuad(positions, normals, uvs, indices, x1, y0, z1, x1, y0, z0, x1, y1, z0, x1, y1, z1, 1, 0, 0, uv);
        AddQuad(positions, normals, uvs, indices, x0, y0, z0, x0, y0, z1, x0, y1, z1, x0, y1, z0, -1, 0, 0, uv);
        AddQuad(positions, normals, uvs, indices, x0, y1, z0, x0, y1, z1, x1, y1, z1, x1, y1, z0, 0, 1, 0, uv);
        AddQuad(positions, normals, uvs, indices, x0, y0, z1, x0, y0, z0, x1, y0, z0, x1, y0, z1, 0, -1, 0, uv);
    }

    private static bool TryFrontWalk(int column, out float front, out int ground)
    {
        front = 0f;
        ground = Stage3HeightField.ClearingY;
        if ((uint)column >= 256)
            return false;
        for (var row = 63; row >= 0; row--)
        {
            var cell = Stage3HeightField.GroundAt(column, row);
            if (!Stage3HeightField.IsWalkable(cell))
                continue;
            front = Stage3HeightField.CellZ0(row) + Stage3HeightField.Cell;
            ground = cell;
            return true;
        }
        return false;
    }

    private static float SmoothFront(int column)
    {
        if (!TryFrontWalk(column, out var z, out _))
            z = Stage3HeightField.FrontWalkableZ(column);
        var sum = z;
        var weight = 1f;
        for (var dc = -8; dc <= 8; dc++)
        {
            if (dc == 0)
                continue;
            if (!TryFrontWalk(column + dc, out var neighbor, out _))
                continue;
            var w = 1f - Math.Abs(dc) / 9f;
            sum += neighbor * w;
            weight += w;
        }
        return sum / weight;
    }

    private static bool TouchesPit(int column, int row) =>
        IsPitAt(column, row + 1) || IsPitAt(column, row - 1) ||
        IsPitAt(column + 1, row) || IsPitAt(column - 1, row);

    private static bool IsPitAt(int column, int row) =>
        (uint)column < 256 && (uint)row < 64 && Stage3HeightField.IsPit(Stage3HeightField.GroundAt(column, row));

    private static bool IsScenicBackCell(int column, int row, out int ground)
    {
        ground = Stage3HeightField.ClearingY;
        var x0 = Stage3HeightField.CellX0(column);
        if (x0 >= Stage3HeightField.JumpGapMinX && x0 <= Stage3HeightField.JumpGapMaxX)
            return false;
        var cell = Stage3HeightField.GroundAt(column, row);
        if (!Stage3HeightField.IsEmpty(cell))
            return false;
        var backRow = -1;
        for (var r = 0; r < 64; r++)
        {
            var g = Stage3HeightField.GroundAt(column, r);
            if (!Stage3HeightField.IsWalkable(g))
                continue;
            backRow = r;
            ground = g;
            break;
        }
        var firstRow = Math.Max(0, backRow - ScenicBackRows);
        return backRow > 0 && row >= firstRow && row < backRow;
    }

    private static bool Covers(in Mesh mesh, double x, double z)
    {
        for (var i = 0; i < mesh.Indices.Length; i += 3)
        {
            var i0 = mesh.Indices[i] * 3;
            var i1 = mesh.Indices[i + 1] * 3;
            var i2 = mesh.Indices[i + 2] * 3;
            if (PointInTri(x, z,
                    mesh.Positions[i0], mesh.Positions[i0 + 2],
                    mesh.Positions[i1], mesh.Positions[i1 + 2],
                    mesh.Positions[i2], mesh.Positions[i2 + 2]))
                return true;
        }
        return false;
    }

    private static bool TopHeightNear(double x, double z, float expected)
    {
        foreach (var mesh in new[] { DirtTop, NeckTop, BridgeTop, TownTop })
        {
            for (var i = 0; i < mesh.Indices.Length; i += 3)
            {
                var i0 = mesh.Indices[i] * 3;
                var i1 = mesh.Indices[i + 1] * 3;
                var i2 = mesh.Indices[i + 2] * 3;
                if (!PointInTri(x, z,
                        mesh.Positions[i0], mesh.Positions[i0 + 2],
                        mesh.Positions[i1], mesh.Positions[i1 + 2],
                        mesh.Positions[i2], mesh.Positions[i2 + 2]))
                    continue;
                return Math.Abs(mesh.Positions[i0 + 1] - expected) < 0.2f;
            }
        }
        return false;
    }

    private static bool PointInTri(double px, double pz, float ax, float az, float bx, float bz, float cx, float cz)
    {
        var v0x = cx - ax;
        var v0z = cz - az;
        var v1x = bx - ax;
        var v1z = bz - az;
        var v2x = px - ax;
        var v2z = pz - az;
        var dot00 = v0x * v0x + v0z * v0z;
        var dot01 = v0x * v1x + v0z * v1z;
        var dot02 = v0x * v2x + v0z * v2z;
        var dot11 = v1x * v1x + v1z * v1z;
        var dot12 = v1x * v2x + v1z * v2z;
        var inv = dot00 * dot11 - dot01 * dot01;
        if (Math.Abs(inv) < 1e-8)
            return false;
        var u = (dot11 * dot02 - dot01 * dot12) / inv;
        var v = (dot00 * dot12 - dot01 * dot02) / inv;
        return u >= -0.001 && v >= -0.001 && u + v <= 1.001;
    }

    private static void AddQuad(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x0, float y0, float z0, float x1, float y1, float z1, float x2, float y2, float z2, float x3, float y3, float z3,
        float nx, float ny, float nz, float uvScale)
    {
        var baseIndex = (uint)(positions.Count / 3);
        var scale = Math.Max(8f, uvScale);
        void Vert(float x, float y, float z)
        {
            positions.Add(x); positions.Add(y); positions.Add(z);
            normals.Add(nx); normals.Add(ny); normals.Add(nz);
            if (MathF.Abs(ny) > 0.5f)
            {
                uvs.Add((x - 4096f) / scale);
                uvs.Add((z - 3968f) / scale);
            }
            else if (MathF.Abs(nx) > 0.5f)
            {
                uvs.Add((z - 3968f) / scale);
                uvs.Add(y / scale);
            }
            else
            {
                uvs.Add((x - 4096f) / scale);
                uvs.Add(y / scale);
            }
        }
        Vert(x0, y0, z0);
        Vert(x1, y1, z1);
        Vert(x2, y2, z2);
        Vert(x3, y3, z3);
        indices.Add(baseIndex);
        indices.Add(baseIndex + 1);
        indices.Add(baseIndex + 2);
        indices.Add(baseIndex);
        indices.Add(baseIndex + 2);
        indices.Add(baseIndex + 3);
    }

    private static Mesh Finish(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices) =>
        new(positions.ToArray(), normals.ToArray(), uvs.ToArray(), indices.ToArray());
}
