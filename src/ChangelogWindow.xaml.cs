using System.Windows;

namespace StickerBench;

public partial class ChangelogWindow : Window
{
    public ChangelogWindow(AppSettings settings)
    {
        InitializeComponent();
        List.ItemsSource = Changelog.Releases;
        CheckBox.IsChecked = settings.CheckForUpdates;
        CheckBox.Click += (_, _) => { settings.CheckForUpdates = CheckBox.IsChecked == true; settings.Save(); };
    }
}
