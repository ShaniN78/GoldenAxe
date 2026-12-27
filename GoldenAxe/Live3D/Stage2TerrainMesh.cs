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

    public const float WaterArcadeY = 5008f;
    public const float WaterHeight = Stage2HeightField.FloorY - WaterArcadeY;
    public const float BlockedDrop = 18f;
    public const int ScenicBackRows = 6;

    public static Mesh PlateauTop { get; } = BuildTops(TopKind.Plateau);
    public static Mesh TurtleShellTop { get; } = BuildTops(TopKind.TurtleShell);
    public static Mesh VillageTop { get; } = BuildTops(TopKind.Village);
    public static Mesh ScenicBack { get; } = BuildScenicBack();
    public static Mesh BlockedLedge { get; } = BuildBlockedLedge();
    public static Mesh CliffFaces { get; } = BuildCliffFaces();
    public static Mesh StepFaces { get; } = BuildStepFaces();
    public static Mesh TurtleRim { get; } = BuildTurtleRim();
    public static Mesh LowerShell { get; } = BuildLowerShell();
    public static Mesh Water { get; } = BuildWater();
    public static Mesh GrassTufts { get; } = BuildGrassTufts();

    public static bool HasGeometry =>
        PlateauTop.Indices.Length > 0 && TurtleShellTop.Indices.Length > 0 &&
        VillageTop.Indices.Length > 0 && CliffFaces.Indices.Length > 0 &&
        Water.Indices.Length > 0;

    public static bool WalkableTopCovers(double x, double z)
    {
        return Covers(PlateauTop, x, z) || Covers(TurtleShellTop, x, z) || Covers(VillageTop, x, z);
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

    private enum TopKind { Plateau, TurtleShell, Village }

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
                var match = kind switch
                {
                    TopKind.Plateau => Stage2HeightField.IsPlateau(ground),
                    TopKind.TurtleShell => Stage2HeightField.IsTurtle(ground) && x0 < 4850,
                    _ => Stage2HeightField.IsTurtle(ground) && x0 >= 4850
                };
                if (!match)
                    continue;
                var z0 = Stage2HeightField.CellZ0(row);
                var z1 = z0 + Stage2HeightField.Cell;
                var y = Stage2HeightField.HeightAboveFloor(ground);
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, x0, z0);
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
            for (var row = Math.Max(0, backRow - ScenicBackRows); row < backRow; row++)
            {
                var cell = Stage2HeightField.GroundAt(column, row);
                if (Stage2HeightField.IsPit(cell) || Stage2HeightField.IsWalkable(cell) ||
                    Stage2HeightField.IsBlockedLedge(cell))
                    continue;
                var z0 = Stage2HeightField.CellZ0(row);
                var z1 = z0 + Stage2HeightField.Cell;
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, x0, z0);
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
                    0, 1, 0, x0, z0);

                if (row == 63 || !Stage2HeightField.IsBlockedLedge(Stage2HeightField.GroundAt(column, row + 1)))
                {
                    var drop = y - BlockedDrop;
                    AddQuad(positions, normals, uvs, indices,
                        x0, drop, z1, x1, drop, z1, x1, y, z1, x0, y, z1,
                        0, 0, 1, x0, z1);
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
            ? Stage2HeightField.GroundAt(nc, nr)
            : Stage2HeightField.EmptyY;
        if (!Stage2HeightField.IsPit(neighbor))
            return;
        AddQuad(positions, normals, uvs, indices,
            xa, WaterHeight, za, xb, WaterHeight, zb, xb, y, zb, xa, y, za,
            nx, ny, nz, xa, za);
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
                nx, ny, nz, plane, a);
        }
        else
        {
            AddQuad(positions, normals, uvs, indices,
                a, yLo, plane, b, yLo, plane, b, yHi, plane, a, yHi, plane,
                nx, ny, nz, a, plane);
        }
    }

    private static Mesh BuildTurtleRim()
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage2HeightField.CellX0(column);
            if (x0 < 4488 || x0 > 4850)
                continue;
            var x1 = x0 + Stage2HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                if (!Stage2HeightField.IsTurtle(Stage2HeightField.GroundAt(column, row)))
                    continue;
                if (!TouchesPit(column, row))
                    continue;
                var z0 = Stage2HeightField.CellZ0(row);
                var z1 = z0 + Stage2HeightField.Cell;
                var y = Stage2HeightField.HeightAboveFloor(Stage2HeightField.TurtleY);
                var bulge = 4.2f + 1.4f * MathF.Sin(x0 * 0.045f);
                AddQuad(positions, normals, uvs, indices,
                    x0 - 1f, y + 2.4f, z0 - 1f, x1 + 1f, y + 2.4f, z0 - 1f, x1 + 1f, y + bulge, z1 + 5f, x0 - 1f, y + bulge, z1 + 5f,
                    0, 1, 0, x0, z0);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildLowerShell()
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage2HeightField.CellX0(column);
            if (x0 < 4488 || x0 > 4864)
                continue;
            var x1 = x0 + Stage2HeightField.Cell;
            for (var row = 0; row < 64; row++)
            {
                if (!Stage2HeightField.IsTurtle(Stage2HeightField.GroundAt(column, row)))
                    continue;
                if (!TouchesPit(column, row))
                    continue;
                var z1 = Stage2HeightField.CellZ0(row) + Stage2HeightField.Cell;
                var y = Stage2HeightField.HeightAboveFloor(Stage2HeightField.TurtleY);
                var midZ = z1 + 10f;
                var midY = y - 46f;
                AddQuad(positions, normals, uvs, indices,
                    x0, y - 2f, z1, x1, y - 2f, z1, x1, midY, midZ, x0, midY, midZ,
                    0, 0, 1, x0, z1);
                AddQuad(positions, normals, uvs, indices,
                    x0, midY, midZ, x1, midY, midZ, x1, WaterHeight + 8f, z1 + 18f, x0, WaterHeight + 8f, z1 + 18f,
                    0, 0, 1, x0, midZ);
            }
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
                    0, 1, 0, xa, za);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildGrassTufts()
    {
        var positions = new List<float>(1024);
        var normals = new List<float>(1024);
        var uvs = new List<float>(1024);
        var indices = new List<uint>(1024);
        float[] xs = [4148, 4196, 4260, 4334, 4390, 4458, 4510];
        for (var i = 0; i < xs.Length; i++)
        {
            var x = xs[i];
            var z = 4144f + (i % 3) * 6f;
            var y = Stage2HeightField.HeightAboveFloor(Stage2HeightField.PlateauY);
            var h = 11f + (i % 3) * 2f;
            AddQuad(positions, normals, uvs, indices,
                x - 4f, y, z, x + 4f, y, z, x + 3f, y + h, z + 1.5f, x - 3f, y + h, z + 1.5f,
                0, 0, 1, x, z);
            AddQuad(positions, normals, uvs, indices,
                x, y, z - 4f, x, y, z + 4f, x + 1.2f, y + h * 0.86f, z + 3f, x + 1.2f, y + h * 0.86f, z - 3f,
                1, 0, 0, x, z);
        }
        return Finish(positions, normals, uvs, indices);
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
        return backRow > 0 && row >= Math.Max(0, backRow - ScenicBackRows) && row < backRow;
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
        foreach (var mesh in new[] { PlateauTop, TurtleShellTop, VillageTop })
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
        float nx, float ny, float nz, float uOriginX, float uOriginZ)
    {
        var baseIndex = (uint)(positions.Count / 3);
        void Vert(float x, float y, float z)
        {
            positions.Add(x); positions.Add(y); positions.Add(z);
            normals.Add(nx); normals.Add(ny); normals.Add(nz);
            uvs.Add((x - 4096f) / 64f); uvs.Add((z - 3968f) / 64f);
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
        _ = uOriginX;
        _ = uOriginZ;
    }

    private static Mesh Finish(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices) =>
        new(positions.ToArray(), normals.ToArray(), uvs.ToArray(), indices.ToArray());
}
