// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace GoldenAxe;

/// <summary>Draws the game at the monitor's physical pixel resolution.</summary>
/// <remarks>Keeping the filter after scaling prevents the UI from stretching the phosphor stripes.</remarks>
internal sealed class CrtDisplay : Control, IDisposable
{
    private WriteableBitmap m_bitmap;
    private CrtMask m_mask;
    private Rect m_picture;
    private bool m_smooth;

    internal CrtDisplay() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

    internal void Update(int[] frame, int sourceWidth, int sourceHeight, Size size, double dpi, bool crt, bool smooth)
    {
        if (sourceWidth < 1 || sourceHeight < 1 || frame == null || frame.Length < sourceWidth * sourceHeight)
            return;

        var width = (int)Math.Round(size.Width * dpi);
        var height = (int)Math.Round(size.Height * dpi);
        if (width < 1 || height < 1)
            return;

        if (m_smooth != smooth)
        {
            m_smooth = smooth;
            RenderOptions.SetBitmapInterpolationMode(this, smooth ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None);
        }

        var scale = Math.Min(width / (double)sourceWidth, height / (double)sourceHeight);
        var w = Math.Max(1, (int)Math.Round(sourceWidth * scale));
        var h = Math.Max(1, (int)Math.Round(sourceHeight * scale));
        m_picture = new Rect(((width - w) / 2) / dpi, ((height - h) / 2) / dpi, w / dpi, h / dpi);
        // The phosphor mask is built for the arcade framebuffer. HD mode scales the true-color image instead.
        var filtered = crt && scale > 2 && sourceWidth == ArcadeData.Width && sourceHeight == ArcadeData.Height;
        var pixels = filtered ? new PixelSize(w, h) : new PixelSize(sourceWidth, sourceHeight);
        if (m_bitmap?.PixelSize != pixels)
        {
            m_bitmap?.Dispose();
            m_bitmap = new WriteableBitmap(pixels, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            m_mask = filtered ? new CrtMask(w, h) : null;
        }
        using (var surface = m_bitmap.Lock())
        {
            if (filtered)
                m_mask.Draw(frame, surface.Address, surface.RowBytes);
            else if (surface.RowBytes == sourceWidth * 4)
            {
                Marshal.Copy(frame, 0, surface.Address, sourceWidth * sourceHeight);
                if (smooth)
                    ForceOpaque(surface.Address, sourceWidth * sourceHeight);
            }
            else
                for (var y = 0; y < sourceHeight; y++)
                {
                    Marshal.Copy(frame, y * sourceWidth, surface.Address + y * surface.RowBytes, sourceWidth);
                    if (smooth)
                        ForceOpaque(surface.Address + y * surface.RowBytes, sourceWidth);
                }
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (m_bitmap != null)
            context.DrawImage(m_bitmap, m_picture);
    }

    private static unsafe void ForceOpaque(IntPtr address, int count)
    {
        var pixels = (int*)address;
        for (var i = 0; i < count; i++)
            pixels[i] |= unchecked((int)0xff000000);
    }

    public void Dispose() => m_bitmap?.Dispose();
}

/// <summary>Caches source pixel boundaries and brightness curves for one viewport size.</summary>
/// <remarks>The beam is averaged over each output pixel. Its mean gain is one in linear light.</remarks>
internal sealed class CrtMask
{
    private readonly (int Left, int Right, int Weight)[] m_columns;
    private readonly int[] m_softRow;
    private static readonly int[] s_linear = new int[256];
    private static readonly byte[] s_encoded = new byte[4096];
    private readonly (int Source, int High, int Low)[] m_rows;
    private readonly int[] m_line;
    private static readonly byte[] s_levels = BuildLevels();

    internal CrtMask(int width, int height)
    {
        m_line = new int[width];
        m_rows = new (int, int, int)[height];
        m_columns = new (int, int, int)[width];
        m_softRow = new int[width];
        var step = Math.PI * ArcadeData.Height / height;
        var fade = Math.Clamp(height / (double)ArcadeData.Height - 2, 0, 1);
        fade = fade * fade * (3 - 2 * fade);
        // Soften just the transition around each pixel boundary, preserving the centre.
        for (var x = 0; x < width; x++)
        {
            var position = (x + 0.5) * ArcadeData.Width / width - 0.5;
            var left = (int)Math.Floor(position);
            var fraction = position - left;
            var t = Math.Clamp((fraction - 0.14) / 0.72, 0, 1);
            var nearest = fraction < 0.5 ? 0 : 1;
            var weight = nearest + fade * (t * t * (3 - 2 * t) - nearest);
            m_columns[x] = (Math.Max(0, left), Math.Min(ArcadeData.Width - 1, left + 1), (int)Math.Round(weight * 256));
        }

        var amplitude = 0.16 * fade * Math.Sin(step) / step;
        for (var y = 0; y < height; y++)
        {
            var source = (int)((y + 0.5) * ArcadeData.Height / height);
            var beam = 1 - amplitude * Math.Cos((2 * y + 1) * step);
            m_rows[y] = (source * ArcadeData.Width, Offset(beam * (1 + 0.10 * fade)), Offset(beam * (1 - 0.05 * fade)));
        }
    }

    // Cache sRGB conversions for gains from 0.75 to 1.28 in steps of 1/512.
    private const int MinGain = 384;
    private const int MaxGain = 656;
    private static int Offset(double gain) => ((int)Math.Round(gain * 512) - MinGain) * 256;

    private static byte Encode(double light)
    {
        var encoded = light <= 0.0031308 ? 12.92 * light : 1.055 * Math.Pow(light, 1 / 2.4) - 0.055;
        return (byte)Math.Round(255 * encoded);
    }

    private static byte[] BuildLevels()
    {
        var levels = new byte[(MaxGain - MinGain + 1) * 256];
        for (var i = 0; i < s_encoded.Length; i++)
            s_encoded[i] = Encode(i / 4095.0);
        for (var c = 0; c < 256; c++)
        {
            var v = c / 255.0;
            var light = v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            s_linear[c] = (int)Math.Round(light * 4095);
            for (var i = MinGain; i <= MaxGain; i++)
            {
                var gain = i / 512.0;
                // Ease off near white so the bright half of the beam has room to grow.
                var adjusted = light + (gain - 1) * Math.Min(light, (1 - light) / 0.28);
                levels[(i - MinGain) * 256 + c] = Encode(adjusted);
            }
        }
        return levels;
    }

    private static int Blend(int a, int b, int weight) =>
        s_encoded[(s_linear[a & 255] * (256 - weight) + s_linear[b & 255] * weight + 128) >> 8];

    // Do the linear-light blend once per arcade row, before adding the phosphor pattern.
    private void SoftenRow(int[] frame, int source)
    {
        for (var x = 0; x < m_columns.Length; x++)
        {
            var (left, right, weight) = m_columns[x];
            var a = frame[source + left];
            var b = frame[source + right];
            m_softRow[x] = weight == 0 || a == b ? a : weight == 256 ? b :
                Blend(a >> 16, b >> 16, weight) << 16 | Blend(a >> 8, b >> 8, weight) << 8 | Blend(a, b, weight);
        }
    }

    private static int Tint(int pixel, int red, int green, int blue) =>
        unchecked((int)0xff000000) | s_levels[red + ((pixel >> 16) & 255)] << 16 |
        s_levels[green + ((pixel >> 8) & 255)] << 8 | s_levels[blue + (pixel & 255)];

    internal void Draw(int[] frame, IntPtr address, int stride)
    {
        var previous = -1;
        for (var y = 0; y < m_rows.Length; y++)
        {
            var (source, high, low) = m_rows[y];
            if (source != previous)
            {
                SoftenRow(frame, source);
                previous = source;
            }

            var x = 0;
            for (; x + 2 < m_line.Length; x += 3)
            {
                m_line[x] = Tint(m_softRow[x], high, low, low);
                m_line[x + 1] = Tint(m_softRow[x + 1], low, high, low);
                m_line[x + 2] = Tint(m_softRow[x + 2], low, low, high);
            }
            if (x < m_line.Length)
                m_line[x] = Tint(m_softRow[x], high, low, low);
            if (x + 1 < m_line.Length)
                m_line[x + 1] = Tint(m_softRow[x + 1], low, high, low);
            Marshal.Copy(m_line, 0, address + y * stride, m_line.Length);
        }
    }
}
