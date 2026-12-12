using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;

namespace DiffRapid.VisualStudio.UI;

/// <summary>The version and build of the installed extension, with the links to find help or report a problem.</summary>
internal sealed class AboutDialog : DialogWindow
{
    private const string Home = "https://github.com/isureshsubramanian/DiffRapid";
    private const string Marketplace = "https://marketplace.visualstudio.com/items?itemName=SureshSubramanian.DiffRapid";

    /// <summary>For example "DiffRapid 1.1.1 (build 412)".</summary>
    public static string Summary => $"DiffRapid {BuildInfo.Version} (build {BuildInfo.Count})";

    /// <summary>The build number with its commit and date, for bug reports.</summary>
    public static string Build =>
        $"{BuildInfo.Count} ({BuildInfo.Commit}{(BuildInfo.Modified ? ", with uncommitted changes" : string.Empty)}), {BuildInfo.Date} UTC";

    public AboutDialog()
    {
        Title = "About DiffRapid";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        HasMinimizeButton = false;
        HasMaximizeButton = false;
        SetResourceReference(BackgroundProperty, ThemedDialogColors.WindowPanelBrushKey);
        SetResourceReference(ForegroundProperty, ThemedDialogColors.WindowPanelTextBrushKey);

        var body = new StackPanel { Margin = new Thickness(26, 22, 26, 18) };
        body.Children.Add(new TextBlock { Text = "DiffRapid", FontSize = 26, FontWeight = FontWeights.SemiBold });
        var tagline = ChangeMapStyle.Muted("Compare and merge files, folders and Git history in Visual Studio.", 13);
        tagline.TextWrapping = TextWrapping.Wrap;
        tagline.Margin = new Thickness(0, 2, 0, 16);
        body.Children.Add(tagline);

        var grid = new Grid { Margin = new Thickness(16, 12, 16, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Row(grid, "VERSION", BuildInfo.Version);
        Row(grid, "BUILD", Build);
        Row(grid, "LICENSE", "Apache License 2.0, free and open source");
        body.Children.Add(ChangeMapStyle.Card(grid));

        var links = new TextBlock { Margin = new Thickness(2, 16, 0, 0) };
        links.Inlines.Add(Link("GitHub", Home));
        links.Inlines.Add("   ·   ");
        links.Inlines.Add(Link("Marketplace", Marketplace));
        links.Inlines.Add("   ·   ");
        links.Inlines.Add(Link("Report a problem", Home + "/issues"));
        body.Children.Add(links);

        var copy = DialogButton("Copy _details", (_, _) => Copy());
        var close = DialogButton("Close", (_, _) => DialogResult = true);
        close.IsDefault = true;
        close.IsCancel = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(copy);
        buttons.Children.Add(close);
        var footer = new Border { Child = buttons, Padding = new Thickness(20, 12, 20, 12), BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BackgroundProperty, EnvironmentColors.CommandBarGradientBeginBrushKey);
        footer.SetResourceReference(Border.BorderBrushProperty, ThemedDialogColors.WindowBorderBrushKey);

        var layout = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(body);
        Content = layout;
    }

    private static void Row(Grid grid, string label, string value)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = ChangeMapStyle.Heading(label);
        heading.Margin = new Thickness(0, 4, 0, 4);
        heading.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(heading, row);
        grid.Children.Add(heading);

        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        Grid.SetRow(text, row);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
    }

    private static Hyperlink Link(string text, string url)
    {
        var link = new Hyperlink(new Run(text)) { ToolTip = url };
        link.SetResourceReference(TextElement.ForegroundProperty, EnvironmentColors.PanelHyperlinkBrushKey);
        link.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Win32Exception)
            {
                // No browser is registered: nothing more to do than leave the dialog open.
            }
        };
        return link;
    }

    private static Button DialogButton(string text, RoutedEventHandler onClick)
    {
        var button = new Button { Content = text, MinWidth = 80, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
        button.SetResourceReference(StyleProperty, VsResourceKeys.ThemedDialogButtonStyleKey);
        button.Click += onClick;
        return button;
    }

    private static void Copy()
    {
        try
        {
            Clipboard.SetText($"DiffRapid {BuildInfo.Version}\nBuild {Build}\n.NET Framework {Environment.Version}, {Environment.OSVersion}");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program holds the clipboard; the user can press the button again.
        }
    }
}
