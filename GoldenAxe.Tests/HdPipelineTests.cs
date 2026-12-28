// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class HdPipelineTests
{
    [Test]
    public void DisplayModeCyclesClassicFiltersThenHdAndRemembersTheClassicChoice()
    {
        var display = new DisplayModeController();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.Hd3D));
        Assert.That(display.UseLive3D, Is.True);
        Assert.That(display.UseHd, Is.True);
        Assert.That(display.UseCrt, Is.False);
        Assert.That(display.SourceWidth, Is.EqualTo(ArcadeData.Width * HdAssetKeys.Scale));
        Assert.That(display.SourceHeight, Is.EqualTo(ArcadeData.Height * HdAssetKeys.Scale));

        display.Cycle();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.ClassicCrt));
        Assert.That(display.UseCrt, Is.True);
        Assert.That(display.SourceWidth, Is.EqualTo(ArcadeData.Width));
        Assert.That(display.SourceHeight, Is.EqualTo(ArcadeData.Height));

        display.Cycle();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.ClassicOriginal));
        Assert.That(display.UseCrt, Is.False);
        Assert.That(display.SourceWidth, Is.EqualTo(320));

        display.Cycle();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.HdModern));
        Assert.That(display.UseHd, Is.True);
        Assert.That(display.UseLive3D, Is.False);
        Assert.That(display.UseCrt, Is.False);
        Assert.That(display.SourceWidth, Is.EqualTo(ArcadeData.Width * HdAssetKeys.Scale));
        Assert.That(display.SourceHeight, Is.EqualTo(ArcadeData.Height * HdAssetKeys.Scale));

        display.Cycle();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.Hd3D));

        display.Cycle();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.ClassicCrt));
        display.Cycle();
        display.ToggleHd();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.HdModern));
        display.ToggleCrt();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.HdModern));
        display.ToggleHd();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.ClassicCrt));
        display.ToggleCrt();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.ClassicOriginal));
        display.ToggleHd();
        display.ToggleHd();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.ClassicOriginal));
        display.ToggleLive3D();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.Hd3D));
        display.ToggleLive3D();
        Assert.That(display.Mode, Is.EqualTo(PictureMode.ClassicOriginal));
    }

    [Test]
    public void UpscaleKeepsFlatColorAndAHardHorizontalEdge()
    {
        var source = new int[8];
        Array.Fill(source, Pack(10, 20, 30), 0, 4);
        Array.Fill(source, Pack(240, 240, 240), 4, 4);
        var dest = new int[8 * 16];
        var scratch = new int[8 * 4];
        PixelArtUpscaler.Scale4x(source, 4, 2, dest, scratch);

        Assert.That(Red(dest[0]), Is.EqualTo(10));
        Assert.That(Red(dest[4 * 16 - 1]), Is.EqualTo(10));
        Assert.That(Red(dest[4 * 16]), Is.EqualTo(240));
        Assert.That(Red(dest[^1]), Is.EqualTo(240));
    }

    [Test]
    public void UpscaleKeepsASinglePixelCompact()
    {
        const int width = 5;
        var source = new int[width * width];
        Array.Fill(source, Pack(0, 0, 0));
        source[2 * width + 2] = Pack(255, 255, 255);
        var dest = new int[width * width * 16];
        PixelArtUpscaler.Scale4x(source, width, width, dest, new int[width * width * 4]);

        Assert.That(dest[0] & 0xffffff, Is.Zero);
        Assert.That(dest[^1] & 0xffffff, Is.Zero);
        Assert.That(Red(dest[9 * (width * 4) + 9]), Is.GreaterThan(200));
        var bright = dest.Count(pixel => ((pixel >> 16) & 255) > 200);
        Assert.That(bright, Is.InRange(4, 16));
    }

    [Test]
    public void UpscaleFollowsADiagonalInsteadOfFillingTheSquare()
    {
        const int size = 4;
        var source = new int[size * size];
        for (var i = 0; i < size; i++)
            source[i * size + i] = Pack(255, 255, 255);
        var dest = new int[size * size * 16];
        PixelArtUpscaler.Scale4x(source, size, size, dest, new int[size * size * 4]);

        var bright = dest.Count(pixel => ((pixel >> 16) & 255) > 180);
        Assert.That(bright, Is.GreaterThan(size * 4));
        Assert.That(bright, Is.LessThan(size * size * 8));
        Assert.That(Red(dest[0]), Is.GreaterThan(180));
        Assert.That(Red(dest[^1]), Is.GreaterThan(180));
        Assert.That(Red(dest[size * 4 - 1]), Is.LessThan(40));
    }

    [Test]
    public void LocalOverrideBeatsShippedArtAndMissingFilesFallBack()
    {
        using var shipped = Temp();
        using var local = Temp();
        WritePng(Path.Combine(shipped.Path, "intro.png"), 2, 2, Pack(1, 2, 3));
        WritePng(Path.Combine(local.Path, "intro.png"), 2, 2, Pack(9, 8, 7));
        WritePng(Path.Combine(shipped.Path, "sprites", "frame-0007.png"), 2, 2, Pack(4, 5, 6));
        var catalog = new HdAssetCatalog(new[] { local.Path, shipped.Path });

        var intro = catalog.TryLoad("intro");
        Assert.That(Red(intro.Pixels[0]), Is.EqualTo(9));
        Assert.That(catalog.TryLoad("does-not-exist"), Is.Null);
        Assert.That(catalog.TryLoad("../intro"), Is.Null);
        Assert.That(catalog.TrySprite(Stamp(7)).Pixels[0] & 0xffffff, Is.EqualTo(Pack(4, 5, 6) & 0xffffff));

        WritePng(Path.Combine(local.Path, "sprites", "frame-0007.png"), 2, 2, Pack(30, 0, 0));
        var preferred = new HdAssetCatalog(new[] { local.Path, shipped.Path });
        Assert.That(Red(preferred.TrySprite(Stamp(7)).Pixels[0]), Is.EqualTo(30));
    }

    [Test]
    public void SpriteSheetSuppliesFramesThatHaveNoStandalonePng()
    {
        using var root = Temp();
        var sheet = Path.Combine(root.Path, "heroes", "friend");
        Directory.CreateDirectory(sheet);
        WritePng(Path.Combine(sheet, "friend.png"), 4, 2, Pack(200, 0, 0), Pack(0, 0, 180));
        File.WriteAllText(Path.Combine(sheet, "sheet.json"), """
            {
              "image": "friend.png",
              "cellWidth": 2,
              "cellHeight": 2,
              "columns": 2,
              "anchorX": 1,
              "anchorY": 1,
              "frames": [12, 13]
            }
            """);
        var catalog = new HdAssetCatalog(new[] { root.Path });
        var first = catalog.TrySprite(Stamp(12));
        var second = catalog.TrySprite(Stamp(13));
        Assert.That(first.NativePlacement, Is.True);
        Assert.That(first.AnchorX, Is.EqualTo(1));
        Assert.That(Red(first.Pixels[0]), Is.EqualTo(200));
        Assert.That(Blue(second.Pixels[0]), Is.EqualTo(180));
        Assert.That(catalog.TrySprite(Stamp(99)), Is.Null);
    }

    [Test]
    public void MissingOverrideFallsBackToTheUpscaledFrame()
    {
        var classic = Solid(6, 4, Pack(40, 50, 60));
        var expected = new int[classic.Length * 16];
        PixelArtUpscaler.Scale4x(classic, 6, 4, expected, new int[classic.Length * 4]);
        var actual = new int[expected.Length];
        new HdCompositor().Compose(classic, 6, 4, new HdDrawLog(), new HdAssetCatalog(Array.Empty<string>()), actual, applyPostProcess: false);
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void IntroCardReplacesTheFrameAndSpritesStretchIntoArcadeBounds()
    {
        using var root = Temp();
        WritePng(Path.Combine(root.Path, "intro.png"), 1, 1, Pack(120, 120, 120));
        WritePng(Path.Combine(root.Path, "sprites", "frame-0003.png"), 1, 1, Pack(255, 0, 0));
        var catalog = new HdAssetCatalog(new[] { root.Path });
        var compositor = new HdCompositor();

        var intro = new int[2 * 2 * 16];
        var introLog = new HdDrawLog { Screen = "intro" };
        compositor.Compose(Solid(2, 2, Pack(0, 0, 0)), 2, 2, introLog, catalog, intro, applyPostProcess: false);
        Assert.That(intro, Is.All.EqualTo(Pack(120, 120, 120)));

        var frame = new int[8 * 8 * 16];
        var log = new HdDrawLog();
        log.Sprites.Add(new HdSpriteStamp(3, 1, 1, 2, 2, 1, 1, false, false, null));
        compositor.Compose(Solid(8, 8, Pack(0, 0, 0)), 8, 8, log, catalog, frame, applyPostProcess: false);
        Assert.That(Red(frame[5 * 32 + 5]), Is.EqualTo(255));
        Assert.That(frame[0] & 0xffffff, Is.Zero);
    }

    [Test]
    public void NativeAnchorAndFlipPlaceThePngOnTheArcadeAnchor()
    {
        using var root = Temp();
        var directory = Path.Combine(root.Path, "sprites");
        Directory.CreateDirectory(directory);
        WritePng(Path.Combine(directory, "frame-0004.png"), 2, 1, Pack(255, 0, 0), Pack(0, 0, 255));
        File.WriteAllText(Path.Combine(directory, "frame-0004.json"), """{ "anchorX": 0, "anchorY": 0 }""");
        var catalog = new HdAssetCatalog(new[] { root.Path });
        var dest = new int[8 * 8 * 16];
        var log = new HdDrawLog();
        log.Sprites.Add(new HdSpriteStamp(4, 0, 0, 2, 1, 2, 3, false, false, null));
        new HdCompositor().Compose(Solid(8, 8, Pack(0, 0, 0)), 8, 8, log, catalog, dest, applyPostProcess: false);

        Assert.That(Red(dest[12 * 32 + 8]), Is.EqualTo(255));
        Assert.That(Blue(dest[12 * 32 + 9]), Is.EqualTo(255));
        Assert.That(dest[0] & 0xffffff, Is.Zero);

        Array.Clear(dest);
        log.Clear();
        log.Sprites.Add(new HdSpriteStamp(4, 0, 0, 2, 1, 2, 3, true, false, null));
        new HdCompositor().Compose(Solid(8, 8, Pack(0, 0, 0)), 8, 8, log, catalog, dest, applyPostProcess: false);
        Assert.That(Blue(dest[12 * 32 + 7]), Is.EqualTo(255));
        Assert.That(Red(dest[12 * 32 + 8]), Is.EqualTo(255));
    }

    [Test]
    public void StageOverrideSitsUnderSpritesAndCampFilesWin()
    {
        using var root = Temp();
        WritePng(Path.Combine(root.Path, "stages", "area-1", "background.png"), 1, 1, Pack(0, 180, 0));
        WritePng(Path.Combine(root.Path, "stages", "area-1", "camp", "background.png"), 1, 1, Pack(0, 0, 180));
        var catalog = new HdAssetCatalog(new[] { root.Path });
        var classic = new int[64];
        var background = new int[64];
        Array.Fill(background, Pack(0, 0, 40));
        Array.Fill(classic, Pack(0, 0, 40));
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 4; x++)
            classic[y * 8 + x] = Pack(220, 20, 20);

        var log = new HdDrawLog { AreaIndex = 0 };
        log.CaptureBackground(new PixelScreenData(8, 8, new[] { new DTC.Core.Rgb(0, 0, 0), new DTC.Core.Rgb(255, 255, 255) }));
        Array.Copy(background, log.BackgroundBgra, background.Length);
        log.Layers.Add(new HdLayerStamp("background", 0, 0, 8, 8, false));
        var dest = new int[32 * 32];
        new HdCompositor().Compose(classic, 8, 8, log, catalog, dest, applyPostProcess: false);

        Assert.That(Red(dest[5 * 32 + 5]), Is.GreaterThan(180));
        Assert.That(Green(dest[5 * 32 + 26]), Is.GreaterThan(150));
        Assert.That(Red(dest[5 * 32 + 26]), Is.LessThan(40));

        log.IsCamp = true;
        new HdCompositor().Compose(classic, 8, 8, log, catalog, dest, applyPostProcess: false);
        Assert.That(Blue(dest[5 * 32 + 26]), Is.GreaterThan(150));
    }

    [Test]
    public void PortraitOverrideReplacesTheHudBlock()
    {
        using var root = Temp();
        WritePng(Path.Combine(root.Path, "hud", "portrait-tyris.png"), 1, 1, Pack(240, 30, 60));
        var log = new HdDrawLog();
        log.Portraits.Add(new HdPortraitStamp("tyris", 2, 2, 2, 2));
        var dest = new int[8 * 8 * 16];
        new HdCompositor().Compose(Solid(8, 8, Pack(0, 0, 0)), 8, 8, log, new HdAssetCatalog(new[] { root.Path }), dest, applyPostProcess: false);
        Assert.That(Red(dest[10 * 32 + 10]), Is.EqualTo(240));
        Assert.That(dest[0] & 0xffffff, Is.Zero);
        Assert.That(HdAssetKeys.HeroForPortraitTile(0x1a4), Is.EqualTo("tyris"));
        Assert.That(HdAssetKeys.Portrait("tyris"), Is.EqualTo("hud/portrait-tyris"));
    }

    [Test]
    public void PostProcessDeepensShadowsAndBloomsFireCores()
    {
        const int size = 24;
        var pixels = new int[size * size];
        Array.Fill(pixels, Pack(128, 128, 128));
        pixels[0] = Pack(20, 20, 20);
        pixels[12 * size + 12] = Pack(255, 140, 20);
        var scratch = new int[pixels.Length];
        var blur = new int[pixels.Length];
        HdPostProcess.Apply(pixels, size, size, scratch, blur);

        Assert.That(Red(pixels[0]), Is.LessThan(20));
        Assert.That(Red(pixels[1]), Is.EqualTo(128));
        Assert.That(Red(pixels[12 * size + 13]), Is.GreaterThan(128));
        Assert.That(Red(pixels[size - 1]), Is.EqualTo(128));
    }

    [Test]
    public void TranslucentOverrideBlendsOverTheUpscaledPixel()
    {
        using var root = Temp();
        WritePng(Path.Combine(root.Path, "intro.png"), 1, 1, Pack(200, 0, 0, 128));
        var dest = new int[2 * 2 * 16];
        var log = new HdDrawLog { Screen = "intro" };
        new HdCompositor().Compose(Solid(2, 2, Pack(0, 0, 0)), 2, 2, log, new HdAssetCatalog(new[] { root.Path }), dest, applyPostProcess: false);
        Assert.That(Red(dest[0]), Is.InRange(90, 110));
        Assert.That((dest[0] >> 24) & 255, Is.EqualTo(255));
    }

    [Test]
    public void ShippedIdoAssetsLoadSelectPortraitAndAxFrames()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Assets", "HD");
        Assert.That(File.Exists(Path.Combine(root, "select", "ax.png")), Is.True, root);
        Assert.That(File.Exists(Path.Combine(root, "select", "gilius.png")), Is.True, root);
        Assert.That(File.Exists(Path.Combine(root, "select", "tyris.png")), Is.True, root);
        Assert.That(File.Exists(Path.Combine(root, "screens", "select.png")), Is.True, root);
        Assert.That(File.Exists(Path.Combine(root, "hud", "portrait-ax.png")), Is.True, root);
        Assert.That(File.Exists(Path.Combine(root, "heroes", "ido", "sheet.json")), Is.True, root);
        Assert.That(File.Exists(Path.Combine(root, "heroes", "ido", "ido.png")), Is.True, root);

        var catalog = new HdAssetCatalog(new[] { root });
        var select = catalog.TryLoad("select/ax");
        var portrait = catalog.TryLoad("hud/portrait-ax");
        AssertVisible(select, 512, 512);
        AssertVisible(catalog.TryLoad("select/gilius"), 512, 512);
        AssertVisible(catalog.TryLoad("select/tyris"), 512, 512);
        AssertVisible(catalog.TryLoad("screens/select"), 1280, 896);
        AssertVisible(portrait, 128, 128);

        foreach (var frame in new[] { 14, 2, 45, 283, 1083, 450 })
        {
            var image = catalog.TrySprite(new HdSpriteStamp(frame, 0, 0, 1, 1, 0, 0, false, false, null));
            AssertVisible(image, 288, 320);
            Assert.That(image.NativePlacement, Is.True, $"frame {frame}");
            Assert.That(image.AnchorX, Is.EqualTo(144), $"frame {frame}");
            Assert.That(image.AnchorY, Is.EqualTo(296), $"frame {frame}");
        }
    }

    private static void AssertVisible(HdImage image, int width, int height)
    {
        Assert.That(image, Is.Not.Null);
        Assert.That(image.Width, Is.EqualTo(width));
        Assert.That(image.Height, Is.EqualTo(height));
        Assert.That(image.Pixels.Length, Is.EqualTo(width * height));
        Assert.That(image.Pixels.Any(pixel => ((pixel >> 24) & 255) != 0 && (pixel & 0xffffff) != 0), Is.True);
    }

    [Test]
    public void RecordingSpritesDoesNotChangeClassicPixels()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var index = Array.FindIndex(data.Frames, frame => frame.Width > 8 && frame.Height > 8);
        Assert.That(index, Is.GreaterThanOrEqualTo(0));
        var first = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var second = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data);
        renderer.Sprite(first, index, 0, 120, 90, true);
        var log = new HdDrawLog();
        renderer.HdLog = log;
        renderer.Sprite(second, index, 0, 120, 90, true);
        Assert.That(second.Pixels, Is.EqualTo(first.Pixels));
        Assert.That(log.Sprites, Has.Count.EqualTo(1));
        Assert.That(log.Sprites[0].FrameIndex, Is.EqualTo(index));
        Assert.That(log.Sprites[0].FlipX, Is.True);
        Assert.That(log.Sprites[0].Width, Is.GreaterThan(0));

        var game = new Game(data);
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        log.Clear();
        renderer.HdLog = log;
        renderer.Draw(screen, game, effects: false);
        Assert.That(log.HasBackground, Is.True);
        Assert.That(log.Layers.Select(layer => layer.Name), Does.Contain("background"));
        Assert.That(log.Layers.Select(layer => layer.Name), Does.Contain("foreground"));
        Assert.That(log.OutputCurve, Is.Not.Null);
    }

    [Test]
    public void HdOverrideSuppressesClassicSpritePixelsWhileClassicAndFallbackStayIntact()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var palette = HeroDefinition.All[0].Palette;
        var catalog = new HdAssetCatalog(new[] { Path.Combine(AppContext.BaseDirectory, "Assets", "HD") });
        var overridden = 14;
        Assert.That(catalog.TrySprite(Stamp(overridden)), Is.Not.Null);
        var fallback = -1;
        for (var index = 0; index < data.Frames.Length; index++)
        {
            var frame = data.Frames[index];
            if (index != overridden && frame.Width > 8 && frame.Height > 8 && catalog.TrySprite(Stamp(index)) == null)
            {
                fallback = index;
                break;
            }
        }
        Assert.That(data.Frames[overridden].Width, Is.GreaterThan(8));
        Assert.That(fallback, Is.GreaterThanOrEqualTo(0));

        var classic = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var hidden = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var loggedFallback = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data);

        renderer.HdLog = null;
        renderer.Sprite(classic, overridden, palette, 120, 90, false);
        Assert.That(classic.Pixels.Any(pixel => pixel != 0), Is.True);

        var log = new HdDrawLog { Catalog = catalog };
        renderer.HdLog = log;
        renderer.Sprite(hidden, overridden, palette, 120, 90, false);
        Assert.That(log.Sprites, Has.Count.EqualTo(1));
        Assert.That(log.Sprites[0].FrameIndex, Is.EqualTo(overridden));
        Assert.That(hidden.Pixels, Is.All.EqualTo(0), "classic Ax pixels must not land in the 320×224 buffer when Ido overrides the frame");

        log.Clear();
        renderer.Sprite(loggedFallback, fallback, palette, 120, 90, false);
        var fallbackClassic = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        renderer.HdLog = null;
        renderer.Sprite(fallbackClassic, fallback, palette, 120, 90, false);
        Assert.That(loggedFallback.Pixels, Is.EqualTo(fallbackClassic.Pixels));
        Assert.That(loggedFallback.Pixels.Any(pixel => pixel != 0), Is.True);
    }

    [Test]
    public void HdPortraitOverrideSuppressesClassicPortraitPixels()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var catalog = new HdAssetCatalog(new[] { Path.Combine(AppContext.BaseDirectory, "Assets", "HD") });
        Assert.That(catalog.TryLoad("hud/portrait-ax"), Is.Not.Null);

        var classic = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var hd = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data);
        renderer.Draw(classic, game, effects: false);

        var log = new HdDrawLog { Catalog = catalog };
        renderer.HdLog = log;
        renderer.Draw(hd, game, effects: false);
        Assert.That(log.Portraits, Has.Count.EqualTo(1));

        var portraitChanged = false;
        for (var y = 200; y < 216; y++)
        for (var x = 136; x < 152; x++)
        {
            if (classic.Pixels[y * ArcadeData.Width + x] != hd.Pixels[y * ArcadeData.Width + x])
                portraitChanged = true;
        }
        Assert.That(portraitChanged, Is.True, "HD portrait override should keep classic Ax portrait pixels out of the arcade buffer");
    }

    [Test]
    public void CatalogServesRepeatedLookupsFromMemoryAndHonorsThrottledReload()
    {
        using var root = Temp();
        var path = Path.Combine(root.Path, "intro.png");
        WritePng(path, 2, 2, Pack(1, 2, 3));
        var catalog = new HdAssetCatalog(new[] { root.Path });
        Assert.That(Red(catalog.TryLoad("intro").Pixels[0]), Is.EqualTo(1));

        File.Delete(path);
        Assert.That(catalog.TryLoad("intro"), Is.Not.Null, "hit must stay cached without touching disk every lookup");
        Assert.That(catalog.TryLoad("missing"), Is.Null);
        WritePng(Path.Combine(root.Path, "missing.png"), 2, 2, Pack(9, 8, 7));
        Assert.That(catalog.TryLoad("missing"), Is.Null, "miss must stay cached until the throttled reload");

        Thread.Sleep(1900);
        Assert.That(catalog.TryLoad("intro"), Is.Null, "throttled reload should notice the deleted override");
        Assert.That(Red(catalog.TryLoad("missing").Pixels[0]), Is.EqualTo(9));

        WritePng(path, 2, 2, Pack(4, 5, 6));
        var fresh = new HdAssetCatalog(new[] { root.Path });
        Assert.That(Red(fresh.TryLoad("intro").Pixels[0]), Is.EqualTo(4));
    }

    private static int Pack(int red, int green, int blue, int alpha = 255) =>
        blue | (green << 8) | (red << 16) | (alpha << 24);

    private static int Red(int pixel) => (pixel >> 16) & 255;
    private static int Green(int pixel) => (pixel >> 8) & 255;
    private static int Blue(int pixel) => pixel & 255;

    private static int[] Solid(int width, int height, int pixel)
    {
        var pixels = new int[width * height];
        Array.Fill(pixels, pixel);
        return pixels;
    }

    private static HdSpriteStamp Stamp(int frame) => new(frame, 0, 0, 2, 2, 0, 0, false, false, null);

    private static TempDir Temp() => new();

    private static void WritePng(string path, int width, int height, params int[] pixels)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var colors = new SKColor[width * height];
        for (var i = 0; i < colors.Length; i++)
        {
            var pixel = pixels[Math.Min(i, pixels.Length - 1)];
            colors[i] = new SKColor((byte)((pixel >> 16) & 255), (byte)((pixel >> 8) & 255), (byte)(pixel & 255), (byte)((pixel >> 24) & 255));
        }
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        bitmap.Pixels = colors;
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    private sealed class TempDir : IDisposable
    {
        public TempDir() => Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "goldenaxe-hd-" + Guid.NewGuid().ToString("N"));
        public string Path { get; }
        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, true);
        }
    }
}
