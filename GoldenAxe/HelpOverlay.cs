using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GoldenAxe;

/// <summary>F1 Help & Shortcuts card and the brief display-mode toast.</summary>
internal sealed class HelpOverlay
{
    private readonly Border m_card;
    private readonly TextBlock m_status;
    private readonly TextBlock m_toast;
    private double m_toastTime;

    public HelpOverlay()
    {
        m_status = Line("", 13, FontWeight.SemiBold, Color.FromRgb(255, 220, 120));
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(Title("Help & Shortcuts"));
        body.Children.Add(Heading("Display & 3D"));
        body.Children.Add(Line("F1  -  Show / hide Help & Shortcuts"));
        body.Children.Add(Line("F2  -  Cycle display mode (Classic CRT -> Classic Original -> HD Modern -> Live 3D)"));
        body.Children.Add(Line("F3  -  Toggle HD Modern / Classic"));
        body.Children.Add(Line("F4  -  Toggle Live 3D mode"));
        body.Children.Add(Line("F5  -  Hitbox & foot-anchor debug overlay (Live 3D) / Quick Save (Classic & HD)"));
        body.Children.Add(Line("F6  -  Toggle Lighting & VFX (Live 3D and HD Modern)"));
        body.Children.Add(Line("F7  -  Live 3D Camera Tuner (I/K pitch, J/L yaw, U/O scale, Y/H foot Y, R reset)"));
        body.Children.Add(Line("F8  -  Toggle full 3D Stage 1 / Stage 2 Turtle Village / Stage 3 town / Camp world (Live 3D)"));
        body.Children.Add(Line("F10  -  Cycle Low / Balanced / High quality     F11  -  Toggle FPS and GPU"));
        body.Children.Add(Line(OperatingSystem.IsMacOS()
            ? "Cmd+Enter  -  Toggle Fullscreen"
            : "Alt+Enter  -  Toggle Fullscreen"));
        body.Children.Add(Heading("Player 1"));
        body.Children.Add(Line("Arrow keys  -  Move     Double-tap Left / Right  -  Run"));
        body.Children.Add(Line("P or Numpad 1  -  Attack, choose a hero, advance dialogue, skip the map"));
        body.Children.Add(Line("O or Numpad 2  -  Jump     I or Numpad 3  -  Cast magic"));
        body.Children.Add(Line("Ctrl / Space / Tab  -  Legacy attack / jump / magic"));
        body.Children.Add(Line("Enter or 1  -  Start / continue"));
        body.Children.Add(Line("Shift + O or Shift + Space  -  Dismount"));
        body.Children.Add(Heading("Player 2"));
        body.Children.Add(Line("W A S D  -  Move     Double-tap A / D  -  Run"));
        body.Children.Add(Line("F  -  Attack     G  -  Jump     H  -  Cast magic"));
        body.Children.Add(Line("2, Right Shift, or gamepad 2 Start  -  Join / continue"));
        body.Children.Add(Line("Shift + G  -  Dismount"));
        body.Children.Add(Line("Down + Attack in air  -  Plunge (downward stab)"));
        body.Children.Add(Heading("Co-op & system"));
        body.Children.Add(Line("F12  -  Toggle friendly fire (ON by default, arcade-authentic)"));
        body.Children.Add(Line("Esc or Pause  -  Pause or resume     Esc  -  Back from difficulty, or return from hero selection to the title"));
        body.Children.Add(Line("Rune chests  -  Stand close and press Attack or Jump. Esc or Magic closes the puzzle."));
        body.Children.Add(Line("F9  -  Load the saved area"));
        body.Children.Add(Line("Gamepad 1  -  Player 1     Gamepad 2  -  Player 2     One pad stays on Player 1"));
        body.Children.Add(Line("USB / Bluetooth gamepad  -  D-pad or left stick move; X attack; Y jump; B magic; LB + jump dismount; Start pause/join; Back title"));
        body.Children.Add(Heading("Live status"));
        body.Children.Add(m_status);

        m_card = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(220, 12, 12, 16)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(180, 220, 190, 90)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(22, 16),
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            IsHitTestVisible = false,
            Child = new Viewbox { Child = body, StretchDirection = StretchDirection.DownOnly }
        };

        m_toast = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromArgb(200, 16, 16, 20)),
            Foreground = Brushes.White,
            Margin = new Thickness(12),
            Padding = new Thickness(10, 6),
            IsHitTestVisible = false,
            IsVisible = false
        };
    }

    public Control Card => m_card;

    public Control Toast => m_toast;

    public bool Visible => m_card.IsVisible;

    public void Toggle() => m_card.IsVisible = !m_card.IsVisible;

    public void ShowToast(string text)
    {
        m_toast.Text = text;
        m_toast.IsVisible = true;
        m_toast.Opacity = 1;
        m_toastTime = 3.5;
    }

    public void Update(double elapsed, string status)
    {
        m_status.Text = status.Replace('·', '|').Replace("—", "-");
        if (!m_toast.IsVisible)
            return;
        m_toastTime -= elapsed;
        m_toast.Opacity = Math.Clamp(m_toastTime * 2, 0, 1);
        m_toast.IsVisible = m_toastTime > 0;
    }

    private static TextBlock Title(string text) => new()
    {
        Text = text,
        FontSize = 22,
        FontWeight = FontWeight.Bold,
        Foreground = Brushes.White,
        Margin = new Thickness(0, 0, 0, 6)
    };

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontSize = 14,
        FontWeight = FontWeight.SemiBold,
        Foreground = new SolidColorBrush(Color.FromRgb(180, 210, 255)),
        Margin = new Thickness(0, 8, 0, 2)
    };

    private static TextBlock Line(string text, double size = 13, FontWeight weight = FontWeight.Normal, Color? color = null) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        Foreground = new SolidColorBrush(color ?? Color.FromRgb(235, 235, 240)),
        TextWrapping = TextWrapping.Wrap
    };
}
