using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using SkiaSharp;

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

    public static unsafe GltfTexture TryDecode(ReadOnlySpan<byte> encoded)
    {
        if (encoded.Length < 8)
            return null;
        try
        {
            // SKData borrows the pinned GLB slice for the lifetime of the codec.
            // Request straight RGBA with no color conversion. The shader handles
            // sRGB separately and normal/roughness maps contain raw data.
            fixed (byte* src = encoded)
            {
                using var data = SKData.Create((IntPtr)src, encoded.Length);
                using var codec = SKCodec.Create(data);
                if (codec == null)
                    return null;
                var width = codec.Info.Width;
                var height = codec.Info.Height;
                if (width <= 0 || height <= 0 || (long)width * height > 4096L * 4096)
                    return null;
                var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                var pixels = GC.AllocateUninitializedArray<byte>(checked(width * height * 4));
                fixed (byte* dst = pixels)
                    if (codec.GetPixels(info, (IntPtr)dst) != SKCodecResult.Success)
                        return null;
                return new GltfTexture { Width = width, Height = height, Rgba = pixels };
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Debug.WriteLine($"Invalid texture: {ex.Message}");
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

/// <summary>Owns decoded images for one model catalog. GLBs often embed identical PNGs.</summary>
internal sealed class GltfTextureCache
{
    private readonly Dictionary<string, GltfTexture> m_images = new();

    public GltfTexture Decode(ReadOnlySpan<byte> image)
    {
        var key = Convert.ToHexString(SHA256.HashData(image));
        if (!m_images.TryGetValue(key, out var texture))
        {
            texture = GltfTexture.TryDecode(image);
            m_images.Add(key, texture);
        }
        return texture;
    }

    // Optional single-material replacement, e.g. characters/tyris.baseColor.png.
    // Keep UVs, normal and metallic/roughness data from the artist's GLB.
    public GltfTexture TryBaseColor(Assets3DCatalog catalog, string model)
    {
        foreach (var path in catalog.CandidatePaths(Path.ChangeExtension(model, ".baseColor.png")))
        {
            try
            {
                using var stream = File.OpenRead(path);
                if (stream.Length is < 24 or > 80 * 1024 * 1024)
                    continue;
                var bytes = new byte[(int)stream.Length];
                stream.ReadExactly(bytes);
                if (!bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                    || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)) is 0 or > 4096
                    || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)) is 0 or > 4096)
                    continue;
                var texture = Decode(bytes);
                if (texture != null)
                    return texture;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Skipping unreadable override {path}: {ex.Message}");
            }
        }
        return null;
    }
}
