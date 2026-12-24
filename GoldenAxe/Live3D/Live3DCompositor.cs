using System;

namespace GoldenAxe;

/// <summary>Composites the HD background, 3D actors, then foreground-priority tiles and HUD.</summary>
internal sealed class Live3DCompositor
{
    public unsafe void OverlayActors(Span<int> destination, ReadOnlySpan<int> live3D, int width, int height)
    {
        var length = Math.Min(destination.Length, Math.Min(live3D.Length, width * height));
        if (length <= 0 || width <= 0)
            return;
        fixed (int* dst = destination)
        fixed (int* src = live3D)
        {
            var rows = length / width;
            for (var y = 0; y < rows; y++)
            {
                var row = y * width;
                var any = false;
                for (var x = 0; x < width; x++)
                {
                    if ((src[row + x] >> 24) != 0)
                    {
                        any = true;
                        break;
                    }
                }
                if (!any)
                    continue;
                for (var x = 0; x < width; x++)
                {
                    var source = src[row + x];
                    var alpha = (source >> 24) & 255;
                    if (alpha <= 0)
                        continue;
                    // Fully covered actor interiors must stay opaque even if MSAA resolve
                    // writes 250–254. Partial edge coverage still blends with the stage.
                    dst[row + x] = alpha >= 250 ? (source & 0x00ffffff) | unchecked((int)0xff000000) : BlendPremultiplied(dst[row + x], source);
                }
            }
        }
    }

    public void RestoreGameplayOverlay(ReadOnlySpan<int> classicHd, int classicWidth, int classicHeight,
        HdDrawLog log, ReadOnlySpan<int> actorCoverage, Span<int> destination, int destWidth, int destHeight, int scale)
    {
        if (log == null || !log.HasGameplayMask || log.GameplayMask == null || log.GameplayMask.Length != classicWidth * classicHeight)
            return;
        var mask = log.GameplayMask;
        var hasCoverage = actorCoverage.Length >= destWidth * destHeight;
        for (var y = 0; y < classicHeight; y++)
        for (var x = 0; x < classicWidth; x++)
        {
            if (mask[y * classicWidth + x] == 0)
                continue;
            var left = x * scale;
            var top = y * scale;
            for (var row = 0; row < scale; row++)
            {
                var destRow = (top + row) * destWidth + left;
                for (var col = 0; col < scale; col++)
                {
                    var dest = destRow + col;
                    if (hasCoverage && ((actorCoverage[dest] >> 24) & 255) >= 200)
                        continue;
                    destination[dest] = classicHd[dest];
                }
            }
        }
    }

    public void RestoreHud(ReadOnlySpan<int> classicHd, int classicWidth, int classicHeight,
        HdDrawLog log, Span<int> destination, int destWidth, int destHeight, int scale)
    {
        if (log == null || !log.HasHudMask || log.HudMask == null || log.HudMask.Length != classicWidth * classicHeight)
            return;
        var mask = log.HudMask;
        for (var y = 0; y < classicHeight; y++)
        for (var x = 0; x < classicWidth; x++)
        {
            if (mask[y * classicWidth + x] == 0)
                continue;
            var left = x * scale;
            var top = y * scale;
            for (var row = 0; row < scale; row++)
                classicHd.Slice((top + row) * destWidth + left, scale)
                    .CopyTo(destination.Slice((top + row) * destWidth + left, scale));
        }
    }

    public void RestorePriority(ReadOnlySpan<int> classicHd, ReadOnlySpan<int> classic, int classicWidth, int classicHeight,
        HdDrawLog log, HdAssetCatalog catalog, Span<int> destination, int destWidth, int destHeight, int scale)
    {
        if (log == null)
            return;
        if (log.HasPriorityMask && log.PriorityMask != null && log.PriorityMask.Length == classicWidth * classicHeight)
        {
            var mask = log.PriorityMask;
            for (var y = 0; y < classicHeight; y++)
            for (var x = 0; x < classicWidth; x++)
            {
                if (mask[y * classicWidth + x] == 0)
                    continue;
                var left = x * scale;
                var top = y * scale;
                for (var row = 0; row < scale; row++)
                    classicHd.Slice((top + row) * destWidth + left, scale)
                        .CopyTo(destination.Slice((top + row) * destWidth + left, scale));
            }
        }

        if (catalog == null)
            return;
        foreach (var layer in log.Layers)
        {
            if (layer.Name != "foreground-priority")
                continue;
            var image = catalog.TryLoad(HdAssetKeys.StageLayer(log.AreaIndex, log.IsCamp, layer.Name))
                ?? catalog.TryLoad(HdAssetKeys.StageLayer(log.AreaIndex, false, layer.Name));
            if (image == null)
                continue;
            BlitLayer(image, layer, scale, log.SceneShake.X, log.SceneShake.Y, destination, destWidth, destHeight);
        }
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

    /// <summary>MSAA resolve stores coverage-weighted RGB, so Live 3D edges composite as premultiplied over.</summary>
    private static int BlendPremultiplied(int destination, int source)
    {
        var alpha = (source >> 24) & 255;
        if (alpha <= 0)
            return destination;
        if (alpha >= 255)
            return source | unchecked((int)0xff000000);
        var inverse = 255 - alpha;
        var b = Math.Min(255, (source & 255) + (destination & 255) * inverse / 255);
        var g = Math.Min(255, ((source >> 8) & 255) + ((destination >> 8) & 255) * inverse / 255);
        var r = Math.Min(255, ((source >> 16) & 255) + ((destination >> 16) & 255) * inverse / 255);
        return b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
    }

    private static int Mod(int value, int length)
    {
        var remainder = value % length;
        return remainder < 0 ? remainder + length : remainder;
    }
}
