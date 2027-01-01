using System;
using System.Linq;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace GoldenAxe;

/// <summary>Draws rune chests, prompts and puzzle overlays for classic, HD and Live 3D frames.</summary>
internal static class RunePuzzleOverlay
{
    public static int RowBytes(int pixelWidth) => checked(pixelWidth * 4);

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
        if (director == null || width < 1 || height < 1 || destination.Length != width * height)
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
        if (director == null || destination == null || width < 1 || height < 1 ||
            destination.Length != width * height)
            return;
        if (!director.PromptVisible && !director.CombatPaused)
            return;

        var handle = GCHandle.Alloc(destination, GCHandleType.Pinned);
        try
        {
            using var bitmap = new SKBitmap();
            bitmap.InstallPixels(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul),
                handle.AddrOfPinnedObject(), RowBytes(width));
            using var canvas = new SKCanvas(bitmap);
            if (director.PromptVisible)
                DrawHdPrompt(canvas, width, height, game, director);
            if (director.BirthdayVisible)
                DrawBirthday(canvas, width, height, director);
            else if (director.OverlayOpen)
                DrawHdPuzzle(canvas, width, height, director);
        }
        finally
        {
            handle.Free();
        }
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
        var opened = chest.Solved && game.RuneChests.LidPhase != RuneChestLidPhase.Closed;
        if (opened)
        {
            Fill(screen, x - 3, y - 4, 6, 4, wood);
            Fill(screen, x - 2, y - 3, 4, 2, gold);
            Fill(screen, x - 3, y - 8, 6, 3, wood);
            screen.SetPixel(x - 2, y - 8, gold);
            screen.SetPixel(x + 1, y - 8, gold);
        }
        else
        {
            Fill(screen, x - 3, y - 4, 6, 4, wood);
            Fill(screen, x - 3, y - 6, 6, 2, gold);
            Fill(screen, x - 1, y - 3, 2, 2, gold);
            screen.SetPixel(x - 2, y - 5, gold);
            screen.SetPixel(x + 1, y - 5, gold);
        }
        if (!chest.Solved)
        {
            var pulse = RunePuzzleDirector.ClassicShimmerRadius + game.TickCount / 6 % 2;
            for (var i = -pulse; i <= pulse; i++)
            {
                screen.SetPixel(x + i, y + 1, gold);
                if (Math.Abs(i) == pulse)
                    screen.SetPixel(x + i, y, gold);
            }
        }
        else
        {
            screen.SetPixel(x, y - 2, gold);
        }
    }

    private static void DrawClassicPrompt(PixelScreenData screen, Game game, ArcadeData data, RunePuzzleDirector director)
    {
        var chest = director.Chest;
        var point = game.ProjectView(chest.X, chest.Z, game.Ground(chest.X, chest.Z));
        var text = RunePuzzleDirector.Prompt;
        var left = Math.Clamp((int)point.X - text.Length * 4, 2, ArcadeData.Width - text.Length * 8 - 2);
        var top = Math.Clamp((int)point.Y - RunePuzzleDirector.ClassicPromptLift, 18, 180);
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

    private static void DrawHdPrompt(SKCanvas canvas, int width, int height, Game game, RunePuzzleDirector director)
    {
        var chest = director.Chest;
        var point = game.ProjectView(chest.X, chest.Z, game.Ground(chest.X, chest.Z));
        var sx = (float)point.X * width / ArcadeData.Width;
        var sy = (float)point.Y * height / ArcadeData.Height - RunePuzzleDirector.HdPromptLift;
        using var fill = new SKPaint { Color = new SKColor(12, 10, 8, 220), IsAntialias = true };
        using var gold = new SKPaint { Color = new SKColor(232, 188, 72), IsAntialias = true };
        using var text = TextPaint(22, new SKColor(255, 230, 150));
        var label = RunePuzzleDirector.Prompt;
        var tw = text.MeasureText(label);
        var rect = new SKRect(sx - tw / 2 - 16, sy - 28, sx + tw / 2 + 16, sy + 10);
        canvas.DrawRoundRect(rect, 8, 8, fill);
        canvas.DrawRoundRect(rect, 8, 8, Stroke(gold));
        canvas.DrawText(label, sx - tw / 2, sy, text);
    }

    private static void DrawHdPuzzle(SKCanvas canvas, int width, int height, RunePuzzleDirector director)
    {
        using var dim = new SKPaint { Color = new SKColor(6, 5, 8, 180) };
        canvas.DrawRect(0, 0, width, height, dim);
        var panel = new SKRect(width * 0.12f, height * 0.08f, width * 0.88f, height * 0.92f);
        using var stone = new SKPaint { Color = new SKColor(28, 24, 22), IsAntialias = true };
        using var gold = new SKPaint { Color = new SKColor(214, 168, 64), IsAntialias = true };
        canvas.DrawRoundRect(panel, 18, 18, stone);
        canvas.DrawRoundRect(panel, 18, 18, Stroke(gold, 4));

        if (director.Chest.AreaIndex == 0)
            DrawLightsOut(canvas, panel, director);
        else if (director.Chest.AreaIndex == 1)
            DrawMastermind(canvas, panel, director);
        else
            DrawConduit(canvas, panel, director);

        using var hint = TextPaint(18, new SKColor(210, 196, 160));
        canvas.DrawText("ARROWS / WASD / D-PAD MOVE    ATTACK OR JUMP CONFIRM    MAGIC OR ESC CLOSE",
            panel.Left + 28, panel.Bottom - 24, hint);
        if (!string.IsNullOrEmpty(director.Status))
        {
            using var status = TextPaint(20, new SKColor(255, 220, 120));
            canvas.DrawText(director.Status, panel.Left + 28, panel.Bottom - 52, status);
        }
    }

    private static void DrawLightsOut(SKCanvas canvas, SKRect panel, RunePuzzleDirector director)
    {
        DrawTitle(canvas, panel, "STAGE 1  ·  LIGHTS-OUT RUNES", $"MOVES {director.LightsOut.Moves}    ATTACK+JUMP RESETS");
        var size = 92f;
        var originX = panel.MidX - size * 1.5f - 12;
        var originY = panel.Top + 130;
        using var lit = new SKPaint { Color = new SKColor(232, 186, 64), IsAntialias = true };
        using var dark = new SKPaint { Color = new SKColor(52, 46, 40), IsAntialias = true };
        using var cursor = Stroke(new SKPaint { Color = new SKColor(255, 236, 170), IsAntialias = true }, 4);
        for (var i = 0; i < 9; i++)
        {
            var r = new SKRect(originX + i % 3 * (size + 12), originY + i / 3 * (size + 12),
                originX + i % 3 * (size + 12) + size, originY + i / 3 * (size + 12) + size);
            canvas.DrawRoundRect(r, 10, 10, director.LightsOut.Lit[i] ? lit : dark);
            if (i == director.LightsOut.Cursor)
                canvas.DrawRoundRect(r, 10, 10, cursor);
            using var mark = TextPaint(28, director.LightsOut.Lit[i] ? new SKColor(48, 28, 8) : new SKColor(160, 140, 90));
            canvas.DrawText(director.LightsOut.Lit[i] ? "✦" : "✧", r.MidX - 12, r.MidY + 10, mark);
        }
    }

    private static void DrawMastermind(SKCanvas canvas, SKRect panel, RunePuzzleDirector director)
    {
        DrawTitle(canvas, panel, "STAGE 2  ·  MASTERMIND LOCK",
            $"ATTEMPTS {director.Mastermind.History.Count}/{MastermindPuzzle.MaxAttempts}    FOUR UNIQUE RUNES");
        var colors = new[]
        {
            new SKColor(220, 64, 48), new SKColor(72, 148, 230), new SKColor(214, 168, 64),
            new SKColor(72, 176, 96), new SKColor(156, 92, 210)
        };
        for (var i = 0; i < 4; i++)
        {
            var rune = director.Mastermind.Current[i];
            var r = new SKRect(panel.Left + 70 + i * 150, panel.Top + 120, panel.Left + 190 + i * 150, panel.Top + 230);
            using var fill = new SKPaint { Color = colors[(int)rune], IsAntialias = true };
            canvas.DrawRoundRect(r, 12, 12, fill);
            if (i == director.Mastermind.Cursor)
                canvas.DrawRoundRect(r, 12, 12, Stroke(new SKPaint { Color = SKColors.White, IsAntialias = true }, 4));
            using var name = TextPaint(20, SKColors.White);
            canvas.DrawText(MastermindPuzzle.Names[(int)rune], r.Left + 16, r.Bottom - 16, name);
            using var symbol = TextPaint(36, SKColors.White);
            canvas.DrawText(MastermindPuzzle.Symbols[(int)rune], r.MidX - 14, r.MidY + 6, symbol);
        }

        using var legend = TextPaint(16, new SKColor(220, 200, 150));
        canvas.DrawText("FLAME ▲ red    FROST ◆ blue    EARTH ■ gold    WIND ● green    VOID ✦ violet",
            panel.Left + 36, panel.Top + 258, legend);

        for (var row = 0; row < director.Mastermind.History.Count; row++)
        {
            var guess = director.Mastermind.History[row];
            var y = panel.Top + 290 + row * 42;
            for (var i = 0; i < 4; i++)
            {
                using var fill = new SKPaint { Color = colors[(int)guess.Runes[i]], IsAntialias = true };
                canvas.DrawCircle(panel.Left + 70 + i * 36, y, 14, fill);
            }
            for (var g = 0; g < guess.Gold; g++)
            {
                using var gem = new SKPaint { Color = new SKColor(232, 188, 64), IsAntialias = true };
                canvas.DrawCircle(panel.Left + 240 + g * 28, y, 10, gem);
            }
            for (var s = 0; s < guess.Silver; s++)
            {
                using var gem = new SKPaint { Color = new SKColor(196, 200, 208), IsAntialias = true };
                canvas.DrawCircle(panel.Left + 240 + (guess.Gold + s) * 28, y, 10, gem);
            }
            using var label = TextPaint(16, new SKColor(230, 220, 190));
            canvas.DrawText($"GOLD {guess.Gold}   SILVER {guess.Silver}", panel.Left + 370, y + 6, label);
        }
    }

    private static void DrawConduit(SKCanvas canvas, SKRect panel, RunePuzzleDirector director)
    {
        DrawTitle(canvas, panel, "STAGE 3  ·  RUNE CONDUIT", "ROTATE TILES TO CARRY POWER FROM SOURCE TO THE ROYAL SEAL");
        var puzzle = director.Conduit;
        var size = 78f;
        var originX = panel.MidX - size * 2 - 18;
        var originY = panel.Top + 140;
        using var source = TextPaint(18, new SKColor(255, 210, 90));
        canvas.DrawText("SOURCE", originX - 86, originY + puzzle.SourceRow * (size + 10) + 46, source);
        canvas.DrawText("SEAL", originX + 4 * (size + 10) + 8, originY + puzzle.SealRow * (size + 10) + 46, source);

        for (var i = 0; i < 16; i++)
        {
            var x = originX + i % 4 * (size + 10);
            var y = originY + i / 4 * (size + 10);
            var r = new SKRect(x, y, x + size, y + size);
            using var fill = new SKPaint
            {
                Color = puzzle.Powered[i] ? new SKColor(92, 68, 28) : new SKColor(46, 42, 38),
                IsAntialias = true
            };
            canvas.DrawRoundRect(r, 8, 8, fill);
            DrawConduitArms(canvas, r, puzzle.Tiles[i], puzzle.Powered[i]);
            if (i == puzzle.Cursor)
                canvas.DrawRoundRect(r, 8, 8, Stroke(new SKPaint { Color = new SKColor(255, 236, 170), IsAntialias = true }, 4));
        }
    }

    private static void DrawConduitArms(SKCanvas canvas, SKRect r, byte mask, bool powered)
    {
        using var paint = new SKPaint
        {
            Color = powered ? new SKColor(255, 208, 72) : new SKColor(120, 108, 88),
            StrokeWidth = 10,
            IsAntialias = true,
            StrokeCap = SKStrokeCap.Round
        };
        var cx = r.MidX;
        var cy = r.MidY;
        if ((mask & ConduitPuzzle.North) != 0) canvas.DrawLine(cx, cy, cx, r.Top + 8, paint);
        if ((mask & ConduitPuzzle.East) != 0) canvas.DrawLine(cx, cy, r.Right - 8, cy, paint);
        if ((mask & ConduitPuzzle.South) != 0) canvas.DrawLine(cx, cy, cx, r.Bottom - 8, paint);
        if ((mask & ConduitPuzzle.West) != 0) canvas.DrawLine(cx, cy, r.Left + 8, cy, paint);
        canvas.DrawCircle(cx, cy, 8, paint);
    }

    private static void DrawBirthday(SKCanvas canvas, int width, int height, RunePuzzleDirector director)
    {
        using var dim = new SKPaint { Color = new SKColor(8, 4, 2, 170) };
        canvas.DrawRect(0, 0, width, height, dim);
        var rng = new Random(director.CelebrateTick * 17 + 3);
        for (var i = 0; i < 80; i++)
        {
            var x = rng.Next(width);
            var y = (rng.Next(height) + director.CelebrateTick * (3 + i % 5)) % height;
            using var confetti = new SKPaint
            {
                Color = (i % 3) switch
                {
                    0 => new SKColor(255, 214, 72),
                    1 => new SKColor(255, 96, 72),
                    _ => new SKColor(255, 244, 180)
                },
                IsAntialias = true
            };
            canvas.DrawCircle(x, y, 3 + i % 4, confetti);
        }
        for (var burst = 0; burst < 5; burst++)
        {
            var cx = width * (0.18f + burst * 0.16f);
            var cy = height * (0.22f + 0.04f * (burst % 2));
            var radius = 18 + (director.CelebrateTick * 3 + burst * 11) % 70;
            using var spark = new SKPaint
            {
                Color = new SKColor(255, 220, 96, 180),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 3
            };
            canvas.DrawCircle(cx, cy, radius, spark);
        }

        var banner = new SKRect(width * 0.12f, height * 0.34f, width * 0.88f, height * 0.66f);
        using var goldFill = new SKPaint { Color = new SKColor(92, 58, 16), IsAntialias = true };
        using var goldEdge = Stroke(new SKPaint { Color = new SKColor(255, 214, 96), IsAntialias = true }, 6);
        canvas.DrawRoundRect(banner, 20, 20, goldFill);
        canvas.DrawRoundRect(banner, 20, 20, goldEdge);
        using var title = TextPaint(64, new SKColor(255, 226, 120));
        title.FakeBoldText = true;
        var tw = title.MeasureText(RunePuzzleDirector.BirthdayTitle);
        canvas.DrawText(RunePuzzleDirector.BirthdayTitle, banner.MidX - tw / 2, banner.MidY - 8, title);
        using var sub = TextPaint(24, new SKColor(255, 236, 190));
        var sw = sub.MeasureText(RunePuzzleDirector.BirthdaySubtitle);
        canvas.DrawText(RunePuzzleDirector.BirthdaySubtitle, banner.MidX - sw / 2, banner.MidY + 36, sub);
        if (director.CelebrateTick >= RunePuzzleDirector.BirthdayBeatTicks)
        {
            using var hint = TextPaint(18, new SKColor(255, 230, 170));
            canvas.DrawText("ATTACK / JUMP / ESC TO CONTINUE", banner.MidX - 160, banner.Bottom - 18, hint);
        }
    }

    private static void DrawTitle(SKCanvas canvas, SKRect panel, string title, string subtitle)
    {
        using var t = TextPaint(32, new SKColor(255, 214, 96));
        t.FakeBoldText = true;
        canvas.DrawText(title, panel.Left + 32, panel.Top + 52, t);
        using var s = TextPaint(18, new SKColor(214, 196, 150));
        canvas.DrawText(subtitle, panel.Left + 32, panel.Top + 82, s);
    }

    private static SKPaint TextPaint(float size, SKColor color) => new()
    {
        Color = color,
        TextSize = size,
        IsAntialias = true,
        Typeface = SKTypeface.FromFamilyName("DejaVu Sans") ?? SKTypeface.Default
    };

    private static SKPaint Stroke(SKPaint paint, float width = 2)
    {
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = width;
        return paint;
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
}
