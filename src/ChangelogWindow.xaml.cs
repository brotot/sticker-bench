using System.Windows;

namespace StickerBench;

public partial class ChangelogWindow : Window
{
    public ChangelogWindow()
    {
        InitializeComponent();
        List.ItemsSource = Changelog.Releases;
    }
}
