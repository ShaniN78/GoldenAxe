using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace GoldenAxe;

internal sealed class GameWindow : Window
{
    private readonly Stopwatch m_clock = new();
    private readonly DispatcherTimer m_timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 60) };
    private readonly int[] m_frame = new int[ArcadeData.Width * ArcadeData.Height];
    private readonly int[] m_hdFrame = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
    private readonly CrtDisplay m_image = new();
    private readonly DisplayModeController m_display = new();
    private readonly HdPresenter m_hd = HdPresenter.CreateDefault();
    private readonly Live3DPresenter m_live3D;
    private readonly Live3DView m_live3DView = new()
    {
        Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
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

    public GameWindow(bool sound)
    {
        Title = "Golden Axe";
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://GoldenAxe/Assets/GoldenAxe.ico")));
        Width = 960;
        Height = 672;
        MinWidth = ArcadeData.Width;
        MinHeight = ArcadeData.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.Black;
        Content = new Grid { ClipToBounds = true, Children = { m_backdrop, m_image, m_live3DView, m_padNotice, m_cameraTuner, m_help.Toast, m_help.Card } };
        PropertyChanged += (_, change) =>
        {
            if (change.Property == WindowStateProperty)
                Cursor = WindowState == WindowState.FullScreen ? m_hiddenCursor : null;
        };
        m_campaign = new Campaign(sound);
        m_live3D = new Live3DPresenter(m_hd);
        if (!m_live3D.TryInitialize())
            m_display.FallBackToHd();
        m_display.SetLive3DAvailable(m_live3D.Available);
        m_help.ShowToast($"{m_display.ModeLabel} | Press F1 for Help");
        m_timer.Tick += (_, _) => UpdateFrame();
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
            m_clock.Start();
            m_timer.Start();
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
            m_campaign.ClearInput();
        };
        Closed += (_, _) =>
        {
            m_timer.Stop();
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
                if (!m_live3D.Available)
                    m_live3D.TryInitialize();
                m_display.SetLive3DAvailable(m_live3D.Available);
                m_display.ToggleLive3D();
                ShowModeToast();
            }
            m_live3DKeyHeld = true;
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
        else if (e.Key == Key.F8 && m_display.UseLive3D)
        {
            if (!m_stage1KeyHeld)
            {
                Stage1Environment3D.Enabled = !Stage1Environment3D.Enabled;
                m_help.ShowToast(Stage1Environment3D.Enabled
                    ? "Stage 1 full 3D environment on"
                    : "Stage 1 full 3D environment off");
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
        else if (e.Key == Key.Enter && m_fullscreenKeyHeld)
            m_fullscreenKeyHeld = false;
        if (e.Key != Key.F5 || !m_display.UseLive3D)
        {
            if (!IsDisplayModifier(e.Key) && e.Key is not (Key.F1 or Key.F2 or Key.F3 or Key.F4 or Key.F6 or Key.F7 or Key.F8) &&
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
        if (!string.IsNullOrEmpty(m_live3D.FallbackReason) && m_live3D.BackendName == "Software 3D")
            backend += " · " + m_live3D.FallbackReason;
        var vfx = m_effects.Enabled ? "Lighting & VFX on" : "Lighting & VFX off";
        return $"{m_display.ModeLabel}  |  {backend}  |  {m_live3D.LoadedRigCount} rigs from Assets/3D/  |  {vfx}";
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
        m_help.Update(elapsed, StatusLine());

        var live = m_display.UseLive3D && m_live3D.Available;
        m_hdLog.Catalog = m_display.UseHd ? m_hd.Catalog : null;
        m_campaign.HdLog = m_display.UseHd ? m_hdLog : null;
        m_campaign.HideLive3DActor = live ? actor => m_live3D.ShouldRender3D(actor, m_campaign.ActiveGame) : null;
        m_campaign.HideLive3DCaptives = live;
        m_campaign.Update(elapsed);
        m_campaign.CopyFrame(m_frame);
        var game = m_campaign.ActiveGame;
        var vfx = m_display.UseHd && m_effects.Enabled;
        if (vfx)
        {
            try
            {
                m_effects.Update(game, (float)elapsed);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("Lighting & VFX update failed: " + ex);
                vfx = false;
            }
        }
        m_live3D.Lighting = vfx ? m_effects.Rig : null;
        if (live)
        {
            if (!m_live3D.Present(m_frame, m_hdLog, game, m_hdFrame) ||
                m_live3D.NeedsSpriteRestore(game))
            {
                if (!m_live3D.Available)
                {
                    m_display.FallBackToHd();
                    ShowModeToast();
                    m_campaign.HideLive3DActor = null;
                    m_campaign.HideLive3DCaptives = false;
                    m_campaign.Redraw();
                    m_campaign.CopyFrame(m_frame);
                    m_hd.Present(m_frame, ArcadeData.Width, ArcadeData.Height, m_hdLog, m_hdFrame);
                }
                else
                {
                    m_campaign.HideLive3DActor = actor => m_live3D.ShouldSuppressSprite(actor, game);
                    m_campaign.HideLive3DCaptives = m_live3D.ShouldSuppressCaptives(game);
                    m_campaign.Redraw();
                    m_campaign.CopyFrame(m_frame);
                    if (!m_live3D.Present(m_frame, m_hdLog, game, m_hdFrame))
                    {
                        m_display.FallBackToHd();
                        ShowModeToast();
                        m_campaign.HideLive3DActor = null;
                        m_campaign.HideLive3DCaptives = false;
                        m_campaign.Redraw();
                        m_campaign.CopyFrame(m_frame);
                        m_hd.Present(m_frame, ArcadeData.Width, ArcadeData.Height, m_hdLog, m_hdFrame);
                    }
                }
            }
            if (vfx)
                CompositeVfx(game, live: true);
            m_image.Update(m_hdFrame, m_display.SourceWidth, m_display.SourceHeight, ClientSize, RenderScaling, crt: false, smooth: true);
        }
        else if (m_display.UseHd)
        {
            m_hd.Present(m_frame, ArcadeData.Width, ArcadeData.Height, m_hdLog, m_hdFrame);
            if (vfx)
                CompositeVfx(game, live: false);
            m_image.Update(m_hdFrame, m_display.SourceWidth, m_display.SourceHeight, ClientSize, RenderScaling, crt: false, smooth: true);
        }
        else
            m_image.Update(m_frame, ArcadeData.Width, ArcadeData.Height, ClientSize, RenderScaling, m_display.UseCrt, smooth: false);
        m_backdrop.Update(m_frame, ClientSize);
    }

    private void CompositeVfx(Game game, bool live)
    {
        if (!m_effects.Enabled)
            return;
        try
        {
            m_effects.Composite(m_hdFrame, m_display.SourceWidth, m_display.SourceHeight, game);
        }
        catch (Exception ex)
        {
            Trace.WriteLine("Lighting & VFX composite failed: " + ex);
            if (live && m_live3D.Available)
                m_live3D.Present(m_frame, m_hdLog, game, m_hdFrame);
            else
                m_hd.Present(m_frame, ArcadeData.Width, ArcadeData.Height, m_hdLog, m_hdFrame);
        }
    }
}
