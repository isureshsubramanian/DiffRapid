using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using DiffRapid.Core.Git;
using DiffRapid.Semantic.Changes;
using DiffRapid.VisualStudio.Commands;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using static DiffRapid.VisualStudio.UI.UiText;
using Task = System.Threading.Tasks.Task;

namespace DiffRapid.VisualStudio.UI;

/// <summary>
/// What changed between two revisions, by project: summary figures, a diagram or a list of the projects, and the
/// public API changes of the picked one. Picking a change opens the file's comparison at that line.
/// </summary>
internal sealed class ChangeMapControl : DockPanel, IComparisonView
{
    // Estimate: more rows than anyone reads in a side panel, and building them stays instant.
    private const int MaxDetailItems = 200;

    // One for all tabs, so a file already parsed is not parsed again.
    private static readonly ChangeMapBuilder Builder = new();

    private readonly DiffRapidPackage _package;
    private readonly GitRepository _repository;
    private readonly TextBox _from = new() { Text = "HEAD", Width = 150 };
    private readonly TextBox _to = new() { Width = 150 };
    private readonly TextBlock _subtitle = ChangeMapStyle.Muted(string.Empty, 13);
    private readonly UniformGrid _metrics = new() { Rows = 1, Margin = new Thickness(18, 0, 18, 12) };
    private readonly ChangeMapDiagram _diagram = new();
    private readonly ListView _list = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _message = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24), FontSize = 14 };
    private readonly StackPanel _details = new() { Margin = new Thickness(16) };
    private bool _noChanges;
    private CardFilter _focus;
    private readonly TextBlock _status = ChangeMapStyle.Muted(string.Empty);
    private readonly TextBlock _hint = ChangeMapStyle.Muted("Read from source without building, so inherited members may be missed.");
    private readonly TextBlock _zoom = ChangeMapStyle.Muted("100%");
    private readonly Button _diagramTab;
    private readonly Button _listTab;
    private StackPanel? _zoomTools;
    private CancellationTokenSource? _cancellation;
    private ChangeMapResult? _map;
    private string? _selected;
    private bool _onlyNear;
    private bool _showingList;
    private bool _disposed;

    public ChangeMapControl(DiffRapidPackage package, GitRepository repository)
    {
        _package = package;
        _repository = repository;
        SetResourceReference(BackgroundProperty, EnvironmentColors.ToolWindowBackgroundBrushKey);
        SetResourceReference(TextElement.ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);

        _diagramTab = ChangeMapStyle.BareButton(new TextBlock(), "Show the diagram", () => ShowList(false));
        _listTab = ChangeMapStyle.BareButton(new TextBlock(), "Show the list", () => ShowList(true));

        var header = BuildHeader();
        SetDock(header, Dock.Top);
        Children.Add(header);
        SetDock(_metrics, Dock.Top);
        Children.Add(_metrics);
        var toolbar = BuildToolbar();
        SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);
        var footer = BuildFooter();
        SetDock(footer, Dock.Bottom);
        Children.Add(footer);
        Children.Add(BuildBody());

        _diagram.Picked += Select;
        _diagram.ZoomChanged += () => _zoom.Text = $"{_diagram.Zoom:P0}";
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F5 || (e.Key == Key.Enter && (_from.IsKeyboardFocused || _to.IsKeyboardFocused)))
            {
                e.Handled = true;
                Refresh();
            }
        };
        ShowList(false);
        Refresh();
    }

    public bool IsDirty => false;

    public void Save()
    {
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancellation?.Cancel();
    }

    private FrameworkElement BuildHeader()
    {
        var inputs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        inputs.Children.Add(Labelled("FROM", _from, "The revision to compare from: a branch, tag or commit", null));
        inputs.Children.Add(Labelled("TO", _to, "The revision to compare to. Leave empty for your working tree.", "working tree"));
        var compare = ChangeMapStyle.BareButton(
            new Border
            {
                Child = new TextBlock { Text = "Compare", FontWeight = FontWeights.SemiBold, Foreground = Brushes.White },
                Background = ChangeMapStyle.Accent,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(20, 5, 20, 6),
            },
            "Compare",
            Refresh);
        compare.VerticalAlignment = VerticalAlignment.Bottom;
        compare.ToolTip = "Compare (F5)";
        inputs.Children.Add(compare);

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        titles.Children.Add(new TextBlock { Text = "Change Map", FontSize = 21, FontWeight = FontWeights.SemiBold });
        _subtitle.Margin = new Thickness(0, 3, 0, 0);
        titles.Children.Add(_subtitle);

        var bar = new Grid { Margin = new Thickness(24, 16, 22, 14) };
        bar.Children.Add(titles);
        bar.Children.Add(inputs);
        DiffTheme.WrapWhenNarrow(bar, titles, inputs);
        return bar;
    }

    private static FrameworkElement Labelled(string label, TextBox box, string help, string? placeholder)
    {
        box.SetResourceReference(StyleProperty, VsResourceKeys.TextBoxStyleKey);
        box.Padding = new Thickness(6, 4, 6, 4);
        box.ToolTip = help;
        AutomationProperties.SetName(box, label == "FROM" ? "From revision" : "To revision");
        AutomationProperties.SetHelpText(box, help);

        var input = new Grid();
        input.Children.Add(box);
        if (placeholder is not null)
        {
            var hint = ChangeMapStyle.Muted(placeholder);
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(10, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            box.TextChanged += (_, _) => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            input.Children.Add(hint);
        }

        var panel = new StackPanel { Margin = new Thickness(0, 0, 10, 2) };
        var heading = ChangeMapStyle.Heading(label);
        heading.Margin = new Thickness(0, 0, 0, 4);
        panel.Children.Add(heading);
        panel.Children.Add(input);
        return panel;
    }

    private FrameworkElement BuildToolbar()
    {
        var views = new StackPanel { Orientation = Orientation.Horizontal };
        views.Children.Add(_diagramTab);
        views.Children.Add(_listTab);
        views.Children.Add(DiffTheme.Separator());
        views.Children.Add(DiffTheme.OptionToggle("Only near changes", "Hide unchanged projects that have no direct reference to or from a changed one", on =>
        {
            _onlyNear = on;
            Render();
        }));

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (text, brush) in new[] { ("+ Added", DiffTheme.AddedBrush), ("~ Changed", DiffTheme.ChangedBrush), ("! Breaking / removed", DiffTheme.RemovedBrush) })
        {
            var (element, value) = DiffTheme.Metric(brush, text);
            value.Text = text;
            right.Children.Add(element);
        }

        _zoomTools = new StackPanel { Orientation = Orientation.Horizontal };
        _zoomTools.Children.Add(DiffTheme.CommandButton("−", "Zoom out (Ctrl+mouse wheel)", () => _diagram.Zoom -= 0.1));
        _zoom.VerticalAlignment = VerticalAlignment.Center;
        _zoom.MinWidth = 38;
        _zoom.TextAlignment = TextAlignment.Center;
        _zoomTools.Children.Add(_zoom);
        _zoomTools.Children.Add(DiffTheme.CommandButton("+", "Zoom in (Ctrl+mouse wheel)", () => _diagram.Zoom += 0.1));
        _zoomTools.Children.Add(DiffTheme.CommandButton("Reset layout", "Put moved cards back", _diagram.ResetLayout));
        right.Children.Add(_zoomTools);

        var bar = new Grid { Margin = new Thickness(20, 5, 20, 5) };
        bar.Children.Add(views);
        bar.Children.Add(right);
        DiffTheme.WrapWhenNarrow(bar, views, right);

        var border = new Border { Child = bar, BorderThickness = new Thickness(0, 1, 0, 1) };
        border.SetResourceReference(Border.BorderBrushProperty, EnvironmentColors.ToolWindowBorderBrushKey);
        return border;
    }

    private FrameworkElement BuildFooter()
    {
        var bar = new DockPanel { Margin = new Thickness(24, 5, 24, 6) };
        var about = ChangeMapStyle.BareButton(ChangeMapStyle.Muted(AboutDialog.Summary + "  ·  About"), "About DiffRapid", () => new AboutDialog().ShowModal());
        about.ToolTip = "Version, build number and links";
        about.Margin = new Thickness(16, 0, 0, 0);
        SetDock(about, Dock.Right);
        bar.Children.Add(about);
        SetDock(_status, Dock.Right);
        bar.Children.Add(_status);
        bar.Children.Add(_hint);
        var border = new Border { Child = bar, BorderThickness = new Thickness(0, 1, 0, 0) };
        border.SetResourceReference(Border.BorderBrushProperty, EnvironmentColors.ToolWindowBorderBrushKey);
        return border;
    }

    private FrameworkElement BuildBody()
    {
        var view = new GridView();
        view.Columns.Add(new GridViewColumn { Header = "Project", Width = 280, DisplayMemberBinding = new Binding(nameof(ProjectRow.Name)) });
        view.Columns.Add(new GridViewColumn { Header = "Status", Width = 120, CellTemplate = StatusTemplate() });
        view.Columns.Add(new GridViewColumn { Header = "Files", Width = 70, DisplayMemberBinding = new Binding(nameof(ProjectRow.Files)) });
        view.Columns.Add(new GridViewColumn { Header = "API changes", Width = 100, DisplayMemberBinding = new Binding(nameof(ProjectRow.Api)) });
        view.Columns.Add(new GridViewColumn { Header = "Breaking", Width = 80, DisplayMemberBinding = new Binding(nameof(ProjectRow.Breaking)) });
        _list.View = view;
        _list.BorderThickness = new Thickness(0);
        _list.Margin = new Thickness(16, 8, 16, 8);
        _list.SelectionMode = SelectionMode.Single;
        _list.SetResourceReference(StyleProperty, VsResourceKeys.ThemedDialogListViewStyleKey);
        _list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, VsResourceKeys.ThemedDialogListViewItemGridStyleKey);
        DiffTheme.ShowColumnHeaders(_list, view);
        AutomationProperties.SetName(_list, "Projects");
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is ProjectRow row && row.Id != _selected)
            {
                Select(row.Id);
            }
        };

        var main = new Grid();
        main.Children.Add(_diagram);
        main.Children.Add(_list);
        main.Children.Add(_message);

        var side = new Border
        {
            Child = new ScrollViewer { Content = _details, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false },
            BorderThickness = new Thickness(1, 0, 0, 0),
        };
        side.SetResourceReference(Border.BorderBrushProperty, EnvironmentColors.ToolWindowBorderBrushKey);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 200 });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(370), MinWidth = 220 });
        var splitter = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(side, 2);
        body.Children.Add(main);
        body.Children.Add(splitter);
        body.Children.Add(side);
        return body;
    }

    private static DataTemplate StatusTemplate()
    {
        var pill = new FrameworkElementFactory(typeof(Border));
        pill.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        pill.SetValue(Border.PaddingProperty, new Thickness(8, 1, 8, 1));
        pill.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        pill.SetBinding(Border.BackgroundProperty, new Binding(nameof(ProjectRow.StatusTint)));
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetValue(TextBlock.FontSizeProperty, 11.0);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(ProjectRow.StatusText)));
        text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ProjectRow.StatusBrush)));
        pill.AppendChild(text);
        return new DataTemplate { VisualTree = pill };
    }

    private void ShowList(bool list)
    {
        _showingList = list;
        StyleTab(_diagramTab, "Diagram", !list);
        StyleTab(_listTab, "List", list);
        ApplyBodyVisibility();
        if (_zoomTools is not null)
        {
            _zoomTools.Visibility = list ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private static void StyleTab(Button tab, string text, bool active)
    {
        var label = new TextBlock { Text = text, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal };
        var chrome = new Border { Child = label, CornerRadius = new CornerRadius(6), Padding = new Thickness(16, 3, 16, 4) };
        if (active)
        {
            chrome.Background = ChangeMapStyle.Accent;
            label.Foreground = Brushes.White;
        }

        tab.Content = chrome;
        AutomationProperties.SetItemStatus(tab, active ? "selected" : string.Empty);
    }

    private void Refresh()
    {
        _package.JoinableTaskFactory.RunAsync(RefreshAsync).FileAndForget("DiffRapid/ChangeMap");
    }

    private async Task RefreshAsync()
    {
        await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
        _cancellation?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_package.DisposalToken);
        _cancellation = cancellation;
        var token = cancellation.Token;
        var from = _from.Text.Trim().Length == 0 ? "HEAD" : _from.Text.Trim();
        var to = _to.Text.Trim().Length == 0 ? null : _to.Text.Trim();

        _subtitle.Text = $"{FolderName(_repository.Root)}  ·  {from} → {to ?? "working tree"}";
        _map = null;
        _selected = null;
        _focus = CardFilter.None;
        Render();
        ShowMessage("Comparing…");
        _status.Text = "Comparing…";

        var finished = false;
        var projectsReady = new Progress<ChangeMapResult>(map =>
        {
            if (!finished && !token.IsCancellationRequested)
            {
                Show(map);
                _status.Text = "Reading public API changes…";
            }
        });

        var clock = Stopwatch.StartNew();
        try
        {
            var map = await Task.Run(() => Builder.BuildAsync(_repository, from, to, projectsReady, token), token);
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync(token);
            finished = true;
            Show(map);
            _status.Text = $"Built in {FormatElapsed(clock.Elapsed)}";
        }
        catch (OperationCanceledException)
        {
            // A newer comparison replaced this one, or the tab closed.
        }
        catch (Exception ex)
        {
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
            finished = true;
            if (!token.IsCancellationRequested)
            {
                Diagnostics.LogError(ex);
                _map = null;
                Render();
                ShowMessage("The comparison failed. Check that both revisions exist.\n\n" + ex.Message);
                _status.Text = string.Empty;
            }
        }
    }

    // Shows a result, keeping the picked project when there already is one.
    private void Show(ChangeMapResult map)
    {
        _map = map;
        _selected ??= map.Projects
            .Where(project => project.Status != ChangeStatus.Unchanged)
            .OrderByDescending(project => project.BreakingChanges)
            .ThenByDescending(project => project.ApiChanges.Count)
            .ThenByDescending(project => project.ChangedFiles)
            .FirstOrDefault()?.Path;
        Render();

        _hint.Text = map.Notes.Count == 0
            ? "Read from source without building, so inherited members may be missed."
            : $"{Plural(map.Notes.Count, "note")}: something was skipped (point here for details).";
        _hint.ToolTip = map.Notes.Count == 0 ? null : string.Join("\n", map.Notes.Take(30));
    }

    // With nothing changed the cards and arrows would only sit behind the message, so draw the message alone.
    private void ApplyBodyVisibility()
    {
        _diagram.Visibility = _showingList || _noChanges ? Visibility.Collapsed : Visibility.Visible;
        _list.Visibility = _showingList && !_noChanges ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowMessage(string? text)
    {
        _message.Text = text ?? string.Empty;
        _message.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Render()
    {
        RenderMetrics();
        var graph = _map is null ? new ChangeMapGraph(Array.Empty<MapBox>(), Array.Empty<MapArrow>(), 0) : ChangeMapGraph.Arrange(_map, _onlyNear, 100, 5, FocusIds(_map));
        _diagram.Show(_map ?? new ChangeMapResult(string.Empty, null, Array.Empty<ProjectNode>(), Array.Empty<ProjectLink>(), Array.Empty<PackageChange>(), 0, Array.Empty<ChangedFile>(), Array.Empty<string>()), graph);
        _diagram.Select(_selected);

        var shown = new HashSet<string>(graph.Boxes.Select(box => box.Id), StringComparer.Ordinal);
        var rows = (_map?.Projects ?? Array.Empty<ProjectNode>())
            .Where(project => (!_onlyNear && _focus == CardFilter.None) || shown.Contains(project.Path))
            .OrderByDescending(project => project.BreakingChanges)
            .ThenBy(project => project.Status == ChangeStatus.Unchanged)
            .ThenBy(project => project.Name, StringComparer.OrdinalIgnoreCase)
            .Select(project => new ProjectRow(project))
            .ToList();

        // Files outside every project have no project row; they get one of their own, as in the diagram.
        var outside = _map?.Files.Count(file => file.Project is null) ?? 0;
        var wanted = _map is null ? null : FocusIds(_map);
        if (outside > 0 && (wanted is null || wanted.Contains(ChangeMapGraph.OtherId)))
        {
            rows.Insert(0, new ProjectRow(outside));
        }

        _list.ItemsSource = rows;
        _list.SelectedItem = rows.FirstOrDefault(row => row.Id == _selected);

        if (_map is not null)
        {
            ShowMessage(_map.Projects.Count == 0 ? "No .NET projects were found in this repository."
                : _map.ChangedFiles == 0 ? "No differences between these two.\n\nTry an older revision in From, for example main or HEAD~5."
                : _onlyNear && graph.Boxes.Count == 0 ? "None of the changed files belongs to a project."
                : null);
        }

        _noChanges = _map is not null && _map.Projects.Count > 0 && _map.ChangedFiles == 0;
        ApplyBodyVisibility();
        _zoom.ToolTip = graph.Hidden > 0 && !_onlyNear && _focus == CardFilter.None ? $"{Plural(graph.Hidden, "box")} not drawn; the list has every project." : null;
        RenderDetails();
    }

    private void RenderMetrics()
    {
        _metrics.Children.Clear();
        var map = _map;
        var changed = map?.Projects.Count(project => project.Status != ChangeStatus.Unchanged) ?? 0;
        var breaking = map?.Projects.Sum(project => project.BreakingChanges) ?? 0;
        var packages = map?.Packages.Select(change => change.Package).Distinct(StringComparer.OrdinalIgnoreCase).Count() ?? 0;
        var packageNote = map is null ? string.Empty : string.Join(" · ", new[]
        {
            (Status: ChangeStatus.Added, Word: "added"),
            (Status: ChangeStatus.Changed, Word: "changed"),
            (Status: ChangeStatus.Removed, Word: "removed"),
        }
            .Select(kind => (Count: map.Packages.Where(c => c.Status == kind.Status).Select(c => c.Package).Distinct(StringComparer.OrdinalIgnoreCase).Count(), kind.Word))
            .Where(kind => kind.Count > 0)
            .Select(kind => $"{kind.Count:N0} {kind.Word}"));

        string Value(int number) => map is null ? "–" : number.ToString("N0");
        var outside = map?.Files.Count(file => file.Project is null) ?? 0;
        var filesTotal = map?.ChangedFiles ?? 0;
        var projectsWithFiles = map?.Projects.Count(project => project.ChangedFiles > 0) ?? 0;
        AddMetric(CardFilter.Projects, "PROJECTS CHANGED", Value(changed), map is null ? string.Empty : $"of {map.Projects.Count:N0}", null, changed);
        AddMetric(CardFilter.Files, "FILES CHANGED", Value(filesTotal), projectsWithFiles > 0 ? $"in {Plural(projectsWithFiles, "project")}" : string.Empty, null, filesTotal);
        AddMetric(CardFilter.Breaking, "BREAKING CHANGES", Value(breaking), breaking > 0 ? "review before release" : string.Empty, breaking > 0 ? DiffTheme.RemovedBrush : null, breaking);
        AddMetric(CardFilter.Packages, "PACKAGES", Value(packages), packageNote, null, packages);
        AddMetric(CardFilter.Other, "OTHER CHANGES", Value(outside), outside > 0 ? "outside any project" : string.Empty, null, outside);
    }

    // A summary card: click it to filter the diagram to what it counts and list the details; click it again to clear.
    private void AddMetric(CardFilter focus, string title, string value, string note, Brush? alert, int count)
    {
        var card = Metric(title, value, note, alert, _focus == focus);
        if (_map is null || count == 0)
        {
            _metrics.Children.Add(card);
            return;
        }

        var button = ChangeMapStyle.BareButton(card, $"{title}, {value}. {(_focus == focus ? "Click to show everything again" : "Click to show only these")}", () => ToggleFocus(focus));
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.ToolTip = _focus == focus ? "Click again to show everything" : "Click to show only these in the diagram and list the details";
        _metrics.Children.Add(button);
    }

    private static FrameworkElement Metric(string title, string value, string note, Brush? alert, bool active = false)
    {
        var figure = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        var number = new TextBlock { Text = value, FontSize = 26, FontWeight = FontWeights.SemiBold };
        if (alert is not null)
        {
            number.Foreground = alert;
        }

        figure.Children.Add(number);
        var small = ChangeMapStyle.Muted(note, 12.5);
        small.Margin = new Thickness(8, 0, 0, 5);
        small.VerticalAlignment = VerticalAlignment.Bottom;
        figure.Children.Add(small);

        var content = new StackPanel { Margin = new Thickness(16, 10, 16, 10) };
        content.Children.Add(ChangeMapStyle.Heading(title));
        content.Children.Add(figure);
        var card = ChangeMapStyle.Card(content);
        card.Margin = new Thickness(6, 0, 6, 0);
        if (alert is not null)
        {
            card.BorderBrush = alert;
        }

        if (active)
        {
            card.BorderBrush = ChangeMapStyle.Accent;
            card.BorderThickness = new Thickness(2);
        }

        return card;
    }

    private enum CardFilter
    {
        None,
        Projects,
        Files,
        Breaking,
        Packages,
        Other,
    }

    // The same card again clears the filter.
    private void ToggleFocus(CardFilter focus)
    {
        _focus = _focus == focus ? CardFilter.None : focus;
        _selected = null;
        Render();
    }

    // The boxes a card keeps in the diagram; null for all.
    private IReadOnlyCollection<string>? FocusIds(ChangeMapResult map) => _focus switch
    {
        CardFilter.Projects => map.Projects.Where(project => project.Status != ChangeStatus.Unchanged).Select(project => project.Path).ToList(),
        CardFilter.Files => map.Projects.Where(project => project.ChangedFiles > 0).Select(project => project.Path).Append(ChangeMapGraph.OtherId).ToList(),
        CardFilter.Breaking => map.Projects.Where(project => project.BreakingChanges > 0).Select(project => project.Path).ToList(),
        CardFilter.Packages => map.Packages.Select(change => change.Project).Concat(map.Packages.Select(change => ChangeMapGraph.PackageId(change.Package))).ToList(),
        CardFilter.Other => new[] { ChangeMapGraph.OtherId },
        _ => null,
    };

    private void Select(string id)
    {
        _selected = id;
        _diagram.Select(id);
        _list.SelectedItem = _list.Items.OfType<ProjectRow>().FirstOrDefault(row => row.Id == id);
        RenderDetails();
    }

    private void RenderDetails()
    {
        _details.Children.Clear();
        if (_map is { } all && _focus != CardFilter.None && _selected is null)
        {
            RenderFocus(all);
            return;
        }

        if (_map is not { } map || _selected is not { } id)
        {
            _details.Children.Add(Wrapped(ChangeMapStyle.Muted("Pick a project to see what changed in it.")));
            return;
        }

        if (id == ChangeMapGraph.OtherId)
        {
            RenderFiles(map, true);
            return;
        }

        if (map.Projects.FirstOrDefault(project => project.Path == id) is { } project)
        {
            RenderProject(map, project);
            return;
        }

        var name = id.Substring(id.IndexOf(':') + 1);
        Title(name, "NuGet package");
        Section("USED BY");
        foreach (var change in map.Packages.Where(change => string.Equals(change.Package, name, StringComparison.OrdinalIgnoreCase)))
        {
            Row(Path.GetFileNameWithoutExtension(change.Project), ChangeMapDiagram.VersionText(change), change.Status);
        }
    }

    private void RenderProject(ChangeMapResult map, ProjectNode project)
    {
        Title(project.Name, project.Path);

        Section("PUBLIC API CHANGES");
        foreach (var change in project.ApiChanges.Take(MaxDetailItems))
        {
            _details.Children.Add(ApiItem(change));
        }

        if (project.ApiChanges.Count > MaxDetailItems)
        {
            _details.Children.Add(Wrapped(ChangeMapStyle.Muted($"{project.ApiChanges.Count - MaxDetailItems:N0} more are not listed. 'diffrapid map' prints all of them.")));
        }

        if (project.ApiChanges.Count == 0)
        {
            _details.Children.Add(Wrapped(ChangeMapStyle.Muted(
                project.Status == ChangeStatus.Added ? "A new project."
                : project.Status == ChangeStatus.Removed ? "This project was removed."
                : "No public API changes.")));
        }

        var projectFiles = map.Files.Where(file => file.Project == project.Path).ToList();
        if (projectFiles.Count > 0)
        {
            Section("CHANGED FILES");
            AddFiles(projectFiles);
        }

        var packages = map.Packages.Where(change => change.Project == project.Path).ToList();
        if (packages.Count > 0)
        {
            Section("PACKAGES");
            foreach (var change in packages)
            {
                Row(change.Package, ChangeMapDiagram.VersionText(change), change.Status);
            }
        }

        var references = map.Links.Where(link => link.From == project.Path && link.Status != ChangeStatus.Unchanged).ToList();
        if (references.Count > 0)
        {
            Section("PROJECT REFERENCES");
            foreach (var link in references)
            {
                Row(Path.GetFileNameWithoutExtension(link.To), link.To, link.Status);
            }
        }
    }

    private void RenderFocus(ChangeMapResult map)
    {
        switch (_focus)
        {
            case CardFilter.Projects:
                RenderChangedProjects(map);
                break;
            case CardFilter.Files:
                RenderFiles(map, false);
                break;
            case CardFilter.Breaking:
                RenderBreaking(map);
                break;
            case CardFilter.Packages:
                RenderPackages(map);
                break;
            case CardFilter.Other:
                RenderFiles(map, true);
                break;
        }
    }

    private void RenderChangedProjects(ChangeMapResult map)
    {
        var changed = map.Projects
            .Where(project => project.Status != ChangeStatus.Unchanged)
            .OrderByDescending(project => project.BreakingChanges)
            .ThenBy(project => project.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Title("Changed projects", $"{changed.Count:N0} of {map.Projects.Count:N0}. Click one to see what changed in it.");
        Section("PROJECTS");
        foreach (var project in changed.Take(MaxDetailItems))
        {
            var (word, brush) = project.BreakingChanges > 0 ? ("! breaking", DiffTheme.RemovedBrush) : ChangeMapStyle.Describe(project.Status);
            var detail = project.ChangedFiles == 0 && project.ApiChanges.Count == 0
                ? "References or packages changed"
                : $"{Plural(project.ChangedFiles, "file")} · {Plural(project.ApiChanges.Count, "API change")}";
            var path = project.Path;
            var button = ChangeMapStyle.BareButton(
                ChangeMapStyle.Card(ItemContent(project.Name, ChangeMapStyle.Pill(word, brush), Wrapped(ChangeMapStyle.Muted(detail))), 8),
                $"{project.Name}, {word}, show what changed",
                () => Select(path));
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(0, 0, 0, 4);
            _details.Children.Add(button);
        }
    }

    private void RenderBreaking(ChangeMapResult map)
    {
        var projects = map.Projects.Where(project => project.BreakingChanges > 0).OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var total = projects.Sum(project => project.BreakingChanges);
        Title("Breaking changes", $"{total:N0} in {Plural(projects.Count, "project")}. Click one to open the comparison.");
        var shown = 0;
        foreach (var project in projects)
        {
            Section(project.Name.ToUpperInvariant());
            foreach (var change in project.ApiChanges.Where(change => change.IsBreaking).Take(Math.Max(0, MaxDetailItems - shown)))
            {
                _details.Children.Add(ApiItem(change));
                shown++;
            }
        }

        if (total > shown)
        {
            _details.Children.Add(Wrapped(ChangeMapStyle.Muted($"{total - shown:N0} more are not listed. 'diffrapid map' prints all of them.")));
        }
    }

    private void RenderPackages(ChangeMapResult map)
    {
        var groups = map.Packages.GroupBy(change => change.Package, StringComparer.OrdinalIgnoreCase).OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase).ToList();
        Title("Packages", $"{Plural(groups.Count, "package")} added, removed or moved to another version.");
        foreach (var group in groups)
        {
            Section(group.Key.ToUpperInvariant());
            foreach (var change in group)
            {
                Row(Path.GetFileNameWithoutExtension(change.Project), ChangeMapDiagram.VersionText(change), change.Status);
            }
        }
    }

    // Changed files, grouped by the project that owns them; those outside every project come last.
    private void RenderFiles(ChangeMapResult map, bool outsideOnly)
    {
        var files = map.Files.Where(file => !outsideOnly || file.Project is null).ToList();
        Title(
            outsideOnly ? "Other changes" : "Changed files",
            outsideOnly ? "Changed files that belong to no project, such as the README." : $"{files.Count:N0} in total. Click one to open the comparison.");
        var names = map.Projects.ToDictionary(project => project.Path, project => project.Name, StringComparer.Ordinal);
        var shown = 0;
        foreach (var group in files.GroupBy(file => file.Project).OrderBy(group => group.Key is null).ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!outsideOnly)
            {
                Section(group.Key is null ? "NOT IN A PROJECT" : (group.Key is { } key && names.TryGetValue(key, out var name) ? name : group.Key).ToUpperInvariant());
            }

            var take = group.Take(Math.Max(0, MaxDetailItems - shown)).ToList();
            AddFiles(take);
            shown += take.Count;
        }

        if (files.Count > shown)
        {
            _details.Children.Add(Wrapped(ChangeMapStyle.Muted($"{files.Count - shown:N0} more are not listed.")));
        }
    }

    private void AddFiles(IEnumerable<ChangedFile> files)
    {
        foreach (var file in files.Take(MaxDetailItems))
        {
            var (word, brush) = ChangeMapStyle.Describe(file.Status);
            var folder = Path.GetDirectoryName(file.Path)?.Replace('\\', '/') ?? string.Empty;
            var button = ChangeMapStyle.BareButton(
                ChangeMapStyle.Card(ItemContent(Path.GetFileName(file.Path), ChangeMapStyle.Pill(word, brush), Code((folder.Length == 0 ? "repository root" : folder) + "  → open diff")), 8),
                $"{file.Path}, {word}, open the comparison",
                () => Open(new SourceApiChange(file.Status, false, file.Path, null, null, file.Path, 1)));
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(0, 0, 0, 4);
            button.ToolTip = file.Path;
            _details.Children.Add(button);
        }
    }

    private static TextBlock Wrapped(TextBlock block)
    {
        block.TextWrapping = TextWrapping.Wrap;
        return block;
    }

    private void Title(string title, string subtitle)
    {
        _details.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var path = Wrapped(ChangeMapStyle.Muted(subtitle));
        path.Margin = new Thickness(0, 2, 0, 0);
        _details.Children.Add(path);
    }

    private void Section(string text)
    {
        var heading = ChangeMapStyle.Heading(text);
        heading.Margin = new Thickness(0, 18, 0, 8);
        _details.Children.Add(heading);
    }

    private void Row(string name, string detail, ChangeStatus status)
    {
        var (word, brush) = ChangeMapStyle.Describe(status);
        var card = ChangeMapStyle.Card(ItemContent(name, ChangeMapStyle.Pill(word, brush), Wrapped(ChangeMapStyle.Muted(detail))), 8);
        card.Margin = new Thickness(2, 0, 2, 8);
        _details.Children.Add(card);
    }

    private static StackPanel ItemContent(string name, Border pill, params UIElement[] lines)
    {
        var top = new DockPanel();
        DockPanel.SetDock(pill, Dock.Right);
        pill.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(pill);
        top.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) });
        var content = new StackPanel { Margin = new Thickness(12, 8, 12, 9) };
        content.Children.Add(top);
        foreach (var line in lines)
        {
            content.Children.Add(line);
        }

        return content;
    }

    private FrameworkElement ApiItem(SourceApiChange change)
    {
        var (word, brush) = change.IsBreaking ? ("! breaking", DiffTheme.RemovedBrush) : ChangeMapStyle.Describe(change.Status);
        var lines = new List<UIElement>();
        if (change.OldDeclaration is { } old)
        {
            var before = Code(old);
            before.TextDecorations = TextDecorations.Strikethrough;
            lines.Add(before);
        }

        if (change.NewDeclaration is { } now)
        {
            lines.Add(Code(now));
        }

        lines.Add(Code($"{Path.GetFileName(change.File)} : {change.Line}  → open diff"));

        var button = ChangeMapStyle.BareButton(
            ChangeMapStyle.Card(ItemContent(ShortName(change.Name), ChangeMapStyle.Pill(word, brush), lines.ToArray()), 8),
            $"{change.Name}, {word}, open the comparison",
            () => Open(change));
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 0, 0, 4);
        button.ToolTip = change.Name;
        return button;
    }

    // "Demo.Shop.Apples(int)" reads as "Shop.Apples(int)": the type and member, without the namespace.
    private static string ShortName(string name)
    {
        var parameters = name.IndexOf('(');
        var head = parameters < 0 ? name : name.Substring(0, parameters);
        var last = head.LastIndexOf('.');
        var previous = last > 0 ? head.LastIndexOf('.', last - 1) : -1;
        return previous < 0 ? name : name.Substring(previous + 1);
    }

    private static TextBlock Code(string text)
    {
        var block = Wrapped(ChangeMapStyle.Muted(text, 11.5));
        block.FontFamily = new FontFamily("Consolas");
        block.Margin = new Thickness(0, 4, 0, 0);
        return block;
    }

    private void Open(SourceApiChange change)
    {
        _package.JoinableTaskFactory.RunAsync(async () =>
        {
            try
            {
                await OpenAsync(change);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                Diagnostics.LogError(ex);
                _status.Text = "Could not open the comparison: " + ex.Message;
            }
        }).FileAndForget("DiffRapid/ChangeMapOpen");
    }

    // Compares the changed file as it was with how it is now, at the line of the declaration.
    private async Task OpenAsync(SourceApiChange change)
    {
        if (_map is not { } map)
        {
            return;
        }

        var token = _package.DisposalToken;
        var (left, right) = await Task.Run(
            async () =>
            {
                var before = await CopyAsync(map.From);
                if (map.To is { } to)
                {
                    return (before, await CopyAsync(to));
                }

                // The working tree: the file itself, so it can be edited.
                var file = Path.GetFullPath(Path.Combine(_repository.Root, change.File));
                return (before, File.Exists(file) ? file : TemporaryFiles.Write(Array.Empty<byte>(), Name("removed"), Path.GetExtension(change.File)));
            },
            token);

        var frame = await _package.OpenTextComparisonAsync(left, right);
        await _package.JoinableTaskFactory.SwitchToMainThreadAsync(token);
        if (ErrorHandler.Succeeded(frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out var pane))
            && pane is WindowPane { Content: TextDiffControl comparison })
        {
            comparison.RevealLine(change.Status == ChangeStatus.Removed, change.Line);
        }

        string Name(string revision) => Path.GetFileNameWithoutExtension(change.File) + "@" + revision;

        async System.Threading.Tasks.Task<string> CopyAsync(string commit)
        {
            var content = await _repository.ReadFileAsync(commit, change.File, token).ConfigureAwait(false);
            return TemporaryFiles.Write(content ?? Array.Empty<byte>(), Name(commit.Substring(0, Math.Min(7, commit.Length))), Path.GetExtension(change.File));
        }
    }

    private sealed class ProjectRow
    {
        public ProjectRow(int otherFiles)
        {
            Id = ChangeMapGraph.OtherId;
            Name = "Other changes";
            (StatusText, StatusBrush) = ChangeMapStyle.Describe(ChangeStatus.Changed);
            StatusTint = DiffTheme.Tint(StatusBrush);
            Files = otherFiles.ToString("N0");
            Api = "–";
            Breaking = "–";
        }

        public ProjectRow(ProjectNode project)
        {
            Id = project.Path;
            Name = project.Name;
            (StatusText, StatusBrush) = ChangeMapStyle.Describe(project.Status);
            StatusTint = DiffTheme.Tint(StatusBrush);
            Files = project.ChangedFiles.ToString("N0");
            Api = project.ApiChanges.Count.ToString("N0");
            Breaking = project.BreakingChanges > 0 ? $"! {project.BreakingChanges:N0}" : "–";
        }

        public string Id { get; }

        public string Name { get; }

        public string StatusText { get; }

        public Brush StatusBrush { get; }

        public Brush StatusTint { get; }

        public string Files { get; }

        public string Api { get; }

        public string Breaking { get; }

        public override string ToString() => $"{Name}, {StatusText}";
    }
}
