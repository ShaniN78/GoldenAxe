using System;
using StbImageSharp;

namespace GoldenAxe;

/// <summary>CPU-side RGBA texture decoded from an embedded GLB image.</summary>
internal sealed class GltfTexture
{
    public int Width;
    public int Height;
    public byte[] Rgba;

    public static GltfTexture White { get; } = Solid(255, 255, 255, 255);
    public static GltfTexture Black { get; } = Solid(0, 0, 0, 255);
    public static GltfTexture FlatNormal { get; } = Solid(128, 128, 255, 255);
    public static GltfTexture DefaultMetalRough { get; } = Solid(0, 255, 255, 255);

    public static GltfTexture TryDecode(ReadOnlySpan<byte> encoded)
    {
        if (encoded.Length < 8)
            return null;
        try
        {
            var image = ImageResult.FromMemory(encoded.ToArray(), ColorComponents.RedGreenBlueAlpha);
            if (image.Width <= 0 || image.Height <= 0 || image.Data == null)
                return null;
            return new GltfTexture { Width = image.Width, Height = image.Height, Rgba = image.Data };
        }
        catch
        {
            return null;
        }
    }

    public void Sample(float u, float v, out float r, out float g, out float b)
    {
        u -= MathF.Floor(u);
        v -= MathF.Floor(v);
        var x = u * (Width - 1);
        var y = v * (Height - 1);
        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(Width - 1, x0 + 1);
        var y1 = Math.Min(Height - 1, y0 + 1);
        var tx = x - x0;
        var ty = y - y0;
        SamplePixel(x0, y0, out var r00, out var g00, out var b00);
        SamplePixel(x1, y0, out var r10, out var g10, out var b10);
        SamplePixel(x0, y1, out var r01, out var g01, out var b01);
        SamplePixel(x1, y1, out var r11, out var g11, out var b11);
        r = Lerp(Lerp(r00, r10, tx), Lerp(r01, r11, tx), ty);
        g = Lerp(Lerp(g00, g10, tx), Lerp(g01, g11, tx), ty);
        b = Lerp(Lerp(b00, b10, tx), Lerp(b01, b11, tx), ty);
    }

    private void SamplePixel(int x, int y, out float r, out float g, out float b)
    {
        var i = (y * Width + x) * 4;
        r = Rgba[i] / 255f;
        g = Rgba[i + 1] / 255f;
        b = Rgba[i + 2] / 255f;
    }

    private static GltfTexture Solid(byte r, byte g, byte b, byte a) =>
        new() { Width = 1, Height = 1, Rgba = [r, g, b, a] };

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
