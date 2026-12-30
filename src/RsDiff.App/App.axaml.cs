using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RsDiff.App.ViewModels;
using RsDiff.App.Views;

namespace RsDiff.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainViewModel();
            // Added after the saved library loaded. Not the restart's "--restore-after <id>" (they became library folders).
            if (desktop.Args is { Length: > 0 } args) vm.StartupPaths.AddRange(RsDiff.Core.Library.Backups.WithoutRestoreArgs(args));
            desktop.MainWindow = new MainWindow { DataContext = vm };
            SingleInstance.Listen(paths => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (desktop.MainWindow is { } window)
                {
                    if (window.WindowState == Avalonia.Controls.WindowState.Minimized) window.WindowState = Avalonia.Controls.WindowState.Normal;
                    window.Activate();
                }
                _ = vm.OpenPathsAsync(paths);
            }));
            // An unexpected error in a click or key handler closed the app without a word. Now it is written to
            // crash.log (next to library.json), shown at the bottom, and the app carries on.
            Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                Program.LogCrash(e.Exception);
                try { vm.ReportProblem($"Unexpected error: {e.Exception.Message} (details in crash.log)"); }
                catch (Exception) { /* reporting must not fail */ }
                e.Handled = true;
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
