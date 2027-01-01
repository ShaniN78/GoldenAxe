using System;
using System.Collections.Generic;

namespace GoldenAxe;

internal enum RuneKind : byte
{
    Flame = 0,
    Frost = 1,
    Earth = 2,
    Wind = 3,
    Void = 4
}

internal readonly record struct MastermindGuess(RuneKind[] Runes, int Gold, int Silver);

/// <summary>4-slot Mastermind lock using 4 unique runes chosen from 5 labeled fantasy runes.</summary>
internal sealed class MastermindPuzzle
{
    public const int Slots = 4;
    public const int RuneCount = 5;
    public const int MaxAttempts = 6;

    public static readonly string[] Names = ["FLAME", "FROST", "EARTH", "WIND", "VOID"];
    public static readonly string[] Symbols = ["▲", "◆", "■", "●", "✦"];

    public RuneKind[] Secret { get; private set; }
    public RuneKind[] Current { get; } = new RuneKind[Slots];
    public List<MastermindGuess> History { get; } = [];
    public int Cursor { get; set; }
    public bool Solved { get; private set; }
    public bool OutOfTries => !Solved && History.Count >= MaxAttempts;

    public MastermindPuzzle(int seed = 0x51A6E2) => Reset(seed);

    public void Reset(int seed = 0x51A6E2)
    {
        Secret = DealSecret(seed);
        History.Clear();
        Solved = false;
        Cursor = 0;
        for (var i = 0; i < Slots; i++)
            Current[i] = (RuneKind)i;
    }

    public void Cycle(int delta)
    {
        if (Solved || OutOfTries)
            return;
        var next = ((int)Current[Cursor] + delta) % RuneCount;
        if (next < 0)
            next += RuneCount;
        Current[Cursor] = (RuneKind)next;
    }

    public void MoveCursor(int dx)
    {
        Cursor = Math.Clamp(Cursor + dx, 0, Slots - 1);
    }

    public bool Submit()
    {
        if (Solved || OutOfTries)
            return false;
        if (!AllUnique(Current))
            return false;
        var (gold, silver) = Score(Secret, Current);
        History.Add(new MastermindGuess((RuneKind[])Current.Clone(), gold, silver));
        Solved = gold == Slots;
        return true;
    }

    public static (int Gold, int Silver) Score(ReadOnlySpan<RuneKind> secret, ReadOnlySpan<RuneKind> guess)
    {
        var gold = 0;
        Span<int> secretLeft = stackalloc int[RuneCount];
        Span<int> guessLeft = stackalloc int[RuneCount];
        for (var i = 0; i < Slots; i++)
        {
            if (secret[i] == guess[i])
                gold++;
            else
            {
                secretLeft[(int)secret[i]]++;
                guessLeft[(int)guess[i]]++;
            }
        }
        var silver = 0;
        for (var i = 0; i < RuneCount; i++)
            silver += Math.Min(secretLeft[i], guessLeft[i]);
        return (gold, silver);
    }

    public static bool AllUnique(ReadOnlySpan<RuneKind> runes)
    {
        var seen = 0;
        for (var i = 0; i < runes.Length; i++)
        {
            var bit = 1 << (int)runes[i];
            if ((seen & bit) != 0)
                return false;
            seen |= bit;
        }
        return true;
    }

    internal static RuneKind[] DealSecret(int seed)
    {
        var pool = new RuneKind[] { RuneKind.Flame, RuneKind.Frost, RuneKind.Earth, RuneKind.Wind, RuneKind.Void };
        var rng = new Random(seed);
        for (var i = pool.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }
        return [pool[0], pool[1], pool[2], pool[3]];
    }
}
