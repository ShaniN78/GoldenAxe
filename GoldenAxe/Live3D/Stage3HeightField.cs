using System;

namespace GoldenAxe;

/// <summary>Stage 3 arcade HeightMap queries. Visual terrain follows these cells exactly.</summary>
internal static class Stage3HeightField
{
    public const int Cell = 8;
    public const int ClearingY = 4944;
    public const int NeckY = 4960;
    public const int BridgeY = 4896;
    public const int PitY = 5376;
    public const int BlockedY = 3840;
    public const int EmptyY = 3584;
    public const int PitThreshold = 5248;
    public const int FloorY = ClearingY;
    public const int JumpGapMinX = 4800;
    public const int JumpGapMaxX = 4831;

    private static readonly byte[] Map = LoadMap();

    public static int Ground(double x, double z)
    {
        var column = Column(x);
        var row = Row(z);
        if (column < 0 || column >= 256 || row < 0 || row >= 64)
            return EmptyY;
        return GroundAt(column, row);
    }

    public static int GroundAt(int column, int row) => Map[column * 64 + row] * 8 + 3584;

    public static int Column(double x) => (int)Math.Floor((x - 4096) / Cell);

    public static int Row(double z) => (int)Math.Floor((z - 3968) / Cell);

    public static int CellX0(int column) => 4096 + column * Cell;

    public static int CellZ0(int row) => 3968 + row * Cell;

    public static bool IsWalkable(int ground) => ground > BlockedY && ground < PitThreshold;

    public static bool IsWalkable(double x, double z) => IsWalkable(Ground(x, z));

    public static bool IsPit(int ground) => ground >= PitThreshold;

    public static bool IsPit(double x, double z) => IsPit(Ground(x, z));

    public static bool IsBlockedLedge(int ground) => ground == BlockedY;

    public static bool IsBlockedLedge(double x, double z) => IsBlockedLedge(Ground(x, z));

    public static bool IsClearing(int ground) => ground == ClearingY;

    public static bool IsNeck(int ground) => ground == NeckY;

    public static bool IsBridge(int ground) => ground == BridgeY;

    public static bool IsEmpty(int ground) => ground <= EmptyY;

    public static bool IsJumpGap(double x, double z) =>
        x >= JumpGapMinX && x <= JumpGapMaxX && IsPit(x, z);

    public static float HeightAboveFloor(int ground) => FloorY - ground;

    public static bool WalkableBounds(out int minX, out int maxX, out int minZ, out int maxZ) =>
        Bounds(IsWalkable, out minX, out maxX, out minZ, out maxZ);

    public static bool PitBounds(out int minX, out int maxX, out int minZ, out int maxZ) =>
        Bounds(IsPit, out minX, out maxX, out minZ, out maxZ);

    public static bool BlockedBounds(out int minX, out int maxX, out int minZ, out int maxZ) =>
        Bounds(IsBlockedLedge, out minX, out maxX, out minZ, out maxZ);

    public static int BackWalkableZ(int column)
    {
        for (var row = 0; row < 64; row++)
        {
            if (IsWalkable(GroundAt(column, row)))
                return CellZ0(row);
        }
        return 4136;
    }

    public static int FrontWalkableZ(int column)
    {
        for (var row = 63; row >= 0; row--)
        {
            if (IsWalkable(GroundAt(column, row)))
                return CellZ0(row) + Cell - 1;
        }
        return 4319;
    }

    public static int NeighborWalkableGround(int column, int row)
    {
        ReadOnlySpan<int> dc = [0, 0, -1, 1, -1, 1, -1, 1];
        ReadOnlySpan<int> dr = [-1, 1, 0, 0, -1, -1, 1, 1];
        for (var i = 0; i < dc.Length; i++)
        {
            var c = column + dc[i];
            var r = row + dr[i];
            if ((uint)c >= 256 || (uint)r >= 64)
                continue;
            var ground = GroundAt(c, r);
            if (IsWalkable(ground))
                return ground;
        }
        return ClearingY;
    }

    private static bool Bounds(Func<int, bool> pred, out int minX, out int maxX, out int minZ, out int maxZ)
    {
        minX = int.MaxValue;
        maxX = int.MinValue;
        minZ = int.MaxValue;
        maxZ = int.MinValue;
        var any = false;
        for (var column = 0; column < 256; column++)
        {
            var x0 = CellX0(column);
            for (var row = 0; row < 64; row++)
            {
                if (!pred(GroundAt(column, row)))
                    continue;
                any = true;
                var z0 = CellZ0(row);
                minX = Math.Min(minX, x0);
                maxX = Math.Max(maxX, x0 + Cell - 1);
                minZ = Math.Min(minZ, z0);
                maxZ = Math.Max(maxZ, z0 + Cell - 1);
            }
        }
        return any;
    }

    private static byte[] LoadMap()
    {
        try
        {
            return new ArcadeData(ArcadeData.AssetDirectory, 2).HeightMap;
        }
        catch
        {
            return new byte[256 * 64];
        }
    }
}
