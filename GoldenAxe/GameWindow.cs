using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;

namespace GoldenAxe;

internal sealed class GameWindow : Window
{
    private readonly Stopwatch m_clock = new();
    private readonly Stopwatch m_statsClock = new();
    private int m_frames;
    private double m_fps;
    private bool m_closed, m_pendingFrame, m_frameReady, m_qualityKeyHeld, m_fpsKeyHeld;
    private readonly bool m_offscreen;
    private readonly int[] m_frame = new int[ArcadeData.Width * ArcadeData.Height];
    private readonly int[] m_hdFrame = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
    private readonly CrtDisplay m_image = new();
    private readonly DisplayModeController m_display = new();
    private readonly HdPresenter m_hd = HdPresenter.CreateDefault();
    private readonly Live3DPresenter m_live3D;
    private readonly Live3DView m_live3DView = new() { IsHitTestVisible = false };
    private readonly TextBlock m_stats = new()
    {
        Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(200, 10, 12, 17)),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(12), Padding = new Thickness(8, 4), FontSize = 13, IsHitTestVisible = false
    };
    private readonly HdDrawLog m_hdLog = new();
    private readonly HelpOverlay m_help = new();
    private readonly TextBlock m_cameraTuner = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        Background = new SolidColorBrush(Color.FromArgb(210, 16, 16, 20)),
        Foreground = Brushes.White,
        Margin = new Thickness(12),
        Padding = new Thickness(10, 6),
        IsHitTestVisible = false,
        IsVisible = false
    };
    private readonly PresentationEffects m_effects = new();
    private bool m_tunerKeyHeld;
    private bool m_displayKeyHeld;
    private bool m_hdKeyHeld;
    private bool m_live3DKeyHeld;
    private bool m_overlayKeyHeld;
    private bool m_helpKeyHeld;
    private bool m_vfxKeyHeld;
    private bool m_stage1KeyHeld;
    private readonly GameBackdrop m_backdrop = new();
    private readonly Cursor m_hiddenCursor = new(StandardCursorType.None);
    private WindowState m_windowedState;
    private bool m_fullscreenKeyHeld;
    private readonly Campaign m_campaign;
    private GamepadController m_gamepad;
    private readonly TextBlock m_padNotice = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Background = new SolidColorBrush(Color.FromArgb(210, 16, 16, 20)), Foreground = Brushes.White,
        Margin = new Thickness(12), Padding = new Thickness(10, 6),
        TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false, IsVisible = false
    };
    private double m_noticeTime;

    public GameWindow(bool sound, Live3DQuality quality, bool fps, bool offscreen)
    {
        Title = "Golden Axe";
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://GoldenAxe/Assets/GoldenAxe.ico")));
        Width = 960;
        Height = 672;
        MinWidth = ArcadeData.Width;
        MinHeight = ArcadeData.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.Black;
        m_stats.IsVisible = fps;
        m_offscreen = offscreen;
        var layers = new Grid { ClipToBounds = true, Children = { m_backdrop } };
        if (!offscreen)
            layers.Children.Add(m_live3DView);
        layers.Children.AddRange([m_image, m_padNotice, m_cameraTuner, m_stats, m_help.Toast, m_help.Card]);
        Content = layers;
        SizeChanged += (_, e) =>
        {
            var scale = Math.Min(e.NewSize.Width / GlDevice.Width, e.NewSize.Height / GlDevice.Height);
            m_live3DView.Width = GlDevice.Width * scale;
            m_live3DView.Height = GlDevice.Height * scale;
        };
        PropertyChanged += (_, change) =>
        {
            if (change.Property == WindowStateProperty)
                Cursor = WindowState == WindowState.FullScreen ? m_hiddenCursor : null;
        };
        m_campaign = new Campaign(sound);
        m_live3D = new Live3DPresenter(m_hd, quality);
        m_live3DView.Present = RenderHosted;
        m_live3DView.Detached = m_live3D.DetachHost;
        m_help.ShowToast("Loading Live 3D · Press F1 for Help");
        Opened += (_, _) =>
        {
            m_gamepad = GamepadController.TryOpen(m_campaign.SetGamepadKey);
            if (m_gamepad != null)
                m_gamepad.Connected += name =>
                {
                    m_padNotice.Text = $"Connected · {name}";
                    m_padNotice.IsVisible = true;
                    m_noticeTime = 3;
                };
            m_live3D.BeginLoading();
            m_statsClock.Start();
            m_clock.Start();
            RequestAnimationFrame(Animate);
        };
        Deactivated += (_, _) =>
        {
            m_fullscreenKeyHeld = false;
            m_displayKeyHeld = false;
            m_hdKeyHeld = false;
            m_live3DKeyHeld = false;
            m_overlayKeyHeld = false;
            m_helpKeyHeld = false;
            m_vfxKeyHeld = false;
            m_tunerKeyHeld = false;
            m_qualityKeyHeld = m_fpsKeyHeld = false;
            m_campaign.ClearInput();
        };
        Closed += (_, _) =>
        {
            m_closed = true;
            m_gamepad?.Dispose();
            m_campaign.Dispose();
            m_live3D.Dispose();
            m_image.Dispose();
            m_backdrop.Dispose();
            m_hiddenCursor.Dispose();
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Alt;
        if (e.Key == Key.F1)
        {
            if (!m_helpKeyHeld)
                m_help.Toggle();
            m_helpKeyHeld = true;
        }
        else if (e.Key == Key.F2)
        {
            if (!m_displayKeyHeld)
            {
                m_display.Cycle();
                ShowModeToast();
            }
            m_displayKeyHeld = true;
        }
        else if (e.Key == Key.F3)
        {
            if (!m_hdKeyHeld)
            {
                m_display.ToggleHd();
                ShowModeToast();
            }
            m_hdKeyHeld = true;
        }
        else if (e.Key == Key.F4)
        {
            if (!m_live3DKeyHeld)
            {
                m_display.ToggleLive3D();
                ShowModeToast();
            }
            m_live3DKeyHeld = true;
        }
        else if (e.Key == Key.F10)
        {
            if (!m_qualityKeyHeld)
            {
                m_live3D.Quality = (Live3DQuality)(((int)m_live3D.Quality + 1) % 3);
                m_help.ShowToast($"Live 3D quality · {m_live3D.Quality}");
            }
            m_qualityKeyHeld = true;
        }
        else if (e.Key == Key.F11)
        {
            if (!m_fpsKeyHeld)
                m_stats.IsVisible = !m_stats.IsVisible;
            m_fpsKeyHeld = true;
        }
        else if (e.Key == Key.F5 && m_display.UseLive3D)
        {
            if (!m_overlayKeyHeld)
                m_live3D.DebugOverlay = !m_live3D.DebugOverlay;
            m_overlayKeyHeld = true;
        }
        else if (e.Key == Key.F6)
        {
            if (!m_vfxKeyHeld)
            {
                m_effects.Enabled = !m_effects.Enabled;
                m_help.ShowToast(m_effects.Enabled ? "Lighting & VFX on" : "Lighting & VFX off");
            }
            m_vfxKeyHeld = true;
        }
        else if (e.Key == Key.F12)
        {
            var on = CoopSettings.ToggleFriendlyFire();
            m_help.ShowToast(on ? "Friendly fire ON" : "Friendly fire OFF");
        }
        else if (e.Key == Key.F8 && m_display.UseLive3D)
        {
            if (!m_stage1KeyHeld)
            {
                var enabled = !(Stage1Environment3D.Enabled && CampEnvironment3D.Enabled && Stage2Environment3D.Enabled && Stage3Environment3D.Enabled);
                Stage1Environment3D.Enabled = enabled;
                CampEnvironment3D.Enabled = enabled;
                Stage2Environment3D.Enabled = enabled;
                Stage3Environment3D.Enabled = enabled;
                m_help.ShowToast(enabled
                    ? "Full 3D Stage 1 / Stage 2 / Stage 3 / Camp environment on"
                    : "Full 3D Stage 1 / Stage 2 / Stage 3 / Camp environment off");
            }
            m_stage1KeyHeld = true;
        }
        else if (e.Key == Key.F7 && m_display.UseLive3D)
        {
            if (!m_tunerKeyHeld)
            {
                Live3DCameraTuner.Visible = !Live3DCameraTuner.Visible;
                m_cameraTuner.IsVisible = Live3DCameraTuner.Visible;
                m_cameraTuner.Text = Live3DCameraTuner.HudText();
                m_help.ShowToast(Live3DCameraTuner.Visible ? "Camera Tuner on" : "Camera Tuner off");
            }
            m_tunerKeyHeld = true;
        }
        else if (Live3DCameraTuner.Visible && m_display.UseLive3D && Live3DCameraTuner.TryHandle(e.Key))
        {
            m_cameraTuner.Text = Live3DCameraTuner.HudText();
        }
        else if (e.Key == Key.Enter && (m_fullscreenKeyHeld || e.KeyModifiers == modifier))
        {
            if (!m_fullscreenKeyHeld)
            {
                m_fullscreenKeyHeld = true;
                if (WindowState == WindowState.FullScreen)
                    WindowState = m_windowedState;
                else
                {
                    m_windowedState = WindowState;
                    WindowState = WindowState.FullScreen;
                }
            }
        }
        else if (!IsDisplayModifier(e.Key) &&
                 !(Live3DCameraTuner.Visible && e.Key is Key.I or Key.K or Key.J or Key.L or Key.U or Key.O or Key.Y or Key.H or Key.R))
            m_campaign.SetKey(e.Key, true);
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.F1)
            m_helpKeyHeld = false;
        else if (e.Key == Key.F2)
            m_displayKeyHeld = false;
        else if (e.Key == Key.F3)
            m_hdKeyHeld = false;
        else if (e.Key == Key.F4)
            m_live3DKeyHeld = false;
        else if (e.Key == Key.F5)
            m_overlayKeyHeld = false;
        else if (e.Key == Key.F6)
            m_vfxKeyHeld = false;
        else if (e.Key == Key.F7)
            m_tunerKeyHeld = false;
        else if (e.Key == Key.F8)
            m_stage1KeyHeld = false;
        else if (e.Key == Key.F10)
            m_qualityKeyHeld = false;
        else if (e.Key == Key.F11)
            m_fpsKeyHeld = false;
        else if (e.Key == Key.Enter && m_fullscreenKeyHeld)
            m_fullscreenKeyHeld = false;
        if (e.Key != Key.F5 || !m_display.UseLive3D)
        {
            if (!IsDisplayModifier(e.Key) && e.Key is not (Key.F1 or Key.F2 or Key.F3 or Key.F4 or Key.F6 or Key.F7 or Key.F8 or Key.F10 or Key.F11) &&
                !(Live3DCameraTuner.Visible && e.Key is Key.I or Key.K or Key.J or Key.L or Key.U or Key.O or Key.Y or Key.H or Key.R))
                m_campaign.SetKey(e.Key, false);
        }
        e.Handled = true;
    }

    // A display shortcut must also leave an idle title screen or demo playing.
    private static bool IsDisplayModifier(Key key) => OperatingSystem.IsMacOS()
        ? key is Key.LWin or Key.RWin
        : key is Key.LeftAlt or Key.RightAlt;

    private void ShowModeToast() => m_help.ShowToast($"{m_display.ModeLabel} | Press F1 for Help");

    private string StatusLine()
    {
        var backend = m_live3D.BackendName;
        if (m_live3D.FallbackReason != null)
            backend += " · " + m_live3D.FallbackReason;
        var path = m_live3D.DirectFrame ? "direct" : "bitmap";
        return $"{m_display.ModeLabel} · {backend} · {m_live3D.LoadedRigCount} rigs · VFX {(m_effects.Enabled ? "on" : "off")}\n" +
            $"{m_live3D.Adapter} · {m_live3D.Quality} · {m_live3D.Samples}× samples · {path} · {m_fps:F0} FPS";
    }

    private void Animate(TimeSpan time)
    {
        if (m_closed) return;
        UpdateFrame();
        RequestAnimationFrame(Animate);
    }

    private void RenderHosted(GlDevice device, uint framebuffer, int width, int height)
    {
        if (m_closed) return;
        if (m_live3D.CpuReady)
            OnAssetsLoaded(m_live3D.FinishLoading(device));
        if (!m_live3D.Hosted) return;
        var pending = m_pendingFrame;
        m_pendingFrame = false;
        if (!pending)
            m_live3D.UploadNext();
        // Avalonia may redraw the GL surface more often than the simulation. Always
        // refill the host framebuffer so a skipped present cannot flash 2D sprites or
        // an uninitialized NVIDIA back buffer.
        if (!m_frameReady || !m_display.UseLive3D || !m_live3D.Available)
            return;
        if (m_campaign.ActiveGame != null)
            PresentLive(m_campaign.ActiveGame, framebuffer, width, height);
        else if (m_campaign.TitleActive)
            PresentTitle(framebuffer, width, height);
    }

    private void OnAssetsLoaded(bool ok)
    {
        m_display.SetLive3DAvailable(ok);
        m_help.ShowToast(ok ? $"Live 3D ready · {m_live3D.Quality} · F10 changes quality" :
            $"HD Modern · {m_live3D.FallbackReason}");
    }

    private void UpdateFrame()
    {
        var elapsed = m_clock.Elapsed.TotalSeconds;
        m_clock.Restart();
        m_gamepad?.Poll(IsActive);
        if (m_padNotice.IsVisible)
        {
            m_noticeTime -= elapsed;
            m_padNotice.Opacity = Math.Clamp(m_noticeTime * 2, 0, 1);
            m_padNotice.IsVisible = m_noticeTime > 0;
        }
        if (m_statsClock.Elapsed.TotalSeconds >= 0.5)
        {
            m_fps = m_frames / m_statsClock.Elapsed.TotalSeconds;
            m_frames = 0;
            m_statsClock.Restart();
            m_stats.Text = $"{m_fps:F0} FPS · {m_live3D.Quality} · {m_live3D.Adapter ?? m_live3D.BackendName}";
        }
        m_help.Update(elapsed, m_help.Visible ? StatusLine() : "");
        if (m_live3D.CpuReady)
        {
            if (!m_offscreen && m_live3DView.ContextReady)
                m_live3DView.RequestNextFrameRendering();
            else
                OnAssetsLoaded(m_live3D.FinishLoading());
        }
        else if (!m_live3D.Loading && !m_live3D.Available && m_display.Live3DAvailable)
            OnAssetsLoaded(m_live3D.TryInitialize());
        if (m_live3D.HasUploads && m_campaign.ActiveGame == null)
        {
            if (m_live3D.Hosted) m_live3DView.RequestNextFrameRendering();
            else m_live3D.UploadNext();
        }

        var live = m_display.UseLive3D && m_live3D.Available;
        // Stage 1 uploads classic HUD and gameplay pixels directly. Keep those pixels even with an HD pack.
        m_hdLog.Catalog = m_display.UseHd && !(live && Live3DWorld.IsActive(m_campaign.ActiveGame)) ? m_hd.Catalog : null;
        m_campaign.HdLog = m_display.UseHd ? m_hdLog : null;
        m_campaign.HideLive3DActor = live ? actor => m_live3D.ShouldRender3D(actor, m_campaign.ActiveGame) : null;
        m_campaign.HideLive3DCaptives = live;
        m_campaign.HideLive3DAirstrike = live && m_live3D.CanDrawAirstrike;
        m_campaign.Update(elapsed);
        m_campaign.HideTitleEmblem = live && m_campaign.TitleActive;
        if (m_campaign.HideTitleEmblem)
            m_campaign.Redraw();
        m_campaign.CopyFrame(m_frame);
        var game = m_campaign.ActiveGame;
        var vfx = m_display.UseHd && m_effects.Enabled;
        if (vfx)
        {
            try
            {
                m_effects.Update(game, (float)elapsed, live && Live3DWorld.IsActive(game) && m_live3D.Adapter != null);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("Lighting & VFX update failed: " + ex);
                vfx = false;
            }
        }
        m_live3D.Lighting = vfx ? m_effects.Rig : null;
        m_live3D.Particles = vfx ? m_effects.Pool : null;
        m_pendingFrame = false;
        if (live && game != null)
        {
            if (m_live3D.Hosted)
            {
                m_pendingFrame = true;
                m_live3DView.RequestNextFrameRendering();
            }
            else
                PresentLive(game);
        }
        else if (live && m_campaign.TitleActive)
        {
            if (m_live3D.Hosted)
            {
                m_pendingFrame = true;
                m_live3DView.RequestNextFrameRendering();
            }
            else
                PresentTitle();
        }
        else if (m_display.UseHd)
        {
            m_hd.Present(m_frame, ArcadeData.Width, ArcadeData.Height, m_hdLog, m_hdFrame);
            RunePuzzleOverlay.DrawPresented(m_hdFrame, GlDevice.Width, GlDevice.Height, game);
            ShowHd(game, vfx);
        }
        else
        {
            m_image.IsVisible = true;
            m_image.Update(m_frame, ArcadeData.Width, ArcadeData.Height, ClientSize, RenderScaling, m_display.UseCrt, smooth: false);
            m_frames++;
        }
        m_backdrop.Update(m_frame, ClientSize);
        m_frameReady = true;
    }

    private readonly int[] m_titleBackground = new int[ArcadeData.Width * ArcadeData.Height];

    private void PresentTitle(uint? target = null, int width = GlDevice.Width, int height = GlDevice.Height)
    {
        m_campaign.CopyTitleBackground(m_titleBackground);
        if (!m_live3D.PresentTitle(m_frame, m_titleBackground, m_hdLog, m_hdFrame,
                m_campaign.TitleElapsedTicks, m_campaign.TitleBrightness))
        {
            m_campaign.HideTitleEmblem = false;
            m_campaign.Redraw();
            m_campaign.CopyFrame(m_frame);
            m_hd.Present(m_frame, ArcadeData.Width, ArcadeData.Height, m_hdLog, m_hdFrame);
        }
        ShowHd(null, false);
        _ = target;
        _ = width;
        _ = height;
    }

    private void PresentLive(Game game, uint? target = null, int width = GlDevice.Width, int height = GlDevice.Height)
    {
        if (!m_live3D.Present(m_frame, m_hdLog, game, m_hdFrame,
                m_campaign.NeedsPresentedFrame ? null : target, width, height))
        {
            m_display.FallBackToHd();
            ShowModeToast();
            m_campaign.HideLive3DActor = null;
            m_campaign.HideLive3DCaptives = false;
            m_campaign.Redraw();
            m_campaign.CopyFrame(m_frame);
            m_hd.Present(m_frame, ArcadeData.Width, ArcadeData.Height, m_hdLog, m_hdFrame);
            ShowHd(game, m_live3D.Lighting != null);
            return;
        }
        if (m_live3D.DirectFrame)
        {
            m_image.IsVisible = false;
            m_frames++;
            return;
        }
        if (m_live3D.NeedsSpriteRestore(game))
        {
            m_campaign.HideLive3DActor = actor => m_live3D.ShouldSuppressSprite(actor, game);
            m_campaign.HideLive3DCaptives = m_live3D.ShouldSuppressCaptives(game);
            m_campaign.Redraw();
            m_campaign.CopyFrame(m_frame);
            m_live3D.Recompose(m_frame, m_hdLog, game, m_hdFrame);
        }
        ShowHd(game, m_live3D.Lighting != null && !m_live3D.DrewWorld);
    }

    private void ShowHd(Game game, bool effects)
    {
        if (effects)
        {
            try { m_effects.Composite(m_hdFrame, GlDevice.Width, GlDevice.Height, game); }
            catch (Exception ex) { Trace.WriteLine("Lighting & VFX composite failed: " + ex); }
        }
        if (m_campaign.NeedsPresentedFrame)
            m_campaign.CapturePresentedFrame(m_hdFrame, GlDevice.Width, GlDevice.Height);
        m_image.IsVisible = true;
        m_image.Update(m_hdFrame, GlDevice.Width, GlDevice.Height, ClientSize, RenderScaling, crt: false, smooth: true);
        m_frames++;
    }
}
