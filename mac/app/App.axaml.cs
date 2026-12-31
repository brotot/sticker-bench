using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using StickerBench.Labels;

namespace StickerBench;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        LabelElement.DefaultFont = "Helvetica Neue";
    }

    private void OnWhatsNew(object? s, EventArgs e) =>
        ((ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow as MainWindow)?.ShowChangelog();

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            Dispatcher.UIThread.UnhandledException += (_, a) =>
            {
                if (!window.IsVisible) return;
                a.Handled = true;
                _ = Dialog.Show(window, $"Something went wrong, but your label is still open.\n\n{a.Exception.Message}", "OK");
            };

            // A label opened from Finder, or dropped on the Dock icon
            if (this.TryGetFeature<IActivatableLifetime>() is { } activation)
                activation.Activated += (_, e) =>
                {
                    if (e is FileActivatedEventArgs { Files: [var file, ..] } && file.TryGetLocalPath() is { } path) window.OpenFromFinder(path);
                };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
