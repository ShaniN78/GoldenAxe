// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// for any purpose. The software is provided as is, without warranty of any kind.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTC.Core;

namespace GoldenAxe;

/// <summary>Plays the set-6 attract title using its original letters and scenery.</summary>
internal sealed class AnimatedTitle
{
    private const int FirstTick = 384;
    private const int Width = ArcadeData.Width, Height = ArcadeData.Height;
    private static readonly int[] s_letters = [1046, 1047, 1048, 1049, 1050, 1051, 1052, 1053, 1050];
    private static readonly int[] s_centers = [39, 67, 96, 124, 153, 181, 224, 251, 279];
    private const int FadeStart = 598, FadeTicks = 30, LogoTop = 145, LogoHeight = 32;
    private const int EmblemGlintStart = FadeStart + FadeTicks + 24;
    private const int WordmarkGlintStart = EmblemGlintStart + 78;
    private const int SubtitleStart = 650, SubtitleGlintStart = WordmarkGlintStart + 64;
    private static readonly string[] s_revisited =
    [
        "#######   ########  ###  ###  ###   #######  ###  ########  ########  ######  ",
        "########  ########  ###  ###  ###  ########  ###  ########  ########  ####### ",
        "###  ###  ###       ###  ###  ###  ###       ###    ####    ###       ###  ###",
        "###  ###  ###       ###  ###  ###  ###       ###    ####    ###       ###  ###",
        "########  #######   ###  ###  ###  #######   ###    ####    #######   ###  ###",
        "#######   #######   ###  ###  ###   #######  ###    ####    #######   ###  ###",
        "######    ###       ###  ###  ###       ###  ###    ####    ###       ###  ###",
        "### ###   ###        ######   ###       ###  ###    ####    ###       ###  ###",
        "###  ###  ###        ######   ###       ###  ###    ####    ###       ###  ###",
        "###  ###  ########    ####    ###  ########  ###    ####    ########  ####### ",
        "###  ###  ########    ####    ###  #######   ###    ####    ########  ######  "
    ];
    private readonly byte[] m_chrome;
    private readonly byte m_shadow;
    private readonly byte[] m_background = new byte[Width * LogoHeight];
    private readonly Dictionary<(byte From, byte To, double Opacity), byte> m_blendPens = new();
    private readonly int m_firstBlendPen;
    private readonly ArcadeData m_data;
    private readonly byte[] m_layers, m_letters, m_splat, m_logo;
    private readonly byte m_key, m_black, m_glint;
    private readonly bool[] m_emblemOutline = new bool[Width * Height];
    private readonly bool[] m_polishedGold = new bool[256];
    private readonly (byte Light, byte Dark)[] m_sky;
    internal Rgb[] Palette { get; }

    internal static AnimatedTitle Load(ArcadeData data)
    {
        var layers = ArcadeTitleCard.TryLoad(Path.Combine(ArcadeData.AssetDirectory, "title-layers.png"), 256, 512);
        return layers == null ? null : new AnimatedTitle(data, layers);
    }

    private AnimatedTitle(ArcadeData data, ArcadeTitleCard layers)
    {
        m_data = data;
        m_layers = layers.Pixels;
        var colors = layers.Palette.Take(m_layers.Max() + 1).ToList();
        byte Pen(Rgb rgb)
        {
            var index = colors.IndexOf(rgb);
            if (index >= 0)
                return (byte)index;
            colors.Add(rgb);
            return checked((byte)(colors.Count - 1));
        }
        byte[] SpritePens(int palette) => data.SpriteColors[palette].Select(c =>
            Pen(new Rgb((byte)(c >> 16), (byte)(c >> 8), (byte)c))).ToArray();

        m_key = Pen(new Rgb(255, 0, 255));
        m_black = Pen(Rgb.Black);
        m_letters = SpritePens(0x81);
        m_splat = SpritePens(0x48);
        m_logo = [m_key, Pen(new Rgb(214, 0, 0))];
        var skyPens = m_layers.Take(256 * Width).Distinct().OrderBy(i => colors[i].R).ToArray();
        int[] darkRed = [8, 16, 25, 33, 41, 49, 58, 66];
        m_sky = skyPens.Select((pen, i) => (pen, Pen(new Rgb((byte)darkRed[i],
            (byte)(colors[pen].G - 107), (byte)(colors[pen].B - 107))))).ToArray();
        m_glint = Pen(new Rgb(255, 251, 213));
        m_shadow = Pen(new Rgb(4, 11, 44));
        m_chrome = [
            Pen(new Rgb(225, 253, 255)), Pen(new Rgb(54, 107, 223)), Pen(new Rgb(57, 161, 255)),
            Pen(new Rgb(120, 222, 255)), Pen(new Rgb(248, 255, 255)), Pen(new Rgb(12, 33, 117)),
            Pen(new Rgb(26, 68, 191)), Pen(new Rgb(37, 120, 241)), Pen(new Rgb(62, 179, 255)),
            Pen(new Rgb(157, 241, 255)), Pen(new Rgb(61, 133, 227))
        ];
        Palette = Enumerable.Repeat(Rgb.Black, 256).ToArray();
        colors.CopyTo(Palette);
        m_firstBlendPen = colors.Count;
        for (var i = 0; i < colors.Count; i++)
            m_polishedGold[i] = colors[i].R >= 197 && colors[i].R > colors[i].G && colors[i].G > colors[i].B;
        for (var y = 1; y < Height - 1; y++)
        for (var x = 1; x < Width - 1; x++)
        {
            var pos = (256 + y) * Width + x;
            if (m_layers[pos] != m_black)
                continue;
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                m_emblemOutline[y * Width + x] |= m_layers[pos + dy * Width + dx] == m_key;
        }
    }

    internal void Draw(PixelScreenData screen, Rgb[] palette, int elapsed, int duration, double brightness = 1, bool skipEmblem = false)
    {
        var tick = FirstTick + elapsed;
        m_blendPens.Clear();
        screen.Clear(m_black);
        screen.SetPalette(palette);
        var dusk = Math.Clamp((tick - 590) / 30.0, 0, 1);
        foreach (var (light, dark) in m_sky)
        {
            var a = palette[light];
            var b = palette[dark];
            screen.Palette[light] = dusk <= 0 ? a : dusk >= 1 ? b : new Rgb(
                (byte)(a.R + (b.R - a.R) * dusk), (byte)(a.G + (b.G - a.G) * dusk), (byte)(a.B + (b.B - a.B) * dusk));
        }

        // Translucent edges capture the background colour as they are drawn.
        ArcadeTitleCard.ApplyBrightness(screen, brightness);
        var scroll = tick < 560 ? (tick - 400) * 1.6 :
            tick < 640 ? (tick - 560) * (207 / 80.0) : 207 + (tick - 640) * 0.5;
        for (var y = 0; y < Height; y++)
            Array.Copy(m_layers, ((y + (int)Math.Round(scroll)) & 255) * Width, screen.Pixels, y * Width, Width);

        if (tick <= FadeStart)
            DrawLetters(screen, tick, behind: true);
        if (!skipEmblem)
            DrawEmblem(screen, Math.Max(0, 493 - tick), tick);
        if (tick <= FadeStart)
            DrawLetters(screen, tick, behind: false);
        else if (tick < FadeStart + FadeTicks)
            CrossfadeTitle(screen, tick);
        else
        {
            int? sweep = tick >= WordmarkGlintStart && tick <= WordmarkGlintStart + 53 ? (tick - WordmarkGlintStart) * 6 - 12 : null;
            Sprite(screen, 1127, m_logo, 17, LogoTop, 287, LogoHeight, glintX: sweep);
        }
        if (tick >= 596)
            Sprite(screen, 959, m_splat, 146, 14, 31, 32, FadeOpacity(tick - 596));
        if (tick >= 620)
            Layer(screen, 480, 32, 192, FadeOpacity(tick - 620));

        if (tick > SubtitleStart)
            DrawSubtitle(screen, tick);

        var inset = Math.Clamp(Width / 2 - (duration - elapsed) * 2, 0, Width / 2);
        if (inset == 0)
            return;
        for (var y = 0; y < Height; y++)
        {
            var row = screen.Pixels.AsSpan(y * Width, Width);
            if (y < inset * Height / Width || y >= Height - inset * Height / Width)
                row.Fill(m_black);
            else
            {
                row[..inset].Fill(m_black);
                row[(Width - inset)..].Fill(m_black);
            }
        }
    }

    /// <summary>Sky and rear orbiting letters only, used as the plate under the Live 3D emblem.</summary>
    internal void DrawBackgroundOnly(PixelScreenData screen, Rgb[] palette, int elapsed, int duration, double brightness = 1)
    {
        var tick = FirstTick + elapsed;
        m_blendPens.Clear();
        screen.Clear(m_black);
        screen.SetPalette(palette);
        var dusk = Math.Clamp((tick - 590) / 30.0, 0, 1);
        foreach (var (light, dark) in m_sky)
        {
            var a = palette[light];
            var b = palette[dark];
            screen.Palette[light] = dusk <= 0 ? a : dusk >= 1 ? b : new Rgb(
                (byte)(a.R + (b.R - a.R) * dusk), (byte)(a.G + (b.G - a.G) * dusk), (byte)(a.B + (b.B - a.B) * dusk));
        }

        ArcadeTitleCard.ApplyBrightness(screen, brightness);
        var scroll = tick < 560 ? (tick - 400) * 1.6 :
            tick < 640 ? (tick - 560) * (207 / 80.0) : 207 + (tick - 640) * 0.5;
        for (var y = 0; y < Height; y++)
            Array.Copy(m_layers, ((y + (int)Math.Round(scroll)) & 255) * Width, screen.Pixels, y * Width, Width);

        if (tick <= FadeStart)
            DrawLetters(screen, tick, behind: true);

        var inset = Math.Clamp(Width / 2 - (duration - elapsed) * 2, 0, Width / 2);
        if (inset == 0)
            return;
        for (var y = 0; y < Height; y++)
        {
            var row = screen.Pixels.AsSpan(y * Width, Width);
            if (y < inset * Height / Width || y >= Height - inset * Height / Width)
                row.Fill(m_black);
            else
            {
                row[..inset].Fill(m_black);
                row[(Width - inset)..].Fill(m_black);
            }
        }
    }

    private void CrossfadeTitle(PixelScreenData screen, int tick)
    {
        // All nine letters have settled into the wordmark's rows by FadeStart.
        var pixels = screen.Pixels.AsSpan(LogoTop * Width, m_background.Length);
        pixels.CopyTo(m_background);
        DrawLetters(screen, tick, behind: false);

        var logo = m_data.Frames[1127];
        screen.BeginTranslucentSprite((byte)Math.Round(255 * FadeOpacity(tick - FadeStart)));
        for (var y = 0; y < LogoHeight; y++)
        for (var x = 0; x < Width; x++)
        {
            var index = y * Width + x;
            var to = m_background[index];
            var logoX = x - 17;
            if (logoX >= 0 && logoX < logo.Width)
            {
                var pen = m_data.SpritePens[(logo.Y + y) * m_data.SpriteStride + logo.X + logoX];
                if (pen is > 0 and < 15)
                    to = m_logo[pen];
            }
            screen.SetPixelAtOffset(LogoTop * Width + index, to);
        }
        screen.EndTranslucentSprite();
    }

    private void DrawSubtitle(PixelScreenData screen, int tick)
    {
        const int top = 190;
        var left = (Width - s_revisited[0].Length - 3) / 2;
        var sweep = (tick - SubtitleGlintStart) * 2 - 6;
        screen.BeginTranslucentSprite((byte)Math.Round(255 * FadeOpacity(tick - SubtitleStart, 90)));
        // Draw downwards so each row covers the preceding shadow in the same opacity group.
        for (var y = 0; y < s_revisited.Length; y++)
        {
            var row = s_revisited[y];
            var slant = (s_revisited.Length - 1 - y) / 3;
            for (var x = 0; x < row.Length; x++)
            {
                if (row[x] != '#')
                    continue;
                var px = left + x + slant;
                screen.SetPixel(px + 1, top + y + 1, m_shadow);
                screen.SetPixel(px, top + y, GlintPen(screen, m_chrome[y], (x - sweep) * 2));
            }
        }
        screen.EndTranslucentSprite();
    }

    private static double FadeOpacity(int elapsed, int duration = FadeTicks)
    {
        var t = Math.Clamp(elapsed / (double)duration, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private byte Blend(PixelScreenData screen, byte from, byte to, double opacity)
    {
        if (opacity >= 1 || from == to)
            return to;
        if (opacity <= 0)
            return from;
        var key = (from, to, opacity);
        if (m_blendPens.TryGetValue(key, out var blended))
            return blended;
        blended = checked((byte)(m_firstBlendPen + m_blendPens.Count));
        m_blendPens.Add(key, blended);
        var a = screen.Palette[from];
        var b = screen.Palette[to];
        screen.Palette[blended] = new Rgb(
            (byte)Math.Round(a.R + (b.R - a.R) * opacity),
            (byte)Math.Round(a.G + (b.G - a.G) * opacity),
            (byte)Math.Round(a.B + (b.B - a.B) * opacity));
        return blended;
    }

    private void DrawLetters(PixelScreenData screen, int tick, bool behind)
    {
        const double orbitRadius = 122, orbitCenterY = 72, baseScale = 0.69;
        Span<(double Depth, int Frame, double Left, double Top, double Width, double Height)> letters = stackalloc
            (double, int, double, double, double, double)[s_letters.Length];
        var count = 0;
        for (var i = 0; i < s_letters.Length; i++)
        {
            var age = tick - FirstTick - i * 7 - (i >= 6 ? 2 : 0);
            if (age < 0)
                continue;
            var frame = s_letters[i];
            var angle = (Math.Min(age, 112) - 16) * -0.103;
            var depth = Math.Sin(angle);
            // Project the tilted ring and the glyphs with the same perspective.
            // At the rear a letter is about half the height it has at the front.
            var perspective = 1 / (1 - 0.31 * depth);
            var x = Width / 2.0 - orbitRadius * Math.Cos(angle) * perspective;
            var centerY = (orbitCenterY + 21 * depth) * perspective;
            var sprite = m_data.Frames[frame];
            var scale = baseScale * perspective;
            var settle = Math.Clamp((age - 112) / 44.0, 0, 1);
            settle *= 2 - settle;
            var height = sprite.Height * scale;
            var top = centerY - height / 2;
            if (age < 16)
            {
                var entry = (16 - age) / 16.0;
                scale = baseScale;
                height = sprite.Height * scale;
                var entryEndX = Width / 2.0 - orbitRadius;
                x = entryEndX + (Width - 15 - entryEndX) * Math.Pow(entry, 1.3);
                top = orbitCenterY - height / 2;
                top += (Height - height - top) * (1 - Math.Pow(1 - entry, 2));
            }
            if (behind != (age >= 16 && depth < 0 && settle < 0.45))
                continue;
            x += (s_centers[i] - x) * settle;
            top += (LogoTop - top) * settle;
            var width = sprite.Width * (scale + (0.51 - scale) * settle);
            letters[count++] = (age < 16 ? 1 : depth * (1 - settle), frame, x - width * 0.5,
                top, width, height + (LogoHeight - height) * settle);
        }

        var visible = letters[..count];
        visible.Sort(static (a, b) => a.Depth.CompareTo(b.Depth));
        foreach (var (_, frame, left, top, width, height) in visible)
            DrawLetter(screen, m_data.Frames[frame], left, top, width, height);
    }

    private void DrawLetter(PixelScreenData screen, SpriteFrame frame, double left, double top, double width, double height)
    {
        // Sample a 4x4 grid at the projected position. The original glyph has just
        // two inks, so colour and coverage can be resolved independently.
        const int samples = 4, total = samples * samples;
        var start = Math.Max(0, (int)Math.Floor(left));
        var end = Math.Min(Width, (int)Math.Ceiling(left + width));
        if (end <= start)
            return;
        Span<int> columns = stackalloc int[(end - start) * samples];
        for (var i = 0; i < columns.Length; i++)
            columns[i] = (int)Math.Floor((start + (i + 0.5) / samples - left) * frame.Width / width);

        Span<int> rows = stackalloc int[samples];
        for (var y = Math.Max(0, (int)Math.Floor(top)); y < Height && y < top + height; y++)
        {
            var count = 0;
            for (var i = 0; i < samples; i++)
            {
                var sy = (int)Math.Floor((y + (i + 0.5) / samples - top) * frame.Height / height);
                if ((uint)sy < frame.Height)
                    rows[count++] = (frame.Y + sy) * m_data.SpriteStride + frame.X;
            }
            for (var x = start; x < end; x++)
            {
                int red = 0, white = 0;
                for (var i = 0; i < samples; i++)
                {
                    var sx = columns[(x - start) * samples + i];
                    if ((uint)sx >= frame.Width)
                        continue;
                    for (var j = 0; j < count; j++)
                    {
                        var pen = m_data.SpritePens[rows[j] + sx];
                        if (pen == 1) red++;
                        if (pen == 2) white++;
                    }
                }
                var covered = red + white;
                if (covered == 0)
                    continue;
                var ink = Blend(screen, m_letters[1], m_letters[2], white / (double)covered);
                if (covered == total)
                {
                    screen.SetPixelAtOffset(y * Width + x, ink);
                    continue;
                }
                screen.BeginTranslucentSprite((byte)((covered * 255 + total / 2) / total));
                screen.SetPixelAtOffset(y * Width + x, ink);
                screen.EndTranslucentSprite();
            }
        }
    }

    private void DrawEmblem(PixelScreenData screen, int top, int tick)
    {
        // A single diagonal reflection passes over the raised gold after the emblem settles.
        var sweep = (tick - EmblemGlintStart) * 6;
        for (var y = 0; top + y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var offset = y * Width + x;
            var pen = m_layers[256 * Width + offset];
            if (pen == m_key)
                continue;
            var destination = top * Width + offset;
            if (m_emblemOutline[offset] && tick <= FadeStart)
            {
                // A rear letter may already be translucent underneath this edge.
                screen.BeginTranslucentSprite(51);
                screen.SetPixelAtOffset(destination, m_black);
                screen.EndTranslucentSprite();
                continue;
            }
            if (m_emblemOutline[offset])
                pen = Blend(screen, screen.Pixels[destination], m_black, 0.20);
            else if (m_polishedGold[pen])
                pen = GlintPen(screen, pen, x + y / 3 - sweep);
            screen.SetPixelAtOffset(destination, pen);
        }
    }

    private byte GlintPen(PixelScreenData screen, byte pen, int offset)
    {
        var strength = Math.Abs(offset) switch { < 4 => 0.80, < 8 => 0.52, < 12 => 0.24, _ => 0 };
        return strength == 0 ? pen : Blend(screen, pen, m_glint, strength);
    }

    private void Layer(PixelScreenData screen, int sourceY, int height, int top, double opacity = 1)
    {
        for (var y = 0; y < height && top + y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var pen = m_layers[(sourceY + y) * Width + x];
            if (pen != m_key)
            {
                var index = (top + y) * Width + x;
                screen.Pixels[index] = opacity >= 1 ? pen : Blend(screen, screen.Pixels[index], pen, opacity);
            }
        }
    }

    private void Sprite(PixelScreenData screen, int id, byte[] palette, int left, int top, int width, int height, double opacity = 1, int? glintX = null)
    {
        var frame = m_data.Frames[id];
        for (var y = Math.Max(0, -top); y < height && top + y < Height; y++)
        for (var x = Math.Max(0, -left); x < width && left + x < Width; x++)
        {
            var source = (frame.Y + y * frame.Height / height) * m_data.SpriteStride + frame.X + x * frame.Width / width;
            var pen = m_data.SpritePens[source];
            if (pen is > 0 and < 15)
            {
                var index = (top + y) * Width + left + x;
                var color = glintX is int sweep ? GlintPen(screen, palette[pen], x + y / 3 - sweep) : palette[pen];
                screen.Pixels[index] = opacity >= 1 ? color : Blend(screen, screen.Pixels[index], color, opacity);
            }
        }
    }
}
