using System;

namespace GoldenAxe;

/// <summary>Stage 1 arcade HeightMap queries used to place the real cliff and keep flat lanes flat.</summary>
internal static class Stage1HeightField
{
    public const int FloorY = 4864;
    public const int LedgeY = 4816;
    public const int CliffHeight = FloorY - LedgeY;
    public const int Cell = 8;

    private static readonly byte[] Map = LoadMap();

    public static int Ground(double x, double z)
    {
        var column = (int)Math.Floor((x - 4096) / Cell);
        var row = (int)Math.Floor((z - 3968) / Cell);
        if (column < 0 || column >= 256 || row < 0 || row >= 64)
            return 3584;
        return Map[column * 64 + row] * 8 + 3584;
    }

    public static bool IsCliff(double x, double z) => Ground(x, z) == LedgeY;

    public static bool IsWalkFloor(double x, double z) => Ground(x, z) == FloorY;

    public static void CliffBounds(out int minX, out int maxX, out int minZ, out int maxZ)
    {
        minX = int.MaxValue;
        maxX = int.MinValue;
        minZ = int.MaxValue;
        maxZ = int.MinValue;
        for (var column = 0; column < 256; column++)
        {
            var x0 = 4096 + column * Cell;
            for (var row = 0; row < 64; row++)
            {
                if (Map[column * 64 + row] * 8 + 3584 != LedgeY)
                    continue;
                var z0 = 3968 + row * Cell;
                minX = Math.Min(minX, x0);
                maxX = Math.Max(maxX, x0 + Cell - 1);
                minZ = Math.Min(minZ, z0);
                maxZ = Math.Max(maxZ, z0 + Cell - 1);
            }
        }
    }

    public static bool BossArenaIsFlat()
    {
        for (var x = 5208; x <= 5623; x += Cell)
        for (var z = 4168; z <= 4296; z += Cell)
        {
            var ground = Ground(x, z);
            if (ground == LedgeY)
                return false;
            if (ground == FloorY)
                continue;
        }
        return true;
    }

    private static byte[] LoadMap()
    {
        try
        {
            return new ArcadeData(ArcadeData.AssetDirectory, 0).HeightMap;
        }
        catch
        {
            return new byte[256 * 64];
        }
    }
}
