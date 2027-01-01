using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>
/// 4×4 rotating rune conduit. Openings use bits N=1, E=2, S=4, W=8.
/// Confirm rotates the selected tile 90° clockwise. Power floods from the Source with BFS.
/// </summary>
internal sealed class ConduitPuzzle
{
    public const int Size = 4;
    public const int Cells = Size * Size;
    public const int North = 1, East = 2, South = 4, West = 8;

    public byte[] Tiles { get; } = new byte[Cells];
    public byte[] SolvedTiles { get; } = new byte[Cells];
    public bool[] Powered { get; } = new bool[Cells];
    public int Cursor { get; set; }
    public int SourceRow { get; private set; }
    public int SealRow { get; private set; }
    public bool SealPowered { get; private set; }

    public bool Solved => SealPowered;

    public ConduitPuzzle(int seed = 0x1D0BE3) => Reset(seed);

    public void Reset(int seed = 0x1D0BE3) => Generate(seed);

    public void MoveCursor(int dx, int dy)
    {
        var x = Math.Clamp(Cursor % Size + dx, 0, Size - 1);
        var y = Math.Clamp(Cursor / Size + dy, 0, Size - 1);
        Cursor = y * Size + x;
    }

    public void RotateCursor()
    {
        if (Solved)
            return;
        Tiles[Cursor] = RotateClockwise(Tiles[Cursor]);
        Propagate();
    }

    public void Propagate()
    {
        Array.Clear(Powered);
        SealPowered = false;
        var start = SourceRow * Size;
        if ((Tiles[start] & West) == 0)
            return;
        var queue = new Queue<int>();
        Powered[start] = true;
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var i = queue.Dequeue();
            var x = i % Size;
            var y = i / Size;
            TryFlow(i, x, y - 1, North, South, queue);
            TryFlow(i, x + 1, y, East, West, queue);
            TryFlow(i, x, y + 1, South, North, queue);
            TryFlow(i, x - 1, y, West, East, queue);
        }
        var seal = SealRow * Size + (Size - 1);
        SealPowered = Powered[seal] && (Tiles[seal] & East) != 0;
    }

    public static byte RotateClockwise(byte mask)
    {
        var next = 0;
        if ((mask & North) != 0) next |= East;
        if ((mask & East) != 0) next |= South;
        if ((mask & South) != 0) next |= West;
        if ((mask & West) != 0) next |= North;
        return (byte)next;
    }

    public static int OpeningCount(byte mask)
    {
        var n = 0;
        for (var b = mask; b != 0; b >>= 1)
            n += b & 1;
        return n;
    }

    private void TryFlow(int from, int x, int y, int outBit, int inBit, Queue<int> queue)
    {
        if ((uint)x >= Size || (uint)y >= Size)
            return;
        if ((Tiles[from] & outBit) == 0)
            return;
        var to = y * Size + x;
        if ((Tiles[to] & inBit) == 0 || Powered[to])
            return;
        Powered[to] = true;
        queue.Enqueue(to);
    }

    private void Generate(int seed)
    {
        var rng = new Random(seed);
        SourceRow = rng.Next(Size);
        SealRow = rng.Next(Size);
        Array.Clear(SolvedTiles);

        var path = BuildPath(rng, SourceRow, SealRow);
        for (var i = 0; i < path.Count; i++)
        {
            var (x, y) = path[i];
            byte mask = 0;
            if (i == 0)
                mask |= West;
            else
                mask |= DirTo(path[i], path[i - 1]);
            if (i == path.Count - 1)
                mask |= East;
            else
                mask |= DirTo(path[i], path[i + 1]);
            SolvedTiles[y * Size + x] = mask;
        }

        for (var i = 0; i < Cells; i++)
        {
            if (SolvedTiles[i] != 0)
                continue;
            SolvedTiles[i] = RandomFiller(rng);
        }

        var scrambled = false;
        for (var i = 0; i < Cells; i++)
        {
            var turns = rng.Next(4);
            var tile = SolvedTiles[i];
            for (var t = 0; t < turns; t++)
                tile = RotateClockwise(tile);
            Tiles[i] = tile;
            if (tile != SolvedTiles[i])
                scrambled = true;
        }
        if (!scrambled)
            Tiles[0] = RotateClockwise(Tiles[0]);

        Cursor = SourceRow * Size;
        Propagate();
        if (Solved)
        {
            Tiles[Cursor] = RotateClockwise(Tiles[Cursor]);
            Propagate();
        }
    }

    private static List<(int X, int Y)> BuildPath(Random rng, int sourceRow, int sealRow)
    {
        var path = new List<(int X, int Y)>();
        var x = 0;
        var y = sourceRow;
        path.Add((x, y));
        while (x < Size - 1)
        {
            if (y != sealRow && rng.Next(3) != 0)
            {
                y += y < sealRow ? 1 : -1;
                if (path.Contains((x, y)))
                    y += y < sealRow ? 1 : -1;
            }
            else
                x++;
            if (!path.Contains((x, y)))
                path.Add((x, y));
        }
        while (y != sealRow)
        {
            y += y < sealRow ? 1 : -1;
            if (!path.Contains((x, y)))
                path.Add((x, y));
        }
        return path;
    }

    private static byte DirTo((int X, int Y) from, (int X, int Y) to)
    {
        if (to.Y < from.Y) return North;
        if (to.X > from.X) return East;
        if (to.Y > from.Y) return South;
        return West;
    }

    private static byte RandomFiller(Random rng)
    {
        return rng.Next(3) switch
        {
            0 => (byte)(East | West),
            1 => (byte)(North | East),
            _ => (byte)(North | East | West)
        };
    }
}
