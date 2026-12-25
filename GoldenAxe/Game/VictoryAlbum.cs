using System;

namespace GoldenAxe;

/// <summary>Keeps one character-focused photograph from each area of this campaign.</summary>
internal sealed class VictoryAlbum
{
    private const int Width = 92, Height = 68;
    private readonly int[][] m_photos = new int[ArcadeData.AreaCount][];
    private readonly int[] m_scores = new int[ArcadeData.AreaCount];
    private readonly int[] m_frame = new int[ArcadeData.Width * ArcadeData.Height];
    private readonly (int X, int Y, double Angle)[] m_places = new (int, int, double)[ArcadeData.AreaCount];
    private (int Area, int Score, int Left, int Top, int Width, int Height)? m_pending;

    public bool NeedsPresentedFrame => m_pending.HasValue;

    public VictoryAlbum()
    {
        for (var i = 0; i < m_places.Length; i++)
            m_places[i] = (90 + i * 34 + Random.Shared.Next(-13, 14), 137 + Random.Shared.Next(-15, 16),
                Random.Shared.NextDouble() * 0.42 - 0.21);
    }

    public void Consider(Game game, PixelScreenData screen, ArcadeRenderer renderer)
    {
        if (game.TickCount % 4 != 0 || game.TickCount < 36 || game.Opening != null ||
            game.GameOver || game.Complete || game.Hero.Health <= 0) return;

        var hero = game.Hero;
        var feet = game.ProjectView(hero.X, hero.Z, hero.Y);
        if (feet.X is < 14 or > 306 || feet.Y is < 60 or > 210) return;
        Fighter subject = null;
        double nearest = 96;
        foreach (var actor in game.Actors)
        {
            if ((!actor.IsEnemy && actor.Kind != ActorKind.Thief) || actor.IsGone || actor.WaitingUnderMound) continue;
            if (hero.Victim != null && actor != hero.Victim) continue;
            var point = game.ProjectView(actor.X, actor.Z, actor.Y);
            if (point.X is < 12 or > 308 || point.Y is < 55 or > 214) continue;
            var distance = Math.Abs(point.X - feet.X) + Math.Abs(point.Y - feet.Y);
            if (distance >= nearest) continue;
            nearest = distance;
            subject = actor;
        }
        var score = subject == null ? 1 : 3;
        if (hero.State == FighterState.Attacking && subject != null) score += 3;
        if (hero.Mount != null) score += 4;
        if (hero.State == FighterState.Throwing) score += 7;
        if (game.MagicTargetsFlashing && subject != null) score += 8;
        if (game.IsCamp && subject != null) score += 3;
        if (subject?.Kind == ActorKind.DeathAdder) score += 15;
        var area = game.AreaIndex;
        if ((score + 1) * 100 <= m_scores[area]) return;
        var bounds = renderer.PhotoBounds(game, hero);
        if (subject != null)
            bounds = System.Drawing.Rectangle.Union(bounds, renderer.PhotoBounds(game, subject));
        // Leave enough space around weapons, raised arms and the mount in the current pose.
        var scale = Math.Max(1.0, Math.Max((bounds.Width + 16.0) / Width, (bounds.Height + 14.0) / Height));
        int cropWidth = (int)Math.Ceiling(scale * Width), cropHeight = (int)Math.Ceiling(scale * Height);
        const int topMargin = 23, bottomMargin = 19;
        if (cropWidth > ArcadeData.Width || cropHeight > ArcadeData.Height - topMargin - bottomMargin) return;
        int idealLeft = bounds.Left + (bounds.Width - cropWidth) / 2;
        int idealTop = bounds.Top + (bounds.Height - cropHeight) / 2;
        int left = Math.Clamp(idealLeft, 0, ArcadeData.Width - cropWidth);
        int top = Math.Clamp(idealTop, topMargin, ArcadeData.Height - cropHeight - bottomMargin);
        int offset = Math.Abs(left - idealLeft) + Math.Abs(top - idealTop);
        if (offset > 12 || bounds.Left < left || bounds.Right > left + cropWidth ||
            bounds.Top < top || bounds.Bottom > top + cropHeight) return;
        score = score * 100 + 99 - offset;
        if (score <= m_scores[area]) return;
        m_pending = (area, score, left, top, cropWidth, cropHeight);
        // HD overrides and 3D actors have been suppressed in the classic buffer.
        // Wait for the complete picture, and only request readback for a winning photo.
        if (renderer.HdLog != null)
            return;
        screen.CopyToBgra(m_frame);
        CapturePresentedFrame(m_frame, ArcadeData.Width, ArcadeData.Height);
    }

    public void CapturePresentedFrame(ReadOnlySpan<int> pixels, int width, int height)
    {
        if (m_pending is not { } crop)
            return;
        m_pending = null;
        m_scores[crop.Area] = crop.Score;
        var photo = m_photos[crop.Area] ??= new int[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            var row = (crop.Top * Height + y * crop.Height) * height / (Height * ArcadeData.Height);
            for (int x = 0; x < Width; x++)
            {
                var column = (crop.Left * Width + x * crop.Width) * width / (Width * ArcadeData.Width);
                photo[y * Width + x] = pixels[row * width + column];
            }
        }
    }

    public void Draw(PixelScreenData screen, double seconds, double brightness)
    {
        screen.CopyToBgra(m_frame);
        var count = 0;
        foreach (var photo in m_photos)
        {
            if (photo == null) continue;
            var age = seconds - 6 - count * 7;
            var place = m_places[count++];
            if (age < 0) break;
            var drop = Math.Pow(Math.Max(0, 1 - age / 0.65), 2);
            var cx = place.X + 28 * drop;
            var cy = place.Y - 250 * drop;
            var cos = Math.Cos(place.Angle + drop * 0.18);
            var sin = Math.Sin(place.Angle + drop * 0.18);
            var colour = Math.Clamp((age - 0.5) / 2.6, 0, 1);
            for (int y = Math.Max(0, (int)cy - 63); y < Math.Min(224, (int)cy + 64); y++)
            for (int x = Math.Max(0, (int)cx - 64); x < Math.Min(320, (int)cx + 65); x++)
            {
                var u = (int)Math.Floor((x - cx) * cos + (y - cy) * sin + 50);
                var v = (int)Math.Floor((y - cy) * cos - (x - cx) * sin + 44);
                var index = y * 320 + x;
                if (u < 0 || v < 0 || u >= 102 || v >= 89) continue;
                if (u >= 100 || v >= 86)
                {
                    m_frame[index] = ArcadeMapRecording.FadePixel(m_frame[index], 182);
                    continue;
                }
                int grain = (u * 73 ^ v * 127 ^ u * v * 13 ^ count * 23) % 11;
                int r = 238 - grain, g = 232 - grain, b = 215 - grain;
                if (u is >= 4 and < 96 && v is >= 4 and < 72)
                {
                    var pixel = photo[(v - 4) * Width + u - 4];
                    int red = pixel >> 16 & 255, green = pixel >> 8 & 255, blue = pixel & 255;
                    double gray = 17 + .86 * (.299 * red + .587 * green + .114 * blue);
                    r = (int)(gray + (24 + red * .87 - gray) * colour);
                    g = (int)(gray + (18 + green * .85 - gray) * colour);
                    b = (int)(gray + (16 + blue * .80 - gray) * colour);
                }
                else if ((u < 2 || v > 83 || u > 97) && grain < 5) { r -= 20; g -= 24; b -= 25; }
                m_frame[index] = unchecked((int)0xff000000) | r << 16 | g << 8 | b;
            }
        }
        if (brightness < 1)
            for (int i = 0; i < m_frame.Length; i++)
                m_frame[i] = ArcadeMapRecording.FadePixel(m_frame[i], (int)(brightness * 256));
        screen.SetBgraFrame(m_frame);
    }
}
