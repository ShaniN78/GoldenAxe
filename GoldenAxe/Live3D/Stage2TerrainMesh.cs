using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>
/// HeightMap-driven Stage 2 terrain. Walkable tops sit on the exact arcade cell,
/// pit cells stay open chasm, and the blocked 3840 ledge stays visually solid.
/// Positions are arcade X, height above the 4864 floor, arcade Z.
/// </summary>
internal static class Stage2TerrainMesh
{
    public readonly record struct Mesh(float[] Positions, float[] Normals, float[] Uvs, uint[] Indices);

    public const float WaterArcadeY = 4988f;
    public const float WaterHeight = Stage2HeightField.FloorY - WaterArcadeY;
    public const float BlockedDrop = 22f;
    public const int ScenicBackRows = 12;

    public static Mesh PlateauTop { get; } = BuildTops(TopKind.Plateau);
    public static Mesh TurtleShellTop { get; } = BuildTops(TopKind.TurtleShell);
    public static Mesh TurtleEarth { get; } = BuildTops(TopKind.TurtleEarth);
    public static Mesh VillageTop { get; } = BuildTops(TopKind.Village);
    public static Mesh ScenicBack { get; } = BuildScenicBack();
    public static Mesh BlockedLedge { get; } = BuildBlockedLedge();
    public static Mesh CliffFaces { get; } = BuildCliffFaces();
    public static Mesh DiagonalCliff { get; } = BuildDiagonalCliff();
    public static Mesh DiagonalLip { get; } = BuildDiagonalLip();
    public static Mesh StepFaces { get; } = BuildStepFaces();
    public static Mesh TurtleRim { get; } = BuildTurtleRim();
    public static Mesh LowerShell { get; } = BuildLowerShell();
    public static Mesh Water { get; } = BuildWater();
    public static Mesh Barnacles { get; } = BuildBarnacles();
    public static Mesh VillagePaving { get; } = BuildVillagePaving();

    public static bool HasGeometry =>
        PlateauTop.Indices.Length > 0 && TurtleShellTop.Indices.Length > 0 &&
        VillageTop.Indices.Length > 0 && CliffFaces.Indices.Length > 0 &&
        Water.Indices.Length > 0;

    public static bool WalkableTopCovers(double x, double z)
    {
        return Covers(PlateauTop, x, z) || Covers(TurtleShellTop, x, z) || Covers(TurtleEarth, x, z) ||
               Covers(VillageTop, x, z) || Covers(VillagePaving, x, z);
    }

    public static bool PitCellIsOpen(int column, int row)
    {
        if (!Stage2HeightField.IsPit(Stage2HeightField.GroundAt(column, row)))
            return false;
        var x = Stage2HeightField.CellX0(column) + 4.0;
        var z = Stage2HeightField.CellZ0(row) + 4.0;
        return !WalkableTopCovers(x, z) && !Covers(BlockedLedge, x, z) && !Covers(ScenicBack, x, z);
    }

    public static bool AllPitCellsAreOpen()
    {
        for (var column = 0; column < 256; column++)
        for (var row = 0; row < 64; row++)
        {
            if (!Stage2HeightField.IsPit(Stage2HeightField.GroundAt(column, row)))
                continue;
            if (!PitCellIsOpen(column, row))
                return false;
        }
        return true;
    }

    public static bool WalkableCellsMatchHeightMap()
    {
        for (var column = 0; column < 256; column++)
        for (var row = 0; row < 64; row++)
        {
            var ground = Stage2HeightField.GroundAt(column, row);
            if (!Stage2HeightField.IsWalkable(ground))
                continue;
            var x = Stage2HeightField.CellX0(column) + 4.0;
            var z = Stage2HeightField.CellZ0(row) + 4.0;
            if (!WalkableTopCovers(x, z))
                return false;
            var expected = Stage2HeightField.HeightAboveFloor(ground);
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
            if (!Stage2HeightField.IsBlockedLedge(Stage2HeightField.GroundAt(column, row)))
                continue;
            any = true;
            var x = Stage2HeightField.CellX0(column) + 4.0;
            var z = Stage2HeightField.CellZ0(row) + 4.0;
            if (!Covers(BlockedLedge, x, z) || WalkableTopCovers(x, z))
                return false;
        }
        return any;
    }

    public static bool HasEightyUnitStep()
    {
        var foundPlateau = false;
        var foundTurtle = false;
        for (var i = 0; i < StepFaces.Positions.Length; i += 3)
        {
            var y = StepFaces.Positions[i + 1];
            if (Math.Abs(y) < 0.1f)
                foundPlateau = true;
            if (Math.Abs(y + 80f) < 0.1f)
                foundTurtle = true;
        }
        return foundPlateau && foundTurtle && StepFaces.Indices.Length > 0;
    }

    private enum TopKind { Plateau, TurtleShell, TurtleEarth, Village }

    private static Mesh BuildTops(TopKind kind)
    {
        var positions = new List<float>(8192);
        var normals = new List<float>(8192);
        var uvs = new List<float>(8192);
        var indices = new List<uint>(8192);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage2HeightField.CellX0(column);
            var x1 = x0 + Stage2HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                var ground = Stage2HeightField.GroundAt(column, row);
                if (!Stage2HeightField.IsWalkable(ground))
                    continue;
                var z0 = Stage2HeightField.CellZ0(row);
                var nearRim = Stage2HeightField.IsTurtle(ground) &&
                    z0 + Stage2HeightField.Cell >= ShellFrontEnvelope(column) - 56f;
                var match = kind switch
                {
                    TopKind.Plateau => Stage2HeightField.IsPlateau(ground),
                    TopKind.TurtleShell => Stage2HeightField.IsTurtle(ground) && x0 < 4850 && nearRim,
                    TopKind.TurtleEarth => Stage2HeightField.IsTurtle(ground) && x0 < 4850 && !nearRim,
                    _ => Stage2HeightField.IsTurtle(ground) && x0 >= 4850 && z0 < 4304
                };
                if (!match)
                    continue;
                var z1 = z0 + Stage2HeightField.Cell;
                var y = Stage2HeightField.HeightAboveFloor(ground);
                var uv = ArcadeFloorMaps.WorldTile;
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, uv);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildVillagePaving()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage2HeightField.CellX0(column);
            if (x0 < 4850)
                continue;
            var x1 = x0 + Stage2HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                var ground = Stage2HeightField.GroundAt(column, row);
                if (!Stage2HeightField.IsTurtle(ground) || Stage2HeightField.CellZ0(row) < 4304)
                    continue;
                var z0 = Stage2HeightField.CellZ0(row);
                var z1 = z0 + Stage2HeightField.Cell;
                var y = Stage2HeightField.HeightAboveFloor(ground);
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, ArcadeFloorMaps.WorldTile);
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
        for (var column = 1; column <= 190; column++)
        {
            var backRow = -1;
            var ground = Stage2HeightField.TurtleY;
            for (var row = 0; row < 64; row++)
            {
                var cell = Stage2HeightField.GroundAt(column, row);
                if (!Stage2HeightField.IsWalkable(cell))
                    continue;
                backRow = row;
                ground = cell;
                break;
            }
            if (backRow <= 0)
                continue;
            var x0 = Stage2HeightField.CellX0(column);
            var x1 = x0 + Stage2HeightField.Cell;
            var y = Stage2HeightField.HeightAboveFloor(ground);
            var firstRow = column >= 100 ? Math.Max(0, backRow - ScenicRowsFor(column)) : 0;
            for (var row = firstRow; row < backRow; row++)
            {
                var cell = Stage2HeightField.GroundAt(column, row);
                if (Stage2HeightField.IsPit(cell) || Stage2HeightField.IsWalkable(cell) ||
                    Stage2HeightField.IsBlockedLedge(cell))
                    continue;
                var z0 = Stage2HeightField.CellZ0(row);
                var z1 = z0 + Stage2HeightField.Cell;
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, ArcadeFloorMaps.WorldTile);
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
            var x0 = Stage2HeightField.CellX0(column);
            var x1 = x0 + Stage2HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                if (!Stage2HeightField.IsBlockedLedge(Stage2HeightField.GroundAt(column, row)))
                    continue;
                var z0 = Stage2HeightField.CellZ0(row);
                var z1 = z0 + Stage2HeightField.Cell;
                var walk = Stage2HeightField.NeighborWalkableGround(column, row);
                var y = Stage2HeightField.HeightAboveFloor(walk) - 6f;
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, ArcadeFloorMaps.WorldTile);

                if (row == 63 || !Stage2HeightField.IsBlockedLedge(Stage2HeightField.GroundAt(column, row + 1)))
                {
                    var drop = y - BlockedDrop;
                    AddQuad(positions, normals, uvs, indices,
                        x0, drop, z1, x1, drop, z1, x1, y, z1, x0, y, z1,
                        0, 0, 1, ArcadeFloorMaps.WorldTile);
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
            var x0 = Stage2HeightField.CellX0(column);
            var x1 = x0 + Stage2HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                var ground = Stage2HeightField.GroundAt(column, row);
                if (!Stage2HeightField.IsWalkable(ground) && !IsScenicBackCell(column, row, out ground))
                    continue;
                var z0 = Stage2HeightField.CellZ0(row);
                var z1 = z0 + Stage2HeightField.Cell;
                var y = Stage2HeightField.HeightAboveFloor(ground);
                if (IsPlateauDiagonalCell(column, row) || IsTurtleFrontCell(column, row))
                    continue;
                TryCliff(positions, normals, uvs, indices, column, row, 0, 1, x0, x1, z1, z1, y, 0, 0, 1);
                TryCliff(positions, normals, uvs, indices, column, row, 0, -1, x1, x0, z0, z0, y, 0, 0, -1);
                TryCliff(positions, normals, uvs, indices, column, row, 1, 0, x1, x1, z1, z0, y, 1, 0, 0);
                TryCliff(positions, normals, uvs, indices, column, row, -1, 0, x0, x0, z0, z1, y, -1, 0, 0);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildDiagonalCliff()
    {
        var positions = new List<float>(512);
        var normals = new List<float>(512);
        var uvs = new List<float>(512);
        var indices = new List<uint>(512);
        if (!TryPlateauDiagonal(out var x0, out var z0, out var x1, out var z1, out var ground))
            return Finish(positions, normals, uvs, indices);
        var y = Stage2HeightField.HeightAboveFloor(ground);
        var dx = x1 - x0;
        var dz = z1 - z0;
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
        const int segs = 18;
        for (var i = 0; i < segs; i++)
        {
            var t0 = i / (float)segs;
            var t1 = (i + 1) / (float)segs;
            var xa = x0 + dx * t0;
            var za = z0 + dz * t0;
            var xb = x0 + dx * t1;
            var zb = z0 + dz * t1;
            AddQuad(positions, normals, uvs, indices,
                xa, WaterHeight, za, xb, WaterHeight, zb, xb, y, zb, xa, y, za,
                nx, 0, nz, ArcadeFloorMaps.WorldTile);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildDiagonalLip()
    {
        var positions = new List<float>(512);
        var normals = new List<float>(512);
        var uvs = new List<float>(512);
        var indices = new List<uint>(512);
        if (!TryPlateauDiagonal(out var x0, out var z0, out var x1, out var z1, out var ground))
            return Finish(positions, normals, uvs, indices);
        var y = Stage2HeightField.HeightAboveFloor(ground) + 0.4f;
        var dx = x1 - x0;
        var dz = z1 - z0;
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
        const float inset = 10f;
        const int segs = 18;
        for (var i = 0; i < segs; i++)
        {
            var t0 = i / (float)segs;
            var t1 = (i + 1) / (float)segs;
            var xa = x0 + dx * t0;
            var za = z0 + dz * t0;
            var xb = x0 + dx * t1;
            var zb = z0 + dz * t1;
            AddQuad(positions, normals, uvs, indices,
                xa - nx * inset, y, za - nz * inset, xb - nx * inset, y, zb - nz * inset,
                xb, y, zb, xa, y, za,
                0, 1, 0, ArcadeFloorMaps.WorldTile);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static bool TryPlateauDiagonal(out float x0, out float z0, out float x1, out float z1, out int ground)
    {
        x0 = z0 = x1 = z1 = 0f;
        ground = Stage2HeightField.PlateauY;
        var start = -1;
        var end = -1;
        for (var column = 1; column < 255; column++)
        {
            if (!TryPlateauFront(column, out _, out _))
                continue;
            var prev = column > 0 && TryPlateauFront(column - 1, out var prevRow, out _) &&
                       TryPlateauFront(column, out var row, out _) && prevRow != row;
            var next = column < 254 && TryPlateauFront(column + 1, out var nextRow, out _) &&
                       TryPlateauFront(column, out row, out _) && nextRow != row;
            if (!prev && !next)
                continue;
            if (start < 0)
                start = column;
            end = column;
        }
        if (start < 0 || end - start < 2)
            return false;
        if (!TryPlateauFront(start, out var startRow, out ground))
            return false;
        if (!TryPlateauFront(end, out var endRow, out _))
            return false;
        x0 = Stage2HeightField.CellX0(start) + Stage2HeightField.Cell;
        z0 = Stage2HeightField.CellZ0(startRow) + Stage2HeightField.Cell;
        x1 = Stage2HeightField.CellX0(end) + Stage2HeightField.Cell;
        z1 = Stage2HeightField.CellZ0(endRow);
        return true;
    }

    private static bool TryPlateauFront(int column, out int row, out int ground)
    {
        row = -1;
        ground = Stage2HeightField.PlateauY;
        if ((uint)column >= 256)
            return false;
        for (var r = 63; r >= 0; r--)
        {
            var cell = Stage2HeightField.GroundAt(column, r);
            if (!Stage2HeightField.IsPlateau(cell))
                continue;
            if (!IsPitAt(column, r + 1) && r < 63 && Stage2HeightField.IsPlateau(Stage2HeightField.GroundAt(column, r + 1)))
                continue;
            row = r;
            ground = cell;
            return IsPitAt(column, r + 1) || IsPitAt(column + 1, r);
        }
        return false;
    }

    private static bool IsPlateauDiagonalCell(int column, int row)
    {
        if (!Stage2HeightField.IsPlateau(Stage2HeightField.GroundAt(column, row)))
            return false;
        return TryPlateauFront(column, out _, out _) &&
               (IsPitAt(column, row + 1) || IsPitAt(column + 1, row) || IsPitAt(column, row - 1));
    }

    private static bool IsTurtleFrontCell(int column, int row)
    {
        if (!Stage2HeightField.IsTurtle(Stage2HeightField.GroundAt(column, row)))
            return false;
        if (Stage2HeightField.CellX0(column) > 4864)
            return false;
        if (!TryShellFront(column, out var front))
            return false;
        var z1 = Stage2HeightField.CellZ0(row) + Stage2HeightField.Cell;
        return z1 >= front - 1f && (IsPitAt(column, row + 1) || IsPitAt(column + 1, row) || IsPitAt(column - 1, row));
    }

    private static void TryCliff(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        int column, int row, int dc, int dr, float xa, float xb, float za, float zb, float y,
        float nx, float ny, float nz)
    {
        var nc = column + dc;
        var nr = row + dr;
        var neighbor = (uint)nc < 256 && (uint)nr < 64
            ? Stage2HeightField.GroundAt(nc, nr)
            : Stage2HeightField.EmptyY;
        if (!Stage2HeightField.IsPit(neighbor))
            return;
        AddQuad(positions, normals, uvs, indices,
            xa, WaterHeight, za, xb, WaterHeight, zb, xb, y, zb, xa, y, za,
            nx, ny, nz, ArcadeFloorMaps.WorldTile);
    }

    private static Mesh BuildStepFaces()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage2HeightField.CellX0(column);
            var x1 = x0 + Stage2HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                var ground = Stage2HeightField.GroundAt(column, row);
                if (!Stage2HeightField.IsWalkable(ground))
                    continue;
                var z0 = Stage2HeightField.CellZ0(row);
                var z1 = z0 + Stage2HeightField.Cell;
                var y = Stage2HeightField.HeightAboveFloor(ground);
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
        var neighbor = Stage2HeightField.GroundAt(nc, nr);
        if (!Stage2HeightField.IsWalkable(neighbor) || neighbor == ground)
            return;
        var nyh = Stage2HeightField.HeightAboveFloor(neighbor);
        if (Math.Abs(nyh - y) < 0.1f)
            return;
        var yLo = Math.Min(y, nyh);
        var yHi = Math.Max(y, nyh);
        if (dc != 0)
        {
            AddQuad(positions, normals, uvs, indices,
                plane, yLo, a, plane, yLo, b, plane, yHi, b, plane, yHi, a,
                nx, ny, nz, ArcadeFloorMaps.WorldTile);
        }
        else
        {
            AddQuad(positions, normals, uvs, indices,
                a, yLo, plane, b, yLo, plane, b, yHi, plane, a, yHi, plane,
                nx, ny, nz, ArcadeFloorMaps.WorldTile);
        }
    }

    private static Mesh BuildTurtleRim()
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        var y = Stage2HeightField.HeightAboveFloor(Stage2HeightField.TurtleY);
        for (var column = 0; column < 255; column++)
        {
            var x0 = Stage2HeightField.CellX0(column);
            if (x0 < 4488 || x0 > 4850)
                continue;
            if (!TryShellFront(column, out _) || !TryShellFront(column + 1, out _))
                continue;
            var x1 = x0 + Stage2HeightField.Cell;
            var front0 = ShellFrontEnvelope(column);
            var front1 = ShellFrontEnvelope(column + 1);
            var bulge0 = 2.4f + 0.8f * MathF.Sin(x0 * 0.018f);
            var bulge1 = 2.4f + 0.8f * MathF.Sin(x1 * 0.018f);
            AddQuad(positions, normals, uvs, indices,
                x0, y + 1.2f, front0 - 64f, x1, y + 1.2f, front1 - 64f,
                x1, y + bulge1, front1 + 4f, x0, y + bulge0, front0 + 4f,
                0, 1, 0, ArcadeFloorMaps.WorldTile);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildLowerShell()
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        var y = Stage2HeightField.HeightAboveFloor(Stage2HeightField.TurtleY);
        for (var column = 0; column < 255; column++)
        {
            var x0 = Stage2HeightField.CellX0(column);
            if (x0 < 4488 || x0 > 4864)
                continue;
            if (!TryShellFront(column, out _) || !TryShellFront(column + 1, out _))
                continue;
            var x1 = x0 + Stage2HeightField.Cell;
            var front0 = ShellFrontEnvelope(column);
            var front1 = ShellFrontEnvelope(column + 1);
            var midY = y - 26f;
            AddQuad(positions, normals, uvs, indices,
                x0, y + 0.4f, front0 + 2f, x1, y + 0.4f, front1 + 2f,
                x1, midY, front1 + 10f, x0, midY, front0 + 10f,
                0, 0, 1, ArcadeFloorMaps.WorldTile);
            AddQuad(positions, normals, uvs, indices,
                x0, midY, front0 + 10f, x1, midY, front1 + 10f,
                x1, WaterHeight + 4f, front1 + 16f, x0, WaterHeight + 4f, front0 + 16f,
                0, 0, 1, ArcadeFloorMaps.WorldTile);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildWater()
    {
        var positions = new List<float>(256);
        var normals = new List<float>(256);
        var uvs = new List<float>(256);
        var indices = new List<uint>(256);
        const float x0 = 4064f, x1 = 5720f, z0 = 4184f, z1 = 4584f;
        const int nx = 28, nz = 16;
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

    private static Mesh BuildBarnacles()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        for (var x = 4748f; x <= 5612f; x += 14f)
        {
            var z = 4336f + (x * 0.17f % 9f);
            var y = Stage2HeightField.HeightAboveFloor(Stage2HeightField.TurtleY) - 5f;
            var s = 5.4f + (x * 0.09f % 3.4f);
            var h = 4.6f + (x * 0.05f % 2.2f);
            AddQuad(positions, normals, uvs, indices,
                x - s, y, z - s, x + s, y, z - s, x + s, y + h, z + s * 0.4f, x - s, y + h, z + s * 0.4f,
                0, 0.7f, 0.7f, 18f);
            AddQuad(positions, normals, uvs, indices,
                x - s, y + h, z + s * 0.4f, x + s, y + h, z + s * 0.4f, x + s * 0.6f, y + h * 0.4f, z + s, x - s * 0.6f, y + h * 0.4f, z + s,
                0, 0.4f, 0.9f, 18f);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static bool TryShellFront(int column, out float front)
    {
        front = 0f;
        if ((uint)column >= 256)
            return false;
        for (var row = 63; row >= 0; row--)
        {
            if (!Stage2HeightField.IsTurtle(Stage2HeightField.GroundAt(column, row)))
                continue;
            if (!TouchesPit(column, row) && row < 63 &&
                Stage2HeightField.IsTurtle(Stage2HeightField.GroundAt(column, row + 1)))
                continue;
            front = Stage2HeightField.CellZ0(row) + Stage2HeightField.Cell;
            return true;
        }
        return false;
    }

    private static float SmoothShellFront(int column)
    {
        if (!TryShellFront(column, out var z))
            z = Stage2HeightField.FrontWalkableZ(column);
        var sum = z;
        var weight = 1f;
        for (var dc = -10; dc <= 10; dc++)
        {
            if (dc == 0)
                continue;
            if (!TryShellFront(column + dc, out var neighbor))
                continue;
            var w = 1f - Math.Abs(dc) / 11f;
            sum += neighbor * w;
            weight += w;
        }
        return sum / weight;
    }

    private static float ShellFrontEnvelope(int column)
    {
        if (!TryShellFront(column, out var raw))
            raw = Stage2HeightField.FrontWalkableZ(column);
        var env = raw;
        for (var dc = -4; dc <= 4; dc++)
        {
            if (!TryShellFront(column + dc, out var neighbor))
                continue;
            env = Math.Max(env, neighbor);
        }
        var sum = env;
        var weight = 1f;
        for (var dc = -4; dc <= 4; dc++)
        {
            if (dc == 0)
                continue;
            var neighbor = env;
            if (TryShellFront(column + dc, out _))
            {
                neighbor = 0f;
                for (var k = -4; k <= 4; k++)
                {
                    if (TryShellFront(column + dc + k, out var n))
                        neighbor = Math.Max(neighbor, n);
                }
            }
            var w = 1f - Math.Abs(dc) / 5f;
            sum += neighbor * w;
            weight += w;
        }
        return Math.Max(raw, sum / weight);
    }

    private static bool TouchesPit(int column, int row)
    {
        return IsPitAt(column, row + 1) || IsPitAt(column, row - 1) ||
               IsPitAt(column + 1, row) || IsPitAt(column - 1, row);
    }

    private static bool IsPitAt(int column, int row) =>
        (uint)column < 256 && (uint)row < 64 && Stage2HeightField.IsPit(Stage2HeightField.GroundAt(column, row));

    private static bool IsScenicBackCell(int column, int row, out int ground)
    {
        ground = Stage2HeightField.TurtleY;
        var cell = Stage2HeightField.GroundAt(column, row);
        if (!Stage2HeightField.IsEmpty(cell))
            return false;
        var backRow = -1;
        for (var r = 0; r < 64; r++)
        {
            var g = Stage2HeightField.GroundAt(column, r);
            if (!Stage2HeightField.IsWalkable(g))
                continue;
            backRow = r;
            ground = g;
            break;
        }
        var firstRow = column >= 100 ? Math.Max(0, backRow - ScenicRowsFor(column)) : 0;
        return backRow > 0 && row >= firstRow && row < backRow;
    }

    private static int ScenicRowsFor(int column) => column >= 100 ? 6 : ScenicBackRows;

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
            foreach (var mesh in new[] { PlateauTop, TurtleShellTop, TurtleEarth, VillageTop, VillagePaving })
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
