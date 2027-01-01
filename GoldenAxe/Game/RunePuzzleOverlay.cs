using System;
using System.Linq;

namespace GoldenAxe;

/// <summary>Draws rune chests, prompts and puzzle overlays for classic, HD and Live 3D frames.</summary>
internal static class RunePuzzleOverlay
{
    public static void DrawClassic(PixelScreenData screen, Game game, ArcadeData data, ArcadeRenderer renderer)
    {
        var director = game?.RuneChests;
        if (director?.Chest == null || game.IsCamp)
            return;
        var hd = renderer.HdLog != null;
        if (!director.CombatPaused && renderer.HideLive3DActor == null)
            DrawClassicChest(screen, game, data, director);
        if (!hd && director.PromptVisible)
            DrawClassicPrompt(screen, game, data, director);
        if (!hd && director.CombatPaused)
            DrawClassicPuzzle(screen, game, data, director);
    }

    public static void DrawPresented(Span<int> destination, int width, int height, Game game)
    {
        var director = game?.RuneChests;
        if (director == null || destination.Length < width * height)
            return;
        if (!director.PromptVisible && !director.CombatPaused)
            return;
        var pixels = destination.ToArray();
        DrawPresented(pixels, width, height, game);
        pixels.AsSpan().CopyTo(destination);
    }

    public static void DrawPresented(int[] destination, int width, int height, Game game)
    {
        var director = game?.RuneChests;
        if (director == null || destination == null || destination.Length < width * height)
            return;
        if (!director.PromptVisible && !director.CombatPaused)
            return;

        var canvas = new HdCanvas(destination, width, height);
        if (director.PromptVisible)
            DrawHdPrompt(canvas, width, height, game, director);
        if (director.BirthdayVisible)
            DrawBirthday(canvas, width, height, director);
        else if (director.OverlayOpen)
            DrawHdPuzzle(canvas, width, height, director);
    }

    private static void DrawClassicChest(PixelScreenData screen, Game game, ArcadeData data, RunePuzzleDirector director)
    {
        var chest = director.Chest;
        var ground = game.Ground(chest.X, chest.Z);
        var point = game.ProjectView(chest.X, chest.Z, ground);
        var x = (int)Math.Round(point.X);
        var y = (int)Math.Round(point.Y);
        if (x < -20 || x > ArcadeData.Width + 20)
            return;
        var wood = Nearest(data, 92, 58, 32);
        var gold = Nearest(data, 220, 176, 64);
        var dark = data.Black;
        var dim = chest.Solved;
        Fill(screen, x - 10, y - 12, 20, 12, dim ? dark : wood);
        Fill(screen, x - 10, y - 16, 20, 5, dim ? wood : gold);
        Fill(screen, x - 2, y - 10, 4, 5, gold);
        screen.SetPixel(x - 8, y - 14, gold);
        screen.SetPixel(x + 7, y - 14, gold);
        if (!chest.Solved)
        {
            var pulse = 6 + game.TickCount / 6 % 3;
            for (var i = -pulse; i <= pulse; i++)
            {
                screen.SetPixel(x + i, y + 1, gold);
                if (Math.Abs(i) == pulse)
                    screen.SetPixel(x + i, y, gold);
            }
        }
    }

    private static void DrawClassicPrompt(PixelScreenData screen, Game game, ArcadeData data, RunePuzzleDirector director)
    {
        var chest = director.Chest;
        var point = game.ProjectView(chest.X, chest.Z, game.Ground(chest.X, chest.Z));
        var text = RunePuzzleDirector.Prompt;
        var left = Math.Clamp((int)point.X - text.Length * 4, 2, ArcadeData.Width - text.Length * 8 - 2);
        var top = Math.Clamp((int)point.Y - 36, 18, 180);
        Fill(screen, left - 2, top - 2, text.Length * 8 + 4, 12, data.Black);
        DrawClassicText(screen, data, text, left, top, Nearest(data, 255, 220, 96));
    }

    private static void DrawClassicPuzzle(PixelScreenData screen, Game game, ArcadeData data, RunePuzzleDirector director)
    {
        Fill(screen, 16, 20, 288, 184, data.Black);
        var gold = Nearest(data, 232, 188, 72);
        var ink = data.White;
        if (director.BirthdayVisible)
        {
            DrawClassicText(screen, data, RunePuzzleDirector.BirthdayTitle, 56, 88, gold);
            DrawClassicText(screen, data, "THE CHEST REVEALS ITS TREASURE", 40, 108, ink);
            return;
        }
        if (director.Chest.AreaIndex == 0)
        {
            DrawClassicText(screen, data, "LIGHTS-OUT RUNES", 88, 28, gold);
            DrawClassicText(screen, data, $"MOVES {director.LightsOut.Moves}", 120, 40, ink);
            for (var i = 0; i < 9; i++)
            {
                var cx = 112 + i % 3 * 32;
                var cy = 64 + i / 3 * 32;
                Fill(screen, cx, cy, 24, 24, director.LightsOut.Lit[i] ? gold : Nearest(data, 48, 44, 40));
                if (i == director.LightsOut.Cursor)
                    DrawClassicText(screen, data, "[]", cx + 4, cy + 8, ink);
            }
            DrawClassicText(screen, data, "ATTACK TOGGLE  ATK+JMP RESET", 40, 176, ink);
        }
        else if (director.Chest.AreaIndex == 1)
        {
            DrawClassicText(screen, data, "MASTERMIND LOCK", 96, 28, gold);
            for (var i = 0; i < 4; i++)
            {
                var label = MastermindPuzzle.Names[(int)director.Mastermind.Current[i]];
                DrawClassicText(screen, data, label, 40 + i * 64, 48, i == director.Mastermind.Cursor ? gold : ink);
            }
            for (var row = 0; row < director.Mastermind.History.Count; row++)
            {
                var guess = director.Mastermind.History[row];
                DrawClassicText(screen, data, $"G{guess.Gold} S{guess.Silver}", 40, 68 + row * 12, gold);
            }
            DrawClassicText(screen, data, "L/R SLOT  U/D RUNE  ATK GUESS", 40, 176, ink);
        }
        else
        {
            DrawClassicText(screen, data, "RUNE CONDUIT", 104, 28, gold);
            for (var i = 0; i < 16; i++)
            {
                var cx = 96 + i % 4 * 28;
                var cy = 52 + i / 4 * 28;
                var color = director.Conduit.Powered[i] ? gold : Nearest(data, 56, 52, 48);
                Fill(screen, cx, cy, 22, 22, color);
                if (i == director.Conduit.Cursor)
                    DrawClassicText(screen, data, "+", cx + 6, cy + 6, ink);
            }
            DrawClassicText(screen, data, "ATTACK ROTATES  MAGIC CLOSES", 48, 176, ink);
        }
    }

    private static void DrawHdPrompt(HdCanvas canvas, int width, int height, Game game, RunePuzzleDirector director)
    {
        var chest = director.Chest;
        var point = game.ProjectView(chest.X, chest.Z, game.Ground(chest.X, chest.Z));
        var sx = (int)(point.X * width / ArcadeData.Width);
        var sy = (int)(point.Y * height / ArcadeData.Height) - 70;
        var label = RunePuzzleDirector.Prompt;
        var tw = canvas.Measure(label, 3);
        canvas.FillRect(sx - tw / 2 - 16, sy - 28, tw + 32, 40, 12, 10, 8, 220);
        canvas.FrameRect(sx - tw / 2 - 16, sy - 28, tw + 32, 40, 232, 188, 72);
        canvas.Text(label, sx - tw / 2, sy - 16, 3, 255, 230, 150);
    }

    private static void DrawHdPuzzle(HdCanvas canvas, int width, int height, RunePuzzleDirector director)
    {
        canvas.FillRect(0, 0, width, height, 6, 5, 8, 180);
        var left = (int)(width * 0.12f);
        var top = (int)(height * 0.08f);
        var panelW = (int)(width * 0.76f);
        var panelH = (int)(height * 0.84f);
        canvas.FillRect(left, top, panelW, panelH, 28, 24, 22);
        canvas.FrameRect(left, top, panelW, panelH, 214, 168, 64, 4);

        if (director.Chest.AreaIndex == 0)
            DrawLightsOut(canvas, left, top, panelW, director);
        else if (director.Chest.AreaIndex == 1)
            DrawMastermind(canvas, left, top, panelW, director);
        else
            DrawConduit(canvas, left, top, panelW, director);

        canvas.Text("ARROWS / WASD / D-PAD MOVE    ATTACK OR JUMP CONFIRM    MAGIC OR ESC CLOSE",
            left + 28, top + panelH - 36, 2, 210, 196, 160);
        if (!string.IsNullOrEmpty(director.Status))
            canvas.Text(director.Status, left + 28, top + panelH - 64, 2, 255, 220, 120);
    }

    private static void DrawLightsOut(HdCanvas canvas, int left, int top, int panelW, RunePuzzleDirector director)
    {
        canvas.Text("STAGE 1  ·  LIGHTS-OUT RUNES", left + 32, top + 28, 4, 255, 214, 96);
        canvas.Text($"MOVES {director.LightsOut.Moves}    ATTACK+JUMP RESETS", left + 32, top + 64, 2, 214, 196, 150);
        const int size = 92;
        var originX = left + panelW / 2 - size * 3 / 2 - 12;
        var originY = top + 130;
        for (var i = 0; i < 9; i++)
        {
            var x = originX + i % 3 * (size + 12);
            var y = originY + i / 3 * (size + 12);
            if (director.LightsOut.Lit[i])
                canvas.FillRect(x, y, size, size, 232, 186, 64);
            else
                canvas.FillRect(x, y, size, size, 52, 46, 40);
            if (i == director.LightsOut.Cursor)
                canvas.FrameRect(x, y, size, size, 255, 236, 170, 4);
            canvas.Text(director.LightsOut.Lit[i] ? "*" : "+", x + 34, y + 32, 4,
                director.LightsOut.Lit[i] ? 48 : 160, director.LightsOut.Lit[i] ? 28 : 140, director.LightsOut.Lit[i] ? 8 : 90);
        }
    }

    private static void DrawMastermind(HdCanvas canvas, int left, int top, int panelW, RunePuzzleDirector director)
    {
        canvas.Text("STAGE 2  ·  MASTERMIND LOCK", left + 32, top + 28, 4, 255, 214, 96);
        canvas.Text($"ATTEMPTS {director.Mastermind.History.Count}/{MastermindPuzzle.MaxAttempts}    FOUR UNIQUE RUNES",
            left + 32, top + 64, 2, 214, 196, 150);
        int[][] colors =
        [
            [220, 64, 48], [72, 148, 230], [214, 168, 64], [72, 176, 96], [156, 92, 210]
        ];
        for (var i = 0; i < 4; i++)
        {
            var rune = director.Mastermind.Current[i];
            var x = left + 70 + i * 150;
            var y = top + 120;
            var c = colors[(int)rune];
            canvas.FillRect(x, y, 120, 110, c[0], c[1], c[2]);
            if (i == director.Mastermind.Cursor)
                canvas.FrameRect(x, y, 120, 110, 255, 255, 255, 4);
            canvas.Text(MastermindPuzzle.Symbols[(int)rune], x + 46, y + 28, 4, 255, 255, 255);
            canvas.Text(MastermindPuzzle.Names[(int)rune], x + 16, y + 78, 2, 255, 255, 255);
        }
        canvas.Text("FLAME red    FROST blue    EARTH gold    WIND green    VOID violet",
            left + 36, top + 246, 2, 220, 200, 150);

        for (var row = 0; row < director.Mastermind.History.Count; row++)
        {
            var guess = director.Mastermind.History[row];
            var y = top + 290 + row * 42;
            for (var i = 0; i < 4; i++)
            {
                var c = colors[(int)guess.Runes[i]];
                canvas.FillCircle(left + 70 + i * 36, y, 14, c[0], c[1], c[2]);
            }
            for (var g = 0; g < guess.Gold; g++)
                canvas.FillCircle(left + 240 + g * 28, y, 10, 232, 188, 64);
            for (var s = 0; s < guess.Silver; s++)
                canvas.FillCircle(left + 240 + (guess.Gold + s) * 28, y, 10, 196, 200, 208);
            canvas.Text($"GOLD {guess.Gold}   SILVER {guess.Silver}", left + 370, y - 8, 2, 230, 220, 190);
        }
    }

    private static void DrawConduit(HdCanvas canvas, int left, int top, int panelW, RunePuzzleDirector director)
    {
        canvas.Text("STAGE 3  ·  RUNE CONDUIT", left + 32, top + 28, 4, 255, 214, 96);
        canvas.Text("ROTATE TILES TO CARRY POWER FROM SOURCE TO THE ROYAL SEAL", left + 32, top + 64, 2, 214, 196, 150);
        var puzzle = director.Conduit;
        const int size = 78;
        var originX = left + panelW / 2 - size * 2 - 18;
        var originY = top + 140;
        canvas.Text("SOURCE", originX - 86, originY + puzzle.SourceRow * (size + 10) + 30, 2, 255, 210, 90);
        canvas.Text("SEAL", originX + 4 * (size + 10) + 8, originY + puzzle.SealRow * (size + 10) + 30, 2, 255, 210, 90);
        for (var i = 0; i < 16; i++)
        {
            var x = originX + i % 4 * (size + 10);
            var y = originY + i / 4 * (size + 10);
            if (puzzle.Powered[i])
                canvas.FillRect(x, y, size, size, 92, 68, 28);
            else
                canvas.FillRect(x, y, size, size, 46, 42, 38);
            DrawConduitArms(canvas, x, y, size, puzzle.Tiles[i], puzzle.Powered[i]);
            if (i == puzzle.Cursor)
                canvas.FrameRect(x, y, size, size, 255, 236, 170, 4);
        }
    }

    private static void DrawConduitArms(HdCanvas canvas, int x, int y, int size, byte mask, bool powered)
    {
        var cx = x + size / 2;
        var cy = y + size / 2;
        int r = powered ? 255 : 120, g = powered ? 208 : 108, b = powered ? 72 : 88;
        if ((mask & ConduitPuzzle.North) != 0) canvas.FillRect(cx - 5, y + 8, 10, cy - (y + 8), r, g, b);
        if ((mask & ConduitPuzzle.South) != 0) canvas.FillRect(cx - 5, cy, 10, y + size - 8 - cy, r, g, b);
        if ((mask & ConduitPuzzle.West) != 0) canvas.FillRect(x + 8, cy - 5, cx - (x + 8), 10, r, g, b);
        if ((mask & ConduitPuzzle.East) != 0) canvas.FillRect(cx, cy - 5, x + size - 8 - cx, 10, r, g, b);
        canvas.FillCircle(cx, cy, 8, r, g, b);
    }

    private static void DrawBirthday(HdCanvas canvas, int width, int height, RunePuzzleDirector director)
    {
        canvas.FillRect(0, 0, width, height, 8, 4, 2, 170);
        var rng = new Random(director.CelebrateTick * 17 + 3);
        for (var i = 0; i < 80; i++)
        {
            var x = rng.Next(width);
            var y = (rng.Next(height) + director.CelebrateTick * (3 + i % 5)) % height;
            if (i % 3 == 0) canvas.FillCircle(x, y, 3 + i % 4, 255, 214, 72);
            else if (i % 3 == 1) canvas.FillCircle(x, y, 3 + i % 4, 255, 96, 72);
            else canvas.FillCircle(x, y, 3 + i % 4, 255, 244, 180);
        }
        for (var burst = 0; burst < 5; burst++)
        {
            var cx = (int)(width * (0.18f + burst * 0.16f));
            var cy = (int)(height * (0.22f + 0.04f * (burst % 2)));
            var radius = 18 + (director.CelebrateTick * 3 + burst * 11) % 70;
            canvas.StrokeCircle(cx, cy, radius, 255, 220, 96);
        }

        var left = (int)(width * 0.12f);
        var top = (int)(height * 0.34f);
        var bannerW = (int)(width * 0.76f);
        var bannerH = (int)(height * 0.32f);
        canvas.FillRect(left, top, bannerW, bannerH, 92, 58, 16);
        canvas.FrameRect(left, top, bannerW, bannerH, 255, 214, 96, 6);
        var title = RunePuzzleDirector.BirthdayTitle;
        var tw = canvas.Measure(title, 6);
        canvas.Text(title, left + (bannerW - tw) / 2, top + bannerH / 2 - 36, 6, 255, 226, 120);
        var sub = RunePuzzleDirector.BirthdaySubtitle;
        var sw = canvas.Measure(sub, 3);
        canvas.Text(sub, left + (bannerW - sw) / 2, top + bannerH / 2 + 16, 3, 255, 236, 190);
        if (director.CelebrateTick >= RunePuzzleDirector.BirthdayBeatTicks)
            canvas.Text("ATTACK / JUMP / ESC TO CONTINUE", left + bannerW / 2 - 180, top + bannerH - 36, 2, 255, 230, 170);
    }

    private static void Fill(PixelScreenData screen, int left, int top, int width, int height, byte color)
    {
        for (var y = top; y < top + height; y++)
        for (var x = left; x < left + width; x++)
            screen.SetPixel(x, y, color);
    }

    private static void DrawClassicText(PixelScreenData screen, ArcadeData data, string text, int left, int top, byte color)
    {
        for (var i = 0; i < text.Length; i++)
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
        {
            var code = text[i];
            if (code < 0 || code > 255)
                continue;
            var pen = data.TilePens[(code / 128 * 8 + y) * data.TileStride + code % 128 * 8 + x];
            if (pen != 0)
                screen.SetPixel(left + i * 8 + x, top + y, pen == 2 ? data.Black : color);
        }
    }

    private static byte Nearest(ArcadeData data, int red, int green, int blue) =>
        (byte)Enumerable.Range(0, data.StaticPaletteCount)
            .OrderBy(i => Math.Pow(data.Palette[i].R - red, 2) + Math.Pow(data.Palette[i].G - green, 2) + Math.Pow(data.Palette[i].B - blue, 2))
            .First();

    private sealed class HdCanvas
    {
        private readonly int[] m_pixels;
        private readonly int m_width;
        private readonly int m_height;

        public HdCanvas(int[] pixels, int width, int height)
        {
            m_pixels = pixels;
            m_width = width;
            m_height = height;
        }

        public int Measure(string text, int scale) => text.Length * 6 * scale;

        public void FillRect(int x, int y, int w, int h, int r, int g, int b, int a = 255)
        {
            for (var py = y; py < y + h; py++)
            for (var px = x; px < x + w; px++)
                Blend(px, py, r, g, b, a);
        }

        public void FrameRect(int x, int y, int w, int h, int r, int g, int b, int thickness = 2)
        {
            FillRect(x, y, w, thickness, r, g, b);
            FillRect(x, y + h - thickness, w, thickness, r, g, b);
            FillRect(x, y, thickness, h, r, g, b);
            FillRect(x + w - thickness, y, thickness, h, r, g, b);
        }

        public void FillCircle(int cx, int cy, int radius, int r, int g, int b)
        {
            for (var y = -radius; y <= radius; y++)
            for (var x = -radius; x <= radius; x++)
                if (x * x + y * y <= radius * radius)
                    Blend(cx + x, cy + y, r, g, b, 255);
        }

        public void StrokeCircle(int cx, int cy, int radius, int r, int g, int b)
        {
            for (var y = -radius; y <= radius; y++)
            for (var x = -radius; x <= radius; x++)
            {
                var d = x * x + y * y;
                if (d <= radius * radius && d >= (radius - 2) * (radius - 2))
                    Blend(cx + x, cy + y, r, g, b, 200);
            }
        }

        public void Text(string text, int x, int y, int scale, int r, int g, int b)
        {
            for (var i = 0; i < text.Length; i++)
                DrawGlyph(text[i], x + i * 6 * scale, y, scale, r, g, b);
        }

        private void DrawGlyph(char ch, int x, int y, int scale, int r, int g, int b)
        {
            var glyph = Glyph(ch);
            for (var row = 0; row < 7; row++)
            for (var col = 0; col < 5; col++)
            {
                if ((glyph[row] & (1 << (4 - col))) == 0)
                    continue;
                FillRect(x + col * scale, y + row * scale, scale, scale, r, g, b);
            }
        }

        private void Blend(int x, int y, int r, int g, int b, int a)
        {
            if ((uint)x >= m_width || (uint)y >= m_height)
                return;
            var i = y * m_width + x;
            if (a >= 250)
            {
                m_pixels[i] = b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
                return;
            }
            var dest = m_pixels[i];
            var inv = 255 - a;
            var nb = ((dest & 255) * inv + b * a) / 255;
            var ng = (((dest >> 8) & 255) * inv + g * a) / 255;
            var nr = (((dest >> 16) & 255) * inv + r * a) / 255;
            m_pixels[i] = nb | (ng << 8) | (nr << 16) | unchecked((int)0xff000000);
        }

        private static byte[] Glyph(char ch) => ch switch
        {
            'A' => [0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
            'B' => [0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E],
            'C' => [0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E],
            'D' => [0x1E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x1E],
            'E' => [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F],
            'F' => [0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10],
            'G' => [0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0E],
            'H' => [0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11],
            'I' => [0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E],
            'J' => [0x01, 0x01, 0x01, 0x01, 0x11, 0x11, 0x0E],
            'K' => [0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11],
            'L' => [0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F],
            'M' => [0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11],
            'N' => [0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11],
            'O' => [0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
            'P' => [0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10],
            'Q' => [0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D],
            'R' => [0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11],
            'S' => [0x0E, 0x11, 0x10, 0x0E, 0x01, 0x11, 0x0E],
            'T' => [0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04],
            'U' => [0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E],
            'V' => [0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04],
            'W' => [0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11],
            'X' => [0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11],
            'Y' => [0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04],
            'Z' => [0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F],
            'a' => [0x00, 0x00, 0x0E, 0x01, 0x0F, 0x11, 0x0F],
            'b' => [0x10, 0x10, 0x1E, 0x11, 0x11, 0x11, 0x1E],
            'c' => [0x00, 0x00, 0x0E, 0x11, 0x10, 0x11, 0x0E],
            'd' => [0x01, 0x01, 0x0F, 0x11, 0x11, 0x11, 0x0F],
            'e' => [0x00, 0x00, 0x0E, 0x11, 0x1F, 0x10, 0x0E],
            'f' => [0x06, 0x08, 0x1C, 0x08, 0x08, 0x08, 0x08],
            'g' => [0x00, 0x0F, 0x11, 0x11, 0x0F, 0x01, 0x0E],
            'h' => [0x10, 0x10, 0x1E, 0x11, 0x11, 0x11, 0x11],
            'i' => [0x04, 0x00, 0x0C, 0x04, 0x04, 0x04, 0x0E],
            'j' => [0x02, 0x00, 0x06, 0x02, 0x02, 0x12, 0x0C],
            'k' => [0x10, 0x10, 0x12, 0x14, 0x18, 0x14, 0x12],
            'l' => [0x0C, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E],
            'm' => [0x00, 0x00, 0x1A, 0x15, 0x15, 0x15, 0x15],
            'n' => [0x00, 0x00, 0x1E, 0x11, 0x11, 0x11, 0x11],
            'o' => [0x00, 0x00, 0x0E, 0x11, 0x11, 0x11, 0x0E],
            'p' => [0x00, 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10],
            'q' => [0x00, 0x0F, 0x11, 0x11, 0x0F, 0x01, 0x01],
            'r' => [0x00, 0x00, 0x16, 0x19, 0x10, 0x10, 0x10],
            's' => [0x00, 0x00, 0x0F, 0x10, 0x0E, 0x01, 0x1E],
            't' => [0x08, 0x08, 0x1C, 0x08, 0x08, 0x09, 0x06],
            'u' => [0x00, 0x00, 0x11, 0x11, 0x11, 0x13, 0x0D],
            'v' => [0x00, 0x00, 0x11, 0x11, 0x11, 0x0A, 0x04],
            'w' => [0x00, 0x00, 0x11, 0x11, 0x15, 0x15, 0x0A],
            'x' => [0x00, 0x00, 0x11, 0x0A, 0x04, 0x0A, 0x11],
            'y' => [0x00, 0x11, 0x11, 0x11, 0x0F, 0x01, 0x0E],
            'z' => [0x00, 0x00, 0x1F, 0x02, 0x04, 0x08, 0x1F],
            '0' => [0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E],
            '1' => [0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E],
            '2' => [0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F],
            '3' => [0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E],
            '4' => [0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02],
            '5' => [0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E],
            '6' => [0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E],
            '7' => [0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08],
            '8' => [0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E],
            '9' => [0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C],
            '!' => [0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04],
            '/' => [0x01, 0x02, 0x04, 0x04, 0x08, 0x10, 0x10],
            '-' => [0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00],
            '+' => [0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00],
            '*' => [0x00, 0x15, 0x0E, 0x1F, 0x0E, 0x15, 0x00],
            '.' => [0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C],
            ',' => [0x00, 0x00, 0x00, 0x00, 0x04, 0x04, 0x08],
            ':' => [0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00],
            '[' => [0x0E, 0x08, 0x08, 0x08, 0x08, 0x08, 0x0E],
            ']' => [0x0E, 0x02, 0x02, 0x02, 0x02, 0x02, 0x0E],
            '·' => [0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00],
            '▲' => [0x04, 0x0E, 0x1F, 0x04, 0x04, 0x04, 0x00],
            '◆' => [0x04, 0x0E, 0x1F, 0x0E, 0x04, 0x00, 0x00],
            '■' => [0x00, 0x1F, 0x1F, 0x1F, 0x1F, 0x1F, 0x00],
            '●' => [0x00, 0x0E, 0x1F, 0x1F, 0x1F, 0x0E, 0x00],
            '✦' => [0x04, 0x04, 0x1F, 0x0E, 0x1F, 0x04, 0x04],
            _ => [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]
        };
    }
}
