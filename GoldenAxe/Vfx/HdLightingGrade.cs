using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GoldenAxe;

/// <summary>Subtle stage grade, vignette and screen-space point-light wash for HD / Live 3D frames.</summary>
internal static class HdLightingGrade
{
    public static void Apply(Span<int> pixels, int width, int height, LightingRig rig, Game game)
    {
        if (pixels.Length < width * height)
            throw new ArgumentException("Buffer must cover the HD frame.", nameof(pixels));

        GradeFrame(pixels, width, height, rig.Stage);

        if (game == null)
            return;

        var points = rig.Points;
        for (var i = 0; i < points.Length; i++)
            Wash(pixels, width, height, game, points[i]);

        if (game.MagicTick >= 0)
        {
            LightingRig.MagicColor(game.Character.MagicKey, out var r, out var g, out var b);
            Tint(pixels, width * height, r, g, b, 0.10f);
        }
    }

    private static void GradeFrame(Span<int> pixels, int width, int height, in StageLighting stage)
    {
        var cx = (width - 1) * 0.5f;
        var cy = (height - 1) * 0.5f;
        var invRx = 1f / Math.Max(1f, cx);
        var invRy = 1f / Math.Max(1f, cy);
        var gradeR = stage.GradeR;
        var gradeG = stage.GradeG;
        var gradeB = stage.GradeB;
        var vignette = stage.Vignette;
        unsafe
        {
            fixed (int* pix = &MemoryMarshal.GetReference(pixels))
            {
                var ptr = (IntPtr)pix;
                Parallel.For(0, height, y =>
                {
                    var p = (int*)ptr;
                    var ny = (y - cy) * invRy;
                    var ny2 = ny * ny;
                    var row = y * width;
                    for (var x = 0; x < width; x++)
                    {
                        var nx = (x - cx) * invRx;
                        var radial = nx * nx + ny2;
                        if (radial > 1.4f)
                            radial = 1.4f;
                        var shade = 1f - vignette * radial * 0.55f;
                        p[row + x] = Grade(p[row + x], gradeR * shade, gradeG * shade, gradeB * shade);
                    }
                });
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
        var gain = light.Intensity * 0.42f;
        var lr = (int)(light.R * 255f);
        var lg = (int)(light.G * 255f);
        var lb = (int)(light.B * 255f);
        for (var y = top; y <= bottom; y++)
        {
            var dy = y - cy;
            var row = y * width;
            for (var x = left; x <= right; x++)
            {
                var dx = x - cx;
                var d2 = dx * dx + dy * dy;
                if (d2 >= radiusSq)
                    continue;
                var atten = 1f - d2 / (float)radiusSq;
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
    private static int Grade(int pixel, float r, float g, float b)
    {
        var pb = (int)((pixel & 255) * b);
        var pg = (int)(((pixel >> 8) & 255) * g);
        var pr = (int)(((pixel >> 16) & 255) * r);
        if (pb > 255) pb = 255;
        if (pg > 255) pg = 255;
        if (pr > 255) pr = 255;
        return pb | (pg << 8) | (pr << 16) | (pixel & unchecked((int)0xff000000));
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
