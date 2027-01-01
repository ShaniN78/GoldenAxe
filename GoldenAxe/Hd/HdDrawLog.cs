// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>Names of files the HD pipeline looks up under an HD asset root.</summary>
internal static class HdAssetKeys
{
    public const int Scale = 4;

    public static string Frame(int index) => "sprites/frame-" + index.ToString("D4");

    public static string Portrait(string hero) => "hud/portrait-" + hero;

    public static string Select(string hero) => "select/" + hero;

    public static string StageLayer(int areaIndex, bool camp, string layer)
    {
        var area = "stages/area-" + (areaIndex + 1) + "/" + layer;
        return camp ? "stages/area-" + (areaIndex + 1) + "/camp/" + layer : area;
    }

    public static string HeroForPortraitTile(int tile) => tile switch
    {
        0x1a0 => "ax",
        0x1a4 => "tyris",
        0x1a8 => "gilius",
        _ => "tile-" + tile.ToString("X")
    };
}

/// <summary>One arcade sprite submission, in 320×224 screen space. Hitboxes are not involved.</summary>
internal readonly record struct HdSpriteStamp(
    int FrameIndex, int Left, int Top, int Width, int Height,
    int AnchorX, int AnchorY, bool FlipX, bool FlipY, string KeyOverride, byte Opacity = 255);

/// <summary>A tile layer's screen placement. Pixel size is the layer in arcade pixels.</summary>
internal readonly record struct HdLayerStamp(
    string Name, int ScreenX, int ScreenY, int PixelWidth, int PixelHeight, bool Wrap);

/// <summary>The 16×16 HUD portrait block.</summary>
internal readonly record struct HdPortraitStamp(string HeroKey, int Left, int Top, int Width, int Height);

/// <summary>Classic rendering can query overrides without loading the desktop image decoder.</summary>
internal interface IHdOverrides
{
    bool HasSpriteOverride(HdSpriteStamp stamp);
    bool HasOverride(string key);
}

/// <summary>
/// Optional side channel filled while the classic renderer draws.
/// HD mode replays this list at 4×. When a catalog override exists, classic pixels for that stamp are skipped.
/// The owner clears it once per frame before drawing.
/// </summary>
internal sealed class HdDrawLog
{
    public string Screen { get; set; } = "game";
    public int AreaIndex { get; set; }
    public bool IsCamp { get; set; }
    public (int X, int Y) SceneShake { get; set; }
    public byte[] OutputCurve { get; set; }
    public bool HasBackground { get; private set; }
    public int[] BackgroundBgra { get; private set; }
    public List<HdSpriteStamp> Sprites { get; } = new();
    public List<HdLayerStamp> Layers { get; } = new();
    public List<HdPortraitStamp> Portraits { get; } = new();

    /// <summary>Optional catalog used to skip classic pixels when an HD override exists.</summary>
    public IHdOverrides Catalog { get; set; }

    public bool HasPriorityMask { get; private set; }
    public byte[] PriorityMask { get; private set; }
    public bool HasHudMask { get; private set; }
    public byte[] HudMask { get; private set; }
    public bool HasGameplayMask { get; private set; }
    public byte[] GameplayMask { get; private set; }
    private byte[] m_hudBaseline;
    private byte[] m_gameplayBaseline;

    public bool HasSpriteOverride(HdSpriteStamp stamp) => Catalog?.HasSpriteOverride(stamp) == true;

    public bool HasOverride(string key) => Catalog?.HasOverride(key) == true;

    public bool HasLayerOverride(string name)
    {
        if (Catalog == null || string.IsNullOrEmpty(name))
            return false;
        if (IsCamp && HasOverride(HdAssetKeys.StageLayer(AreaIndex, true, name)))
            return true;
        return HasOverride(HdAssetKeys.StageLayer(AreaIndex, false, name));
    }

    public void Clear()
    {
        Screen = "game";
        AreaIndex = 0;
        IsCamp = false;
        SceneShake = default;
        OutputCurve = null;
        HasBackground = false;
        HasPriorityMask = false;
        if (PriorityMask != null)
            Array.Clear(PriorityMask);
        HasHudMask = false;
        if (HudMask != null)
            Array.Clear(HudMask);
        HasGameplayMask = false;
        if (GameplayMask != null)
            Array.Clear(GameplayMask);
        Sprites.Clear();
        Layers.Clear();
        Portraits.Clear();
    }

    public void CaptureBackground(PixelScreenData screen)
    {
        var length = screen.Width * screen.Height;
        if (BackgroundBgra == null || BackgroundBgra.Length != length)
            BackgroundBgra = new int[length];
        screen.CopyToBgra(BackgroundBgra, applyOutputCurve: false);
        HasBackground = true;
    }

    public void EnsurePriorityMask(int length)
    {
        if (PriorityMask == null || PriorityMask.Length != length)
            PriorityMask = new byte[length];
        HasPriorityMask = true;
    }

    public void MarkPriorityPixel(int offset)
    {
        if (PriorityMask != null && (uint)offset < (uint)PriorityMask.Length)
            PriorityMask[offset] = 1;
    }

    public void CaptureGameplayBaseline(PixelScreenData screen)
    {
        var length = screen.Width * screen.Height;
        if (m_gameplayBaseline == null || m_gameplayBaseline.Length != length)
            m_gameplayBaseline = new byte[length];
        screen.Pixels.CopyTo(m_gameplayBaseline, 0);
    }

    public void FinishGameplayOverlay(PixelScreenData screen)
    {
        var length = screen.Width * screen.Height;
        if (m_gameplayBaseline == null || m_gameplayBaseline.Length != length)
            return;
        if (GameplayMask == null || GameplayMask.Length != length)
            GameplayMask = new byte[length];
        var pixels = screen.Pixels;
        for (var i = 0; i < length; i++)
            GameplayMask[i] = pixels[i] != m_gameplayBaseline[i] ? (byte)1 : (byte)0;
        HasGameplayMask = true;
    }

    public void CaptureHudBaseline(PixelScreenData screen)
    {
        var length = screen.Width * screen.Height;
        if (m_hudBaseline == null || m_hudBaseline.Length != length)
            m_hudBaseline = new byte[length];
        screen.Pixels.CopyTo(m_hudBaseline, 0);
    }

    /// <summary>Moves gameplay and priority masks with <see cref="PixelScreenData.OffsetScene"/>.</summary>
    public void ShiftOverlayMasks(int dx, int dy, int width, int height)
    {
        if (dx == 0 && dy == 0)
            return;
        if (HasGameplayMask && GameplayMask != null)
            ShiftMask(GameplayMask, dx, dy, width, height);
        if (HasPriorityMask && PriorityMask != null)
            ShiftMask(PriorityMask, dx, dy, width, height);
    }

    private static void ShiftMask(byte[] mask, int dx, int dy, int width, int height)
    {
        if (mask.Length < width * height)
            return;
        var shifted = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            var sourceY = Math.Clamp(y - dy, 0, height - 1);
            for (var x = 0; x < width; x++)
            {
                var sourceX = Math.Clamp(x - dx, 0, width - 1);
                shifted[y * width + x] = mask[sourceY * width + sourceX];
            }
        }
        shifted.CopyTo(mask, 0);
    }

    public void FinishHudMask(PixelScreenData screen)
    {
        var length = screen.Width * screen.Height;
        if (m_hudBaseline == null || m_hudBaseline.Length != length)
            return;
        if (HudMask == null || HudMask.Length != length)
            HudMask = new byte[length];
        var pixels = screen.Pixels;
        for (var i = 0; i < length; i++)
            HudMask[i] = pixels[i] != m_hudBaseline[i] ? (byte)1 : (byte)0;
        HasHudMask = true;
    }
}
