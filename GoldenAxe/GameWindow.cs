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
    private readonly HdDrawLog m_hdLog = new();
    private bool m_displayKeyHeld;
    private bool m_hdKeyHeld;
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
        Content = new Grid { ClipToBounds = true, Children = { m_backdrop, m_image, m_padNotice } };
        PropertyChanged += (_, change) =>
        {
            if (change.Property == WindowStateProperty)
                Cursor = WindowState == WindowState.FullScreen ? m_hiddenCursor : null;
        };
        m_campaign = new Campaign(sound);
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
            m_campaign.ClearInput();
        };
        Closed += (_, _) =>
        {
            m_timer.Stop();
            m_gamepad?.Dispose();
            m_campaign.Dispose();
            m_image.Dispose();
            m_backdrop.Dispose();
            m_hiddenCursor.Dispose();
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Alt;
        if (e.Key == Key.F2)
        {
            if (!m_displayKeyHeld)
                m_display.Cycle();
            m_displayKeyHeld = true;
        }
        else if (e.Key == Key.F3)
        {
            if (!m_hdKeyHeld)
                m_display.ToggleHd();
            m_hdKeyHeld = true;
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
        else if (!IsDisplayModifier(e.Key))
            m_campaign.SetKey(e.Key, true);
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.F2)
            m_displayKeyHeld = false;
        else if (e.Key == Key.F3)
            m_hdKeyHeld = false;
        else if (e.Key == Key.Enter && m_fullscreenKeyHeld)
            m_fullscreenKeyHeld = false;
        else if (!IsDisplayModifier(e.Key))
            m_campaign.SetKey(e.Key, false);
        e.Handled = true;
    }

    // A display shortcut must also leave an idle title screen or demo playing.
    private static bool IsDisplayModifier(Key key) => OperatingSystem.IsMacOS()
        ? key is Key.LWin or Key.RWin
        : key is Key.LeftAlt or Key.RightAlt;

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
        m_hdLog.Catalog = m_display.UseHd ? m_hd.Catalog : null;
        m_campaign.HdLog = m_display.UseHd ? m_hdLog : null;
        m_campaign.Update(elapsed);
        m_campaign.CopyFrame(m_frame);
        if (m_display.UseHd)
        {
            m_hd.Present(m_frame, ArcadeData.Width, ArcadeData.Height, m_hdLog, m_hdFrame);
            m_image.Update(m_hdFrame, m_display.SourceWidth, m_display.SourceHeight, ClientSize, RenderScaling, crt: false, smooth: true);
        }
        else
            m_image.Update(m_frame, ArcadeData.Width, ArcadeData.Height, ClientSize, RenderScaling, m_display.UseCrt, smooth: false);
        m_backdrop.Update(m_frame, ClientSize);
    }
}
