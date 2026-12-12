using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DiffRapid.Semantic.Changes;
using Microsoft.VisualStudio.PlatformUI;
using static DiffRapid.VisualStudio.UI.UiText;

namespace DiffRapid.VisualStudio.UI;

/// <summary>Draws a <see cref="ChangeMapGraph"/>: project cards, package capsules and the references between them.</summary>
internal sealed class ChangeMapDiagram : ScrollViewer
{
    private const double BoxWidth = 260;
    private const double BoxHeight = 72;
    private const double ColumnGap = 36;
    private const double RowGap = 64;
    private const double Edge = 32;
    private const double MinZoom = 0.3;
    private const double MaxZoom = 2;
    private const double KeyStep = 12;

    private readonly Canvas _canvas = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly List<(MapArrow Arrow, Path Line, Polygon Head)> _arrows = new();
    private readonly Dictionary<string, Border> _cards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Point> _places = new(StringComparer.Ordinal);

    // Where the user put cards; kept while the tab is open, so comparing again does not undo the arrangement.
    private readonly Dictionary<string, Point> _moved = new(StringComparer.Ordinal);
    private (ChangeMapResult Map, ChangeMapGraph Graph)? _shown;
    private string? _selected;

    public ChangeMapDiagram()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = false;
        _canvas.LayoutTransform = _scale;
        Content = _canvas;
        Background = DotGrid();
        PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                Zoom += e.Delta > 0 ? 0.1 : -0.1;
                e.Handled = true;
            }
        };
    }

    /// <summary>Raised with a box's id when the user picks it.</summary>
    public event Action<string>? Picked;

    public event Action? ZoomChanged;

    public double Zoom
    {
        get => _scale.ScaleX;
        set
        {
            _scale.ScaleX = _scale.ScaleY = Math.Max(MinZoom, Math.Min(MaxZoom, value));
            ZoomChanged?.Invoke();
        }
    }

    /// <summary>Puts every card back where the automatic layout places it.</summary>
    public void ResetLayout()
    {
        _moved.Clear();
        _canvas.HorizontalAlignment = HorizontalAlignment.Center;
        _canvas.Margin = default;
        if (_shown is { } shown)
        {
            Show(shown.Map, shown.Graph);
        }
    }

    public void Show(ChangeMapResult map, ChangeMapGraph graph)
    {
        _shown = (map, graph);
        _canvas.Children.Clear();
        _arrows.Clear();
        _cards.Clear();
        _places.Clear();

        var rows = graph.Boxes.GroupBy(box => box.Row).ToDictionary(row => row.Key, row => row.Count());
        var widest = rows.Count == 0 ? 0 : rows.Values.Max();
        var width = (widest * (BoxWidth + ColumnGap)) - ColumnGap;
        foreach (var box in graph.Boxes)
        {
            _places[box.Id] = _moved.TryGetValue(box.Id, out var moved)
                ? moved
                : new Point(
                    Edge + ((width - ((rows[box.Row] * (BoxWidth + ColumnGap)) - ColumnGap)) / 2) + (box.Column * (BoxWidth + ColumnGap)),
                    Edge + (box.Row * (BoxHeight + RowGap)));
        }

        FitCanvas();

        // Arrows first, so the cards are drawn over them.
        foreach (var arrow in graph.Arrows)
        {
            AddArrow(arrow);
        }

        var projects = map.Projects.ToDictionary(project => project.Path, StringComparer.Ordinal);
        foreach (var box in graph.Boxes)
        {
            projects.TryGetValue(box.Id, out var project);
            var element = CreateBox(map, box, project);
            Place(element, _places[box.Id]);
            MakeMovable(element, box.Id);
            _canvas.Children.Add(element);
        }

        Select(_selected);
    }

    /// <summary>Outlines a box and lights up its arrows.</summary>
    public void Select(string? id)
    {
        _selected = id;
        foreach (var pair in _cards)
        {
            if (pair.Key == id)
            {
                pair.Value.BorderBrush = ChangeMapStyle.Accent;
                pair.Value.BorderThickness = new Thickness(2);
            }
            else
            {
                pair.Value.SetResourceReference(Border.BorderBrushProperty, EnvironmentColors.ToolWindowBorderBrushKey);
                pair.Value.BorderThickness = new Thickness(1);
            }
        }

        foreach (var (arrow, line, head) in _arrows)
        {
            var lit = id is not null && (arrow.From == id || arrow.To == id);
            var plain = arrow.Status == ChangeStatus.Unchanged;
            if (lit || !plain)
            {
                var brush = lit ? ChangeMapStyle.Accent : ChangeMapStyle.Describe(arrow.Status).Brush;
                line.Stroke = brush;
                head.Fill = brush;
            }
            else
            {
                line.SetResourceReference(Shape.StrokeProperty, EnvironmentColors.SystemGrayTextBrushKey);
                head.SetResourceReference(Shape.FillProperty, EnvironmentColors.SystemGrayTextBrushKey);
            }

            line.StrokeThickness = lit ? 2 : 1.4;
            line.Opacity = head.Opacity = lit || !plain ? 1 : 0.3;
        }
    }

    private void AddArrow(MapArrow arrow)
    {
        var line = new Path();
        if (arrow.Status == ChangeStatus.Removed)
        {
            line.StrokeDashArray = new DoubleCollection { 4, 3 };
        }

        var head = new Polygon();
        Route(arrow, line, head);
        _arrows.Add((arrow, line, head));
        _canvas.Children.Add(line);
        _canvas.Children.Add(head);
    }

    // From the bottom of one card to the top of the other, or to its bottom when it was moved above.
    private void Route(MapArrow arrow, Path line, Polygon head)
    {
        var from = _places[arrow.From];
        var to = _places[arrow.To];
        var down = to.Y >= from.Y + (BoxHeight / 2);
        var start = new Point(from.X + (BoxWidth / 2), from.Y + (down ? BoxHeight : 0));
        var end = new Point(to.X + (BoxWidth / 2), to.Y + (down ? 0 : BoxHeight));
        var direction = down ? 1 : -1;
        var middle = (start.Y + end.Y) / 2;
        var figure = new PathFigure { StartPoint = start };
        figure.Segments.Add(new BezierSegment(new Point(start.X, middle), new Point(end.X, middle), new Point(end.X, end.Y - (6 * direction)), true));
        line.Data = new PathGeometry(new[] { figure });
        head.Points = new PointCollection { new(end.X - 4.5, end.Y - (8 * direction)), end, new(end.X + 4.5, end.Y - (8 * direction)) };
    }

    // The button is two units wider than its card on each side, for the focus ring.
    private static void Place(UIElement element, Point place)
    {
        Canvas.SetLeft(element, place.X - 2);
        Canvas.SetTop(element, place.Y - 2);
    }

    private void FitCanvas()
    {
        _canvas.Width = _places.Count == 0 ? 0 : _places.Values.Max(place => place.X) + BoxWidth + Edge;
        _canvas.Height = _places.Count == 0 ? 0 : _places.Values.Max(place => place.Y) + BoxHeight + Edge;
    }

    private void Move(UIElement element, string id, Point place)
    {
        // A centred canvas would slide under the pointer as it grows, so it is pinned where it is now.
        if (_canvas.HorizontalAlignment == HorizontalAlignment.Center)
        {
            var left = Math.Max(0, (ViewportWidth - (_canvas.Width * Zoom)) / 2);
            _canvas.HorizontalAlignment = HorizontalAlignment.Left;
            _canvas.Margin = new Thickness(left, 0, 0, 0);
        }

        place = new Point(Math.Max(2, place.X), Math.Max(2, place.Y));
        _places[id] = _moved[id] = place;
        Place(element, place);
        foreach (var (arrow, line, head) in _arrows)
        {
            if (arrow.From == id || arrow.To == id)
            {
                Route(arrow, line, head);
            }
        }
    }

    // Drag with the mouse, or Ctrl+arrow keys. A press without movement is still a click.
    private void MakeMovable(Button button, string id)
    {
        Point? pressed = null;
        var origin = default(Point);
        var dragging = false;
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            pressed = e.GetPosition(_canvas);
            origin = _places[id];
            dragging = false;
        };
        button.PreviewMouseMove += (_, e) =>
        {
            if (pressed is not { } start || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            var delta = e.GetPosition(_canvas) - start;
            if (!dragging && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            dragging = true;
            button.Cursor = Cursors.SizeAll;
            Move(button, id, origin + delta);
        };
        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            pressed = null;
            if (!dragging)
            {
                return;
            }

            dragging = false;
            button.ClearValue(CursorProperty);
            button.ReleaseMouseCapture();
            FitCanvas();
            e.Handled = true;
        };
        button.PreviewKeyDown += (_, e) =>
        {
            var step = e.Key switch
            {
                Key.Left => new Vector(-KeyStep, 0),
                Key.Right => new Vector(KeyStep, 0),
                Key.Up => new Vector(0, -KeyStep),
                Key.Down => new Vector(0, KeyStep),
                _ => default,
            };
            if (step != default && Keyboard.Modifiers == ModifierKeys.Control)
            {
                Move(button, id, _places[id] + step);
                FitCanvas();
                e.Handled = true;
            }
        };
    }

    private Button CreateBox(ChangeMapResult map, MapBox box, ProjectNode? project)
    {
        var breaking = project?.BreakingChanges ?? 0;
        var (word, brush) = ChangeMapStyle.Describe(box.Status);
        var pill = breaking > 0 ? ChangeMapStyle.Pill($"! {breaking:N0} breaking", DiffTheme.RemovedBrush) : ChangeMapStyle.Pill(word, brush);
        var detail = box.Id == ChangeMapGraph.OtherId
            ? $"{Plural(map.Files.Count(file => file.Project is null), "file")} · in no project"
            : project is null
            ? PackageSummary(map, box.Title)
            : project.ChangedFiles == 0 && project.ApiChanges.Count == 0
                ? box.Status == ChangeStatus.Unchanged ? "No changes" : "References or packages changed"
                : $"{Plural(project.ChangedFiles, "file")} · {Plural(project.ApiChanges.Count, "API change")}";

        var title = new DockPanel();
        DockPanel.SetDock(pill, Dock.Right);
        title.Children.Add(pill);
        title.Children.Add(new TextBlock { Text = box.Title, FontWeight = FontWeights.SemiBold, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(box.IsPackage ? 22 : 16, 0, 10, 0) };
        text.Children.Add(title);
        var summary = ChangeMapStyle.Muted(detail);
        summary.Margin = new Thickness(0, 6, 0, 0);
        text.Children.Add(summary);

        var layers = new Grid();
        if (!box.IsPackage && (breaking > 0 || box.Status != ChangeStatus.Unchanged))
        {
            layers.Children.Add(new Border
            {
                Width = 5,
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(9, 0, 0, 9),
                Background = breaking > 0 ? DiffTheme.RemovedBrush : brush,
            });
        }

        layers.Children.Add(text);

        // Only the content fades: a see-through card would show the arrows passing behind it.
        layers.Opacity = box.Status == ChangeStatus.Unchanged ? 0.85 : 1;
        var card = ChangeMapStyle.Card(layers, box.IsPackage ? BoxHeight / 2 : 10);
        card.Width = BoxWidth;
        card.Height = BoxHeight;
        _cards[box.Id] = card;

        var button = ChangeMapStyle.BareButton(card, $"{box.Title}, {(box.IsPackage ? "package" : "project")}, {word}, {detail}", () => Picked?.Invoke(box.Id));
        button.ToolTip = (box.Id == ChangeMapGraph.OtherId ? "Changed files that belong to no project, such as the README" : box.IsPackage ? box.Title : box.Id)
            + "\nDrag to move (or Ctrl+arrow keys).";
        return button;
    }

    private static string PackageSummary(ChangeMapResult map, string package)
    {
        var changes = map.Packages.Where(change => string.Equals(change.Package, package, StringComparison.OrdinalIgnoreCase)).ToList();
        var texts = changes.Select(VersionText).Distinct().ToList();
        return texts.Count == 1 ? texts[0] : $"Changed in {Plural(changes.Count, "project")}";
    }

    /// <summary>"added 4.0.0", "removed", or "12.0.3 → 13.0.3".</summary>
    public static string VersionText(PackageChange change) => change.Status switch
    {
        ChangeStatus.Added => ("added " + change.NewVersion).TrimEnd(),
        ChangeStatus.Removed => ("removed " + change.OldVersion).TrimEnd(),
        _ => $"{change.OldVersion ?? "?"} → {change.NewVersion ?? "?"}",
    };

    private static Brush DotGrid()
    {
        var dot = new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x38, 0x80, 0x80, 0x80)), null, new EllipseGeometry(new Point(1, 1), 1, 1));
        var brush = new DrawingBrush(dot)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 20, 20),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 20, 20),
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }
}
