using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.PlatformUI;

namespace DiffRapid.VisualStudio.UI;

/// <summary>Asks for one short piece of text, such as a review comment.</summary>
internal sealed class NoteDialog : DialogWindow
{
    private readonly TextBox _text = new() { AcceptsReturn = false, MinWidth = 420, Margin = new Thickness(0, 8, 0, 0) };

    public NoteDialog(string heading, string prompt)
    {
        Title = "DiffRapid";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        HasMinimizeButton = false;
        HasMaximizeButton = false;
        SetResourceReference(BackgroundProperty, ThemedDialogColors.WindowPanelBrushKey);
        SetResourceReference(ForegroundProperty, ThemedDialogColors.WindowPanelTextBrushKey);

        var ok = new Button { Content = "Add", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            if (_text.Text.Trim().Length > 0)
            {
                DialogResult = true;
            }
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = heading, FontSize = 16, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
        panel.Children.Add(_text);
        panel.Children.Add(buttons);
        Content = panel;
        Loaded += (_, _) => _text.Focus();
    }

    public string Note => _text.Text.Trim();
}
