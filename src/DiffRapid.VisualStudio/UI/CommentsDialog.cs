using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DiffRapid.Core.Output;
using Microsoft.VisualStudio.PlatformUI;

namespace DiffRapid.VisualStudio.UI;

/// <summary>Lists the review comments of a comparison; a comment can be deleted or jumped to.</summary>
internal sealed class CommentsDialog : DialogWindow
{
    private readonly ObservableCollection<ReviewComment> _comments;
    private readonly ListBox _list = new() { MinHeight = 220, MinWidth = 520, SelectionMode = SelectionMode.Single };

    public CommentsDialog(IEnumerable<ReviewComment> comments)
    {
        _comments = new ObservableCollection<ReviewComment>(comments);
        Title = "DiffRapid";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        HasMinimizeButton = false;
        HasMaximizeButton = false;
        SetResourceReference(BackgroundProperty, ThemedDialogColors.WindowPanelBrushKey);
        SetResourceReference(ForegroundProperty, ThemedDialogColors.WindowPanelTextBrushKey);

        _list.ItemsSource = _comments;
        _list.ItemTemplate = new DataTemplate();
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding { Converter = new CommentText() });
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        text.SetValue(FrameworkElement.MaxWidthProperty, 500.0);
        _list.ItemTemplate.VisualTree = text;

        var goTo = new Button { Content = "Go to line", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        goTo.Click += (_, _) =>
        {
            if (_list.SelectedItem is ReviewComment selected)
            {
                GoTo = selected;
                DialogResult = true;
            }
        };
        var delete = new Button { Content = "Delete", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        delete.Click += (_, _) =>
        {
            if (_list.SelectedItem is ReviewComment selected)
            {
                _comments.Remove(selected);
            }
        };
        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 90 };
        close.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(goTo);
        buttons.Children.Add(delete);
        buttons.Children.Add(close);

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Review comments", FontSize = 16, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = "These notes are included when you export a report or save a session.", Margin = new Thickness(0, 4, 0, 8) });
        panel.Children.Add(_list);
        panel.Children.Add(buttons);
        Content = panel;
    }

    /// <summary>The comments left after any were deleted.</summary>
    public IReadOnlyList<ReviewComment> Remaining => _comments.ToList();

    /// <summary>The comment the user chose Go to line for, or null.</summary>
    public ReviewComment? GoTo { get; private set; }

    private sealed class CommentText : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            value is ReviewComment c ? $"{(c.Side == ReviewSide.Left ? "Left" : "Right")} line {c.Line}: {c.Text}" : string.Empty;

        public object ConvertBack(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            throw new System.NotSupportedException();
    }
}
