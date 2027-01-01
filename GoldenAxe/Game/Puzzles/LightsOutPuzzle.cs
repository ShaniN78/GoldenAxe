using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>3×3 Lights-Out rune grid. Activating a tile toggles it and its orthogonal neighbors.</summary>
internal sealed class LightsOutPuzzle
{
    public const int Size = 3;
    public const int Cells = Size * Size;

    /// <summary>Four distinct tiles toggled from the all-lit board. Verified solvable.</summary>
    public static readonly int[] ScrambleTiles = [0, 4, 5, 7];

    public bool[] Lit { get; } = new bool[Cells];
    public int Moves { get; private set; }
    public int Cursor { get; set; }

    public bool Solved
    {
        get
        {
            for (var i = 0; i < Cells; i++)
                if (!Lit[i])
                    return false;
            return true;
        }
    }

    public LightsOutPuzzle() => Reset();

    public void Reset()
    {
        Array.Fill(Lit, true);
        Moves = 0;
        Cursor = 4;
        foreach (var tile in ScrambleTiles)
            Toggle(tile, countMove: false);
    }

    public void Activate(int index)
    {
        if ((uint)index >= Cells || Solved)
            return;
        Toggle(index, countMove: true);
    }

    public void ActivateCursor() => Activate(Cursor);

    public void MoveCursor(int dx, int dy)
    {
        var x = Math.Clamp(Cursor % Size + dx, 0, Size - 1);
        var y = Math.Clamp(Cursor / Size + dy, 0, Size - 1);
        Cursor = y * Size + x;
    }

    public static bool IsSolvableFromScramble()
    {
        var puzzle = new LightsOutPuzzle();
        return ShortestSolution(puzzle.Lit) is { Length: > 0 };
    }

    public static int[] ShortestSolution(bool[] start)
    {
        var origin = Pack(start);
        var goal = (1 << Cells) - 1;
        if (origin == goal)
            return [];
        var prev = new int[1 << Cells];
        var how = new int[1 << Cells];
        Array.Fill(prev, -1);
        var queue = new Queue<int>();
        queue.Enqueue(origin);
        prev[origin] = origin;
        while (queue.Count > 0)
        {
            var state = queue.Dequeue();
            for (var tile = 0; tile < Cells; tile++)
            {
                var next = Apply(state, tile);
                if (prev[next] >= 0)
                    continue;
                prev[next] = state;
                how[next] = tile;
                if (next == goal)
                    return Reconstruct(prev, how, origin, goal);
                queue.Enqueue(next);
            }
        }
        return null;
    }

    private void Toggle(int index, bool countMove)
    {
        Flip(index);
        var x = index % Size;
        var y = index / Size;
        if (x > 0) Flip(index - 1);
        if (x < Size - 1) Flip(index + 1);
        if (y > 0) Flip(index - Size);
        if (y < Size - 1) Flip(index + Size);
        if (countMove)
            Moves++;
    }

    private void Flip(int index) => Lit[index] = !Lit[index];

    private static int Pack(bool[] lit)
    {
        var bits = 0;
        for (var i = 0; i < Cells; i++)
            if (lit[i])
                bits |= 1 << i;
        return bits;
    }

    private static int Apply(int state, int index)
    {
        state ^= 1 << index;
        var x = index % Size;
        var y = index / Size;
        if (x > 0) state ^= 1 << (index - 1);
        if (x < Size - 1) state ^= 1 << (index + 1);
        if (y > 0) state ^= 1 << (index - Size);
        if (y < Size - 1) state ^= 1 << (index + Size);
        return state;
    }

    private static int[] Reconstruct(int[] prev, int[] how, int origin, int goal)
    {
        var tiles = new List<int>();
        for (var state = goal; state != origin; state = prev[state])
            tiles.Add(how[state]);
        tiles.Reverse();
        return tiles.ToArray();
    }
}
