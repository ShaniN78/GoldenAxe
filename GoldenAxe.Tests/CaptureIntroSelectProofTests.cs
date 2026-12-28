using System;
using System.IO;
using System.Reflection;
using Avalonia.Input;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

[Explicit("Writes intro and hero-select proof frames for the pull request.")]
public class CaptureIntroSelectProofTests
{
    [Test]
    public void CaptureTitleAndSelectProofFrames()
    {
        Directory.CreateDirectory("/opt/cursor/artifacts");
        CaptureTitle();
        CaptureSelect();
        Assert.That(File.Exists("/opt/cursor/artifacts/intro_3d_emblem.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/select_1p_zorder.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/select_2p_both_hands.png"), Is.True);
        Assert.That(File.Exists("/opt/cursor/artifacts/select_difficulty_screen.png"), Is.True);
    }

    private static void CaptureTitle()
    {
        using var campaign = new Campaign(sound: false);
        for (var i = 0; i <= Campaign.IntroDurationTicks / 6; i++)
            campaign.Update(0.1);
        for (var i = 0; i < 420; i++)
            campaign.Update(1.0 / 60);

        var hd = HdPresenter.CreateDefault();
        using var presenter = new Live3DPresenter(hd);
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        var background = new int[classic.Length];
        var dest = new int[GlDevice.Width * GlDevice.Height];
        var log = new HdDrawLog { Catalog = hd.Catalog, Screen = "title" };

        campaign.HideTitleEmblem = presenter.TryInitialize() && presenter.FallbackReason == null;
        campaign.Redraw();
        campaign.CopyFrame(classic);
        campaign.CopyTitleBackground(background);
        if (campaign.HideTitleEmblem &&
            presenter.PresentTitle(classic, background, log, dest, campaign.TitleElapsedTicks, campaign.TitleBrightness))
        {
            SaveBgra("/opt/cursor/artifacts/intro_3d_emblem.png", dest, GlDevice.Width, GlDevice.Height);
            return;
        }

        campaign.HideTitleEmblem = false;
        campaign.Redraw();
        campaign.CopyFrame(classic);
        hd.Present(classic, ArcadeData.Width, ArcadeData.Height, log, dest);
        SaveBgra("/opt/cursor/artifacts/intro_3d_emblem.png", dest, GlDevice.Width, GlDevice.Height);
        Assert.Ignore(presenter.FallbackReason ?? "OpenGL context unavailable for the 3D title emblem.");
    }

    private static void CaptureSelect()
    {
        using var campaign = new Campaign(sound: false);
        for (var i = 0; i <= Campaign.IntroDurationTicks / 6; i++)
            campaign.Update(0.1);
        campaign.SetKey(Key.LeftCtrl, true);
        campaign.SetKey(Key.LeftCtrl, false);
        campaign.Update(1.0 / 60);

        var selection = Field<HeroSelection>(campaign, "m_selection");
        Assert.That(selection, Is.Not.Null);

        // Spin until Ido is behind another hero so the proof frame shows the z-order fix.
        for (var spin = 0; spin < 8; spin++)
        {
            var figures = selection.CaptureCarousel();
            var ido = Array.Find(figures, f => f.Hero == 0);
            var front = figures[^1];
            if (ido.Depth < front.Depth - 0.2)
                break;
            campaign.SetKey(Key.Right, true);
            campaign.SetKey(Key.Right, false);
            for (var t = 0; t < 60; t++)
                campaign.Update(1.0 / 60);
        }
        for (var t = 0; t < 20; t++)
            campaign.Update(1.0 / 60);
        SaveCampaign(campaign, "/opt/cursor/artifacts/select_1p_zorder.png");

        campaign.SetKey(Key.D2, true);
        campaign.SetKey(Key.D2, false);
        campaign.Update(1.0 / 60);
        campaign.SetKey(Key.D, true);
        campaign.SetKey(Key.D, false);
        for (var t = 0; t < 40; t++)
            campaign.Update(1.0 / 60);
        SaveCampaign(campaign, "/opt/cursor/artifacts/select_2p_both_hands.png");

        campaign.SetKey(Key.LeftCtrl, true);
        campaign.SetKey(Key.LeftCtrl, false);
        campaign.Update(1.0 / 60);
        campaign.SetKey(Key.F, true);
        campaign.SetKey(Key.F, false);
        campaign.Update(1.0 / 60);
        var difficulty = Field<HeroSelection>(campaign, "m_selection");
        Assert.That(difficulty.ChoosingDifficulty, Is.True);
        Assert.That(difficulty.Difficulty, Is.EqualTo(Difficulty.Arcade));
        SaveCampaign(campaign, "/opt/cursor/artifacts/select_difficulty_screen.png");
    }

    private static void SaveCampaign(Campaign campaign, string path)
    {
        var hd = HdPresenter.CreateDefault();
        var classic = new int[ArcadeData.Width * ArcadeData.Height];
        var dest = new int[GlDevice.Width * GlDevice.Height];
        var log = Field<HdDrawLog>(campaign, "HdLog") ?? new HdDrawLog();
        campaign.HdLog = log;
        log.Catalog = hd.Catalog;
        campaign.Redraw();
        campaign.CopyFrame(classic);
        hd.Present(classic, ArcadeData.Width, ArcadeData.Height, log, dest);
        SaveBgra(path, dest, GlDevice.Width, GlDevice.Height);
    }

    private static T Field<T>(object target, string name)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var field = target.GetType().GetField(name, flags);
        if (field != null)
            return (T)field.GetValue(target);
        var property = target.GetType().GetProperty(name, flags);
        return (T)property!.GetValue(target);
    }

    private static void SaveBgra(string path, int[] pixels, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var bytes = new byte[pixels.Length * 4];
        Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.OpenWrite(path);
        data.SaveTo(stream);
    }
}
