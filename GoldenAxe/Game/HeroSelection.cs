// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// for any purpose. The software is provided as is, without warranty of any kind.

using System;
using System.Linq;
using DTC.Core;

namespace GoldenAxe;

/// <summary>Turns the arcade figures on the skeleton palms, then opens a dedicated difficulty screen.</summary>
internal sealed class HeroSelection
{
    private const int ConfirmHoldTicks = 45;
    private const int FadeTicks = 18;
    private const int LeftPalmX = 80;
    private const int RightPalmX = 240;
    private readonly ArcadeTitleCard m_skull;
    private readonly ArcadeData m_data;
    private readonly byte[][] m_pens;
    private readonly bool m_demo;
    private int m_target, m_previousDirection, m_previousVertical, m_age;
    private int m_target2, m_previousDirection2;
    private double m_position, m_position2;
    internal bool Player2Joined { get; private set; }
    internal bool Player1Locked { get; private set; }
    internal bool Player2Locked { get; private set; }
    internal bool ChoosingDifficulty { get; private set; }
    internal int Hero2 => (m_target2 % 3 + 3) % 3;
    private readonly Action<ArcadeSound, float> m_playSound;
    private readonly Action<ArcadeSound, float> m_playNavigationSound;
    private int m_confirmTicks, m_fadeTicks;
    private bool m_previousConfirm2;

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
        m_position2 = m_target2;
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
        var p2Confirm = player2.AdvanceDialogue || player2.Attack;
        var joinedThisTick = false;
        if (!m_demo && !Player2Joined && (joinPlayer2 || p2Confirm))
        {
            Player2Joined = true;
            joinedThisTick = true;
            if (Hero2 == Hero)
                m_target2 = NextAvailable(Hero2, Hero, locked: Player1Locked);
            m_position2 = m_target2;
        }

        if (m_confirmTicks == 0)
        {
            if (!ChoosingDifficulty)
                TickHeroSelect(input, player2, p2Confirm && !joinedThisTick);
            else
                TickDifficulty(input);
        }
        else
        {
            if (m_confirmTicks == 1)
                m_playSound?.Invoke(Hero == 0 ? ArcadeSound.FireballImpact : ArcadeSound.SpellCharge, 0.5f);
            m_confirmTicks++;
        }

        AdvanceOrbit(ref m_position, m_target);
        if (Player2Joined)
            AdvanceOrbit(ref m_position2, m_target2);
        m_previousConfirm2 = p2Confirm;
        if (m_confirmTicks > ConfirmHoldTicks + 1 && m_position == m_target && m_fadeTicks < FadeTicks)
            m_fadeTicks++;
        return m_fadeTicks == FadeTicks;
    }

    internal bool TryBack()
    {
        if (!ChoosingDifficulty || m_confirmTicks > 0)
            return false;
        ChoosingDifficulty = false;
        Player1Locked = Player2Locked = false;
        m_previousVertical = 0;
        return true;
    }

    private void TickHeroSelect(GameInput input, GameInput player2, bool p2Confirm)
    {
        var direction = m_demo && m_age == 36 ? 1 : input.X;
        if (!Player1Locked && direction != 0 && direction != m_previousDirection)
            Cycle(ref m_target, -direction, Player2Joined && Player2Locked ? Hero2 : -1);
        m_previousDirection = direction;

        if (Player2Joined && !Player2Locked)
        {
            if (player2.X != 0 && player2.X != m_previousDirection2)
                Cycle(ref m_target2, -player2.X, Player1Locked ? Hero : -1);
            m_previousDirection2 = player2.X;
        }

        if (!m_demo && input.AdvanceDialogue && !Player1Locked)
            LockPlayer1();
        if (Player2Joined && !Player2Locked && p2Confirm && !m_previousConfirm2)
            LockPlayer2();
        if (m_demo && m_age >= 146 && !Player1Locked)
            LockPlayer1();

        if (Player1Locked && (!Player2Joined || Player2Locked))
        {
            if (m_demo)
            {
                m_playSound?.Invoke(Hero == 0 ? ArcadeSound.SpellCharge : ArcadeSound.FireballImpact, 0.5f);
                m_confirmTicks = 1;
            }
            else
                ChoosingDifficulty = true;
        }
    }

    private void TickDifficulty(GameInput input)
    {
        if (input.Z != 0 && input.Z != m_previousVertical)
        {
            var next = (Difficulty)Math.Clamp((int)Difficulty + input.Z, 0, 2);
            if (next != Difficulty)
            {
                Difficulty = next;
                m_playNavigationSound?.Invoke(ArcadeSound.Swing, 0.5f);
            }
        }
        m_previousVertical = input.Z;
        if (input.AdvanceDialogue)
        {
            m_playSound?.Invoke(Hero == 0 ? ArcadeSound.SpellCharge : ArcadeSound.FireballImpact, 0.5f);
            m_confirmTicks = 1;
        }
    }

    private void LockPlayer1()
    {
        if (Player2Locked && Hero == Hero2)
            Cycle(ref m_target, 1, Hero2);
        Player1Locked = true;
        m_playSound?.Invoke(Hero == 0 ? ArcadeSound.SpellCharge : ArcadeSound.FireballImpact, 0.5f);
    }

    private void LockPlayer2()
    {
        if (Player1Locked && Hero2 == Hero)
            Cycle(ref m_target2, 1, Hero);
        Player2Locked = true;
        m_playSound?.Invoke(Hero2 == 0 ? ArcadeSound.SpellCharge : ArcadeSound.FireballImpact, 0.5f);
    }

    private static void Cycle(ref int target, int delta, int blocked)
    {
        target += delta;
        if (blocked >= 0 && ((target % 3 + 3) % 3) == blocked)
            target += delta;
    }

    private static int NextAvailable(int hero, int taken, bool locked) =>
        locked && hero == taken ? (hero + 1) % 3 : hero == taken ? (hero + 1) % 3 : hero;

    private static void AdvanceOrbit(ref double position, int target)
    {
        position += Math.Clamp(target - position, -1.0 / 60, 1.0 / 60);
        if (Math.Abs(target - position) < 1e-7)
            position = target;
    }

    internal void Draw(PixelScreenData screen, Rgb[] palette, HdDrawLog hdLog = null)
    {
        m_skull.Draw(screen, palette, Brightness);
        if (ChoosingDifficulty)
        {
            DrawDifficulty(screen, hdLog);
            return;
        }

        DrawCarousel(screen, hdLog, m_position, LeftPalmX, Hero, 1);
        if (Player2Joined)
            DrawCarousel(screen, hdLog, m_position2, RightPalmX, Hero2, 2);

        if (!m_demo)
        {
            hdLog?.CaptureHudBaseline(screen);
            Text(screen, "1P", 16, 8, m_gold);
            Text(screen, HeroDefinition.All[Hero].Name, 40, 8, Player1Locked ? m_gold : m_ink);
            if (Player1Locked)
                Text(screen, "READY!", 40, 20, m_gold);
            if (Player2Joined)
            {
                Text(screen, "2P", 216, 8, m_gold);
                Text(screen, HeroDefinition.All[Hero2].Name, 240, 8, Player2Locked ? m_gold : m_ink);
                if (Player2Locked)
                    Text(screen, "READY!", 240, 20, m_gold);
            }
            else
            {
                Text(screen, "2P JOIN", 200, 148, m_gold);
                Text(screen, "PRESS 2", 204, 160, m_ink);
                Text(screen, "R-SHIFT", 204, 172, m_ink);
            }
            Text(screen, "LEFT/RIGHT", 32, 212, m_ink);
            hdLog?.FinishHudMask(screen);
        }
    }

    private void DrawDifficulty(PixelScreenData screen, HdDrawLog hdLog)
    {
        var gold = screen.Palette[m_gold];
        var ink = screen.Palette[m_ink];
        var shadow = screen.Palette[m_shadow];
        for (var i = 0; i < screen.Palette.Length; i++)
        {
            var color = screen.Palette[i];
            screen.Palette[i] = new Rgb((byte)(color.R * 2 / 5), (byte)(color.G * 2 / 5), (byte)(color.B * 2 / 5));
        }
        screen.Palette[m_gold] = gold;
        screen.Palette[m_ink] = ink;
        screen.Palette[m_shadow] = shadow;
        hdLog?.CaptureHudBaseline(screen);
        Text(screen, "SELECT DIFFICULTY", 92, 72, m_gold);
        string[] labels = ["BEGINNER", "NORMAL", "HARD"];
        for (var row = 0; row < labels.Length; row++)
        {
            var selected = row == (int)Difficulty;
            Text(screen, labels[row], 160 - labels[row].Length * 4, 108 + row * 22, selected ? m_gold : m_ink);
            if (selected)
                Text(screen, ">", 112, 108 + row * 22, m_gold);
        }
        Text(screen, "UP/DOWN  CONFIRM  ESC BACK", 56, 196, m_ink);
        hdLog?.FinishHudMask(screen);
    }

    internal readonly record struct CarouselFigure(double Depth, int Hero, int Left, int Top, int Width, int Height, byte Opacity, int Player);

    internal CarouselFigure[] CaptureCarousel()
    {
        var figures = new System.Collections.Generic.List<CarouselFigure>(6);
        CollectCarousel(figures, m_position, LeftPalmX, 1);
        if (Player2Joined)
            CollectCarousel(figures, m_position2, RightPalmX, 2);
        figures.Sort(static (a, b) => a.Depth.CompareTo(b.Depth));
        return figures.ToArray();
    }

    private void DrawCarousel(PixelScreenData screen, HdDrawLog hdLog, double position, int palmX, int selected, int player)
    {
        var figures = new System.Collections.Generic.List<CarouselFigure>(3);
        CollectCarousel(figures, position, palmX, player);
        figures.Sort(static (a, b) => a.Depth.CompareTo(b.Depth));
        foreach (var figure in figures)
        {
            if (hdLog != null && figure.Width > 0 && figure.Height > 0)
            {
                var stamp = new HdSpriteStamp(450 + figure.Hero, figure.Left, figure.Top, figure.Width, figure.Height,
                    figure.Left + figure.Width / 2, figure.Top + figure.Height, false, false,
                    HdAssetKeys.Select(HeroDefinition.All[figure.Hero].MagicKey), figure.Opacity);
                hdLog.Sprites.Add(stamp);
                if (hdLog.HasSpriteOverride(stamp))
                    continue;
            }
            DrawArcadeFigure(screen, figure);
        }
    }

    private void CollectCarousel(System.Collections.Generic.List<CarouselFigure> figures, double position, int palmX, int player)
    {
        for (int i = 0; i < 3; i++)
        {
            double angle = (i - position) * Math.Tau / 3;
            double depth = Math.Cos(angle);
            double x = palmX + 31 * Math.Sin(angle);
            double scale = 0.78 + 0.22 * ((depth + 1) * 0.5);
            int width = (int)Math.Round(74 * scale);
            int height = (int)Math.Round(102 * scale);
            int left = (int)Math.Round(x - width / 2.0);
            int feet = (int)Math.Round(186 + 8 * depth);
            int top = feet - height;
            double distance = (1 - depth) / 2;
            byte opacity = (byte)Math.Round(255 * (1 - 0.55 * distance));
            figures.Add(new CarouselFigure(depth, i, left, top, width, height, opacity, player));
        }
    }

    private void DrawArcadeFigure(PixelScreenData screen, CarouselFigure figure)
    {
        var frame = m_data.Frames[450 + figure.Hero];
        double scale = figure.Height / (double)Math.Max(1, frame.Height);
        int width = (int)Math.Round(frame.Width * scale), height = figure.Height;
        int left = figure.Left + (figure.Width - width) / 2;
        int top = figure.Top;
        screen.BeginTranslucentSprite(figure.Opacity);
        for (int row = 0; row < height; row++)
        {
            int source = (frame.Y + row * frame.Height / height) * m_data.SpriteStride + frame.X + frame.Width - 1;
            for (int col = 0; col < width; col++)
            {
                byte pen = m_data.SpritePens[source - col * frame.Width / width];
                if (pen is > 0 and < 15)
                    screen.SetPixel(left + col, top + row, m_pens[figure.Hero][pen]);
            }
        }
        screen.EndTranslucentSprite();
    }

    private void Text(PixelScreenData screen, string text, int left, int top, byte color)
    {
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
