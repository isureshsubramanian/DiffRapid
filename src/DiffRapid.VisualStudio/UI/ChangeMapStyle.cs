using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using DiffRapid.Semantic.Changes;
using Microsoft.VisualStudio.PlatformUI;

namespace DiffRapid.VisualStudio.UI;

/// <summary>The cards, badges and buttons of the Change Map. Surfaces and text follow the Visual Studio theme.</summary>
internal static class ChangeMapStyle
{
    public static readonly Brush Accent = Frozen(Color.FromRgb(0x71, 0x60, 0xE8));

    // Solid, unlike the see-through grey for ignored lines, so "unchanged" stays readable in the list.
    private static readonly Brush Neutral = Frozen(Color.FromRgb(0x84, 0x84, 0x8C));

    // A button that is only its content, with an accent ring on hover and keyboard focus.
    private static readonly Lazy<Style> Bare = new(() => (Style)XamlReader.Parse(
        """
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
               xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Setter Property="Cursor" Value="Hand" />
          <Setter Property="FocusVisualStyle" Value="{x:Null}" />
          <Setter Property="Template">
            <Setter.Value>
              <ControlTemplate TargetType="Button">
                <Border x:Name="Ring" BorderThickness="2" CornerRadius="12" BorderBrush="Transparent" Background="Transparent">
                  <ContentPresenter />
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="Ring" Property="BorderBrush" Value="#807160E8" />
                  </Trigger>
                  <Trigger Property="IsKeyboardFocused" Value="True">
                    <Setter TargetName="Ring" Property="BorderBrush" Value="#FF7160E8" />
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Setter.Value>
          </Setter>
        </Style>
        """));

    public static Button BareButton(UIElement content, string accessibleName, Action onClick)
    {
        var button = new Button { Content = content, Style = Bare.Value };
        button.SetResourceReference(Control.ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
        AutomationProperties.SetName(button, accessibleName);
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Border Card(UIElement? child = null, double radius = 10)
    {
        var card = new Border { Child = child, CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, EnvironmentColors.CommandBarGradientBeginBrushKey);
        card.SetResourceReference(Border.BorderBrushProperty, EnvironmentColors.ToolWindowBorderBrushKey);
        return card;
    }

    public static TextBlock Muted(string text, double size = 12)
    {
        var block = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
        block.SetResourceReference(TextBlock.ForegroundProperty, EnvironmentColors.SystemGrayTextBrushKey);
        return block;
    }

    /// <summary>A small upper-case heading.</summary>
    public static TextBlock Heading(string text)
    {
        var block = Muted(text, 10.5);
        block.FontWeight = FontWeights.SemiBold;
        return block;
    }

    public static Border Pill(string text, Brush accent)
    {
        var label = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = accent };

        // Grey on grey cannot be read in a dark theme; the neutral badge takes the theme's text colour instead.
        if (accent == Neutral)
        {
            label.SetResourceReference(TextBlock.ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
        }

        return new Border
        {
            Child = label,
            Background = DiffTheme.Tint(accent, accent == Neutral ? (byte)0x50 : (byte)0x33),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 1, 8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
    }

    /// <summary>The word and colour of a status; the symbol means colour is never the only sign.</summary>
    public static (string Text, Brush Brush) Describe(ChangeStatus status) => status switch
    {
        ChangeStatus.Added => ("+ added", DiffTheme.AddedBrush),
        ChangeStatus.Removed => ("− removed", DiffTheme.RemovedBrush),
        ChangeStatus.Changed => ("~ changed", DiffTheme.ChangedBrush),
        _ => ("unchanged", Neutral),
    };

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
