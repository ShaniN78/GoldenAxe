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

    public const float WaterArcadeY = 4984f;
    public const float WaterHeight = Stage3HeightField.FloorY - WaterArcadeY;
    public const float BlockedDrop = 28f;
    public const float CliffLip = 34f;
    public const int ScenicBackRows = 10;

    // One texture repeat covers the arcade-panel crop those maps were baked from.
    public const float DirtUv = 40f;
    public const float NeckUv = 48f;
    public const float CobbleUv = 100f;
    public const float ShellUv = 52f;
    public const float HideUv = 60f;

    public static Mesh OpeningDirt { get; } = BuildOpeningDirt();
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
    public static Mesh TavernBody { get; } = BuildTavernBody();
    public static Mesh TownWood { get; } = BuildTownWood();
    public static Mesh TavernRoof { get; } = BuildTavernRoof();
    public static Mesh TavernDoor { get; } = BuildTavernDoor();
    public static Mesh Barrels { get; } = BuildBarrels();
    public static Mesh AlleyCurb { get; } = BuildAlleyCurb();
    public static Mesh AlleyWall { get; } = BuildAlleyWall();
    public static Mesh RightEdge { get; } = BuildRightEdge();
    public static Mesh RightWall { get; } = BuildRightWall();
    public static Mesh TavernTrim { get; } = BuildTavernTrim();
    public static Mesh EyeMesh { get; } = BuildEye();
    public static Mesh EyelidMesh { get; } = BuildEyelid();
    public static Mesh DoorLeaf { get; } = BuildDoorLeaf();
    public static Mesh HideWall { get; } = BuildHideWall();
    public static Mesh WoodenSteps { get; } = BuildWoodenSteps();
    public static Mesh ShellRamp { get; } = BuildShellRamp();

    public static bool HasGeometry =>
        DirtTop.Indices.Length > 0 && OpeningDirt.Indices.Length > 0 &&
        BridgeTop.Indices.Length > 0 && TownTop.Indices.Length > 0 &&
        ShellRim.Indices.Length > 0 && ShellRamp.Indices.Length > 0 && Water.Indices.Length > 0;

    public static bool WaterLeavesSkyBehindBridges()
    {
        var positions = Water.Positions;
        var sawForegroundSea = false;
        for (var i = 0; i < positions.Length; i += 3)
        {
            var x = positions[i];
            var z = positions[i + 2];
            if (z >= 4340f)
                sawForegroundSea = true;
            if (x < 4672f || x > 4943f)
                continue;
            if (z < BackRidgeZ(x) - 2f)
                return false;
        }
        return sawForegroundSea;
    }

    public static bool WalkableTopCovers(double x, double z) =>
        WalkableFloorCovers(x, z) || Covers(ShellRamp, x, z);

    private static bool WalkableFloorCovers(double x, double z) =>
        Covers(DirtTop, x, z) || Covers(NeckTop, x, z) || Covers(BridgeTop, x, z) || Covers(TownTop, x, z) ||
        Covers(AlleyCurb, x, z) || Covers(OpeningDirt, x, z) || Covers(WoodenSteps, x, z);

    public static bool PitCellIsOpen(int column, int row)
    {
        if (!Stage3HeightField.IsPit(Stage3HeightField.GroundAt(column, row)))
            return false;
        var x = Stage3HeightField.CellX0(column) + 4.0;
        var z = Stage3HeightField.CellZ0(row) + 4.0;
        // ShellRamp is the curved cliff lip; pit centers stay open sea beneath that lip.
        return !WalkableFloorCovers(x, z) && !Covers(BlockedLedge, x, z) && !Covers(ScenicBack, x, z) &&
               !Covers(TownParapet, x, z);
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
            if (WalkableFloorCovers(x, z))
                return false;
            // Pit B foreground stays open sea so the stilt bridges read over the water.
            if (x >= 4688 && x <= 4943)
                continue;
            // Smooth shell ramp replaces the HeightMap ledge stairs onto the turtle neck.
            if (x >= 4336 && x <= 4588)
            {
                if (z > TurtleNeckLip((float)x) + 14f)
                    continue;
                if (!Covers(ShellRamp, x, z) && !Covers(ShellRim, x, z) && !Covers(OpeningDirt, x, z))
                    return false;
                continue;
            }
            // Neck foreground is a curved hide lip; cells past the lip open onto the turtle and sea.
            if (x >= 4592 && x <= 4671)
            {
                if (z > TurtleNeckLip((float)x) + 8f)
                    continue;
                if (!Covers(HideWall, x, z) && !Covers(ShellRamp, x, z) && !Covers(OpeningDirt, x, z))
                    return false;
                continue;
            }
            // Hollow stairs keep the blocked cells underneath visually open.
            if (x >= 4672 && x <= 4727)
                continue;
            if (!Covers(BlockedLedge, x, z))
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
                // Alley stair columns are replaced by the smooth diagonal cobble curb.
                if (kind == TopKind.Town && x0 >= 5224 && x0 <= 5368)
                    continue;
                // Opening drop-off uses a clipped dirt mesh so the shell rim can taper cleanly.
                if (kind == TopKind.Dirt && x0 >= 4336 && x0 < 4552)
                    continue;
                if (kind == TopKind.Neck && x0 >= 4552 && x0 <= 4671)
                    continue;
                if (kind == TopKind.Dirt && x0 >= 4552 && x0 <= 4671)
                    continue;
                // Hollow timber stairs replace the HeightMap step-up onto the bridge.
                if (kind == TopKind.Neck && x0 >= 4672 && x0 <= 4727)
                    continue;
                if (kind == TopKind.Bridge && x0 >= 4672 && x0 <= 4727)
                    continue;
                var z0 = Stage3HeightField.CellZ0(row);
                var z1 = z0 + Stage3HeightField.Cell;
                var y = Stage3HeightField.HeightAboveFloor(ground);
                // Stilt-bridge decks are open plank runs; centers stay covered for the HeightMap.
                if (kind == TopKind.Bridge && x0 >= 4728 && x0 <= 4943)
                {
                    AddPlankDeck(positions, normals, uvs, indices, x0, x1, y, z0, z1);
                    continue;
                }
                var uv = kind == TopKind.Town ? CobbleUv : kind == TopKind.Neck ? NeckUv : DirtUv;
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
            // Alley scenic dirt would recreate the voxel staircase behind the town.
            if (x0 >= 5224 && x0 <= 5368)
                continue;
            // Broken bridges silhouette against open sky; scenic dirt reads as beige walls.
            if (x0 >= 4672 && x0 <= 4943)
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
                    0, 1, 0, DirtUv);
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
                // Pit B keeps the HeightMap ledge for gameplay, but the foreground stays open sea.
                if (x0 >= 4688 && x0 <= 4943)
                    continue;
                // Smooth ramp, curved neck lip, and hollow stairs replace the voxel ledge.
                if (x0 >= 4336 && x0 <= 4727)
                    continue;
                var z0 = Stage3HeightField.CellZ0(row);
                var z1 = z0 + Stage3HeightField.Cell;
                var walk = Stage3HeightField.NeighborWalkableGround(column, row);
                var y = Stage3HeightField.HeightAboveFloor(walk) - 4f;
                AddQuad(positions, normals, uvs, indices,
                    x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
                    0, 1, 0, ShellUv);

                if (row == 63 || !Stage3HeightField.IsBlockedLedge(Stage3HeightField.GroundAt(column, row + 1)))
                {
                    // Opening drop-off uses the curved shell rim instead of cell-step faces.
                    if (x0 >= 4416 && x0 <= 4560)
                        continue;
                    var drop = y - BlockedDrop;
                    AddQuad(positions, normals, uvs, indices,
                        x0, drop, z1, x1, drop, z1, x1, y, z1, x0, y, z1,
                        0, 0, 1, ShellUv);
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
        var x0 = Stage3HeightField.CellX0(column);
        // Opening shell drop, town alley, and Pit B use smooth or open-sea replacement faces.
        if (x0 >= 4352 && x0 <= 4671)
            return;
        if (x0 >= 5224 && x0 <= 5368)
            return;
        if (x0 >= 4672 && x0 <= 4943)
            return;
        var ground = Stage3HeightField.GroundAt(column, row);
        var lipDrop = Stage3HeightField.IsBridge(ground) ? 8f : CliffLip;
        var lip = Stage3HeightField.IsBridge(ground)
            ? y - lipDrop
            : Math.Max(WaterHeight + 6f, y - lipDrop);
        AddQuad(positions, normals, uvs, indices,
            xa, lip, za, xb, lip, zb, xb, y, zb, xa, y, za,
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
        var x0 = Stage3HeightField.CellX0(column);
        if (x0 >= 5224 && x0 <= 5368)
            return;
        if (x0 >= 4352 && x0 <= 4671)
            return;
        if (x0 >= 4672 && x0 <= 4943)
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

    private static Mesh BuildOpeningDirt()
    {
        var positions = new List<float>(8192);
        var normals = new List<float>(8192);
        var uvs = new List<float>(8192);
        var indices = new List<uint>(8192);
        for (var column = 0; column < 255; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            if (x0 < 4336 || x0 > 4671)
                continue;
            if (!TryFrontWalk(column, out _, out _))
                continue;
            // 2-unit strips keep the dirt lip on the organic curve instead of 8-unit column stairs.
            for (var sub = 0; sub < 4; sub++)
            {
                var sx0 = x0 + sub * 2f;
                var sx1 = sx0 + 2f;
                var clip0 = TurtleNeckDirtClip(sx0);
                var clip1 = TurtleNeckDirtClip(sx1);
                for (var row = 0; row < 64; row++)
                {
                    var ground = Stage3HeightField.GroundAt(column, row);
                    if (!Stage3HeightField.IsWalkable(ground))
                        continue;
                    var z0 = Stage3HeightField.CellZ0(row);
                    var z1 = z0 + Stage3HeightField.Cell;
                    var front0 = Math.Min(z1, clip0);
                    var front1 = Math.Min(z1, clip1);
                    if (front0 <= z0 + 0.05f && front1 <= z0 + 0.05f)
                        continue;
                    front0 = Math.Max(front0, z0);
                    front1 = Math.Max(front1, z0);
                    var y = Stage3HeightField.HeightAboveFloor(ground);
                    // Overlap the shared edge so the clearing-to-neck drop does not open a hole.
                    var back = (float)z0;
                    var lead0 = front0;
                    var lead1 = front1;
                    var left = sx0;
                    var right = sx1;
                    if (row > 0 && Stage3HeightField.IsWalkable(Stage3HeightField.GroundAt(column, row - 1)) &&
                        Math.Abs(Stage3HeightField.HeightAboveFloor(Stage3HeightField.GroundAt(column, row - 1)) - y) > 0.1f)
                        back -= 2.2f;
                    if (row + 1 < 64 && Stage3HeightField.IsWalkable(Stage3HeightField.GroundAt(column, row + 1)) &&
                        Math.Abs(Stage3HeightField.HeightAboveFloor(Stage3HeightField.GroundAt(column, row + 1)) - y) > 0.1f)
                    {
                        lead0 = Math.Min(TurtleNeckDirtClip(sx0), front0 + 2.2f);
                        lead1 = Math.Min(TurtleNeckDirtClip(sx1), front1 + 2.2f);
                    }
                    if (sx0 <= Stage3HeightField.CellX0(column) + 0.05f && column > 0 &&
                        Stage3HeightField.IsWalkable(Stage3HeightField.GroundAt(column - 1, row)) &&
                        Math.Abs(Stage3HeightField.HeightAboveFloor(Stage3HeightField.GroundAt(column - 1, row)) - y) > 0.1f)
                        left -= 2.2f;
                    if (sx1 >= Stage3HeightField.CellX0(column) + Stage3HeightField.Cell - 0.05f && column + 1 < 256 &&
                        Stage3HeightField.IsWalkable(Stage3HeightField.GroundAt(column + 1, row)) &&
                        Math.Abs(Stage3HeightField.HeightAboveFloor(Stage3HeightField.GroundAt(column + 1, row)) - y) > 0.1f)
                        right += 2.2f;
                    AddQuad(positions, normals, uvs, indices,
                        left, y, back, right, y, back, right, y, lead1, left, y, lead0,
                        0, 1, 0, DirtUv);
                    AddDirtDropSlope(positions, normals, uvs, indices, column, row, sx0, sx1, z0, front0, front1, y);
                    // Curved dirt lip so the shell meets a solid organic edge instead of a paper cut.
                    if (front0 >= clip0 - 0.2f || front1 >= clip1 - 0.2f)
                    {
                        var clearing = Stage3HeightField.HeightAboveFloor(Stage3HeightField.ClearingY);
                        var neck = Stage3HeightField.HeightAboveFloor(Stage3HeightField.NeckY);
                        var fy0 = Math.Min(y, WideFrontWalkY(sx0, clearing, neck));
                        var fy1 = Math.Min(y, WideFrontWalkY(sx1, clearing, neck));
                        // Front apron rolls with the cobble so the dirt edge does not cliff at the neck drop.
                        if (fy0 < y - 0.15f || fy1 < y - 0.15f)
                        {
                            var apron0 = Math.Max(z0, clip0 - 9f);
                            var apron1 = Math.Max(z0, clip1 - 9f);
                            AddQuad(positions, normals, uvs, indices,
                                sx0, y, apron0, sx1, y, apron1, sx1, fy1, clip1, sx0, fy0, clip0,
                                0, 1, 0, DirtUv);
                            var centerX = Stage3HeightField.CellX0(column) + Stage3HeightField.Cell * 0.5f;
                            var centerZ = Stage3HeightField.CellZ0(row) + Stage3HeightField.Cell * 0.5f;
                            if (centerX >= sx0 - 0.01f && centerX <= sx1 + 0.01f &&
                                centerZ >= Math.Min(apron0, apron1) - 0.2f && centerZ <= Math.Max(clip0, clip1) + 0.2f)
                            {
                                AddQuad(positions, normals, uvs, indices,
                                    centerX - 1.1f, y, centerZ - 1.1f, centerX + 1.1f, y, centerZ - 1.1f,
                                    centerX + 1.1f, y, centerZ + 1.1f, centerX - 1.1f, y, centerZ + 1.1f,
                                    0, 1, 0, DirtUv);
                            }
                        }
                        AddQuad(positions, normals, uvs, indices,
                            sx0, fy0 - 4.4f, clip0, sx1, fy1 - 4.4f, clip1,
                            sx1, fy1, clip1, sx0, fy0, clip0,
                            0, 0.15f, 1, DirtUv);
                    }
                }
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static void AddDirtDropSlope(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        int column, int row, float sx0, float sx1, float z0, float front0, float front1, float y)
    {
        if (row + 1 < 64)
        {
            var next = Stage3HeightField.GroundAt(column, row + 1);
            if (Stage3HeightField.IsWalkable(next))
            {
                var ny = Stage3HeightField.HeightAboveFloor(next);
                var z = z0 + Stage3HeightField.Cell;
                if (Math.Abs(ny - y) > 0.1f && z <= Math.Min(TurtleNeckDirtClip(sx0), TurtleNeckDirtClip(sx1)) + 0.4f)
                {
                    AddQuad(positions, normals, uvs, indices,
                        sx0, y, z - 0.6f, sx1, y, z - 0.6f, sx1, ny, z + 0.6f, sx0, ny, z + 0.6f,
                        0, 1, 0, DirtUv);
                }
            }
        }

        if (sx1 < Stage3HeightField.CellX0(column) + Stage3HeightField.Cell - 0.05f || column + 1 >= 256)
            return;
        var beside = Stage3HeightField.GroundAt(column + 1, row);
        if (!Stage3HeightField.IsWalkable(beside))
            return;
        var by = Stage3HeightField.HeightAboveFloor(beside);
        if (Math.Abs(by - y) < 0.1f)
            return;
        var zFront = Math.Min(Math.Min(front0, front1), TurtleNeckDirtClip(sx1));
        if (zFront <= z0 + 0.4f)
            return;
        var x = sx1;
        AddQuad(positions, normals, uvs, indices,
            x - 0.6f, y, z0, x - 0.6f, y, zFront, x + 0.6f, by, zFront, x + 0.6f, by, z0,
            0, 1, 0, DirtUv);
    }

    private static Mesh BuildShellRim()
    {
        var positions = new List<float>(8192);
        var normals = new List<float>(8192);
        var uvs = new List<float>(8192);
        var indices = new List<uint>(8192);
        const int segs = 96;
        const float xStart = 4104f;
        const float xEnd = 4364f;
        for (var i = 0; i < segs; i++)
        {
            var x0 = xStart + (xEnd - xStart) * i / segs;
            var x1 = xStart + (xEnd - xStart) * (i + 1) / segs;
            var front0 = OpeningRimFront(x0);
            var front1 = OpeningRimFront(x1);
            var inner0 = OpeningRimInner(x0);
            var inner1 = OpeningRimInner(x1);
            var y = 0.8f;
            // Smooth stone shelf covering the stepped blocked ledge and dirt drop-off.
            AddQuad(positions, normals, uvs, indices,
                x0, y, inner0, x1, y, inner1, x1, y + 1.4f, front1, x0, y + 1.4f, front0,
                0, 1, 0, ShellUv);
            AddQuad(positions, normals, uvs, indices,
                x0, y + 1.4f, front0, x1, y + 1.4f, front1,
                x1, -34f, front1 + 6f, x0, -34f, front0 + 6f,
                0, 0.15f, 1, ShellUv);
            AddQuad(positions, normals, uvs, indices,
                x0, -34f, front0 + 6f, x1, -34f, front1 + 6f,
                x1, -34f, front1 + 18f, x0, -34f, front0 + 18f,
                0, 1, 0, ShellUv);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildShellRamp()
    {
        var positions = new List<float>(24576);
        var normals = new List<float>(24576);
        var uvs = new List<float>(24576);
        var indices = new List<uint>(24576);
        const int xSegs = 160;
        const int zSegs = 36;
        const int skirtSegs = 18;
        const float xStart = 4336f;
        const float xEnd = 4672f;
        var clearing = Stage3HeightField.HeightAboveFloor(Stage3HeightField.ClearingY);
        var neck = Stage3HeightField.HeightAboveFloor(Stage3HeightField.NeckY);
        for (var ix = 0; ix < xSegs; ix++)
        {
            var x0 = RampX(xStart, xEnd, ix, xSegs);
            var x1 = RampX(xStart, xEnd, ix + 1, xSegs);
            for (var iz = 0; iz < zSegs; iz++)
            {
                var u0 = iz / (float)zSegs;
                var u1 = (iz + 1) / (float)zSegs;
                RampPoint(x0, u0, clearing, neck, out var ax, out var ay, out var az, out var anx, out var any, out var anz);
                RampPoint(x1, u0, clearing, neck, out var bx, out var by, out var bz, out var bnx, out var bny, out var bnz);
                RampPoint(x1, u1, clearing, neck, out var cx, out var cy, out var cz, out var cnx, out var cny, out var cnz);
                RampPoint(x0, u1, clearing, neck, out var dx, out var dy, out var dz, out var dnx, out var dny, out var dnz);
                AddSmoothQuad(positions, normals, uvs, indices,
                    ax, ay, az, anx, any, anz,
                    bx, by, bz, bnx, bny, bnz,
                    cx, cy, cz, cnx, cny, cnz,
                    dx, dy, dz, dnx, dny, dnz,
                    ShellUv);
            }
            // Rounded lip bead so the shell edge reads as a curve instead of a cobble cut.
            LipPoint(x0, 0f, clearing, neck, out var l0x, out var l0y, out var l0z, out var l0nx, out var l0ny, out var l0nz);
            LipPoint(x1, 0f, clearing, neck, out var l1x, out var l1y, out var l1z, out var l1nx, out var l1ny, out var l1nz);
            LipPoint(x1, 1f, clearing, neck, out var l2x, out var l2y, out var l2z, out var l2nx, out var l2ny, out var l2nz);
            LipPoint(x0, 1f, clearing, neck, out var l3x, out var l3y, out var l3z, out var l3nx, out var l3ny, out var l3nz);
            AddSmoothQuad(positions, normals, uvs, indices,
                l0x, l0y, l0z, l0nx, l0ny, l0nz,
                l1x, l1y, l1z, l1nx, l1ny, l1nz,
                l2x, l2y, l2z, l2nx, l2ny, l2nz,
                l3x, l3y, l3z, l3nx, l3ny, l3nz,
                ShellUv);
            // Rounded bead along the dirt clip so the shell curves onto the neck.
            JunctionPoint(x0, 0f, clearing, neck, out var j0x, out var j0y, out var j0z, out var j0nx, out var j0ny, out var j0nz);
            JunctionPoint(x1, 0f, clearing, neck, out var j1x, out var j1y, out var j1z, out var j1nx, out var j1ny, out var j1nz);
            JunctionPoint(x1, 1f, clearing, neck, out var j2x, out var j2y, out var j2z, out var j2nx, out var j2ny, out var j2nz);
            JunctionPoint(x0, 1f, clearing, neck, out var j3x, out var j3y, out var j3z, out var j3nx, out var j3ny, out var j3nz);
            AddSmoothQuad(positions, normals, uvs, indices,
                j0x, j0y, j0z, j0nx, j0ny, j0nz,
                j1x, j1y, j1z, j1nx, j1ny, j1nz,
                j2x, j2y, j2z, j2nx, j2ny, j2nz,
                j3x, j3y, j3z, j3nx, j3ny, j3nz,
                ShellUv);
            for (var iz = 0; iz < skirtSegs; iz++)
            {
                var v0 = iz / (float)skirtSegs;
                var v1 = (iz + 1) / (float)skirtSegs;
                SkirtPoint(x0, v0, clearing, neck, out var ax, out var ay, out var az, out var anx, out var any, out var anz);
                SkirtPoint(x1, v0, clearing, neck, out var bx, out var by, out var bz, out var bnx, out var bny, out var bnz);
                SkirtPoint(x1, v1, clearing, neck, out var cx, out var cy, out var cz, out var cnx, out var cny, out var cnz);
                SkirtPoint(x0, v1, clearing, neck, out var dx, out var dy, out var dz, out var dnx, out var dny, out var dnz);
                AddSmoothQuad(positions, normals, uvs, indices,
                    ax, ay, az, anx, any, anz,
                    bx, by, bz, bnx, bny, bnz,
                    cx, cy, cz, cnx, cny, cnz,
                    dx, dy, dz, dnx, dny, dnz,
                    ShellUv);
            }
        }

        // Walkable neck centers that sit past the dirt clip still need an arcade-Y cobble pad.
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            if (x0 < 4432 || x0 > 4671)
                continue;
            for (var row = 0; row < 64; row++)
            {
                var ground = Stage3HeightField.GroundAt(column, row);
                if (!Stage3HeightField.IsWalkable(ground))
                    continue;
                var cx = x0 + 4f;
                var cz = Stage3HeightField.CellZ0(row) + 4f;
                if (cz <= TurtleNeckDirtClip(cx) + 0.35f)
                    continue;
                if (cz > TurtleNeckLip(cx) + 1f)
                    continue;
                var y = Stage3HeightField.HeightAboveFloor(ground) + 0.04f;
                AddQuad(positions, normals, uvs, indices,
                    cx - 0.9f, y, cz - 0.9f, cx + 0.9f, y, cz - 0.9f,
                    cx + 0.9f, y, cz + 0.9f, cx - 0.9f, y, cz + 0.9f,
                    0, 1, 0, NeckUv);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static float RampX(float xStart, float xEnd, int i, int segs)
    {
        var t = i / (float)segs;
        // Ease both ends so the cobble shelf rounds onto the rim and the neck.
        if (t < 0.08f)
        {
            var u = t / 0.08f;
            t = 0.08f * (u * u * (3f - 2f * u));
        }
        else if (t > 0.82f)
        {
            var u = (t - 0.82f) / 0.18f;
            var curve = u * u * (3f - 2f * u);
            t = 0.82f + 0.18f * curve;
        }
        return Mix(xStart, xEnd, t);
    }

    private static void RampPoint(float x, float u, float clearing, float neck,
        out float px, out float py, out float pz, out float nx, out float ny, out float nz)
    {
        var taper = RampRightTaper(x);
        var clip = TurtleNeckDirtClip(x);
        var lip = Mix(TurtleNeckLip(x), clip + 4.5f, taper);
        var inner = clip - 6.5f;
        px = x;
        pz = Mix(inner, lip, u);
        var walk = TurtleNeckSurfaceY(x, pz, clearing, neck);
        var dirtY = Math.Min(ExactFrontWalkY(x, clearing, neck), WideFrontWalkY(x, clearing, neck));
        // Outer band rolls down so the shell reads as a rounded lip over Pit A.
        var edge = Math.Clamp((pz - (lip - 7.5f)) / 7.5f, 0f, 1f);
        var roll = edge * edge * (3f - 2f * edge);
        py = walk + 0.28f - 5.4f * roll;
        py = Mix(py, dirtY - 1.1f, taper);
        // Sit the overlap under the dirt so the smooth dirt clip is the visible shell-to-neck curve.
        if (pz <= clip + 0.35f)
            py = Math.Min(py, dirtY - 0.58f);
        SurfaceNormal(x, pz, clearing, neck, roll, out nx, out ny, out nz);
    }

    private static void JunctionPoint(float x, float v, float clearing, float neck,
        out float px, out float py, out float pz, out float nx, out float ny, out float nz)
    {
        var clip = TurtleNeckDirtClip(x);
        var dirtY = Math.Min(ExactFrontWalkY(x, clearing, neck), WideFrontWalkY(x, clearing, neck));
        var angle = v * MathF.PI;
        px = x;
        pz = clip - 1.6f + 3.4f * MathF.Sin(angle);
        py = dirtY + 0.18f + 1.35f * MathF.Sin(angle);
        nx = 0f;
        ny = MathF.Cos(angle * 0.5f);
        nz = MathF.Sin(angle) * 0.35f;
        var inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        nx *= inv; ny *= inv; nz *= inv;
        _ = neck;
    }

    private static float RampRightTaper(float x)
    {
        var t = Math.Clamp((x - 4592f) / 80f, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float ExactFrontWalkY(float x, float clearing, float neck)
    {
        var column = Math.Clamp(Stage3HeightField.Column(x), 0, 255);
        if (!TryFrontWalk(column, out _, out var ground))
            return x < 4552f ? clearing : neck;
        return Stage3HeightField.HeightAboveFloor(ground);
    }

    private static void LipPoint(float x, float v, float clearing, float neck,
        out float px, out float py, out float pz, out float nx, out float ny, out float nz)
    {
        var taper = RampRightTaper(x);
        var clip = TurtleNeckDirtClip(x);
        var lip = Mix(TurtleNeckLip(x), clip + 4.5f, taper);
        var angle = v * MathF.PI * 0.55f;
        var walk = TurtleNeckSurfaceY(x, lip, clearing, neck);
        px = x;
        pz = lip - 2.2f + 5.5f * MathF.Sin(angle);
        py = walk - 1.1f - 4.8f * (1f - MathF.Cos(angle));
        py = Mix(py, Math.Min(ExactFrontWalkY(x, clearing, neck), WideFrontWalkY(x, clearing, neck)) - 1.4f, taper);
        nx = 0f;
        ny = MathF.Cos(angle);
        nz = MathF.Sin(angle);
        var inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        nx *= inv; ny *= inv; nz *= inv;
    }

    private static void SkirtPoint(float x, float v, float clearing, float neck,
        out float px, out float py, out float pz, out float nx, out float ny, out float nz)
    {
        var taper = RampRightTaper(x);
        var clip = TurtleNeckDirtClip(x);
        var lip = Mix(TurtleNeckLip(x), clip + 4.5f, taper);
        var walk = TurtleNeckSurfaceY(x, lip, clearing, neck);
        var curve = v * v * (3f - 2f * v);
        var angle = curve * MathF.PI * 0.52f;
        px = x;
        pz = lip + Mix(16f, 6f, taper) * MathF.Sin(angle);
        py = walk - 5.1f - Mix(32f, 10f, taper) * (1f - MathF.Cos(angle));
        nx = -0.06f;
        ny = MathF.Cos(angle);
        nz = MathF.Sin(angle);
        var inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        nx *= inv; ny *= inv; nz *= inv;
    }

    /// <summary>Organic shell lip from the opening clearing down onto the turtle neck.</summary>
    internal static float TurtleNeckLip(float x)
    {
        // Continue the opening rim, then ease onto the neck. Stay in front of walkable centers.
        ReadOnlySpan<float> xs = [4348f, 4388f, 4432f, 4472f, 4504f, 4532f, 4556f, 4580f, 4604f, 4624f, 4672f];
        ReadOnlySpan<float> zs = [4371f, 4366f, 4332f, 4314f, 4300f, 4278f, 4250f, 4234f, 4230f, 4226f, 4224f];
        var lip = SampleSmoothCurve(x, xs, zs);
        var wobble = 0.35f * MathF.Sin((x - 4348f) * 0.028f) *
                     MathF.Sin(Math.Clamp((x - 4348f) / 276f, 0f, 1f) * MathF.PI);
        return lip + wobble;
    }

    /// <summary>Smooth inner edge of the cobble shelf; hides the HeightMap dirt stairs.</summary>
    internal static float TurtleNeckInner(float x)
    {
        ReadOnlySpan<float> xs = [4348f, 4388f, 4432f, 4472f, 4504f, 4532f, 4556f, 4580f, 4604f, 4624f, 4672f];
        ReadOnlySpan<float> zs = [4294f, 4286f, 4270f, 4256f, 4242f, 4222f, 4204f, 4196f, 4192f, 4188f, 4184f];
        return SampleSmoothCurve(x, xs, zs);
    }

    private static float SampleSmoothCurve(float x, ReadOnlySpan<float> xs, ReadOnlySpan<float> zs)
    {
        if (x <= xs[0])
            return zs[0];
        if (x >= xs[^1])
            return zs[^1];
        for (var i = 0; i < xs.Length - 1; i++)
        {
            if (x > xs[i + 1])
                continue;
            var t = (x - xs[i]) / (xs[i + 1] - xs[i]);
            var p0 = zs[Math.Max(i - 1, 0)];
            var p1 = zs[i];
            var p2 = zs[i + 1];
            var p3 = zs[Math.Min(i + 2, zs.Length - 1)];
            var t2 = t * t;
            var t3 = t2 * t;
            return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                           (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }
        return zs[^1];
    }

    /// <summary>Smooth dirt cutoff; cobble ramp owns the band from here out to the shell lip.</summary>
    internal static float TurtleNeckDirtClip(float x)
    {
        // Keep one organic dirt curve onto the neck; a forward jump recreates a square shelf.
        return TurtleNeckInner(x) - 1.2f;
    }

    private static float TurtleNeckSurfaceY(float x, float z, float clearing, float neck)
    {
        // The cobble shelf follows a wide front-walk blend so the shell rolls onto the neck
        // instead of cliffing at the clearing/neck HeightMap step. Walkable centers that sit
        // on the cobble keep an arcade-Y pad for the HeightMap coverage test.
        _ = z;
        return WideFrontWalkY(x, clearing, neck);
    }

    private static float WideFrontWalkY(float x, float clearing, float neck)
    {
        var sum = 0f;
        var weight = 0f;
        for (var i = -8; i <= 8; i++)
        {
            var column = Math.Clamp(Stage3HeightField.Column(x + i * 6f), 0, 255);
            if (!TryFrontWalk(column, out _, out var ground))
                continue;
            var w = 1f - Math.Abs(i) / 9f;
            sum += Stage3HeightField.HeightAboveFloor(ground) * w;
            weight += w;
        }
        if (weight < 1e-4f)
            return x < 4552f ? clearing : neck;
        return sum / weight;
    }

    private static void SurfaceNormal(float x, float z, float clearing, float neck, float roll,
        out float nx, out float ny, out float nz)
    {
        const float d = 1.35f;
        var dydx = (TurtleNeckSurfaceY(x + d, z, clearing, neck) - TurtleNeckSurfaceY(x - d, z, clearing, neck)) / (2f * d);
        var dydz = (TurtleNeckSurfaceY(x, z + d, clearing, neck) - TurtleNeckSurfaceY(x, z - d, clearing, neck)) / (2f * d);
        nx = -dydx;
        ny = 1f;
        nz = -dydz + 0.85f * roll;
        var inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        nx *= inv;
        ny *= inv;
        nz *= inv;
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
                0, 1, 0, CobbleUv);
            AddQuad(positions, normals, uvs, indices,
                x0, y - 22f, front0 + 8f, x1, y - 22f, front1 + 8f,
                x1, y + 10f, front1 + 8f, x0, y + 10f, front0 + 8f,
                0, 0, 1, CobbleUv);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildWater()
    {
        var positions = new List<float>(256);
        var normals = new List<float>(256);
        var uvs = new List<float>(256);
        var indices = new List<uint>(256);
        const float x0 = 4064f, x1 = 5780f, z0 = 4040f, z1 = 4760f;
        const int nx = 48, nz = 24;
        for (var iz = 0; iz < nz; iz++)
        {
            var za = z0 + (z1 - z0) * iz / nz;
            var zb = z0 + (z1 - z0) * (iz + 1) / nz;
            for (var ix = 0; ix < nx; ix++)
            {
                var xa = x0 + (x1 - x0) * ix / nx;
                var xb = x0 + (x1 - x0) * (ix + 1) / nx;
                var cx = (xa + xb) * 0.5f;
                var cz = (za + zb) * 0.5f;
                // Turtle body owns the foreground; sea stays low and only past the snout / jump gap.
                if (cx >= 4340f && cx <= 4796f && cz < 4510f)
                    continue;
                // Background water projects as a navy wall. Keep sky open behind the bridges and ridge.
                var backA = BackRidgeZ(xa);
                var backB = BackRidgeZ(xb);
                if (za < Math.Max(backA, backB) - 2f)
                    continue;
                AddQuad(positions, normals, uvs, indices,
                    xa, WaterHeight, za, xb, WaterHeight, za, xb, WaterHeight, zb, xa, WaterHeight, zb,
                    0, 1, 0, 64f);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static int BackRidgeZ(float x)
    {
        var column = Stage3HeightField.Column(x);
        return (uint)column < 256 ? Stage3HeightField.BackWalkableZ(column) : 4136;
    }

    private static Mesh BuildBridgeStilts()
    {
        var positions = new List<float>(1024);
        var normals = new List<float>(1024);
        var uvs = new List<float>(1024);
        var indices = new List<uint>(1024);
        var deck = Stage3HeightField.HeightAboveFloor(Stage3HeightField.BridgeY);
        float[] left = [4740, 4772, 4794];
        float[] right = [4848, 4884, 4924];
        void Span(float[] posts, float foot)
        {
            for (var i = 0; i < posts.Length; i++)
            {
                var x = posts[i];
                AddStilt(positions, normals, uvs, indices, x, 4174, deck, foot);
                AddStilt(positions, normals, uvs, indices, x, 4214, deck, foot);
                if (i + 1 >= posts.Length)
                    continue;
                var next = posts[i + 1];
                AddBrace(positions, normals, uvs, indices, x, 4174, deck - 8f, next, 4214, foot + 10f);
                AddBrace(positions, normals, uvs, indices, x, 4214, deck - 8f, next, 4174, foot + 10f);
                AddBrace(positions, normals, uvs, indices, x, 4174, deck - 22f, next, 4174, deck - 22f);
                AddBrace(positions, normals, uvs, indices, x, 4214, deck - 22f, next, 4214, deck - 22f);
            }
        }
        Span(left, TurtleBodyTop(4760f) - 2f);
        Span(right, WaterHeight + 2f);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildHideWall()
    {
        var positions = new List<float>(32768);
        var normals = new List<float>(32768);
        var uvs = new List<float>(32768);
        var indices = new List<uint>(32768);
        var clearing = Stage3HeightField.HeightAboveFloor(Stage3HeightField.ClearingY);
        var neck = Stage3HeightField.HeightAboveFloor(Stage3HeightField.NeckY);
        const int xSegs = 96;
        const int zSegs = 18;
        const float xStart = 4348f;
        const float xEnd = 4796f;
        for (var ix = 0; ix < xSegs; ix++)
        {
            var x0 = Mix(xStart, xEnd, ix / (float)xSegs);
            var x1 = Mix(xStart, xEnd, (ix + 1) / (float)xSegs);
            for (var iz = 0; iz < zSegs; iz++)
            {
                var v0 = iz / (float)zSegs;
                var v1 = (iz + 1) / (float)zSegs;
                TurtleBodyPoint(x0, v0, clearing, neck, out var ax, out var ay, out var az, out var anx, out var any, out var anz);
                TurtleBodyPoint(x1, v0, clearing, neck, out var bx, out var by, out var bz, out var bnx, out var bny, out var bnz);
                TurtleBodyPoint(x1, v1, clearing, neck, out var cx, out var cy, out var cz, out var cnx, out var cny, out var cnz);
                TurtleBodyPoint(x0, v1, clearing, neck, out var dx, out var dy, out var dz, out var dnx, out var dny, out var dnz);
                AddSmoothQuad(positions, normals, uvs, indices,
                    ax, ay, az, anx, any, anz,
                    bx, by, bz, bnx, bny, bnz,
                    cx, cy, cz, cnx, cny, cnz,
                    dx, dy, dz, dnx, dny, dnz,
                    HideUv);
            }
        }
        return Finish(positions, normals, uvs, indices);
    }

    /// <summary>Top of the pebbled turtle body under the neck, steps, and left bridge.</summary>
    internal static float TurtleBodyTop(float x)
    {
        var clearing = Stage3HeightField.HeightAboveFloor(Stage3HeightField.ClearingY);
        var neck = Stage3HeightField.HeightAboveFloor(Stage3HeightField.NeckY);
        TurtleBodyPoint(x, 0f, clearing, neck, out _, out var y, out _, out _, out _, out _);
        return y;
    }

    private static void TurtleBodyPoint(float x, float v, float clearing, float neck,
        out float px, out float py, out float pz, out float nx, out float ny, out float nz)
    {
        var lip = x <= 4672f ? TurtleNeckLip(x) : Mix(4224f, 4288f, Math.Clamp((x - 4672f) / 124f, 0f, 1f));
        var top = x < 4552f
            ? WideFrontWalkY(x, clearing, neck) - 2.4f
            : neck - 2.2f;
        if (x > 4672f)
            top = Mix(neck - 2.2f, neck - 8f, Math.Clamp((x - 4672f) / 124f, 0f, 1f));
        var snout = Math.Clamp((x - 4720f) / 76f, 0f, 1f);
        var bellyZ = Mix(4508f, 4440f, snout);
        var bellyY = WaterHeight - 6f - 4f * snout;
        var curve = v * v * (3f - 2f * v);
        var angle = curve * MathF.PI * 0.52f;
        px = x;
        pz = lip + (bellyZ - lip) * MathF.Sin(angle);
        py = top - (top - bellyY) * (1f - MathF.Cos(angle));
        nx = -0.04f;
        ny = MathF.Cos(angle);
        nz = MathF.Sin(angle);
        var inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        nx *= inv;
        ny *= inv;
        nz *= inv;
    }

    private static Mesh BuildWoodenSteps()
    {
        var positions = new List<float>(8192);
        var normals = new List<float>(8192);
        var uvs = new List<float>(8192);
        var indices = new List<uint>(8192);

        // One readable tread per height run, plus thin center covers. Bays stay open air.
        for (var column = 0; column < 256; column++)
        {
            var x0 = Stage3HeightField.CellX0(column);
            if (x0 < 4672 || x0 > 4727)
                continue;
            var x1 = x0 + Stage3HeightField.Cell;
            var row = 0;
            while (row < 64)
            {
                var ground = Stage3HeightField.GroundAt(column, row);
                if (!Stage3HeightField.IsWalkable(ground))
                {
                    row++;
                    continue;
                }
                var start = row;
                while (row + 1 < 64 && Stage3HeightField.GroundAt(column, row + 1) == ground)
                    row++;
                var y = Stage3HeightField.HeightAboveFloor(ground);
                for (var r = start; r <= row; r++)
                {
                    var z = Stage3HeightField.CellZ0(r);
                    // Thick weathered plank; the bay under it stays open onto the turtle body.
                    AddHollowTread(positions, normals, uvs, indices, x0 + 0.35f, x1 - 0.35f, y, z + 2.4f, z + 5.6f);
                }
                var front = Stage3HeightField.CellZ0(row);
                AddHollowTread(positions, normals, uvs, indices, x0 + 0.1f, x1 - 0.1f, y, front + 3.6f, front + 7.85f);
                var back = Stage3HeightField.CellZ0(start);
                AddHollowTread(positions, normals, uvs, indices, x0 + 0.1f, x1 - 0.1f, y, back + 0.15f, back + 3.4f);
                row++;
            }
        }

        float[] posts = [4678f, 4698f, 4718f];
        for (var i = 0; i < posts.Length; i++)
        {
            var x = posts[i];
            var y = StepDeckY(x);
            var foot = TurtleBodyTop(x) - 1.2f;
            AddStepPost(positions, normals, uvs, indices, x, 4172f, y, foot);
            AddStepPost(positions, normals, uvs, indices, x, 4218f, y, foot);
            if (i + 1 >= posts.Length)
                continue;
            var next = posts[i + 1];
            var yNext = StepDeckY(next);
            var footNext = TurtleBodyTop(next) - 1.2f;
            AddBrace(positions, normals, uvs, indices, x, 4218f, y - 4.5f, next, 4218f, yNext - 4.5f);
            AddBrace(positions, normals, uvs, indices, x, 4172f, y - 8f, next, 4218f, Math.Min(foot, footNext) + 8f);
            AddBrace(positions, normals, uvs, indices, x, 4218f, y - 8f, next, 4172f, Math.Min(foot, footNext) + 8f);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static float StepDeckY(float x)
    {
        var column = Math.Clamp(Stage3HeightField.Column(x), 0, 255);
        var best = float.NegativeInfinity;
        for (var row = 0; row < 64; row++)
        {
            var ground = Stage3HeightField.GroundAt(column, row);
            if (!Stage3HeightField.IsWalkable(ground))
                continue;
            best = Math.Max(best, Stage3HeightField.HeightAboveFloor(ground));
        }
        return float.IsNegativeInfinity(best) ? 0f : best;
    }

    private static void AddHollowTread(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x0, float x1, float y, float z0, float z1)
    {
        // Exact-Y board covers the HeightMap center; thickness stays thin so the bay below reads open.
        AddQuad(positions, normals, uvs, indices,
            x0, y, z0, x1, y, z0, x1, y, z1, x0, y, z1,
            0, 1, 0, 8f);
        AddQuad(positions, normals, uvs, indices,
            x0, y - 2.4f, z1, x1, y - 2.4f, z1, x1, y, z1, x0, y, z1,
            0, 0, 1, 8f);
        AddQuad(positions, normals, uvs, indices,
            x0, y - 2.4f, z0, x1, y - 2.4f, z0, x1, y, z0, x0, y, z0,
            0, 0, -1, 8f);
    }

    private static void AddPlankDeck(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x0, float x1, float y, float z0, float z1)
    {
        // Thin deck boards with open seams; nothing solid is extruded under the span.
        const int planks = 3;
        var dz = (z1 - z0) / planks;
        for (var i = 0; i < planks; i++)
        {
            var za = z0 + i * dz + 0.35f;
            var zb = z0 + (i + 1) * dz - 0.35f;
            AddQuad(positions, normals, uvs, indices,
                x0, y, za, x1, y, za, x1, y, zb, x0, y, zb,
                0, 1, 0, 10f);
            AddQuad(positions, normals, uvs, indices,
                x0, y - 1.05f, zb, x1, y - 1.05f, zb, x1, y, zb, x0, y, zb,
                0, 0, 1, 10f);
        }
        // Center strip keeps the HeightMap sample covered even between board seams.
        AddQuad(positions, normals, uvs, indices,
            x0 + 0.4f, y, z0 + 3.35f, x1 - 0.4f, y, z0 + 3.35f, x1 - 0.4f, y, z0 + 4.65f, x0 + 0.4f, y, z0 + 4.65f,
            0, 1, 0, 10f);
        AddBox(positions, normals, uvs, indices, x0, y - 1.35f, z1 - 0.85f, x1, y - 0.05f, z1 - 0.15f, 10f);
        AddBox(positions, normals, uvs, indices, x0, y - 1.35f, z0 + 0.15f, x1, y - 0.05f, z0 + 0.85f, 10f);
    }

    private static void AddStepPost(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x, float z, float deck, float foot)
    {
        AddLogColumn(positions, normals, uvs, indices, x, z, foot, deck - 0.15f, 4.6f);
    }

    private static void AddBrace(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x0, float z0, float y0, float x1, float z1, float y1)
    {
        const float t = 2.6f;
        AddQuad(positions, normals, uvs, indices,
            x0, y0, z0 - t, x1, y1, z1 - t, x1, y1 + 4.4f, z1 + t, x0, y0 + 4.4f, z0 + t,
            0.2f, 0.3f, 1, 8f);
        AddQuad(positions, normals, uvs, indices,
            x0, y0, z0 + t, x1, y1, z1 + t, x1, y1 + 4.4f, z1 - t, x0, y0 + 4.4f, z0 - t,
            0.2f, 0.3f, -1, 8f);
    }

    private static void AddStilt(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x, float z, float deck, float foot)
    {
        AddLogColumn(positions, normals, uvs, indices, x, z, foot, deck, 5.2f);
    }

    private static void AddLogColumn(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x, float z, float y0, float y1, float radius)
    {
        const int sides = 8;
        for (var i = 0; i < sides; i++)
        {
            var a0 = i * MathF.Tau / sides;
            var a1 = (i + 1) * MathF.Tau / sides;
            var x0 = x + MathF.Cos(a0) * radius;
            var z0 = z + MathF.Sin(a0) * radius;
            var x1 = x + MathF.Cos(a1) * radius;
            var z1 = z + MathF.Sin(a1) * radius;
            var nx = MathF.Cos((a0 + a1) * 0.5f);
            var nz = MathF.Sin((a0 + a1) * 0.5f);
            AddQuad(positions, normals, uvs, indices,
                x0, y0, z0, x1, y0, z1, x1, y1, z1, x0, y1, z0,
                nx, 0, nz, 10f);
        }
    }

    private static Mesh BuildCastleTowers()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        // Shader silhouettes carry the distant towers so they stay seated on the ridge.
        return Finish(positions, normals, uvs, indices);
    }

    private static void AddTower(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x, float z, float baseY, float topY, float half)
    {
        AddBox(positions, normals, uvs, indices, x - half, baseY, z - 10f, x + half, topY, z + 8f, 12f);
        // Battlements.
        for (var i = 0; i < 4; i++)
        {
            var bx = x - half + 1.5f + i * (half * 0.5f);
            AddBox(positions, normals, uvs, indices, bx, topY, z - 10f, bx + half * 0.28f, topY + 8f, z + 8f, 8f);
        }
        // Spire rises from the tower cap.
        AddQuad(positions, normals, uvs, indices,
            x - 3.2f, topY + 8f, z + 8f, x + 3.2f, topY + 8f, z + 8f, x, topY + 28f, z - 1f, x, topY + 28f, z - 1f,
            0, 0.3f, 1, 8f);
        AddQuad(positions, normals, uvs, indices,
            x + 3.2f, topY + 8f, z - 10f, x - 3.2f, topY + 8f, z - 10f, x, topY + 28f, z - 1f, x, topY + 28f, z - 1f,
            0, 0.3f, -1, 8f);
    }

    private static Mesh BuildTownDressing()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        AddBox(positions, normals, uvs, indices, 5064, 0, 4132, 5128, 72, 4166, 18f);
        AddBox(positions, normals, uvs, indices, 5072, 28, 4164, 5092, 46, 4168, 10f);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildTavernBody()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        // Stone plinth and weathered vertical plank facade.
        AddBox(positions, normals, uvs, indices, 5368, 0, 4088, 5476, 16, 4168, 12f);
        for (var i = 0; i < 12; i++)
        {
            var x0 = 5374f + i * 8.2f;
            AddBox(positions, normals, uvs, indices, x0, 16, 4156, x0 + 7.2f, 78, 4170, 8f);
        }
        AddBox(positions, normals, uvs, indices, 5368, 74, 4086, 5476, 82, 4172, 10f);
        // Side walls so the tavern reads as a building, not a flat card.
        AddBox(positions, normals, uvs, indices, 5368, 16, 4088, 5376, 78, 4170, 10f);
        AddBox(positions, normals, uvs, indices, 5468, 16, 4088, 5476, 78, 4170, 10f);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildTownWood()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        // Small awning tucked on the far-left alley edge so the boss square stays open.
        const int planks = 5;
        for (var i = 0; i < planks; i++)
        {
            var x0 = 5248f + i * 12.2f;
            var x1 = x0 + 10.6f;
            AddQuad(positions, normals, uvs, indices,
                x0, 54f, 4148, x1, 54f, 4148, x1, 42f, 4188, x0, 42f, 4188,
                0, 0.88f, 0.36f, 10f);
            AddQuad(positions, normals, uvs, indices,
                x0, 51.4f, 4148, x1, 51.4f, 4148, x1, 39.4f, 4188, x0, 39.4f, 4188,
                0, -0.88f, -0.36f, 10f);
            AddQuad(positions, normals, uvs, indices,
                x1, 39.4f, 4188, x1, 51.4f, 4148, x1, 54f, 4148, x1, 42f, 4188,
                1, 0, 0, 8f);
        }
        AddBox(positions, normals, uvs, indices, 5246, 38, 4182, 5310, 43, 4190, 8f);
        AddBox(positions, normals, uvs, indices, 5250, 0, 4180, 5258, 40, 4188, 8f);
        AddBox(positions, normals, uvs, indices, 5300, 0, 4180, 5308, 40, 4188, 8f);
        // Timber corner posts and window frames on the tavern facade.
        AddBox(positions, normals, uvs, indices, 5370, 16, 4166, 5380, 80, 4174, 8f);
        AddBox(positions, normals, uvs, indices, 5464, 16, 4166, 5474, 80, 4174, 8f);
        AddBox(positions, normals, uvs, indices, 5388, 42, 4168, 5408, 62, 4176, 8f);
        AddBox(positions, normals, uvs, indices, 5438, 42, 4168, 5458, 62, 4176, 8f);
        AddBox(positions, normals, uvs, indices, 5392, 46, 4170, 5404, 58, 4178, 6f);
        AddBox(positions, normals, uvs, indices, 5442, 46, 4170, 5454, 58, 4178, 6f);
        // Wooden rail and posts follow the diagonal alley so the stair edge stays hidden.
        const int rails = 14;
        for (var i = 0; i < rails; i++)
        {
            var t0 = i / (float)rails;
            var t1 = (i + 1) / (float)rails;
            var x0 = 5236f + 120f * t0;
            var x1 = 5236f + 120f * t1;
            var z0 = AlleyBack(x0) + 22f;
            var z1 = AlleyBack(x1) + 22f;
            AddQuad(positions, normals, uvs, indices,
                x0, 22f, z0, x1, 22f, z1, x1, 26f, z1, x0, 26f, z0,
                0, 0.2f, 1, 8f);
            AddBox(positions, normals, uvs, indices, x0 - 1.6f, 0, z0 - 1.6f, x0 + 1.6f, 28f, z0 + 1.6f, 8f);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildTavernRoof()
    {
        var positions = new List<float>(512);
        var normals = new List<float>(512);
        var uvs = new List<float>(512);
        var indices = new List<uint>(512);
        AddQuad(positions, normals, uvs, indices,
            5372, 78, 4176, 5472, 78, 4176, 5472, 98, 4132, 5372, 98, 4132,
            0, 0.78f, 0.62f, 10f);
        AddQuad(positions, normals, uvs, indices,
            5472, 78, 4088, 5372, 78, 4088, 5372, 98, 4132, 5472, 98, 4132,
            0, 0.78f, -0.62f, 10f);
        AddQuad(positions, normals, uvs, indices,
            5374, 80, 4092, 5374, 80, 4172, 5374, 94, 4132, 5374, 94, 4132,
            -1, 0.3f, 0, 12f);
        AddQuad(positions, normals, uvs, indices,
            5470, 80, 4172, 5470, 80, 4092, 5470, 94, 4132, 5470, 94, 4132,
            1, 0.3f, 0, 12f);
        AddBox(positions, normals, uvs, indices, 5374, 92, 4126, 5470, 98, 4138, 8f);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildTavernDoor()
    {
        var positions = new List<float>(128);
        var normals = new List<float>(128);
        var uvs = new List<float>(128);
        var indices = new List<uint>(128);
        AddQuad(positions, normals, uvs, indices,
            5408, 16, 4172, 5438, 16, 4172, 5438, 64, 4172, 5408, 64, 4172,
            0, 0, 1, 10f);
        // Plank seams on the red door.
        AddBox(positions, normals, uvs, indices, 5421, 16, 4172, 5424, 64, 4175, 6f);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildTavernTrim()
    {
        var positions = new List<float>(256);
        var normals = new List<float>(256);
        var uvs = new List<float>(256);
        var indices = new List<uint>(256);
        AddBox(positions, normals, uvs, indices, 5402, 14, 4168, 5444, 68, 4174, 10f);
        AddBox(positions, normals, uvs, indices, 5368, 0, 4164, 5476, 16, 4174, 12f);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildBarrels()
    {
        var positions = new List<float>(4096);
        var normals = new List<float>(4096);
        var uvs = new List<float>(4096);
        var indices = new List<uint>(4096);
        float[] barrels = [5328, 5352, 5376, 5400];
        foreach (var x in barrels)
            AddBarrel(positions, normals, uvs, indices, x, 0, 4236, 9.4f, 22f, 18);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildAlleyCurb()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        const int segs = 20;
        for (var i = 0; i < segs; i++)
        {
            var t0 = i / (float)segs;
            var t1 = (i + 1) / (float)segs;
            var x0 = 5200f + 200f * t0;
            var x1 = 5200f + 200f * t1;
            var z0 = AlleyBack(x0);
            var z1 = AlleyBack(x1);
            // Keep a continuous cobble floor under the alley so skipped stair cells stay covered.
            // The smooth diagonal silhouette comes from AlleyWall, which occludes the back edge.
            AddQuad(positions, normals, uvs, indices,
                x0, 0f, 4028f, x1, 0f, 4028f, x1, 0f, 4224f, x0, 0f, 4224f,
                0, 1, 0, CobbleUv);
            // Straight diagonal cobble curb covers the stepped alley lip.
            var lip0 = 4188f - (x0 - 5224f) * 1.35f;
            var lip1 = 4188f - (x1 - 5224f) * 1.35f;
            // Wide smooth cobble band hides the voxel stair lip along the alley.
            AddQuad(positions, normals, uvs, indices,
                x0, 1.1f, z0 - 8f, x1, 1.1f, z1 - 8f, x1, 1.1f, Math.Max(z0, z1) + 36f, x0, 1.1f, Math.Max(z0, z1) + 36f,
                0, 1, 0, CobbleUv);
            AddQuad(positions, normals, uvs, indices,
                x0, 0.2f, lip0 + 30f, x1, 0.2f, lip1 + 30f, x1, 14f, lip1 + 30f, x0, 14f, lip0 + 30f,
                0, 0.2f, 1, CobbleUv);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildAlleyWall()
    {
        var positions = new List<float>(2048);
        var normals = new List<float>(2048);
        var uvs = new List<float>(2048);
        var indices = new List<uint>(2048);
        const int segs = 20;
        for (var i = 0; i < segs; i++)
        {
            var t0 = i / (float)segs;
            var t1 = (i + 1) / (float)segs;
            var x0 = 5200f + 200f * t0;
            var x1 = 5200f + 200f * t1;
            var back0 = AlleyBack(x0);
            var back1 = AlleyBack(x1);
            // Wall sits on the camera side of the stepped back edge so voxel stairs stay hidden.
            AddQuad(positions, normals, uvs, indices,
                x0, 0f, back0 + 18f, x1, 0f, back1 + 18f, x1, 92f, back1 + 10f, x0, 92f, back0 + 10f,
                0.12f, 0.18f, 1, DirtUv);
            AddQuad(positions, normals, uvs, indices,
                x0, 86f, back0 - 10f, x1, 86f, back1 - 10f, x1, 86f, back1 - 36f, x0, 86f, back0 - 36f,
                0, 1, 0, DirtUv);
            AddQuad(positions, normals, uvs, indices,
                x0, 0f, back0 - 36f, x1, 0f, back1 - 36f, x1, 86f, back1 - 36f, x0, 86f, back0 - 36f,
                0, 0.1f, -1, DirtUv);
            AddQuad(positions, normals, uvs, indices,
                x0, 0.3f, back0 + 10f, x1, 0.3f, back1 + 10f, x1, 0.3f, back1 - 8f, x0, 0.3f, back0 - 8f,
                0, 1, 0, DirtUv);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildRightEdge()
    {
        var positions = new List<float>(256);
        var normals = new List<float>(256);
        var uvs = new List<float>(256);
        var indices = new List<uint>(256);
        AddQuad(positions, normals, uvs, indices,
            5520, 0.18f, 4032, 6120, 0.18f, 4032, 6120, 0.18f, 4320, 5520, 0.18f, 4320,
            0, 1, 0, CobbleUv);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildRightWall()
    {
        var positions = new List<float>(256);
        var normals = new List<float>(256);
        var uvs = new List<float>(256);
        var indices = new List<uint>(256);
        // Plaster wall and timber posts continue past the right edge of the boss square.
        AddBox(positions, normals, uvs, indices, 5640, 0, 4028, 6120, 92, 4072, 14f);
        AddBox(positions, normals, uvs, indices, 5640, 88, 4024, 6120, 100, 4076, 10f);
        for (var i = 0; i < 8; i++)
        {
            var x0 = 5624f + i * 36f;
            AddBox(positions, normals, uvs, indices, x0, 8, 4084, x0 + 6f, 92, 4092, 8f);
        }
        AddBox(positions, normals, uvs, indices, 5608, 92, 4032, 5920, 102, 4094, 10f);
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildEye()
    {
        var positions = new List<float>(1024);
        var normals = new List<float>(1024);
        var uvs = new List<float>(1024);
        var indices = new List<uint>(1024);
        const int slices = 18;
        const int stacks = 10;
        const float radius = 0.20f;
        const float cx = 1.66f, cy = 3.67f, cz = 0.84f;
        for (var iy = 0; iy <= stacks; iy++)
        {
            var v = iy / (float)stacks;
            var phi = v * MathF.PI;
            var sy = MathF.Cos(phi);
            var sr = MathF.Sin(phi);
            for (var ix = 0; ix <= slices; ix++)
            {
                var u = ix / (float)slices;
                var theta = u * MathF.Tau;
                var nx = MathF.Cos(theta) * sr;
                var nz = MathF.Sin(theta) * sr;
                positions.Add(cx + nx * radius);
                positions.Add(cy + sy * radius);
                positions.Add(cz + nz * radius * 0.78f);
                normals.Add(nx); normals.Add(sy); normals.Add(nz);
                uvs.Add(u); uvs.Add(v);
            }
        }
        for (var iy = 0; iy < stacks; iy++)
        for (var ix = 0; ix < slices; ix++)
        {
            var a = (uint)(iy * (slices + 1) + ix);
            var b = a + (uint)(slices + 1);
            indices.Add(a); indices.Add(b); indices.Add(a + 1);
            indices.Add(a + 1); indices.Add(b); indices.Add(b + 1);
        }
        return Finish(positions, normals, uvs, indices);
    }

    private static Mesh BuildEyelid()
    {
        var positions = new List<float>(512);
        var normals = new List<float>(512);
        var uvs = new List<float>(512);
        var indices = new List<uint>(512);
        const int segs = 16;
        const float cx = 1.66f, cy = 3.69f, cz = 0.88f;
        const float radius = 0.24f;
        for (var i = 0; i < segs; i++)
        {
            var t0 = i / (float)segs;
            var t1 = (i + 1) / (float)segs;
            var a0 = MathF.PI * (0.06f + 0.88f * t0);
            var a1 = MathF.PI * (0.06f + 0.88f * t1);
            var x0 = cx + MathF.Cos(a0) * radius * 0.92f;
            var x1 = cx + MathF.Cos(a1) * radius * 0.92f;
            var y0 = cy + 0.10f + MathF.Sin(a0) * radius * 0.72f;
            var y1 = cy + 0.10f + MathF.Sin(a1) * radius * 0.72f;
            var xo0 = cx + MathF.Cos(a0) * (radius + 0.08f);
            var xo1 = cx + MathF.Cos(a1) * (radius + 0.08f);
            var yo0 = cy + 0.08f + MathF.Sin(a0) * (radius + 0.06f);
            var yo1 = cy + 0.08f + MathF.Sin(a1) * (radius + 0.06f);
            AddQuad(positions, normals, uvs, indices,
                x0, y0, cz + 0.03f, x1, y1, cz + 0.03f, xo1, yo1, cz - 0.01f, xo0, yo0, cz - 0.01f,
                0, 0.25f, 1, 8f);
        }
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
        float x, float y, float z, float radius, float height, int segs)
    {
        const int rings = 6;
        for (var ring = 0; ring < rings; ring++)
        {
            var t0 = ring / (float)rings;
            var t1 = (ring + 1) / (float)rings;
            var y0 = y + height * t0;
            var y1 = y + height * t1;
            var r0 = radius * (0.86f + 0.14f * MathF.Sin(t0 * MathF.PI));
            var r1 = radius * (0.86f + 0.14f * MathF.Sin(t1 * MathF.PI));
            for (var i = 0; i < segs; i++)
            {
                var a0 = i / (float)segs * MathF.Tau;
                var a1 = (i + 1) / (float)segs * MathF.Tau;
                var nx = MathF.Cos((a0 + a1) * 0.5f);
                var nz = MathF.Sin((a0 + a1) * 0.5f);
                AddQuad(positions, normals, uvs, indices,
                    x + MathF.Cos(a0) * r0, y0, z + MathF.Sin(a0) * r0,
                    x + MathF.Cos(a1) * r0, y0, z + MathF.Sin(a1) * r0,
                    x + MathF.Cos(a1) * r1, y1, z + MathF.Sin(a1) * r1,
                    x + MathF.Cos(a0) * r1, y1, z + MathF.Sin(a0) * r1,
                    nx, 0, nz, 10f);
            }
        }
        var topR = radius * 0.86f;
        for (var i = 0; i < segs; i++)
        {
            var a0 = i / (float)segs * MathF.Tau;
            var a1 = (i + 1) / (float)segs * MathF.Tau;
            AddQuad(positions, normals, uvs, indices,
                x, y + height, z,
                x + MathF.Cos(a0) * topR, y + height, z + MathF.Sin(a0) * topR,
                x + MathF.Cos(a1) * topR, y + height, z + MathF.Sin(a1) * topR,
                x, y + height, z,
                0, 1, 0, 8f);
        }
        foreach (var hy in new[] { y + 3.2f, y + height * 0.5f - 0.8f, y + height - 4.0f })
        {
            var t = (hy - y) / height;
            var r = radius * (0.86f + 0.14f * MathF.Sin(t * MathF.PI)) + 0.55f;
            for (var i = 0; i < segs; i++)
            {
                var a0 = i / (float)segs * MathF.Tau;
                var a1 = (i + 1) / (float)segs * MathF.Tau;
                AddQuad(positions, normals, uvs, indices,
                    x + MathF.Cos(a0) * r, hy, z + MathF.Sin(a0) * r,
                    x + MathF.Cos(a1) * r, hy, z + MathF.Sin(a1) * r,
                    x + MathF.Cos(a1) * r, hy + 1.7f, z + MathF.Sin(a1) * r,
                    x + MathF.Cos(a0) * r, hy + 1.7f, z + MathF.Sin(a0) * r,
                    MathF.Cos(a0), 0, MathF.Sin(a0), 8f);
            }
        }
    }

    private static void AddCylinder(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x, float y, float z, float radius, float height, int segs)
    {
        for (var i = 0; i < segs; i++)
        {
            var a0 = i / (float)segs * MathF.Tau;
            var a1 = (i + 1) / (float)segs * MathF.Tau;
            var x0 = x + MathF.Cos(a0) * radius;
            var z0 = z + MathF.Sin(a0) * radius;
            var x1 = x + MathF.Cos(a1) * radius;
            var z1 = z + MathF.Sin(a1) * radius;
            var nx = MathF.Cos((a0 + a1) * 0.5f);
            var nz = MathF.Sin((a0 + a1) * 0.5f);
            AddQuad(positions, normals, uvs, indices,
                x0, y, z0, x1, y, z1, x1, y + height, z1, x0, y + height, z0,
                nx, 0, nz, 10f);
            AddQuad(positions, normals, uvs, indices,
                x, y + height, z, x0, y + height, z0, x1, y + height, z1, x, y + height, z,
                0, 1, 0, 8f);
        }
        // Dark iron hoops.
        foreach (var hy in new[] { y + 2.6f, y + height * 0.5f - 0.6f, y + height - 3.2f })
        {
            for (var i = 0; i < segs; i++)
            {
                var a0 = i / (float)segs * MathF.Tau;
                var a1 = (i + 1) / (float)segs * MathF.Tau;
                var r = radius + 0.42f;
                AddQuad(positions, normals, uvs, indices,
                    x + MathF.Cos(a0) * r, hy, z + MathF.Sin(a0) * r,
                    x + MathF.Cos(a1) * r, hy, z + MathF.Sin(a1) * r,
                    x + MathF.Cos(a1) * r, hy + 1.5f, z + MathF.Sin(a1) * r,
                    x + MathF.Cos(a0) * r, hy + 1.5f, z + MathF.Sin(a0) * r,
                    MathF.Cos(a0), 0, MathF.Sin(a0), 8f);
            }
        }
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

    private static float OpeningRimInner(float x)
    {
        if (x <= 4416f)
            return 4296f;
        var t = Math.Clamp((x - 4416f) / 150f, 0f, 1f);
        var curve = t * t * (3f - 2f * t);
        return 4296f - 78f * curve;
    }

    private static float OpeningRimFront(float x)
    {
        // Keep a broad stone shelf that meets the turtle-neck ramp without a square corner.
        if (x <= 4348f)
            return 4368f + 3f * MathF.Sin(x * 0.02f);
        return TurtleNeckLip(x);
    }

    private static float AlleyBack(float x)
    {
        var column = Math.Clamp(Stage3HeightField.Column(x), 0, 255);
        var sum = 0f;
        var weight = 0f;
        for (var dc = -5; dc <= 5; dc++)
        {
            var c = Math.Clamp(column + dc, 0, 255);
            var w = 1f - Math.Abs(dc) / 6f;
            sum += Stage3HeightField.BackWalkableZ(c) * w;
            weight += w;
        }
        // Stay slightly behind the walkable back so every alley cell center is covered.
        return sum / weight - 6f;
    }

    private static float Mix(float a, float b, float t) => a + (b - a) * t;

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
        if (HeightNear(DirtTop, x, z, expected, 0.2f) || HeightNear(NeckTop, x, z, expected, 0.2f) ||
            HeightNear(BridgeTop, x, z, expected, 0.2f) || HeightNear(TownTop, x, z, expected, 0.2f) ||
            HeightNear(AlleyCurb, x, z, expected, 0.2f) || HeightNear(OpeningDirt, x, z, expected, 0.2f) ||
            HeightNear(WoodenSteps, x, z, expected, 0.2f))
            return true;
        return HeightNear(ShellRamp, x, z, expected, 0.85f);
    }

    private static bool HeightNear(in Mesh mesh, double x, double z, float expected, float tol)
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
            if (Math.Abs(mesh.Positions[i0 + 1] - expected) < tol)
                return true;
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

    private static void AddSmoothQuad(List<float> positions, List<float> normals, List<float> uvs, List<uint> indices,
        float x0, float y0, float z0, float nx0, float ny0, float nz0,
        float x1, float y1, float z1, float nx1, float ny1, float nz1,
        float x2, float y2, float z2, float nx2, float ny2, float nz2,
        float x3, float y3, float z3, float nx3, float ny3, float nz3,
        float uvScale)
    {
        var baseIndex = (uint)(positions.Count / 3);
        var scale = Math.Max(8f, uvScale);
        void Vert(float x, float y, float z, float nx, float ny, float nz)
        {
            positions.Add(x); positions.Add(y); positions.Add(z);
            normals.Add(nx); normals.Add(ny); normals.Add(nz);
            uvs.Add((x - 4096f) / scale);
            uvs.Add((z - 3968f) / scale);
        }
        Vert(x0, y0, z0, nx0, ny0, nz0);
        Vert(x1, y1, z1, nx1, ny1, nz1);
        Vert(x2, y2, z2, nx2, ny2, nz2);
        Vert(x3, y3, z3, nx3, ny3, nz3);
        indices.Add(baseIndex);
        indices.Add(baseIndex + 1);
        indices.Add(baseIndex + 2);
        indices.Add(baseIndex);
        indices.Add(baseIndex + 2);
        indices.Add(baseIndex + 3);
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
