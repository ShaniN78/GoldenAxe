using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using NUnit.Framework;
using Silk.NET.OpenGL;
using SkiaSharp;

namespace GoldenAxe.Tests;

public partial class Live3DWorldPassTests
{
    [Test, Category("HardwareTiming"), Explicit("Replay fixed Stage 1 checkpoints on a real GL device in Release.")]
    public void BenchmarkStage1()
    {
        var frames = int.Parse(Environment.GetEnvironmentVariable("GOLDENAXE_BENCH_FRAMES") ?? "100");
        Assert.That(frames, Is.Positive);
        var qualities = (Environment.GetEnvironmentVariable("GOLDENAXE_BENCH_QUALITY") ?? "Low,Balanced,High")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.That(qualities, Is.Not.Empty);
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data, random: new Random(42));
        var controller = new CodedController();
        var hd = HdPresenter.CreateDefault();
        using var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("A GPU context is required for the offscreen benchmark");
        using var presenter = new Live3DPresenter(hd, Live3DQuality.Balanced);
        var gl = device.Gl;
        var target = gl.GenFramebuffer();
        var color = gl.GenRenderbuffer();
        var previous = Stage1Environment3D.Enabled;
        try
        {
            // A separate renderbuffer stands in for Avalonia's output. No swap or display time is measured.
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, color);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Rgba8, GlDevice.Width, GlDevice.Height);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, target);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                RenderbufferTarget.Renderbuffer, color);
            Assert.That(gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer), Is.EqualTo(GLEnum.FramebufferComplete));
            var startup = Stopwatch.StartNew();
            presenter.BeginLoading();
            while (!presenter.CpuReady)
                Thread.Sleep(5);
            Assert.That(presenter.FinishLoading(device), Is.True, presenter.FallbackReason);
            while (presenter.HasUploads)
                presenter.UploadNext();
            gl.Finish();
            TestContext.Progress.WriteLine($"GPU {device.Adapter}, {device.ApiName}, preload {startup.Elapsed.TotalSeconds:F2}s");
            var report = TestArtifacts.Output("stage1.csv");
            TestContext.Progress.WriteLine(report);
            using var csv = new StreamWriter(report) { AutoFlush = true };
            csv.WriteLine("scene,progress,actors,quality,samples,path,frames,median_ms,p95_ms,p99_ms,restores");

            Stage1Environment3D.Enabled = true;
            for (var i = 0; i < 90 && game.Opening != null; i++)
                game.Tick(controller.Read(game));
            for (var i = 0; i < 24; i++)
                game.Tick(default);
            foreach (var checkpoint in new[] { 4160, 4900, 5312 })
            {
                for (var tick = 0; game.Progress < checkpoint && tick < 60 * 420; tick++)
                {
                    game.Hero.Health = game.HeroHealthLimit;
                    game.Tick(controller.Read(game));
                }
                Assert.That(game.Progress, Is.GreaterThanOrEqualTo(checkpoint), "Autoplay stalled");
                var scene = checkpoint switch { 4160 => "wilderness", 4900 => "village", _ => "arena" };
                foreach (var name in qualities)
                {
                    presenter.Quality = Enum.Parse<Live3DQuality>(name, true);
                    Measure(scene, null);
                    Measure(scene, target);
                    if (checkpoint == 4900)
                    {
                        Stage1Environment3D.Enabled = false;
                        Measure("world-off", null);
                        Stage1Environment3D.Enabled = true;
                    }
                }
            }

            void Measure(string scene, uint? output)
            {
                var screen = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
                var classic = new int[ArcadeData.Width * ArcadeData.Height];
                var pixels = new int[GlDevice.Width * GlDevice.Height];
                var log = new HdDrawLog { Catalog = Stage1Environment3D.Enabled ? null : hd.Catalog };
                var renderer = new ArcadeRenderer(data) { HdLog = log };
                var effects = new PresentationEffects();
                presenter.Lighting = effects.Rig;
                presenter.Particles = effects.Pool;
                Func<Fighter, bool> hide = actor => presenter.ShouldRender3D(actor, game);
                Func<Fighter, bool> restore = actor => presenter.ShouldSuppressSprite(actor, game);

                bool Draw()
                {
                    log.Clear();
                    renderer.HideLive3DActor = hide;
                    renderer.Draw(screen, game, effects: true);
                    screen.CopyToBgra(classic);
                    effects.Update(game, 1f / 60f, Stage1Environment3D.IsActive(game));
                    if (!presenter.Present(classic, log, game, pixels, output))
                        Assert.Fail(presenter.FallbackReason);
                    var redraw = presenter.NeedsSpriteRestore(game);
                    if (redraw)
                    {
                        log.Clear();
                        renderer.HideLive3DActor = restore;
                        renderer.Draw(screen, game, effects: true);
                        screen.CopyToBgra(classic);
                        presenter.Recompose(classic, log, game, pixels);
                    }
                    if (!presenter.DrewWorld)
                        effects.Composite(pixels, GlDevice.Width, GlDevice.Height, game);
                    if (output.HasValue)
                        gl.Finish(); // Include completed GPU work even when no CPU readback occurs.
                    return redraw;
                }

                for (var i = 0; i < 25; i++)
                    Draw();
                Assert.That(presenter.DrewWorld, Is.EqualTo(Stage1Environment3D.Enabled), presenter.FallbackReason);
                Assert.That(presenter.DirectFrame, Is.EqualTo(output.HasValue), "Direct frame was not verified");
                var times = new double[frames];
                var restores = 0;
                for (var i = 0; i < frames; i++)
                {
                    var start = Stopwatch.GetTimestamp();
                    var redraw = Draw();
                    times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    if (redraw)
                        restores++;
                    if (presenter.DirectFrame != output.HasValue || presenter.DrewWorld != Stage1Environment3D.Enabled)
                        Assert.Fail(presenter.FallbackReason ?? "Rendering path changed during timing");
                }
                Array.Sort(times);
                double Percentile(double q) => times[(int)Math.Ceiling(q * times.Length) - 1];
                var path = output.HasValue ? "direct" : "readback";
                var row = FormattableString.Invariant($"{scene},{game.Progress:0},{game.Actors.Count},{presenter.Quality},{presenter.Samples},{path},{frames},{Percentile(0.5):F3},{Percentile(0.95):F3},{Percentile(0.99):F3},{restores}");
                csv.WriteLine(row);
                TestContext.Progress.WriteLine(row);
                if (output.HasValue)
                    ReadDirectTarget(gl, output.Value, pixels);
                using var bmp = new SKBitmap(GlDevice.Width, GlDevice.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
                Marshal.Copy(pixels, 0, bmp.GetPixels(), pixels.Length);
                using var png = bmp.Encode(SKEncodedImageFormat.Png, 100);
                using var file = File.Create(TestArtifacts.Output($"{scene}-{presenter.Quality}-{path}.png"));
                png.SaveTo(file);
            }
        }
        finally
        {
            Stage1Environment3D.Enabled = previous;
            presenter.DetachHost(lost: false);
            gl.DeleteFramebuffer(target);
            gl.DeleteRenderbuffer(color);
        }
    }

    private static unsafe void ReadDirectTarget(GL gl, uint framebuffer, int[] pixels)
    {
        var rgba = new int[pixels.Length];
        gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, framebuffer);
        fixed (int* ptr = rgba)
            gl.ReadPixels(0, 0, GlDevice.Width, GlDevice.Height, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        GlDevice.FlipRgba(rgba, pixels);
    }
}
