// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GoldenAxe;

/// <summary>Subtle HD grade: deeper shadows, a small lift on highlights, and bloom on fire, magic and potion cores.</summary>
internal static class HdPostProcess
{
    public static void Apply(Span<int> pixels, int width, int height, Span<int> scratch, Span<int> blur)
    {
        if (pixels.Length < width * height || scratch.Length < width * height || blur.Length < width * height)
            throw new ArgumentException("Buffers must cover the HD frame.");

        var quarter = width >= 8 && height >= 8 && (width & 3) == 0 && (height & 3) == 0;
        if (quarter)
            ApplyQuarterBloom(pixels, width, height, scratch, blur);
        else
            ApplyFullBloom(pixels, width, height, scratch, blur);
    }

    private static void ApplyQuarterBloom(Span<int> pixels, int width, int height, Span<int> scratch, Span<int> blur)
    {
        var qw = width / 4;
        var qh = height / 4;
        var qCount = qw * qh;
        ExtractHotQuarter(pixels, scratch, width, height, qw, qh);
        var radius = Math.Clamp(qw / 80, 2, 4);
        BoxBlur(scratch[..qCount], blur[..qCount], qw, qh, radius, horizontal: true);
        BoxBlur(blur[..qCount], scratch[..qCount], qw, qh, radius, horizontal: false);
        LightAndBloomQuarter(pixels, scratch, width, height, qw);
    }

    private static void ApplyFullBloom(Span<int> pixels, int width, int height, Span<int> scratch, Span<int> blur)
    {
        EnhanceLighting(pixels, width * height);
        var radius = Math.Clamp(width / 200, 2, 8);
        ExtractHot(pixels, scratch, width * height);
        BoxBlur(scratch, blur, width, height, radius, horizontal: true);
        BoxBlur(blur, scratch, width, height, radius, horizontal: false);
        AddBloom(pixels, scratch, width * height);
    }

    private static void ExtractHotQuarter(ReadOnlySpan<int> pixels, Span<int> hot, int width, int height, int qw, int qh)
    {
        unsafe
        {
            fixed (int* src = &MemoryMarshal.GetReference(pixels))
            fixed (int* dst = &MemoryMarshal.GetReference(hot))
            {
                var srcPtr = (IntPtr)src;
                var dstPtr = (IntPtr)dst;
                var workers = Math.Max(1, Environment.ProcessorCount);
                Parallel.For(0, workers, worker =>
                {
                    var s = (int*)srcPtr;
                    var d = (int*)dstPtr;
                    var qy0 = worker * qh / workers;
                    var qy1 = (worker + 1) * qh / workers;
                    for (var qy = qy0; qy < qy1; qy++)
                    {
                        var y0 = qy * 4;
                        for (var qx = 0; qx < qw; qx++)
                        {
                            var x0 = qx * 4;
                            var best = 0;
                            var bestScore = -1;
                            for (var row = 0; row < 4; row++)
                            {
                                var line = (y0 + row) * width + x0;
                                for (var col = 0; col < 4; col++)
                                {
                                    var pixel = s[line + col];
                                    var score = HotScore(pixel);
                                    if (score > bestScore)
                                    {
                                        bestScore = score;
                                        best = pixel;
                                    }
                                }
                            }
                            d[qy * qw + qx] = bestScore > 0 ? best & 0xffffff : 0;
                        }
                    }
                });
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int HotScore(int pixel)
    {
        var b = pixel & 255;
        var g = (pixel >> 8) & 255;
        var r = (pixel >> 16) & 255;
        var luma = (r * 54 + g * 183 + b * 19) >> 8;
        var fire = r >= 170 && r >= g + 45 && r >= b + 35;
        return luma >= 188 || fire ? luma + 1 : 0;
    }

    private static void LightAndBloomQuarter(Span<int> pixels, ReadOnlySpan<int> bloom, int width, int height, int qw)
    {
        const int gain = 72;
        unsafe
        {
            fixed (int* pix = &MemoryMarshal.GetReference(pixels))
            fixed (int* add = &MemoryMarshal.GetReference(bloom))
            {
                var pixPtr = (IntPtr)pix;
                var addPtr = (IntPtr)add;
                var workers = Math.Max(1, Environment.ProcessorCount);
                Parallel.For(0, workers, worker =>
                {
                    var p = (int*)pixPtr;
                    var bsrc = (int*)addPtr;
                    var y0 = worker * height / workers;
                    var y1 = (worker + 1) * height / workers;
                    for (var y = y0; y < y1; y++)
                    {
                        var bloomRow = (y >> 2) * qw;
                        var row = y * width;
                        for (var x = 0; x < width; x += 4)
                        {
                            var glow = bsrc[bloomRow + (x >> 2)];
                            p[row + x] = Shade(p[row + x], glow, gain);
                            p[row + x + 1] = Shade(p[row + x + 1], glow, gain);
                            p[row + x + 2] = Shade(p[row + x + 2], glow, gain);
                            p[row + x + 3] = Shade(p[row + x + 3], glow, gain);
                        }
                    }
                });
            }
        }
    }

    private static void EnhanceLighting(Span<int> pixels, int count)
    {
        unsafe
        {
            fixed (int* pix = &MemoryMarshal.GetReference(pixels))
            {
                var ptr = (IntPtr)pix;
                Parallel.For(0, (count + 255) / 256, block =>
                {
                    var p = (int*)ptr;
                    var start = block * 256;
                    var end = Math.Min(count, start + 256);
                    for (var i = start; i < end; i++)
                        p[i] = Grade(p[i]);
                });
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Shade(int pixel, int glow, int gain)
    {
        pixel = Grade(pixel);
        return glow == 0 ? pixel : AddGlow(pixel, glow, gain);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Grade(int pixel)
    {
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
        return b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
    }

    private static void ExtractHot(ReadOnlySpan<int> pixels, Span<int> hot, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var pixel = pixels[i];
            hot[i] = HotScore(pixel) > 0 ? pixel & 0xffffff : 0;
        }
    }

    private static void BoxBlur(ReadOnlySpan<int> source, Span<int> destination, int width, int height, int radius, bool horizontal)
    {
        var span = radius * 2 + 1;
        unsafe
        {
            fixed (int* src = &MemoryMarshal.GetReference(source))
            fixed (int* dst = &MemoryMarshal.GetReference(destination))
            {
                var srcPtr = (IntPtr)src;
                var dstPtr = (IntPtr)dst;
                if (horizontal)
                {
                    Parallel.For(0, height, y =>
                    {
                        var s = (int*)srcPtr;
                        var d = (int*)dstPtr;
                        var row = y * width;
                        var r = 0;
                        var g = 0;
                        var b = 0;
                        for (var k = -radius; k <= radius; k++)
                        {
                            var sx = k < 0 ? 0 : k >= width ? width - 1 : k;
                            var pixel = s[row + sx];
                            b += pixel & 255;
                            g += (pixel >> 8) & 255;
                            r += (pixel >> 16) & 255;
                        }
                        d[row] = (b / span) | ((g / span) << 8) | ((r / span) << 16);
                        for (var x = 1; x < width; x++)
                        {
                            var removeX = x - radius - 1;
                            var addX = x + radius;
                            if (removeX < 0) removeX = 0;
                            if (addX >= width) addX = width - 1;
                            var remove = s[row + removeX];
                            var add = s[row + addX];
                            b += (add & 255) - (remove & 255);
                            g += ((add >> 8) & 255) - ((remove >> 8) & 255);
                            r += ((add >> 16) & 255) - ((remove >> 16) & 255);
                            d[row + x] = (b / span) | ((g / span) << 8) | ((r / span) << 16);
                        }
                    });
                }
                else
                {
                    Parallel.For(0, width, x =>
                    {
                        var s = (int*)srcPtr;
                        var d = (int*)dstPtr;
                        var r = 0;
                        var g = 0;
                        var b = 0;
                        for (var k = -radius; k <= radius; k++)
                        {
                            var sy = k < 0 ? 0 : k >= height ? height - 1 : k;
                            var pixel = s[sy * width + x];
                            b += pixel & 255;
                            g += (pixel >> 8) & 255;
                            r += (pixel >> 16) & 255;
                        }
                        d[x] = (b / span) | ((g / span) << 8) | ((r / span) << 16);
                        for (var y = 1; y < height; y++)
                        {
                            var removeY = y - radius - 1;
                            var addY = y + radius;
                            if (removeY < 0) removeY = 0;
                            if (addY >= height) addY = height - 1;
                            var remove = s[removeY * width + x];
                            var add = s[addY * width + x];
                            b += (add & 255) - (remove & 255);
                            g += ((add >> 8) & 255) - ((remove >> 8) & 255);
                            r += ((add >> 16) & 255) - ((remove >> 16) & 255);
                            d[y * width + x] = (b / span) | ((g / span) << 8) | ((r / span) << 16);
                        }
                    });
                }
            }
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
            pixels[i] = AddGlow(pixels[i], add, gain);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int AddGlow(int pixel, int add, int gain)
    {
        var b = Math.Min(255, (pixel & 255) + ((add & 255) * gain / 255));
        var g = Math.Min(255, ((pixel >> 8) & 255) + (((add >> 8) & 255) * gain / 255));
        var r = Math.Min(255, ((pixel >> 16) & 255) + (((add >> 16) & 255) * gain / 255));
        return b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
    }
}
