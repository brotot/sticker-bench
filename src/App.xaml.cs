using System.Windows;

namespace StickerBench;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, a) =>
        {
            MessageBox.Show($"Something went wrong, but your label is still open.\n\n{a.Exception.Message}", "Sticker Bench",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            a.Handled = MainWindow is { IsLoaded: true };
        };
        base.OnStartup(e);
    }
}
