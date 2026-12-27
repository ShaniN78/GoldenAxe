using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GoldenAxe;

/// <summary>Subtle stage grade, vignette and screen-space point-light wash for HD / Live 3D frames.</summary>
internal static class HdLightingGrade
{
    private static int m_cachedWidth;
    private static int m_cachedHeight;
    private static float[] m_radial = [];

    public static void Apply(Span<int> pixels, int width, int height, LightingRig rig, Game game)
    {
        if (pixels.Length < width * height)
            throw new ArgumentException("Buffer must cover the HD frame.", nameof(pixels));

        GradeFrame(pixels, width, height, rig.Stage);

        if (game != null)
        {
            var points = rig.Points;
            for (var i = 0; i < points.Length; i++)
                Wash(pixels, width, height, game, points[i]);

            if (game.MagicTick >= 0)
            {
                LightingRig.MagicColor(game.MagicCharacter.MagicKey, out var r, out var g, out var b);
                Tint(pixels, width * height, r, g, b, 0.10f);
            }
        }

        ForceOpaque(pixels, width * height);
    }

    public static void ForceOpaque(Span<int> pixels, int count)
    {
        count = Math.Min(count, pixels.Length);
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
                        p[i] |= unchecked((int)0xff000000);
                });
            }
        }
    }

    private static void GradeFrame(Span<int> pixels, int width, int height, in StageLighting stage)
    {
        EnsureRadial(width, height);
        var gradeR = stage.GradeR;
        var gradeG = stage.GradeG;
        var gradeB = stage.GradeB;
        var vignette = stage.Vignette;
        // A missing preset must never multiply the whole frame to black.
        if (gradeR < 0.05f || gradeG < 0.05f || gradeB < 0.05f)
        {
            gradeR = 1f;
            gradeG = 1f;
            gradeB = 1f;
            vignette = 0f;
        }

        var gradeR8 = (int)(gradeR * 256f);
        var gradeG8 = (int)(gradeG * 256f);
        var gradeB8 = (int)(gradeB * 256f);
        var radial = m_radial;
        unsafe
        {
            fixed (int* pix = &MemoryMarshal.GetReference(pixels))
            fixed (float* rad = radial)
            {
                var ptr = (IntPtr)pix;
                var rptr = (IntPtr)rad;
                Parallel.For(0, height, y =>
                {
                    var p = (int*)ptr;
                    var table = (float*)rptr;
                    var row = y * width;
                    for (var x = 0; x < width; x++)
                    {
                        var shade = 1f - vignette * table[row + x] * 0.55f;
                        var scaleR = (int)(gradeR8 * shade + 0.5f);
                        var scaleG = (int)(gradeG8 * shade + 0.5f);
                        var scaleB = (int)(gradeB8 * shade + 0.5f);
                        p[row + x] = Grade(p[row + x], scaleR, scaleG, scaleB);
                    }
                });
            }
        }
    }

    private static void EnsureRadial(int width, int height)
    {
        if (m_radial.Length == width * height && m_cachedWidth == width && m_cachedHeight == height)
            return;
        m_cachedWidth = width;
        m_cachedHeight = height;
        m_radial = new float[width * height];
        var cx = (width - 1) * 0.5f;
        var cy = (height - 1) * 0.5f;
        var invRx = 1f / Math.Max(1f, cx);
        var invRy = 1f / Math.Max(1f, cy);
        for (var y = 0; y < height; y++)
        {
            var ny = (y - cy) * invRy;
            var ny2 = ny * ny;
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                var nx = (x - cx) * invRx;
                var radial = nx * nx + ny2;
                m_radial[row + x] = radial > 1.4f ? 1.4f : radial;
            }
        }
    }

    private static void Wash(Span<int> pixels, int width, int height, Game game, in PointLight light)
    {
        var projected = game.ProjectView(light.X, light.Z, light.Y);
        var cx = (int)Math.Round(projected.X * HdAssetKeys.Scale);
        var cy = (int)Math.Round(projected.Y * HdAssetKeys.Scale);
        var radius = Math.Max(8, (int)(light.Radius * HdAssetKeys.Scale * 0.55f));
        var left = Math.Max(0, cx - radius);
        var right = Math.Min(width - 1, cx + radius);
        var top = Math.Max(0, cy - radius);
        var bottom = Math.Min(height - 1, cy + radius);
        var radiusSq = radius * radius;
        var invRadiusSq = 1f / radiusSq;
        var gain = light.Intensity * 0.42f;
        var lr = (int)(light.R * 255f);
        var lg = (int)(light.G * 255f);
        var lb = (int)(light.B * 255f);
        for (var y = top; y <= bottom; y++)
        {
            var dy = y - cy;
            var dy2 = dy * dy;
            var row = y * width;
            for (var x = left; x <= right; x++)
            {
                var dx = x - cx;
                var d2 = dx * dx + dy2;
                if (d2 >= radiusSq)
                    continue;
                var atten = 1f - d2 * invRadiusSq;
                atten *= atten * gain;
                pixels[row + x] = Add(pixels[row + x], lr, lg, lb, atten);
            }
        }
    }

    private static void Tint(Span<int> pixels, int count, float r, float g, float b, float amount)
    {
        var tr = (int)(r * 255f);
        var tg = (int)(g * 255f);
        var tb = (int)(b * 255f);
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
                        p[i] = Mix(p[i], tr, tg, tb, amount);
                });
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Grade(int pixel, int scaleR, int scaleG, int scaleB)
    {
        var pb = ((pixel & 255) * scaleB) >> 8;
        var pg = (((pixel >> 8) & 255) * scaleG) >> 8;
        var pr = (((pixel >> 16) & 255) * scaleR) >> 8;
        if (pb > 255) pb = 255;
        if (pg > 255) pg = 255;
        if (pr > 255) pr = 255;
        return pb | (pg << 8) | (pr << 16) | unchecked((int)0xff000000);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Add(int pixel, int r, int g, int b, float amount)
    {
        var pb = Math.Min(255, (pixel & 255) + (int)(b * amount));
        var pg = Math.Min(255, ((pixel >> 8) & 255) + (int)(g * amount));
        var pr = Math.Min(255, ((pixel >> 16) & 255) + (int)(r * amount));
        return pb | (pg << 8) | (pr << 16) | unchecked((int)0xff000000);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Mix(int pixel, int r, int g, int b, float amount)
    {
        var inv = 1f - amount;
        var pb = Math.Clamp((int)((pixel & 255) * inv + b * amount), 0, 255);
        var pg = Math.Clamp((int)(((pixel >> 8) & 255) * inv + g * amount), 0, 255);
        var pr = Math.Clamp((int)(((pixel >> 16) & 255) * inv + r * amount), 0, 255);
        return pb | (pg << 8) | (pr << 16) | unchecked((int)0xff000000);
    }
}
