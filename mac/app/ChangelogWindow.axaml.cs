using Avalonia.Controls;

namespace StickerBench;

public partial class ChangelogWindow : Window
{
    public ChangelogWindow() : this(new(), () => { }) { }

    public ChangelogWindow(AppSettings settings, Action save)
    {
        InitializeComponent();
        List.ItemsSource = Changelog.Releases;
        CheckBox.IsChecked = settings.CheckForUpdates;
        CheckBox.IsCheckedChanged += (_, _) => { settings.CheckForUpdates = CheckBox.IsChecked == true; save(); };
        CloseButton.Click += (_, _) => Close();
    }
}
