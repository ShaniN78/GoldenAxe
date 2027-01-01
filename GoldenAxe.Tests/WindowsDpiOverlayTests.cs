using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace GoldenAxe.Tests;

[NonParallelizable]
public class WindowsDpiOverlayTests
{
    [Test]
    public void OverlayRowBytesArePixelWidthTimesFourNeverPixelWidth()
    {
        Assert.That(RunePuzzleOverlay.RowBytes(ArcadeData.Width), Is.EqualTo(ArcadeData.Width * 4));
        Assert.That(RunePuzzleOverlay.RowBytes(GlDevice.Width), Is.EqualTo(GlDevice.Width * 4));
        Assert.That(RunePuzzleOverlay.RowBytes(GlDevice.Width), Is.Not.EqualTo(GlDevice.Width),
            "passing pixel width where a byte stride is required packs four overlay copies into each HD row");
        Assert.That(RunePuzzleOverlay.RowBytes(960), Is.EqualTo(3840));
        Assert.That(RunePuzzleOverlay.RowBytes(1200), Is.EqualTo(4800));
    }

    [Test]
    public void DrawPresentedRequiresTheDestinationBufferDimensions()
    {
        var game = OpenStage1Puzzle();
        var dest = new int[GlDevice.Width * GlDevice.Height];
        Array.Fill(dest, unchecked((int)0xff203040));
        var before = (int[])dest.Clone();

        RunePuzzleOverlay.DrawPresented(dest, 960, 672, game);
        Assert.That(dest, Is.EqualTo(before),
            "a host-sized overlay draw must not reinterpret the 1280x896 HD buffer with a 960-pixel stride");

        RunePuzzleOverlay.DrawPresented(dest, ArcadeData.Width, ArcadeData.Height, game);
        Assert.That(dest, Is.EqualTo(before),
            "a 320x224 overlay draw must not pack four copies into each 1280-wide HD row");
    }

    [Test]
    public void LightsOutPromptAndBirthdayOverlaysStaySingleAndUntiledOnTheHdBuffer()
    {
        AssertSmoothOverlay(OpenStage1Puzzle(), "LIGHTS-OUT");

        var prompt = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        prompt.Hero.X = prompt.RuneChests.Chest.X;
        prompt.Hero.Z = prompt.RuneChests.Chest.Z + 8;
        prompt.Hero.Y = prompt.Ground(prompt.Hero.X, prompt.Hero.Z);
        Assert.That(prompt.RuneChests.PromptVisible, Is.True);
        AssertPromptIsSingle(prompt);

        var birthday = new Game(new ArcadeData(ArcadeData.AssetDirectory, 2));
        birthday.RuneChests.ForceSolveForCapture();
        Assert.That(birthday.RuneChests.BirthdayVisible, Is.True);
        AssertSmoothOverlay(birthday, "HAPPY BIRTHDAY");
    }

    [Test]
    public void HostedLive3DPresentKeepsPuzzleOverlayUntiledWhenTheWindowIsNot1280x896()
    {
        var game = OpenStage1Puzzle();
        using var presenter = new Live3DPresenter(HdPresenter.CreateDefault());
        Assert.That(presenter.TryInitialize(), Is.True, presenter.FallbackReason);
        var native = Present(presenter, game, GlDevice.Width, GlDevice.Height);
        var hosted = Present(presenter, game, 960, 672);
        Assert.That(DiffCount(native, hosted), Is.LessThan(2000),
            "a 960x672 host present must composite the same 1280x896 overlay and scene as a native HD present");
        Assert.That(ScanlineDelta(hosted), Is.LessThan(20.0),
            "the puzzle overlay must not scanline-interleave when the host viewport is smaller than the HD buffer");
    }

    [TestCase(1.0)]
    [TestCase(1.25)]
    [TestCase(1.5)]
    [TestCase(2.0)]
    public void HostFramebufferPixelsFollowAvaloniaDpiScaling(double scaling)
    {
        var pixels = Live3DSurface.HostPixelSize(960, 672, scaling);
        Assert.That(pixels.Width, Is.EqualTo(Math.Max(1, (int)(960 * scaling))));
        Assert.That(pixels.Height, Is.EqualTo(Math.Max(1, (int)(672 * scaling))));
        Assert.That(Live3DSurface.ReadbackWidth, Is.EqualTo(GlDevice.Width));
        Assert.That(Live3DSurface.ReadbackHeight, Is.EqualTo(GlDevice.Height));
        var readback = Live3DSurface.CompositeViewport(hostTarget: false, pixels.Width, pixels.Height);
        Assert.That(readback.Width, Is.EqualTo(GlDevice.Width),
            "readback FBOs stay 1280x896 at every DPI scale");
        Assert.That(readback.Height, Is.EqualTo(GlDevice.Height));
        var host = Live3DSurface.CompositeViewport(hostTarget: true, pixels.Width, pixels.Height);
        Assert.That(host, Is.EqualTo(pixels),
            "the Avalonia host framebuffer viewport must use physical pixels");
    }

    [Test]
    public void PresenterAndCompositorKeepHdOverlayAndReadbackSizes()
    {
        var presenter = File.ReadAllText(FindRepoFile("GoldenAxe", "Live3D", "Live3DPresenter.cs"));
        Assert.That(presenter, Does.Contain("DrawPresented(destination, GlDevice.Width, GlDevice.Height, game)"));
        Assert.That(presenter, Does.Not.Contain("DrawPresented(destination, m_width"));
        var compositor = File.ReadAllText(FindRepoFile("GoldenAxe", "Live3D", "WorldCompositor.cs"));
        Assert.That(compositor, Does.Contain("Live3DSurface.CompositeViewport"));
        var view = File.ReadAllText(FindRepoFile("GoldenAxe", "Live3D", "Live3DView.cs"));
        Assert.That(view, Does.Contain("Live3DSurface.HostPixelSize"));
    }

    private static Game OpenStage1Puzzle()
    {
        var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
        game.RuneChests.ForceOpen(game.Hero);
        Assert.That(game.PuzzleOverlayOpen, Is.True);
        return game;
    }

    private static void AssertSmoothOverlay(Game game, string label)
    {
        var dest = new int[GlDevice.Width * GlDevice.Height];
        Array.Fill(dest, unchecked((int)0xff101014));
        RunePuzzleOverlay.DrawPresented(dest, GlDevice.Width, GlDevice.Height, game);
        Assert.That(dest.Count(p => p != unchecked((int)0xff101014)), Is.GreaterThan(1000),
            label + " overlay must paint the HD buffer");
        Assert.That(ScanlineDelta(dest), Is.LessThan(20.0),
            label + " overlay must not scanline-interleave");
    }

    private static void AssertPromptIsSingle(Game game)
    {
        var dest = new int[GlDevice.Width * GlDevice.Height];
        Array.Fill(dest, unchecked((int)0xff101014));
        RunePuzzleOverlay.DrawPresented(dest, GlDevice.Width, GlDevice.Height, game);
        var gold = 0;
        var minX = GlDevice.Width;
        var maxX = 0;
        for (var i = 0; i < dest.Length; i++)
        {
            var p = dest[i];
            var r = (p >> 16) & 255;
            var g = (p >> 8) & 255;
            var b = p & 255;
            if (r < 180 || g < 140 || b > 140)
                continue;
            gold++;
            var x = i % GlDevice.Width;
            minX = Math.Min(minX, x);
            maxX = Math.Max(maxX, x);
        }
        Assert.That(gold, Is.GreaterThan(40), "UNLOCK CHEST prompt must draw gold pixels");
        Assert.That(maxX - minX, Is.LessThan(GlDevice.Width / 2),
            "UNLOCK CHEST must stay a single prompt, not copies stretched across the HD buffer");
    }

    private static int[] Present(Live3DPresenter presenter, Game game, int width, int height)
    {
        var log = new HdDrawLog();
        var renderer = new ArcadeRenderer(game.Data)
        {
            HdLog = log,
            HideLive3DActor = actor => presenter.ShouldRender3D(actor, game)
        };
        var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, game.Data.Palette);
        renderer.Draw(screen, game);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        screen.CopyToBgra(classic);
        var dest = new int[GlDevice.Width * GlDevice.Height];
        Assert.That(presenter.Present(classic, log, game, dest, width: width, height: height), Is.True);
        return dest;
    }

    private static int DiffCount(int[] a, int[] b)
    {
        var diff = 0;
        for (var i = 0; i < a.Length; i++)
            if (((a[i] ^ b[i]) & 0xffffff) != 0)
                diff++;
        return diff;
    }

    private static double ScanlineDelta(int[] px)
    {
        double sum = 0;
        var n = 0;
        for (var y = 80; y < 200; y++)
        for (var x = 0; x < GlDevice.Width; x++)
        {
            var a = px[y * GlDevice.Width + x];
            var b = px[(y + 1) * GlDevice.Width + x];
            sum += Math.Abs((a & 255) - (b & 255)) + Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)) +
                   Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255));
            n++;
        }
        return sum / n;
    }

    private static string FindRepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException(string.Join("/", parts));
    }
}
