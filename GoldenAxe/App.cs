using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace GoldenAxe;

internal sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            var quality = Live3DQuality.Balanced;
            foreach (var arg in args)
                if (arg.StartsWith("--quality=", StringComparison.OrdinalIgnoreCase) &&
                    Enum.TryParse<Live3DQuality>(arg[10..], true, out var preset) && Enum.IsDefined(preset))
                    quality = preset;
            desktop.MainWindow = new GameWindow(!Array.Exists(args, a => a == "--mute"), quality,
                Array.Exists(args, a => a == "--fps"), Array.Exists(args, a => a == "--offscreen"));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
