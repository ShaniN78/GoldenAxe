// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// for any purpose. The software is provided as is, without warranty of any kind.

using System;
using System.Linq;
using DTC.Core;

namespace GoldenAxe;

/// <summary>Turns the arcade figures on the left hand and selects difficulty above the right.</summary>
internal sealed class HeroSelection
{
    private const int ConfirmHoldTicks = 45;
    private const int FadeTicks = 18;
    private readonly ArcadeTitleCard m_skull;
    private readonly ArcadeData m_data;
    private readonly byte[][] m_pens;
    private readonly bool m_demo;
    private int m_target, m_previousDirection, m_previousVertical, m_age;
    private int m_target2, m_previousDirection2;
    private double m_position;
    internal bool Player2Joined { get; private set; }
    internal int Hero2 => (m_target2 % 3 + 3) % 3;
    private readonly Action<ArcadeSound, float> m_playSound;
    private readonly Action<ArcadeSound, float> m_playNavigationSound;
    private int m_confirmTicks, m_fadeTicks;

    internal float Brightness => 1f - m_fadeTicks / (float)FadeTicks;
    private readonly byte m_gold, m_ink, m_shadow;
    internal Difficulty Difficulty { get; private set; }
    internal int Hero => (m_target % 3 + 3) % 3;
    internal Rgb[] Palette => m_skull.Palette;

    internal static HeroSelection Load(ArcadeData data, int hero, bool demo, Action<ArcadeSound, float> playSound = null,
        Difficulty difficulty = Difficulty.Arcade, Action<ArcadeSound, float> playNavigationSound = null)
    {
        var skull = ArcadeTitleCard.Load("select.png", 256);
        return skull == null ? null : new HeroSelection(data, skull, Math.Clamp(hero, 0, 2), demo, playSound, difficulty, playNavigationSound);
    }

    private HeroSelection(ArcadeData data, ArcadeTitleCard skull, int hero, bool demo, Action<ArcadeSound, float> playSound, Difficulty difficulty, Action<ArcadeSound, float> playNavigationSound)
    {
        Difficulty = difficulty;
        m_data = data;
        m_playSound = playSound;
        m_playNavigationSound = playNavigationSound ?? playSound;
        m_skull = skull;
        m_demo = demo;
        m_target = demo ? (hero + 1) % 3 : hero;
        m_target2 = (m_target + 1) % 3;
        m_position = m_target;
        int count = skull.Pixels.Max() + 1;
        byte Pen(Rgb color)
        {
            int index = Array.IndexOf(Palette, color, 0, count);
            if (index >= 0)
                return (byte)index;
            Palette[count] = color;
            return checked((byte)count++);
        }
        m_gold = Pen(new Rgb(255, 222, 115));
        m_ink = Pen(new Rgb(214, 198, 156));
        m_shadow = Pen(new Rgb(49, 33, 0));
        m_pens = HeroDefinition.All.Select(h => data.SpriteColors[h.Palette]
            .Select(c => Pen(new Rgb((byte)(c >> 16), (byte)(c >> 8), (byte)c))).ToArray()).ToArray();
    }

    internal bool Tick(GameInput input) => Tick(input, default, false);

    internal bool Tick(GameInput input, GameInput player2, bool joinPlayer2)
    {
        m_age++;
        if (joinPlayer2 && !m_demo)
        {
            Player2Joined = true;
            if (Hero2 == Hero)
                m_target2 = (Hero + 1) % 3;
        }
        if (m_confirmTicks == 0)
        {
            // The demo turns the carousel once to bring its chosen hero to the front.
            var direction = m_demo && m_age == 36 ? 1 : input.X;
            if (direction != 0 && direction != m_previousDirection)
                m_target -= direction;
            m_previousDirection = direction;
            if (Player2Joined)
            {
                if (player2.X != 0 && player2.X != m_previousDirection2)
                {
                    m_target2 -= player2.X;
                    if (Hero2 == Hero)
                        m_target2 -= player2.X;
                }
                m_previousDirection2 = player2.X;
            }
            if (!m_demo && input.Z != 0 && input.Z != m_previousVertical)
            {
                var next = (Difficulty)Math.Clamp((int)Difficulty + input.Z, 0, 2);
                if (next != Difficulty)
                {
                    Difficulty = next;
                    m_playNavigationSound?.Invoke(ArcadeSound.Swing, 0.5f);
                }
            }
            m_previousVertical = input.Z;
            if (input.AdvanceDialogue || m_demo && m_age >= 146)
            {
                // The set-6 sound latch receives these commands on consecutive frames.
                m_playSound?.Invoke(Hero == 0 ? ArcadeSound.SpellCharge : ArcadeSound.FireballImpact, 0.5f);
                m_confirmTicks = 1;
            }
        }
        else
        {
            if (m_confirmTicks == 1)
                m_playSound?.Invoke(Hero == 0 ? ArcadeSound.FireballImpact : ArcadeSound.SpellCharge, 0.5f);
            m_confirmTicks++;
        }
        // One 120-degree turn takes about sixty set-6 video ticks.
        m_position += Math.Clamp(m_target - m_position, -1.0 / 60, 1.0 / 60);
        if (Math.Abs(m_target - m_position) < 1e-7)
            m_position = m_target;
        if (m_confirmTicks > ConfirmHoldTicks + 1 && m_position == m_target && m_fadeTicks < FadeTicks)
            m_fadeTicks++;
        return m_fadeTicks == FadeTicks;
    }

    internal void Draw(PixelScreenData screen, Rgb[] palette, HdDrawLog hdLog = null)
    {
        m_skull.Draw(screen, palette, Brightness);
        Span<(double Depth, int Hero, double X)> figures = stackalloc (double, int, double)[3];
        for (int i = 0; i < figures.Length; i++)
        {
            double angle = (i - m_position) * Math.Tau / 3;
            // The set-6 anchors turn around the left hand. Ax's frame sits slightly farther left.
            figures[i] = (Math.Cos(angle), i, (i == 0 ? 80 : 85) + 31 * Math.Sin(angle));
        }
        figures.Sort();
        foreach (var (depth, hero, x) in figures)
        {
            var frame = m_data.Frames[450 + hero];
            double scale = 0.81 + 0.19 * depth;
            int width = (int)Math.Round(frame.Width * scale), height = (int)Math.Round(frame.Height * scale);
            int left = (int)Math.Round(x - (frame.Ox + frame.Width) * scale);
            int top = (int)Math.Round(175 + 19 * depth + frame.Oy * scale);
            if (hdLog != null && width > 0 && height > 0)
            {
                var stamp = new HdSpriteStamp(450 + hero, left, top, width, height,
                    left + width / 2, top + height / 2, false, false, HdAssetKeys.Select(HeroDefinition.All[hero].MagicKey));
                hdLog.Sprites.Add(stamp);
                if (hdLog.HasSpriteOverride(stamp))
                    continue;
            }
            // Fully opaque at the front of the orbit, 45% opaque at the back.
            double distance = (1 - depth) / 2;
            byte opacity = (byte)Math.Round(255 * (1 - 0.55 * distance));
            screen.BeginTranslucentSprite(opacity);
            for (int row = 0; row < height; row++)
            {
                int source = (frame.Y + row * frame.Height / height) * m_data.SpriteStride + frame.X + frame.Width - 1;
                for (int col = 0; col < width; col++)
                {
                    byte pen = m_data.SpritePens[source - col * frame.Width / width];
                    if (pen is > 0 and < 15)
                        screen.SetPixel(left + col, top + row, m_pens[hero][pen]);
                }
            }
            screen.EndTranslucentSprite();
        }
        if (!m_demo)
        {
            Text(screen, "DIFFICULTY", 200, 83, m_ink);
            string[] labels = ["EASY", "ARCADE", "HARD"];
            for (var row = 0; row < labels.Length; row++)
            {
                var selected = row == (int)Difficulty;
                Text(screen, labels[row], 240 - labels[row].Length * 4, 108 + row * 22, selected ? m_gold : m_ink);
                if (selected)
                    Text(screen, ">", 200, 108 + row * 22, m_gold);
            }
            Text(screen, "LEFT/RIGHT", 32, 212, m_ink);
            Text(screen, "UP/DOWN", 212, 212, m_ink);
            Text(screen, Player2Joined ? $"P2 {HeroDefinition.All[Hero2].Name}" : "P2 PRESS 2 TO JOIN", 16, 8, m_gold);
        }
    }

    private void Text(PixelScreenData screen, string text, int left, int top, byte color)
    {
        // Use the arcade's original tile font for the labels and selection arrow.
        for (var letter = 0; letter < text.Length; letter++)
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
        {
            var code = text[letter];
            var pen = m_data.TilePens[(code / 128 * 8 + y) * m_data.TileStride + code % 128 * 8 + x];
            if (pen != 0)
                screen.SetPixel(left + letter * 8 + x, top + y, pen == 2 ? m_shadow : color);
        }
    }
}
