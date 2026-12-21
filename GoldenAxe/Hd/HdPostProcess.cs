// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

using System;

namespace GoldenAxe;

/// <summary>Subtle HD grade: deeper shadows, a small lift on highlights, and bloom on fire, magic and potion cores.</summary>
internal static class HdPostProcess
{
    public static void Apply(Span<int> pixels, int width, int height, Span<int> scratch, Span<int> blur)
    {
        if (pixels.Length < width * height || scratch.Length < width * height || blur.Length < width * height)
            throw new ArgumentException("Buffers must cover the HD frame.");

        EnhanceLighting(pixels, width * height);
        var radius = Math.Clamp(width / 200, 2, 8);
        ExtractHot(pixels, scratch, width * height);
        BoxBlur(scratch, blur, width, height, radius, horizontal: true);
        BoxBlur(blur, scratch, width, height, radius, horizontal: false);
        AddBloom(pixels, scratch, width * height);
    }

    private static void EnhanceLighting(Span<int> pixels, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var pixel = pixels[i];
            var b = pixel & 255;
            var g = (pixel >> 8) & 255;
            var r = (pixel >> 16) & 255;
            var luma = (r * 54 + g * 183 + b * 19) >> 8;
            if (luma < 90)
            {
                r = r * 220 / 255;
                g = g * 220 / 255;
                b = b * 220 / 255;
            }
            else if (luma > 200)
            {
                r += (255 - r) * 18 / 255;
                g += (255 - g) * 18 / 255;
                b += (255 - b) * 18 / 255;
            }
            pixels[i] = b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
        }
    }

    private static void ExtractHot(ReadOnlySpan<int> pixels, Span<int> hot, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var pixel = pixels[i];
            var b = pixel & 255;
            var g = (pixel >> 8) & 255;
            var r = (pixel >> 16) & 255;
            var luma = (r * 54 + g * 183 + b * 19) >> 8;
            var fire = r >= 170 && r >= g + 45 && r >= b + 35;
            hot[i] = luma >= 188 || fire ? pixel & 0xffffff : 0;
        }
    }

    private static void BoxBlur(ReadOnlySpan<int> source, Span<int> destination, int width, int height, int radius, bool horizontal)
    {
        var span = radius * 2 + 1;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var r = 0;
            var g = 0;
            var b = 0;
            for (var k = -radius; k <= radius; k++)
            {
                var sx = horizontal ? Math.Clamp(x + k, 0, width - 1) : x;
                var sy = horizontal ? y : Math.Clamp(y + k, 0, height - 1);
                var pixel = source[sy * width + sx];
                b += pixel & 255;
                g += (pixel >> 8) & 255;
                r += (pixel >> 16) & 255;
            }
            destination[y * width + x] = (b / span) | ((g / span) << 8) | ((r / span) << 16);
        }
    }

    private static void AddBloom(Span<int> pixels, ReadOnlySpan<int> bloom, int count)
    {
        const int gain = 72;
        for (var i = 0; i < count; i++)
        {
            var add = bloom[i];
            if (add == 0)
                continue;
            var pixel = pixels[i];
            var b = Math.Min(255, (pixel & 255) + ((add & 255) * gain / 255));
            var g = Math.Min(255, ((pixel >> 8) & 255) + (((add >> 8) & 255) * gain / 255));
            var r = Math.Min(255, ((pixel >> 16) & 255) + (((add >> 16) & 255) * gain / 255));
            pixels[i] = b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
        }
    }
}
