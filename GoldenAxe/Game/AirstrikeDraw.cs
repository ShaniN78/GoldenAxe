using System;

namespace GoldenAxe;

/// <summary>Classic/HD 2D airstrike: flying-wing silhouette, sweeping shadow, bombs and blasts.</summary>
internal static class AirstrikeDraw
{
    public static void DrawShadow(PixelScreenData screen, Game game, ArcadeRenderer renderer)
    {
        var strike = game.Airstrike;
        if (!strike.Active)
            return;
        var feet = game.ProjectView(strike.ShadowX, strike.ShadowZ, strike.ShadowY);
        var span = SpanPixels(strike);
        DrawWing(screen, feet.X, feet.Y + 2, span, span * 0.38, renderer.AirstrikeShadow, 0.72);
    }

    public static void DrawCraftAndOrdnance(PixelScreenData screen, Game game, ArcadeRenderer renderer)
    {
        var strike = game.Airstrike;
        if (!strike.Active)
            return;

        if (strike.SkyDarkenAmount > 0.02f)
            DarkenSky(screen, strike.SkyDarkenAmount);

        foreach (var bomb in strike.Bombs)
        {
            if (bomb.Falling)
                DrawBomb(screen, game, bomb, renderer);
            if (bomb.Exploding)
                DrawBlast(screen, game, bomb, renderer, strike.Level);
        }

        if (strike.FlightProgress < 1.08f && strike.Tick <= strike.FlightDuration + 4)
            DrawBomber(screen, game, strike, renderer);
    }

    public static (int X, int Y) CombineShake((int X, int Y) magic, Game game)
    {
        var extra = game.Airstrike.SampleShake();
        return (magic.X + extra.X, magic.Y + extra.Y);
    }

    private static void DrawBomber(PixelScreenData screen, Game game, Airstrike strike, ArcadeRenderer renderer)
    {
        var point = game.ProjectView(strike.X, strike.Z, strike.Y);
        var span = SpanPixels(strike);
        DrawContrail(screen, point.X, point.Y, span, renderer);
        DrawWing(screen, point.X, point.Y, span, span * 0.42, renderer.AirstrikeHull, 1);
        DrawWing(screen, point.X, point.Y - 1, span * 0.72, span * 0.22, renderer.AirstrikeAccent, 0.85);
        DrawBanner(screen, point.X, point.Y, span, renderer);
        DrawExhaust(screen, point.X, point.Y, span, strike.Tick, renderer);
    }

    private static void DrawBomb(PixelScreenData screen, Game game, AirstrikeBomb bomb, ArcadeRenderer renderer)
    {
        var point = game.ProjectView(bomb.X, bomb.Z, bomb.Y);
        FillRect(screen, (int)point.X - 2, (int)point.Y - 6, 5, 9, renderer.AirstrikeHull);
        screen.SetPixel((int)point.X, (int)point.Y - 5, renderer.AirstrikeAccent);
        screen.SetPixel((int)point.X - 2, (int)point.Y - 1, renderer.AirstrikeShadow);
        screen.SetPixel((int)point.X + 2, (int)point.Y - 1, renderer.AirstrikeShadow);
        screen.SetPixel((int)point.X, (int)point.Y + 2, renderer.AirstrikeFire);
    }

    private static void DrawBlast(PixelScreenData screen, Game game, AirstrikeBomb bomb, ArcadeRenderer renderer, int level)
    {
        var point = game.ProjectView(bomb.X, bomb.Z, bomb.Ground);
        var life = 1.0 - bomb.ExplosionAge / (double)Airstrike.ExplosionLifetime;
        var radius = (12 + bomb.ExplosionAge * 2.1) * bomb.BlastScale;
        DrawRing(screen, point.X, point.Y, radius, radius * 0.38, renderer.AirstrikeFire);
        DrawRing(screen, point.X, point.Y, radius * 0.62, radius * 0.24, renderer.AirstrikeCore);
        FillDisc(screen, point.X, point.Y - 4, 3 + bomb.ExplosionAge * 0.4 * bomb.BlastScale, renderer.AirstrikeCore);
        if (level >= 3)
            DrawRing(screen, point.X, point.Y + 1, radius * 1.15, radius * 0.28, renderer.AirstrikeAccent);
        _ = life;
    }

    private static void DrawWing(PixelScreenData screen, double cx, double cy, double span, double depth, byte color, double opacity)
    {
        var half = span * 0.5;
        var top = cy - depth * 0.55;
        var bot = cy + depth * 0.45;
        for (var y = (int)Math.Floor(top); y <= (int)Math.Ceiling(bot); y++)
        {
            var v = (y - top) / Math.Max(1, bot - top);
            var width = half * (v < 0.35 ? 0.35 + v * 1.6 : 1.05 - (v - 0.35) * 0.55);
            var left = (int)Math.Round(cx - width);
            var right = (int)Math.Round(cx + width);
            for (var x = left; x <= right; x++)
            {
                if (opacity < 1 && ((x + y) & 1) == 0)
                    continue;
                screen.SetPixel(x, y, color);
            }
        }
        // Nose chevron toward the top of the banner.
        for (var i = 0; i < (int)(depth * 0.35); i++)
        {
            screen.SetPixel((int)cx, (int)(top - i * 0.2), color);
            screen.SetPixel((int)cx - 1, (int)(top + i), color);
            screen.SetPixel((int)cx + 1, (int)(top + i), color);
        }
    }

    private static void DrawBanner(PixelScreenData screen, double cx, double cy, double span, ArcadeRenderer renderer)
    {
        var w = (int)Math.Max(18, span * 0.62);
        var h = 5;
        var left = (int)cx - w / 2;
        var top = (int)cy - 2;
        FillRect(screen, left, top, w, h, renderer.AirstrikeBanner);
        FillRect(screen, left + 1, top + 1, w - 2, h - 2, renderer.AirstrikeBannerInk);
        // Tiny block letters suggesting REMOVE BEFORE FLIGHT without a birthday overlay.
        for (var i = 0; i < 11; i++)
        {
            var x = left + 2 + i * Math.Max(1, (w - 4) / 11);
            screen.SetPixel(x, top + 2, renderer.AirstrikeBanner);
            if (i % 2 == 0)
                screen.SetPixel(x, top + 1, renderer.AirstrikeBanner);
        }
    }

    private static void DrawContrail(PixelScreenData screen, double cx, double cy, double span, ArcadeRenderer renderer)
    {
        var half = span * 0.48;
        for (var i = 1; i <= 10; i++)
        {
            var xL = (int)(cx - half - i * 2);
            var xR = (int)(cx + half + i * 2);
            var y = (int)cy + (i % 2);
            screen.SetPixel(xL, y, renderer.AirstrikeContrail);
            screen.SetPixel(xR, y, renderer.AirstrikeContrail);
        }
    }

    private static void DrawExhaust(PixelScreenData screen, double cx, double cy, double span, int tick, ArcadeRenderer renderer)
    {
        var pulse = tick % 4;
        screen.SetPixel((int)cx - 3, (int)cy + 3, pulse < 2 ? renderer.AirstrikeCyan : renderer.AirstrikeAccent);
        screen.SetPixel((int)cx + 3, (int)cy + 3, pulse < 2 ? renderer.AirstrikeAccent : renderer.AirstrikeCyan);
        screen.SetPixel((int)cx - 3, (int)cy + 4, renderer.AirstrikeCyan);
        screen.SetPixel((int)cx + 3, (int)cy + 4, renderer.AirstrikeAccent);
        _ = span;
    }

    private static void DarkenSky(PixelScreenData screen, float amount)
    {
        var limit = Math.Min(screen.Height, 78);
        var step = amount > 0.25f ? 1 : 2;
        for (var y = 0; y < limit; y += step)
        {
            for (var x = 0; x < screen.Width; x += 2)
            {
                var offset = y * screen.Width + x;
                if (screen.Pixels[offset] != 0)
                    screen.SetPixel(x, y, 0);
            }
        }
    }

    private static void DrawRing(PixelScreenData screen, double cx, double cy, double rx, double ry, byte color)
    {
        var steps = Math.Max(12, (int)(rx * 4));
        for (var i = 0; i < steps; i++)
        {
            var a = i * Math.PI * 2 / steps;
            screen.SetPixel((int)Math.Round(cx + Math.Cos(a) * rx), (int)Math.Round(cy + Math.Sin(a) * ry), color);
        }
    }

    private static void FillDisc(PixelScreenData screen, double cx, double cy, double radius, byte color)
    {
        var r = (int)Math.Ceiling(radius);
        for (var y = -r; y <= r; y++)
        for (var x = -r; x <= r; x++)
            if (x * x + y * y <= radius * radius)
                screen.SetPixel((int)cx + x, (int)cy + y, color);
    }

    private static void FillRect(PixelScreenData screen, int x, int y, int w, int h, byte color)
    {
        for (var yy = 0; yy < h; yy++)
        for (var xx = 0; xx < w; xx++)
            screen.SetPixel(x + xx, y + yy, color);
    }

    private static double SpanPixels(Airstrike strike) =>
        ArcadeData.Width * Airstrike.ViewportWidthFraction * (0.92 + 0.04 * strike.Level);
}
