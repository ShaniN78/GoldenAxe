using System;
using System.Runtime.CompilerServices;

namespace GoldenAxe;

/// <summary>Draws pooled particles into the 1280×896 HD / Live 3D buffer.</summary>
internal static class ParticleRenderer
{
    public static void Draw(Span<int> pixels, int width, int height, ParticlePool pool)
    {
        var live = pool.Live;
        for (var i = 0; i < live.Length; i++)
            Stamp(pixels, width, height, live[i]);
    }

    private static void Stamp(Span<int> pixels, int width, int height, in Particle particle)
    {
        var fade = particle.MaxLife <= 0f ? 1f : Math.Clamp(particle.Life / particle.MaxLife, 0f, 1f);
        var radius = Math.Max(1, (int)MathF.Ceiling(particle.Size * (0.55f + 0.45f * fade)));
        var cx = (int)MathF.Round(particle.X);
        var cy = (int)MathF.Round(particle.Y);
        var left = Math.Max(0, cx - radius);
        var right = Math.Min(width - 1, cx + radius);
        var top = Math.Max(0, cy - radius);
        var bottom = Math.Min(height - 1, cy + radius);
        if (left > right || top > bottom)
            return;

        var alpha = (int)Math.Clamp(fade * (particle.Additive ? 230f : 180f), 0, 255);
        if (alpha <= 4)
            return;
        var radiusSq = radius * radius;
        for (var y = top; y <= bottom; y++)
        {
            var dy = y - cy;
            var row = y * width;
            for (var x = left; x <= right; x++)
            {
                var dx = x - cx;
                var d2 = dx * dx + dy * dy;
                if (d2 > radiusSq)
                    continue;
                var falloff = 1f - d2 / (float)Math.Max(1, radiusSq);
                var a = (int)(alpha * falloff);
                if (a <= 0)
                    continue;
                pixels[row + x] = particle.Additive
                    ? Add(pixels[row + x], particle.R, particle.G, particle.B, a)
                    : Blend(pixels[row + x], particle.R, particle.G, particle.B, a);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Blend(int destination, int r, int g, int b, int alpha)
    {
        var inverse = 255 - alpha;
        var db = destination & 255;
        var dg = (destination >> 8) & 255;
        var dr = (destination >> 16) & 255;
        var ob = (b * alpha + db * inverse) / 255;
        var og = (g * alpha + dg * inverse) / 255;
        var or = (r * alpha + dr * inverse) / 255;
        return ob | (og << 8) | (or << 16) | unchecked((int)0xff000000);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Add(int destination, int r, int g, int b, int alpha)
    {
        var db = Math.Min(255, (destination & 255) + b * alpha / 255);
        var dg = Math.Min(255, ((destination >> 8) & 255) + g * alpha / 255);
        var dr = Math.Min(255, ((destination >> 16) & 255) + r * alpha / 255);
        return db | (dg << 8) | (dr << 16) | unchecked((int)0xff000000);
    }
}
