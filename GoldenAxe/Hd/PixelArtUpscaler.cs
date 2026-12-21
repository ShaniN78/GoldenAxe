// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

using System;

namespace GoldenAxe;

/// <summary>
/// Edge-aware 2×/4× scaler. Corners follow the same equality tests as EPX and xBR,
/// and a 3:1 blend softens a detected edge without crossing it.
/// </summary>
internal static class PixelArtUpscaler
{
    public static void Scale4x(ReadOnlySpan<int> source, int width, int height, Span<int> destination, Span<int> scratch)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        var mid = width * 2 * height * 2;
        if (scratch.Length < mid)
            throw new ArgumentException("Scratch must hold the 2× image.", nameof(scratch));
        if (destination.Length < width * height * 16)
            throw new ArgumentException("Destination must hold the 4× image.", nameof(destination));
        if (source.Length < width * height)
            throw new ArgumentException("Source is smaller than width × height.", nameof(source));

        Scale2x(source, width, height, scratch);
        Scale2x(scratch[..mid], width * 2, height * 2, destination);
    }

    public static void Scale2x(ReadOnlySpan<int> source, int width, int height, Span<int> destination)
    {
        var destWidth = width * 2;
        for (var y = 0; y < height; y++)
        {
            var ym = y > 0 ? y - 1 : 0;
            var yp = y + 1 < height ? y + 1 : y;
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                var xm = x > 0 ? x - 1 : 0;
                var xp = x + 1 < width ? x + 1 : x;
                var center = source[row + x];
                var up = source[ym * width + x];
                var down = source[yp * width + x];
                var left = source[row + xm];
                var right = source[row + xp];
                var offset = (y * 2) * destWidth + x * 2;
                destination[offset] = Edge(center, left, up, right, down);
                destination[offset + 1] = Edge(center, right, up, left, down);
                destination[offset + destWidth] = Edge(center, left, down, right, up);
                destination[offset + destWidth + 1] = Edge(center, right, down, left, up);
            }
        }
    }

    // side == along && side != opposite && along != otherSide → blend toward the edge, else keep the pixel.
    private static int Edge(int center, int side, int along, int otherSide, int opposite)
    {
        if (SameRgb(side, along) && !SameRgb(side, opposite) && !SameRgb(along, otherSide))
            return Blend3To1(side, center);
        return center | unchecked((int)0xff000000);
    }

    private static bool SameRgb(int a, int b) => ((a ^ b) & 0xffffff) == 0;

    private static int Blend3To1(int dominant, int other)
    {
        var r = (((dominant >> 16) & 255) * 3 + ((other >> 16) & 255)) >> 2;
        var g = (((dominant >> 8) & 255) * 3 + ((other >> 8) & 255)) >> 2;
        var b = ((dominant & 255) * 3 + (other & 255)) >> 2;
        return b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
    }
}
