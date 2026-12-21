// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using SkiaSharp;

namespace GoldenAxe;

/// <summary>A decoded RGBA image. Native placement maps <see cref="AnchorX"/>/<see cref="AnchorY"/> onto the arcade anchor.</summary>
internal sealed class HdImage
{
    public HdImage(int width, int height, int[] pixels, int anchorX, int anchorY, bool nativePlacement)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
        AnchorX = anchorX;
        AnchorY = anchorY;
        NativePlacement = nativePlacement;
    }

    public int Width { get; }
    public int Height { get; }
    public int[] Pixels { get; }
    public int AnchorX { get; }
    public int AnchorY { get; }
    public bool NativePlacement { get; }
}

/// <summary>
/// Resolves HD PNG overrides. Earlier roots win, so a local folder replaces shipped art file by file.
/// Hits and misses stay in memory; disk timestamps are rechecked on a throttle so local overrides can still hot-reload.
/// </summary>
internal sealed class HdAssetCatalog
{
    private static readonly long ReloadIntervalTicks = Stopwatch.Frequency * 7 / 4; // 1.75 s
    private readonly string[] m_roots;
    private readonly Dictionary<string, CacheEntry> m_files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HdImage> m_keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> m_keyMisses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, HdImage> m_frames = new();
    private readonly HashSet<int> m_frameMisses = new();
    private Dictionary<int, SheetCell> m_sheets = new();
    private long m_sheetStamp = long.MinValue;
    private long m_diskStamp = long.MinValue;
    private long m_nextDiskCheck;
    private bool m_diskStampReady;

    public HdAssetCatalog(IReadOnlyList<string> roots)
    {
        var list = new List<string>();
        if (roots != null)
        {
            foreach (var root in roots)
            {
                if (!string.IsNullOrWhiteSpace(root))
                    list.Add(root);
            }
        }
        m_roots = list.ToArray();
        m_nextDiskCheck = Stopwatch.GetTimestamp();
    }

    public HdImage TryLoad(string key) => TryLoadFirst(key);

    public HdImage TryLoadFirst(params string[] keys)
    {
        if (keys == null)
            return null;
        foreach (var key in keys)
        {
            var image = LoadKey(key);
            if (image != null)
                return image;
        }
        return null;
    }

    public bool HasSpriteOverride(HdSpriteStamp stamp) => TrySprite(stamp) != null;

    public HdImage TrySprite(HdSpriteStamp stamp)
    {
        MaybeRefreshFromDisk();
        if (!string.IsNullOrEmpty(stamp.KeyOverride))
        {
            var keyed = LoadKey(stamp.KeyOverride);
            if (keyed != null)
                return keyed;
        }
        if (stamp.FrameIndex >= 0)
        {
            if (m_frames.TryGetValue(stamp.FrameIndex, out var cached))
                return cached;
            if (m_frameMisses.Contains(stamp.FrameIndex))
                return null;

            var frame = LoadKey(HdAssetKeys.Frame(stamp.FrameIndex));
            if (frame != null)
            {
                m_frames[stamp.FrameIndex] = frame;
                return frame;
            }
            EnsureSheets();
            if (m_sheets.TryGetValue(stamp.FrameIndex, out var cell))
            {
                m_frames[stamp.FrameIndex] = cell.Image;
                return cell.Image;
            }
            m_frameMisses.Add(stamp.FrameIndex);
        }
        return null;
    }

    private HdImage LoadKey(string key)
    {
        MaybeRefreshFromDisk();
        if (!IsSafeKey(key))
            return null;
        if (m_keys.TryGetValue(key, out var cached))
            return cached;
        if (m_keyMisses.Contains(key))
            return null;

        foreach (var root in m_roots)
        {
            var path = ResolvePath(root, key + ".png");
            if (path == null || !File.Exists(path))
                continue;
            var image = LoadPng(path);
            if (image != null)
            {
                m_keys[key] = image;
                return image;
            }
        }
        m_keyMisses.Add(key);
        return null;
    }

    private HdImage LoadPng(string path)
    {
        var write = File.GetLastWriteTimeUtc(path).Ticks;
        if (m_files.TryGetValue(path, out var cached) && cached.Ticks == write)
            return cached.Image;

        HdImage image = null;
        try
        {
            using var bitmap = SKBitmap.Decode(path);
            if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0)
                return null;
            var colors = bitmap.Pixels;
            var pixels = new int[colors.Length];
            for (var i = 0; i < colors.Length; i++)
            {
                var color = colors[i];
                pixels[i] = color.Blue | (color.Green << 8) | (color.Red << 16) | (color.Alpha << 24);
            }
            var native = false;
            var anchorX = 0;
            var anchorY = 0;
            ReadAnchor(Path.ChangeExtension(path, ".json"), ref native, ref anchorX, ref anchorY);
            image = new HdImage(bitmap.Width, bitmap.Height, pixels, anchorX, anchorY, native);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }

        m_files[path] = new CacheEntry(write, image);
        return image;
    }

    private static void ReadAnchor(string jsonPath, ref bool native, ref int anchorX, ref int anchorY)
    {
        if (!File.Exists(jsonPath))
            return;
        using var document = JsonDocument.Parse(File.ReadAllText(jsonPath));
        var root = document.RootElement;
        if (!root.TryGetProperty("anchorX", out var x) || !root.TryGetProperty("anchorY", out var y))
            return;
        native = true;
        anchorX = x.GetInt32();
        anchorY = y.GetInt32();
    }

    private void MaybeRefreshFromDisk()
    {
        var now = Stopwatch.GetTimestamp();
        if (m_diskStampReady && now < m_nextDiskCheck)
            return;
        m_nextDiskCheck = now + ReloadIntervalTicks;
        var stamp = ComputeDiskStamp();
        if (m_diskStampReady && stamp != m_diskStamp)
            InvalidateLookups();
        m_diskStamp = stamp;
        m_diskStampReady = true;
    }

    private void InvalidateLookups()
    {
        m_keys.Clear();
        m_keyMisses.Clear();
        m_frames.Clear();
        m_frameMisses.Clear();
        m_sheets = new Dictionary<int, SheetCell>();
        m_sheetStamp = long.MinValue;
    }

    private long ComputeDiskStamp()
    {
        long stamp = 17;
        foreach (var root in m_roots)
        {
            stamp = unchecked(stamp * 31 + StampPath(root));
            foreach (var directory in SheetDirectories(root))
            {
                stamp = unchecked(stamp * 31 + StampPath(directory));
                if (!Directory.Exists(directory))
                    continue;
                foreach (var json in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
                    stamp = unchecked(stamp * 31 + File.GetLastWriteTimeUtc(json).Ticks);
            }
        }
        foreach (var path in m_files.Keys)
            stamp = unchecked(stamp * 31 + StampPath(path));
        foreach (var key in m_keyMisses)
        {
            foreach (var root in m_roots)
            {
                var path = ResolvePath(root, key + ".png");
                if (path != null)
                    stamp = unchecked(stamp * 31 + StampPath(path));
            }
        }
        return stamp;
    }

    private static long StampPath(string path)
    {
        try
        {
            if (File.Exists(path))
                return File.GetLastWriteTimeUtc(path).Ticks;
            if (Directory.Exists(path))
                return Directory.GetLastWriteTimeUtc(path).Ticks;
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return 0;
    }

    private void EnsureSheets()
    {
        if (m_sheetStamp != long.MinValue)
            return;

        long stamp = 17;
        foreach (var root in m_roots)
        {
            foreach (var directory in SheetDirectories(root))
            {
                if (!Directory.Exists(directory))
                    continue;
                foreach (var json in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
                    stamp = unchecked(stamp * 31 + File.GetLastWriteTimeUtc(json).Ticks);
            }
        }

        var map = new Dictionary<int, SheetCell>();
        foreach (var root in m_roots)
        {
            foreach (var directory in SheetDirectories(root))
            {
                if (!Directory.Exists(directory))
                    continue;
                foreach (var json in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
                    ReadSheet(root, json, map);
            }
        }
        m_sheets = map;
        m_sheetStamp = stamp;
    }

    private static IEnumerable<string> SheetDirectories(string root)
    {
        yield return Path.Combine(root, "sprites", "sheets");
        yield return Path.Combine(root, "heroes");
        var heroes = Path.Combine(root, "heroes");
        if (!Directory.Exists(heroes))
            yield break;
        foreach (var child in Directory.EnumerateDirectories(heroes))
            yield return child;
    }

    private void ReadSheet(string root, string jsonPath, Dictionary<int, SheetCell> map)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var element = document.RootElement;
            if (!element.TryGetProperty("image", out var imageName) ||
                !element.TryGetProperty("cellWidth", out var cellWidthElement) ||
                !element.TryGetProperty("cellHeight", out var cellHeightElement) ||
                !element.TryGetProperty("columns", out var columnsElement) ||
                !element.TryGetProperty("frames", out var framesElement) ||
                framesElement.ValueKind != JsonValueKind.Array)
                return;

            var cellWidth = cellWidthElement.GetInt32();
            var cellHeight = cellHeightElement.GetInt32();
            var columns = columnsElement.GetInt32();
            if (cellWidth <= 0 || cellHeight <= 0 || columns <= 0)
                return;

            var imagePath = ResolvePath(root, Path.Combine(Path.GetDirectoryName(jsonPath) ?? root, imageName.GetString() ?? ""));
            if (imagePath == null)
                return;
            var sheet = LoadPng(imagePath);
            if (sheet == null)
                return;

            var native = false;
            var anchorX = 0;
            var anchorY = 0;
            if (element.TryGetProperty("anchorX", out var anchorXElement) && element.TryGetProperty("anchorY", out var anchorYElement))
            {
                native = true;
                anchorX = anchorXElement.GetInt32();
                anchorY = anchorYElement.GetInt32();
            }

            var index = 0;
            foreach (var frame in framesElement.EnumerateArray())
            {
                var frameIndex = frame.GetInt32();
                if (!map.ContainsKey(frameIndex))
                {
                    var cellX = index % columns;
                    var cellY = index / columns;
                    var image = ExtractCell(sheet, cellX * cellWidth, cellY * cellHeight, cellWidth, cellHeight, anchorX, anchorY, native);
                    if (image != null)
                        map.Add(frameIndex, new SheetCell(image));
                }
                index++;
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (JsonException)
        {
        }
        catch (FormatException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static HdImage ExtractCell(HdImage sheet, int x, int y, int width, int height, int anchorX, int anchorY, bool native)
    {
        if (x < 0 || y < 0 || x + width > sheet.Width || y + height > sheet.Height)
            return null;
        var pixels = new int[width * height];
        for (var row = 0; row < height; row++)
            Array.Copy(sheet.Pixels, (y + row) * sheet.Width + x, pixels, row * width, width);
        return new HdImage(width, height, pixels, anchorX, anchorY, native);
    }

    private static bool IsSafeKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;
        if (key.Contains("..", StringComparison.Ordinal))
            return false;
        return !Path.IsPathRooted(key);
    }

    private static string ResolvePath(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relative))
            return null;
        string full;
        string rootFull;
        try
        {
            rootFull = Path.GetFullPath(root);
            full = Path.GetFullPath(Path.IsPathRooted(relative) ? relative : Path.Combine(root, relative));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        var prefix = rootFull.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            !full.Equals(rootFull, StringComparison.OrdinalIgnoreCase))
            return null;
        return full;
    }

    private readonly record struct CacheEntry(long Ticks, HdImage Image);
    private readonly record struct SheetCell(HdImage Image);
}
