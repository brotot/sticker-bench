using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace StickerBench;

/// <summary>A short question or message. Answers with the button's text, or null when it's closed.</summary>
internal static class Dialog
{
    /// <param name="buttons">The first is the default, and Escape picks "Cancel".</param>
    public static Task<string?> Show(Window owner, string message, params string[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 20, 0, 0) };
        var window = new Window
        {
            Title = "Sticker Bench", Width = 420, SizeToContent = SizeToContent.Height, CanResize = false, CanMinimize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(22), Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, row } },
        };
        foreach (var text in buttons.Reverse()) // on a Mac the default button is on the right
        {
            var button = new Button { Content = text, IsDefault = text == buttons[0], IsCancel = text == "Cancel" || buttons.Length == 1, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (text == buttons[0]) button.Classes.Add("accent");
            button.Click += (_, _) => window.Close(text);
            row.Children.Add(button);
        }
        return window.ShowDialog<string?>(owner);
    }
}
