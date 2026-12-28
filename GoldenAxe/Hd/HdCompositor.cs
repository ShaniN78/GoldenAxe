// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

using System;

namespace GoldenAxe;

/// <summary>
/// Builds a true-color HD frame from the classic BGRA image, edge-aware upscaling, and optional PNG overrides.
/// </summary>
internal sealed class HdCompositor
{
    private int[] m_classicHd = [];
    internal ReadOnlySpan<int> ClassicHd => m_classicHd;
    private int[] m_scratch = [];
    private int[] m_blur = [];
    private int[] m_plate = [];
    private int[] m_shift = [];
    private byte[] m_mask = [];
    private byte[] m_maskCopy = [];
    private HdImage[] m_layerImages = [];

    public void Compose(ReadOnlySpan<int> classic, int width, int height, HdDrawLog log, HdAssetCatalog catalog,
        Span<int> destination, int scale = HdAssetKeys.Scale, bool applyPostProcess = true)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (scale is not (2 or 4))
            throw new ArgumentOutOfRangeException(nameof(scale));
        if (classic.Length < width * height)
            throw new ArgumentException("Classic frame is smaller than width × height.", nameof(classic));

        var destWidth = width * scale;
        var destHeight = height * scale;
        var destLength = destWidth * destHeight;
        if (destination.Length < destLength)
            throw new ArgumentException("Destination is smaller than the HD frame.", nameof(destination));

        Ensure(ref m_classicHd, destLength);
        Ensure(ref m_scratch, Math.Max(destLength, width * height * 4));
        if (scale == 2)
            PixelArtUpscaler.Scale2x(classic, width, height, m_classicHd);
        else
            PixelArtUpscaler.Scale4x(classic, width, height, m_classicHd, m_scratch);

        var layered = TryComposeLayers(classic, width, height, log, catalog, destination, scale, destWidth, destHeight);
        if (!layered)
            m_classicHd.AsSpan(0, destLength).CopyTo(destination);

        var restoreFigures = false;
        var selectScreen = log != null && (log.Screen == "select" || log.Screen == "difficulty");
        if (selectScreen && catalog != null &&
            catalog.TryLoadFirst("screens/select", "select/backdrop") is { } backdrop)
        {
            Blit(backdrop, 0, 0, destWidth, destHeight, false, false, destination, destWidth, destHeight);
            restoreFigures = log.Screen == "select";
            if (log.Screen == "difficulty")
                Darken(destination, destWidth, destHeight);
        }

        if (log != null && catalog != null)
        {
            var shakeX = log.SceneShake.X;
            var shakeY = log.SceneShake.Y;
            foreach (var stamp in log.Sprites)
            {
                var image = catalog.TrySprite(stamp);
                if (image != null)
                    PlaceSprite(image, stamp, scale, shakeX, shakeY, destination, destWidth, destHeight);
                else if (restoreFigures)
                    CopyArcadeRect(stamp.Left, stamp.Top, stamp.Width, stamp.Height, scale, destination, destWidth, destHeight);
            }
            // Priority scenery is submitted after actors in the arcade, so restore classic occlusion then apply any HD override.
            RestoreClassicPriority(classic, width, height, log, destination, scale, destWidth, destHeight);
            BlitNamedLayers(log, catalog, scale, "foreground-priority", destination, destWidth, destHeight);
            foreach (var portrait in log.Portraits)
            {
                var image = catalog.TryLoad(HdAssetKeys.Portrait(portrait.HeroKey));
                if (image == null)
                    continue;
                var placed = new HdSpriteStamp(0, portrait.Left, portrait.Top, portrait.Width, portrait.Height,
                    portrait.Left, portrait.Top, false, false, null);
                PlaceSprite(image, placed, scale, 0, 0, destination, destWidth, destHeight);
            }
            if (FullScreenCard(catalog, log) is { } card)
                Blit(card, 0, 0, destWidth, destHeight, false, false, destination, destWidth, destHeight);
            if (selectScreen)
                RestoreHud(destination, destWidth, destHeight, log, scale);
        }

        if (applyPostProcess)
        {
            Ensure(ref m_scratch, destLength);
            Ensure(ref m_blur, destLength);
            HdPostProcess.Apply(destination[..destLength], destWidth, destHeight, m_scratch, m_blur);
        }
    }

    private bool TryComposeLayers(ReadOnlySpan<int> classic, int width, int height, HdDrawLog log, HdAssetCatalog catalog,
        Span<int> destination, int scale, int destWidth, int destHeight)
    {
        if (log == null || catalog == null || !log.HasBackground || log.BackgroundBgra == null ||
            log.BackgroundBgra.Length != width * height || log.Layers.Count == 0)
            return false;

        if (m_layerImages.Length < log.Layers.Count)
            m_layerImages = new HdImage[log.Layers.Count];
        Array.Clear(m_layerImages, 0, log.Layers.Count);
        var any = false;
        for (var i = 0; i < log.Layers.Count; i++)
        {
            var image = LayerImage(catalog, log, log.Layers[i].Name);
            if (image == null)
                continue;
            m_layerImages[i] = image;
            any = true;
        }
        if (!any)
            return false;
        var images = m_layerImages;

        Ensure(ref m_plate, width * height);
        Ensure(ref m_shift, width * height);
        Array.Copy(log.BackgroundBgra, m_plate, m_plate.Length);
        Shift(m_plate, m_shift, width, height, log.SceneShake.X, log.SceneShake.Y);
        ApplyCurve(m_plate, log.OutputCurve);

        Ensure(ref m_scratch, Math.Max(destWidth * destHeight, width * height * 4));
        if (scale == 2)
            PixelArtUpscaler.Scale2x(m_plate, width, height, destination);
        else
            PixelArtUpscaler.Scale4x(m_plate, width, height, destination, m_scratch);

        for (var i = 0; i < log.Layers.Count; i++)
        {
            if (images[i] == null || log.Layers[i].Name == "foreground-priority")
                continue;
            BlitLayer(images[i], log.Layers[i], scale, log.SceneShake.X, log.SceneShake.Y, destination, destWidth, destHeight);
        }

        Ensure(ref m_mask, width * height);
        Ensure(ref m_maskCopy, width * height);
        Array.Clear(m_mask);
        for (var i = 0; i < m_mask.Length; i++)
        {
            if (((classic[i] ^ m_plate[i]) & 0xffffff) != 0)
                m_mask[i] = 1;
        }
        Dilate(m_mask, m_maskCopy, width, height);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (m_mask[y * width + x] == 0)
                continue;
            var left = x * scale;
            var top = y * scale;
            for (var row = 0; row < scale; row++)
                m_classicHd.AsSpan((top + row) * destWidth + left, scale).CopyTo(destination.Slice((top + row) * destWidth + left, scale));
        }
        return true;
    }

    private static HdImage FullScreenCard(HdAssetCatalog catalog, HdDrawLog log) => log.Screen switch
    {
        "intro" => catalog.TryLoadFirst("intro", "screens/intro"),
        "title" => catalog.TryLoadFirst("title", "screens/title"),
        _ => null
    };

    private static void BlitNamedLayers(HdDrawLog log, HdAssetCatalog catalog, int scale, string name,
        Span<int> destination, int destWidth, int destHeight)
    {
        foreach (var layer in log.Layers)
        {
            if (layer.Name != name)
                continue;
            var image = LayerImage(catalog, log, layer.Name);
            if (image != null)
                BlitLayer(image, layer, scale, log.SceneShake.X, log.SceneShake.Y, destination, destWidth, destHeight);
        }
    }

    private static HdImage LayerImage(HdAssetCatalog catalog, HdDrawLog log, string name)
    {
        if (log.IsCamp)
        {
            var camp = catalog.TryLoad(HdAssetKeys.StageLayer(log.AreaIndex, true, name));
            if (camp != null)
                return camp;
        }
        return catalog.TryLoad(HdAssetKeys.StageLayer(log.AreaIndex, false, name));
    }

    private void RestoreClassicPriority(ReadOnlySpan<int> classic, int width, int height, HdDrawLog log,
        Span<int> destination, int scale, int destWidth, int destHeight)
    {
        if (log == null || !log.HasPriorityMask || log.PriorityMask == null || log.PriorityMask.Length != width * height)
            return;
        var mask = log.PriorityMask;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (mask[y * width + x] == 0)
                continue;
            var left = x * scale;
            var top = y * scale;
            for (var row = 0; row < scale; row++)
                m_classicHd.AsSpan((top + row) * destWidth + left, scale)
                    .CopyTo(destination.Slice((top + row) * destWidth + left, scale));
        }
    }

    private void CopyArcadeRect(int left, int top, int width, int height, int scale, Span<int> destination, int destWidth, int destHeight)
    {
        var sourceWidth = destWidth / scale;
        var sourceHeight = destHeight / scale;
        for (var y = 0; y < height; y++)
        {
            var arcadeY = top + y;
            if ((uint)arcadeY >= (uint)sourceHeight)
                continue;
            for (var x = 0; x < width; x++)
            {
                var arcadeX = left + x;
                if ((uint)arcadeX >= (uint)sourceWidth)
                    continue;
                var originX = arcadeX * scale;
                var originY = arcadeY * scale;
                for (var sy = 0; sy < scale; sy++)
                    m_classicHd.AsSpan((originY + sy) * destWidth + originX, scale)
                        .CopyTo(destination.Slice((originY + sy) * destWidth + originX, scale));
            }
        }
    }

    private static void PlaceSprite(HdImage image, HdSpriteStamp stamp, int scale, int shakeX, int shakeY,
        Span<int> destination, int destWidth, int destHeight)
    {
        var anchorX = stamp.AnchorX + shakeX;
        var anchorY = stamp.AnchorY + shakeY;
        if (image.NativePlacement)
        {
            var originX = stamp.FlipX ? image.Width - 1 - image.AnchorX : image.AnchorX;
            var originY = stamp.FlipY ? image.Height - 1 - image.AnchorY : image.AnchorY;
            Blit(image, anchorX * scale - originX, anchorY * scale - originY, image.Width, image.Height,
                stamp.FlipX, stamp.FlipY, destination, destWidth, destHeight, stamp.Opacity);
            return;
        }

        Blit(image, (stamp.Left + shakeX) * scale, (stamp.Top + shakeY) * scale,
            Math.Max(1, stamp.Width) * scale, Math.Max(1, stamp.Height) * scale,
            stamp.FlipX, stamp.FlipY, destination, destWidth, destHeight, stamp.Opacity);
    }

    private static void BlitLayer(HdImage image, HdLayerStamp layer, int scale, int shakeX, int shakeY,
        Span<int> destination, int destWidth, int destHeight)
    {
        if (layer.PixelWidth <= 0 || layer.PixelHeight <= 0 || image.Width <= 0 || image.Height <= 0)
            return;
        var originX = (layer.ScreenX + shakeX) * scale;
        var originY = (layer.ScreenY + shakeY) * scale;
        var layerWidth = layer.PixelWidth * scale;
        var layerHeight = layer.PixelHeight * scale;
        for (var y = 0; y < destHeight; y++)
        {
            var layerY = y - originY;
            if (layer.Wrap)
                layerY = Mod(layerY, layerHeight);
            else if ((uint)layerY >= (uint)layerHeight)
                continue;
            var sourceY = layerY * image.Height / layerHeight;
            for (var x = 0; x < destWidth; x++)
            {
                var layerX = x - originX;
                if (layer.Wrap)
                    layerX = Mod(layerX, layerWidth);
                else if ((uint)layerX >= (uint)layerWidth)
                    continue;
                var sourceX = layerX * image.Width / layerWidth;
                destination[y * destWidth + x] = Blend(destination[y * destWidth + x], image.Pixels[sourceY * image.Width + sourceX]);
            }
        }
    }

    private void RestoreHud(Span<int> destination, int destWidth, int destHeight, HdDrawLog log, int scale)
    {
        if (log == null || !log.HasHudMask || log.HudMask == null)
            return;
        var width = destWidth / scale;
        var height = destHeight / scale;
        if (log.HudMask.Length != width * height || m_classicHd.Length < destWidth * destHeight)
            return;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (log.HudMask[y * width + x] == 0)
                continue;
            var left = x * scale;
            var top = y * scale;
            for (var row = 0; row < scale; row++)
                m_classicHd.AsSpan((top + row) * destWidth + left, scale)
                    .CopyTo(destination.Slice((top + row) * destWidth + left, scale));
        }
    }

    private static void Darken(Span<int> destination, int destWidth, int destHeight)
    {
        var cx = (destWidth - 1) * 0.5f;
        var cy = (destHeight - 1) * 0.5f;
        var maxR = MathF.Sqrt(cx * cx + cy * cy);
        for (var y = 0; y < destHeight; y++)
        for (var x = 0; x < destWidth; x++)
        {
            var i = y * destWidth + x;
            var pixel = destination[i];
            var dx = x - cx;
            var dy = y - cy;
            var vignette = 0.42f + 0.28f * (1f - MathF.Sqrt(dx * dx + dy * dy) / maxR);
            var b = (int)((pixel & 255) * vignette);
            var g = (int)(((pixel >> 8) & 255) * vignette);
            var r = (int)(((pixel >> 16) & 255) * vignette);
            destination[i] = b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
        }
    }

    private static void Blit(HdImage image, int destX, int destY, int destW, int destH, bool flipX, bool flipY,
        Span<int> destination, int destWidth, int destHeight, byte opacity = 255)
    {
        if (image.Width <= 0 || image.Height <= 0 || destW <= 0 || destH <= 0)
            return;
        var x0 = Math.Max(0, destX);
        var y0 = Math.Max(0, destY);
        var x1 = Math.Min(destWidth, destX + destW);
        var y1 = Math.Min(destHeight, destY + destH);
        var oneToOne = destW == image.Width && destH == image.Height;
        unsafe
        {
            fixed (int* dst = &System.Runtime.InteropServices.MemoryMarshal.GetReference(destination))
            fixed (int* src = image.Pixels)
            {
                for (var y = y0; y < y1; y++)
                {
                    var localY = y - destY;
                    if (flipY)
                        localY = destH - 1 - localY;
                    var sourceY = oneToOne ? localY : localY * image.Height / destH;
                    var srcRow = src + sourceY * image.Width;
                    var dstRow = dst + y * destWidth;
                    for (var x = x0; x < x1; x++)
                    {
                        var localX = x - destX;
                        if (flipX)
                            localX = destW - 1 - localX;
                        var sourceX = oneToOne ? localX : localX * image.Width / destW;
                        var source = srcRow[sourceX];
                        var alpha = ((source >> 24) & 255) * opacity / 255;
                        if (alpha <= 0)
                            continue;
                        if (alpha < 255)
                            source = (source & 0x00ffffff) | (alpha << 24);
                        dstRow[x] = alpha >= 255 ? source | unchecked((int)0xff000000) : Blend(dstRow[x], source);
                    }
                }
            }
        }
    }

    private static int Blend(int destination, int source)
    {
        var alpha = (source >> 24) & 255;
        if (alpha <= 0)
            return destination;
        if (alpha >= 255)
            return source | unchecked((int)0xff000000);
        var inverse = 255 - alpha;
        var b = ((source & 255) * alpha + (destination & 255) * inverse) / 255;
        var g = (((source >> 8) & 255) * alpha + ((destination >> 8) & 255) * inverse) / 255;
        var r = (((source >> 16) & 255) * alpha + ((destination >> 16) & 255) * inverse) / 255;
        return b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
    }

    private static void ApplyCurve(int[] pixels, byte[] curve)
    {
        if (curve == null)
            return;
        for (var i = 0; i < pixels.Length; i++)
        {
            var pixel = pixels[i];
            pixels[i] = curve[pixel & 255] | (curve[(pixel >> 8) & 255] << 8) |
                (curve[(pixel >> 16) & 255] << 16) | unchecked((int)0xff000000);
        }
    }

    private static void Shift(int[] pixels, int[] shifted, int width, int height, int dx, int dy)
    {
        if (dx == 0 && dy == 0)
            return;
        var shiftX = Math.Clamp(dx, -width, width);
        var left = Math.Max(0, shiftX);
        var right = Math.Max(0, -shiftX);
        var count = width - left - right;
        for (var y = 0; y < height; y++)
        {
            var sourceY = Math.Clamp(y - dy, 0, height - 1);
            var source = sourceY * width;
            var destination = y * width;
            for (var x = 0; x < left; x++)
                shifted[destination + x] = pixels[source];
            Array.Copy(pixels, source + right, shifted, destination + left, count);
            var edge = pixels[source + width - 1];
            for (var x = left + count; x < width; x++)
                shifted[destination + x] = edge;
        }
        Array.Copy(shifted, pixels, pixels.Length);
    }

    private static void Dilate(byte[] mask, byte[] copy, int width, int height)
    {
        Array.Copy(mask, copy, mask.Length);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (copy[y * width + x] == 0)
                continue;
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var nx = x + dx;
                var ny = y + dy;
                if ((uint)nx < (uint)width && (uint)ny < (uint)height)
                    mask[ny * width + nx] = 1;
            }
        }
    }

    private static int Mod(int value, int length)
    {
        var remainder = value % length;
        return remainder < 0 ? remainder + length : remainder;
    }

    private static void Ensure(ref int[] buffer, int length)
    {
        if (buffer.Length < length)
            buffer = new int[length];
    }

    private static void Ensure(ref byte[] buffer, int length)
    {
        if (buffer.Length < length)
            buffer = new byte[length];
    }
}
