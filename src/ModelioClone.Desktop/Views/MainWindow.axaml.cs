using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;
using ModelioClone.Desktop.Controls;
using ModelioClone.Modules.Uml;
using ModelioClone.Services.Audit;
using ModelioClone.Services.Layout;
using ModelioClone.Services.Query;
using ModelioClone.Services.Scripting;

namespace ModelioClone.Desktop;

public sealed class ModelTreeNode
{
    public ModelElement? Element { get; init; }
    public Diagram? Diagram { get; init; }
    public required string Name { get; init; }
    public required string IconKey { get; init; }
    public List<ModelTreeNode> Children { get; init; } = [];
}

public partial class MainWindow : Window
{
    private static readonly string[] VisibilityChoices = ["+", "-", "#", "~"];
    private static readonly string[] FillPalette =
        ["#FFFFFCE8", "#FFFFF3C4", "#FFEDF5FF", "#FFF2FAF2", "#FFFDF2F8", "#FFF3E8FF", "#FFFFFFFF", "#FFF1F5F9"];
    private static readonly string[] StrokePalette =
        ["#FF9C7A2C", "#FF3B73B9", "#FF3E7B3E", "#FF9D174D", "#FF6B21A8", "#FF334155", "#FFDC2626", "#FF0F172A"];

    private readonly ModuleRegistry _registry = new();
    private readonly CommandManager _commands = new();
    private readonly AuditService _auditService;
    private readonly VisualQueryService _queryService = new();
    private readonly AutoLayoutService _layoutService = new();
    private readonly PythonScriptingService _pythonService = new();
    private readonly List<DiagramDefinition> _startupDiagramDefs;
    private readonly Dictionary<PaletteItem, Button> _paletteButtons = [];

    private ProjectModel _project = new();
    private List<Diagram> _openDiagrams = [];
    private Diagram? _activeDiagram;
    private ModelElement? _selectedElement;
    private DiagramNode? _selectedNode;
    private DiagramEdge? _selectedEdge;
    private IReadOnlyList<AuditIssue> _lastAuditIssues = [];
    private IReadOnlyList<ModelElement> _lastQueryResults = [];
    private List<(ModelElement Element, DiagramNode Node)> _clipboard = [];
    private int _pasteCount;
    private bool _isRefreshingUi;
    private bool _hasActiveProject;
    private string? _currentProjectPath;

    public MainWindow()
    {
        InitializeComponent();

        _registry.Register(new UmlModule());
        _startupDiagramDefs = _registry.GetDiagrams(["uml"]).ToList();
        _auditService = new AuditService(_registry);

        _commands.StateChanged += () =>
        {
            _project.ModifiedUtc = DateTime.UtcNow;
            ValidateActiveState();
            UpdateUndoRedoUi();
            RefreshAllViews();
        };

        CanvasControl.CommandManager = _commands;
        CanvasControl.Registry = _registry;
        CanvasControl.SelectionChanged += OnCanvasSelectionChanged;
        CanvasControl.EdgeSelectionChanged += OnEdgeSelectionChanged;
        CanvasControl.ActiveToolChanged += UpdatePaletteHighlight;
        CanvasControl.ModelMutated += RefreshAllViews;
        CanvasControl.ViewportChanged += () => MinimapControl.InvalidateVisual();
        CanvasControl.SizeChanged += (_, _) => MinimapControl.InvalidateVisual();
        CanvasControl.StatusChanged += msg => StatusText.Text = msg;

        MinimapControl.TargetCanvas = CanvasControl;

        TreeTypeFilterBox.ItemsSource = new[]
        {
            "All Types", "uml:Package", "uml:Class", "uml:Interface", "uml:Enum",
            "uml:Lifeline", "uml:Actor", "uml:Action", "uml:Decision", "uml:State", "uml:Note"
        };
        TreeTypeFilterBox.SelectedIndex = 0;

        StartupDiagramTypeBox.ItemsSource = _startupDiagramDefs.Select(d => d.DisplayName).ToList();
        if (_startupDiagramDefs.Count > 0)
            StartupDiagramTypeBox.SelectedIndex = 0;

        AttrVisBox.ItemsSource = VisibilityChoices;
        AttrVisBox.SelectedIndex = 1;
        OpVisBox.ItemsSource = VisibilityChoices;
        OpVisBox.SelectedIndex = 0;
        RelSrcVisBox.ItemsSource = VisibilityChoices;
        RelSrcVisBox.SelectedIndex = 0;
        RelDstVisBox.ItemsSource = VisibilityChoices;
        RelDstVisBox.SelectedIndex = 0;
        RelNavBox.ItemsSource = Enum.GetValues<NavigabilityKind>();
        RelNavBox.SelectedIndex = 1;

        BuildColorSwatches();

        PythonCodeBox.Text = """
            classes = model.find_by_type("uml:Class")
            print("Classes found:", len(classes))
            for c in classes:
                print(" -", c.Name)
            """;

        UpdateViewMenuHeaders();
        LoadProject(CreateEmptyProject("MyUmlProject", "uml:ClassDiagram"), null);
        ShowStartupOverlay(allowCancel: false);
    }

    private void BuildColorSwatches()
    {
        FillSwatchesPanel.Children.Clear();
        foreach (var hex in FillPalette)
        {
            var colorHex = hex;
            var btn = new Button
            {
                Width = 24,
                Height = 22,
                Margin = new Thickness(0, 0, 4, 4),
                Padding = new Thickness(0),
                Background = SolidColorBrush.Parse(colorHex),
                BorderBrush = SolidColorBrush.Parse("#FF94A3B8"),
                BorderThickness = new Thickness(1)
            };
            ToolTip.SetTip(btn, colorHex);
            btn.Click += (_, _) => ApplyQuickColor(isFill: true, colorHex);
            FillSwatchesPanel.Children.Add(btn);
        }

        StrokeSwatchesPanel.Children.Clear();
        foreach (var hex in StrokePalette)
        {
            var colorHex = hex;
            var btn = new Button
            {
                Width = 24,
                Height = 22,
                Margin = new Thickness(0, 0, 4, 4),
                Padding = new Thickness(0),
                Background = SolidColorBrush.Parse(colorHex),
                BorderBrush = SolidColorBrush.Parse("#FF475569"),
                BorderThickness = new Thickness(1)
            };
            ToolTip.SetTip(btn, colorHex);
            btn.Click += (_, _) => ApplyQuickColor(isFill: false, colorHex);
            StrokeSwatchesPanel.Children.Add(btn);
        }
    }

    private void ApplyQuickColor(bool isFill, string hex)
    {
        if (_selectedNode is null) return;
        var updated = _selectedNode.Style.Clone();
        if (isFill)
        {
            updated.FillColor = hex;
            SymFillBox.Text = hex;
        }
        else
        {
            updated.StrokeColor = hex;
            SymStrokeBox.Text = hex;
        }
        _commands.Execute(new UpdateSymbolStyleCommand(_selectedNode, updated));
    }

    private ProjectModel CreateEmptyProject(string projectName, string initialDiagramType)
    {
        var project = new ProjectModel
        {
            Name = projectName,
            Description = string.Empty,
            EnabledModules = ["uml"]
        };
        project.RootPackage.Name = projectName;

        var def = _registry.FindDiagramDefinition(initialDiagramType);
        var diagName = $"{projectName} {def?.DisplayName ?? initialDiagramType.Split(':').Last()}";

        project.Diagrams.Add(new Diagram
        {
            Name = diagName,
            DiagramType = initialDiagramType,
            OwnerElementId = project.RootPackage.Id
        });

        return project;
    }

    private void ShowStartupOverlay(bool allowCancel)
    {
        StartupErrorText.IsVisible = false;
        StartupCancelBtn.IsVisible = allowCancel;
        StartupOverlay.IsVisible = true;
    }

    private async void OnBrowseStartupFolderClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Project Destination Folder"
        });
        if (folders.Count > 0)
        {
            StartupFolderBox.Text = folders[0].Path.LocalPath;
            StartupErrorText.IsVisible = false;
        }
    }

    private void OnStartupCreateClick(object? sender, RoutedEventArgs e)
    {
        var rawName = StartupProjectNameBox.Text?.Trim();
        var projectName = string.IsNullOrWhiteSpace(rawName) ? "MyUmlProject" : rawName;
        var folder = StartupFolderBox.Text?.Trim();

        if (string.IsNullOrWhiteSpace(folder))
        {
            StartupErrorText.Text = "Please choose a destination folder before creating the project.";
            StartupErrorText.IsVisible = true;
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
            var safeFileName = string.Concat(projectName.Split(Path.GetInvalidFileNameChars())).Trim();
            if (string.IsNullOrWhiteSpace(safeFileName))
                safeFileName = "MyUmlProject";

            var idx = Math.Clamp(StartupDiagramTypeBox.SelectedIndex, 0, Math.Max(0, _startupDiagramDefs.Count - 1));
            var diagramType = _startupDiagramDefs.Count > 0
                ? _startupDiagramDefs[idx].DiagramType
                : "uml:ClassDiagram";

            var project = CreateEmptyProject(projectName, diagramType);
            var filePath = Path.Combine(folder, $"{safeFileName}.mproj");
            ProjectSerializer.Save(project, filePath);

            _hasActiveProject = true;
            StartupOverlay.IsVisible = false;
            LoadProject(project, filePath);
            StatusText.Text = $"Created empty project at {filePath}";
        }
        catch (Exception ex)
        {
            StartupErrorText.Text = $"Could not create project: {ex.Message}";
            StartupErrorText.IsVisible = true;
        }
    }

    private async void OnStartupOpenClick(object? sender, RoutedEventArgs e)
    {
        if (await OpenProjectAsync())
        {
            _hasActiveProject = true;
            StartupOverlay.IsVisible = false;
        }
    }

    private void OnStartupCancelClick(object? sender, RoutedEventArgs e)
    {
        if (_hasActiveProject)
            StartupOverlay.IsVisible = false;
    }

    private void OnStartupCloseClick(object? sender, RoutedEventArgs e)
    {
        _hasActiveProject = true;
        StartupOverlay.IsVisible = false;
    }

    private void OnNewProjectClick(object? sender, RoutedEventArgs e) =>
        ShowStartupOverlay(allowCancel: _hasActiveProject);

    private void LoadProject(ProjectModel project, string? projectPath = null)
    {
        _project = project;
        _currentProjectPath = projectPath;
        _commands.Clear();
        _openDiagrams = _project.Diagrams.ToList();
        _activeDiagram = _openDiagrams.FirstOrDefault();
        _selectedElement = _project.RootPackage;
        _selectedNode = null;
        _selectedEdge = null;
        _clipboard.Clear();

        CanvasControl.Project = _project;
        CanvasControl.Diagram = _activeDiagram;
        CanvasControl.ClearSelection(false);
        MinimapControl.Project = _project;
        MinimapControl.Diagram = _activeDiagram;

        ModelTab.Header = _project.Name;
        Title = string.IsNullOrWhiteSpace(_currentProjectPath)
            ? $"{_project.Name} - ModelioClone"
            : $"{_project.Name} - ModelioClone ({_currentProjectPath})";

        RefreshDiagramTypesBox();
        RefreshAllTypeChoices();
        RefreshAllViews();
        BuildPalette();
        StatusText.Text = $"Loaded project '{_project.Name}'";
    }

    private void ValidateActiveState()
    {
        _openDiagrams.RemoveAll(d => !_project.Diagrams.Contains(d));

        if (_activeDiagram is not null && !_project.Diagrams.Contains(_activeDiagram))
        {
            _activeDiagram = _openDiagrams.FirstOrDefault() ?? _project.Diagrams.FirstOrDefault();
            if (_activeDiagram is not null && !_openDiagrams.Contains(_activeDiagram))
                _openDiagrams.Add(_activeDiagram);
            CanvasControl.Diagram = _activeDiagram;
            MinimapControl.Diagram = _activeDiagram;
            CanvasControl.ClearSelection(false);
            BuildPalette();
        }

        if (_selectedElement is not null && _project.FindElement(_selectedElement.Id) is null)
            _selectedElement = _project.RootPackage;

        if (_selectedNode is not null && (_activeDiagram is null || !_activeDiagram.Nodes.Contains(_selectedNode)))
        {
            _selectedNode = null;
            CanvasControl.ClearSelection(false);
        }

        if (_selectedEdge is not null && (_activeDiagram is null || !_activeDiagram.Edges.Contains(_selectedEdge)))
        {
            _selectedEdge = null;
            CanvasControl.SelectEdge(null, false);
        }
    }

    private void RefreshAllViews()
    {
        if (_isRefreshingUi)
            return;

        _isRefreshingUi = true;
        try
        {
            RefreshModelTree();

            DiagramsList.ItemsSource = _project.Diagrams.Select(d => d.Name).ToList();
            DiagramsList.SelectedIndex = _activeDiagram is not null ? _project.Diagrams.IndexOf(_activeDiagram) : -1;

            RefreshDiagramTabs();

            CanvasControl.Project = _project;
            CanvasControl.Diagram = _activeDiagram;
            CanvasControl.InvalidateVisual();

            MinimapControl.Project = _project;
            MinimapControl.Diagram = _activeDiagram;
            MinimapControl.InvalidateVisual();

            RefreshInspector();
            UpdateUndoRedoUi();
            ProjectSummaryText.Text = $"{_project.Name} | Elements: {_project.GetAllElements().Count()} | Relations: {_project.Relations.Count} | Diagrams: {_project.Diagrams.Count}";
        }
        finally
        {
            _isRefreshingUi = false;
        }
    }

    private static string GetDiagramIconKey(string diagramType) => diagramType switch
    {
        "uml:ActivityDiagram" => "diagram:Activity",
        "uml:SequenceDiagram" => "diagram:Sequence",
        "uml:StateDiagram" => "diagram:State",
        _ => "diagram:Class"
    };

    private void RefreshDiagramTabs()
    {
        DiagramTabsPanel.Children.Clear();
        foreach (var diag in _openDiagrams)
        {
            var isActive = diag == _activeDiagram;
            var captured = diag;

            var tabContent = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 6
            };
            tabContent.Children.Add(new ModelioIcon
            {
                IconKey = GetDiagramIconKey(diag.DiagramType),
                Width = 14,
                Height = 14,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            tabContent.Children.Add(new TextBlock
            {
                Text = diag.Name,
                FontSize = 12,
                FontWeight = isActive ? FontWeight.SemiBold : FontWeight.Normal,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Foreground = SolidColorBrush.Parse("#FF1E293B")
            });

            var closeBtn = new Button
            {
                Content = "×",
                FontSize = 12,
                Padding = new Thickness(4, 0),
                MinHeight = 16,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = SolidColorBrush.Parse("#FF64748B")
            };
            closeBtn.Click += (_, ev) =>
            {
                ev.Handled = true;
                CloseDiagramTab(captured);
            };
            tabContent.Children.Add(closeBtn);

            var tabBtn = new Button
            {
                Content = tabContent,
                Padding = new Thickness(8, 4),
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                Background = isActive ? Brushes.White : SolidColorBrush.Parse("#FFE2E8F0"),
                BorderBrush = SolidColorBrush.Parse("#FFCBD5E1"),
                BorderThickness = isActive ? new Thickness(1, 2, 1, 0) : new Thickness(1, 1, 1, 0)
            };
            if (isActive)
                tabBtn.BorderBrush = SolidColorBrush.Parse("#FF2563EB");

            tabBtn.Click += (_, _) => SwitchActiveDiagram(captured);
            DiagramTabsPanel.Children.Add(tabBtn);
        }
    }

    private void CloseDiagramTab(Diagram diagram)
    {
        _openDiagrams.Remove(diagram);
        if (_activeDiagram == diagram)
        {
            _activeDiagram = _openDiagrams.LastOrDefault();
            _selectedEdge = null;
            _selectedNode = null;
            CanvasControl.ActiveTool = null;
            CanvasControl.Diagram = _activeDiagram;
            MinimapControl.Diagram = _activeDiagram;
            CanvasControl.ClearSelection(false);
            BuildPalette();
        }
        RefreshAllViews();
    }

    private void SwitchActiveDiagram(Diagram diagram)
    {
        if (!_openDiagrams.Contains(diagram))
            _openDiagrams.Add(diagram);

        if (_activeDiagram == diagram)
        {
            RefreshAllViews();
            return;
        }

        _activeDiagram = diagram;
        _selectedEdge = null;
        _selectedNode = null;
        CanvasControl.ActiveTool = null;
        CanvasControl.Diagram = _activeDiagram;
        MinimapControl.Diagram = _activeDiagram;
        CanvasControl.ClearSelection(false);
        BuildPalette();
        RefreshAllViews();
        StatusText.Text = diagram.Name;
    }

    private void RefreshModelTree()
    {
        var query = TreeSearchBox.Text?.Trim() ?? string.Empty;
        var typeFilter = TreeTypeFilterBox.SelectedItem as string ?? "All Types";
        var rootNode = BuildTreeNode(_project.RootPackage, query, typeFilter, isRoot: true);
        ModelTree.ItemsSource = rootNode is not null ? new[] { rootNode } : Array.Empty<ModelTreeNode>();
    }

    private ModelTreeNode? BuildTreeNode(ModelElement elem, string query, string typeFilter, bool isRoot = false)
    {
        var childNodes = new List<ModelTreeNode>();

        foreach (var child in elem.Children)
        {
            var built = BuildTreeNode(child, query, typeFilter);
            if (built is not null)
                childNodes.Add(built);
        }

        foreach (var diag in _project.Diagrams.Where(d => d.OwnerElementId == elem.Id || (isRoot && _project.FindElement(d.OwnerElementId) is null)))
        {
            if (string.IsNullOrEmpty(query) || diag.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                childNodes.Add(new ModelTreeNode
                {
                    Diagram = diag,
                    Name = diag.Name,
                    IconKey = GetDiagramIconKey(diag.DiagramType)
                });
            }
        }

        bool nameMatches = string.IsNullOrEmpty(query) ||
            elem.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            elem.ElementType.Contains(query, StringComparison.OrdinalIgnoreCase);

        bool typeMatches = typeFilter == "All Types" ||
            elem.ElementType.Contains(typeFilter, StringComparison.OrdinalIgnoreCase);

        if ((nameMatches && typeMatches) || childNodes.Count > 0 || isRoot)
        {
            return new ModelTreeNode
            {
                Element = elem,
                Name = elem.Name,
                IconKey = isRoot ? "project" : elem.ElementType,
                Children = childNodes
            };
        }

        return null;
    }

    private void UpdateUndoRedoUi()
    {
        UndoBtn.IsEnabled = _commands.CanUndo;
        RedoBtn.IsEnabled = _commands.CanRedo;
        UndoMenuItem.IsEnabled = _commands.CanUndo;
        RedoMenuItem.IsEnabled = _commands.CanRedo;

        var undoTip = _commands.CanUndo ? $"Undo: {_commands.NextUndoDescription} (Ctrl+Z)" : "Undo (Ctrl+Z)";
        var redoTip = _commands.CanRedo ? $"Redo: {_commands.NextRedoDescription} (Ctrl+Y)" : "Redo (Ctrl+Y)";
        ToolTip.SetTip(UndoBtn, undoTip);
        ToolTip.SetTip(RedoBtn, redoTip);
        UndoMenuItem.Header = undoTip;
        RedoMenuItem.Header = redoTip;
    }

    private void UpdateViewMenuHeaders()
    {
        ViewMinimapMenuItem.Header = (MinimapContainer.IsVisible ? "✓ " : "   ") + "Outline / Minimap";
        ViewQueryMenuItem.Header = (QueryTab.IsVisible ? "✓ " : "   ") + "Visual Query";
        ViewPythonMenuItem.Header = (PythonTab.IsVisible ? "✓ " : "   ") + "Python Console";
    }

    private void RefreshDiagramTypesBox()
    {
        var flyout = new MenuFlyout();
        foreach (var def in _registry.GetDiagrams(_project.EnabledModules))
        {
            var item = new MenuItem { Header = def.DisplayName };
            var diagType = def.DiagramType;
            var dispName = def.DisplayName;
            item.Click += (_, _) => CreateDiagramOfType(diagType, dispName);
            flyout.Items.Add(item);
        }
        NewDiagramBtn.Flyout = flyout;
    }

    private void CreateDiagramOfType(string type, string displayName)
    {
        var ownerId = _selectedElement?.Id ?? _project.RootPackage.Id;
        var diag = new Diagram
        {
            Name = $"{displayName} {_project.Diagrams.Count + 1}",
            DiagramType = type,
            OwnerElementId = ownerId
        };
        _commands.Execute(new AddDiagramCommand(_project, diag));
        SwitchActiveDiagram(diag);
        StatusText.Text = $"Created {diag.Name}";
    }

    private void RefreshAllTypeChoices()
    {
        var types = _registry.Modules
            .Where(m => _project.EnabledModules.Contains(m.Id, StringComparer.OrdinalIgnoreCase))
            .SelectMany(m => m.ElementTypes)
            .Distinct()
            .ToList();
        PropTypeBox.ItemsSource = types;
    }

    private void BuildPalette()
    {
        PalettePanel.Children.Clear();
        _paletteButtons.Clear();
        if (_activeDiagram is null)
        {
            UpdatePaletteHighlight(null);
            return;
        }

        var def = _registry.FindDiagramDefinition(_activeDiagram.DiagramType);
        if (def is null)
        {
            UpdatePaletteHighlight(null);
            return;
        }

        foreach (var group in def.Palette.GroupBy(p => p.Category))
        {
            var grid = new WrapPanel
            {
                Margin = new Thickness(4, 4, 4, 6)
            };

            foreach (var item in group)
            {
                var captured = item;
                var btn = new Button
                {
                    Width = 36,
                    Height = 30,
                    Margin = new Thickness(2),
                    Padding = new Thickness(4),
                    Background = Brushes.White,
                    BorderBrush = SolidColorBrush.Parse("#FFE2E8F0"),
                    BorderThickness = new Thickness(1),
                    Content = new ModelioIcon
                    {
                        IconKey = item.TargetType,
                        Width = 18,
                        Height = 18
                    }
                };
                ToolTip.SetTip(btn, item.Label);
                btn.Click += (_, _) => ActivatePaletteItem(captured);
                _paletteButtons[captured] = btn;
                grid.Children.Add(btn);
            }

            var chevron = new TextBlock
            {
                Text = "▾",
                FontSize = 11,
                Foreground = SolidColorBrush.Parse("#FF475569"),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            DockPanel.SetDock(chevron, Dock.Right);

            var folderIcon = new ModelioIcon
            {
                IconKey = "folder",
                Width = 14,
                Height = 14,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            DockPanel.SetDock(folderIcon, Dock.Left);

            var titleText = new TextBlock
            {
                Text = group.Key,
                FontSize = 11.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = SolidColorBrush.Parse("#FF334155"),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var headerDock = new DockPanel { LastChildFill = true };
            headerDock.Children.Add(chevron);
            headerDock.Children.Add(folderIcon);
            headerDock.Children.Add(titleText);

            var headerBtn = new Button
            {
                Content = headerDock,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                Padding = new Thickness(6, 4),
                CornerRadius = new CornerRadius(0),
                Background = SolidColorBrush.Parse("#FFEAECEF"),
                BorderBrush = SolidColorBrush.Parse("#FFCBD5E1"),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            ToolTip.SetTip(headerBtn, group.Key);
            headerBtn.Click += (_, _) =>
            {
                grid.IsVisible = !grid.IsVisible;
                chevron.Text = grid.IsVisible ? "▾" : "▸";
            };

            var section = new StackPanel();
            section.Children.Add(headerBtn);
            section.Children.Add(grid);

            PalettePanel.Children.Add(new Border
            {
                Background = SolidColorBrush.Parse("#FFF8FAFC"),
                BorderBrush = SolidColorBrush.Parse("#FFCBD5E1"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(1, 0, 1, 3),
                Child = section
            });
        }

        UpdatePaletteHighlight(CanvasControl.ActiveTool);
    }

    private void UpdatePaletteHighlight(PaletteItem? activeTool)
    {
        var activeBg = SolidColorBrush.Parse("#FFDBEAFE");
        var activeBorder = SolidColorBrush.Parse("#FF2563EB");
        var idleBg = Brushes.White;
        var idleBorder = SolidColorBrush.Parse("#FFE2E8F0");

        SelectToolBtn.Background = activeTool is null ? activeBg : idleBg;
        SelectToolBtn.BorderBrush = activeTool is null ? activeBorder : idleBorder;
        SelectToolBtn.BorderThickness = new Thickness(activeTool is null ? 1.5 : 1);

        foreach (var (item, btn) in _paletteButtons)
        {
            var isSel = item == activeTool;
            btn.Background = isSel ? activeBg : idleBg;
            btn.BorderBrush = isSel ? activeBorder : idleBorder;
            btn.BorderThickness = new Thickness(isSel ? 1.5 : 1);
        }
    }

    private void ActivatePaletteItem(PaletteItem item)
    {
        CanvasControl.ActiveTool = item;
        StatusText.Text = item.IsRelation
            ? $"Link tool '{item.Label}': click source node, then target node."
            : $"Create tool '{item.Label}': click on canvas to place.";
    }

    private void RefreshInspector()
    {
        if (_selectedEdge is not null)
        {
            var rel = _project.FindRelation(_selectedEdge.RelationId);
            if (rel is not null)
            {
                ElementPropertiesPanel.IsVisible = false;
                RelationPropertiesPanel.IsVisible = true;
                RelTypeLabel.Text = rel.RelationType;
                RelNameBox.Text = rel.Name;
                RelStereoBox.Text = rel.Stereotype;
                RelNavBox.SelectedItem = rel.Navigability;
                RelSrcVisBox.SelectedIndex = VisibilityToIndex(rel.SourceVisibility);
                RelSrcRoleBox.Text = rel.SourceRole;
                RelSrcMultBox.Text = rel.SourceMultiplicity;
                RelDstVisBox.SelectedIndex = VisibilityToIndex(rel.TargetVisibility);
                RelDstRoleBox.Text = rel.TargetRole;
                RelDstMultBox.Text = rel.TargetMultiplicity;
                RelOrthogonalCheck.IsChecked = _selectedEdge.IsOrthogonal;
                UpdateSymbolPanelState();
                return;
            }
        }

        ElementPropertiesPanel.IsVisible = true;
        RelationPropertiesPanel.IsVisible = false;

        if (_selectedElement is not null)
        {
            var prevAttrIdx = AttributesList.SelectedIndex;
            var prevOpIdx = OperationsList.SelectedIndex;

            PropNameBox.Text = _selectedElement.Name;
            PropTypeBox.SelectedItem = _selectedElement.ElementType;
            PropStereoBox.Text = _selectedElement.Stereotype;
            PropAbstractCheck.IsChecked = _selectedElement.IsAbstract;
            PropDocBox.Text = _selectedElement.Documentation;
            AttributesList.ItemsSource = _selectedElement.Attributes.Select(a => a.FormatSignature()).ToList();
            OperationsList.ItemsSource = _selectedElement.Operations.Select(o => o.FormatSignature()).ToList();

            if (prevAttrIdx >= 0 && prevAttrIdx < _selectedElement.Attributes.Count)
                AttributesList.SelectedIndex = prevAttrIdx;
            if (prevOpIdx >= 0 && prevOpIdx < _selectedElement.Operations.Count)
                OperationsList.SelectedIndex = prevOpIdx;
        }

        UpdateSymbolPanelState();
    }

    private void UpdateSymbolPanelState()
    {
        var hasNode = _selectedNode is not null;
        SymbolEmptyHint.IsVisible = !hasNode;
        SymbolEditorPanel.IsEnabled = hasNode;

        if (_selectedNode is not null)
        {
            SymFillBox.Text = _selectedNode.Style.FillColor;
            SymStrokeBox.Text = _selectedNode.Style.StrokeColor;
            SymFontSizeBox.Text = _selectedNode.Style.FontSize.ToString("0.#");
            SymShowAttrCheck.IsChecked = _selectedNode.Style.ShowAttributes;
            SymShowOpsCheck.IsChecked = _selectedNode.Style.ShowOperations;
        }
        else
        {
            SymFillBox.Text = string.Empty;
            SymStrokeBox.Text = string.Empty;
            SymFontSizeBox.Text = string.Empty;
            SymShowAttrCheck.IsChecked = false;
            SymShowOpsCheck.IsChecked = false;
        }
    }

    private void AdjustSelectedClassifierHeight()
    {
        if (_selectedElement is null || _selectedNode is null) return;
        if (_selectedElement.ElementType is not ("uml:Class" or "uml:Interface" or "uml:Enum" or "uml:DataType")) return;

        var preferred = DiagramCanvas.ComputePreferredClassifierHeight(_selectedElement, _selectedNode.Style);
        if (preferred > _selectedNode.Height)
            _selectedNode.Height = preferred;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (StartupOverlay.IsVisible)
            return;

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl && e.Key == Key.S) { OnSaveProjectClick(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (ctrl && e.Key == Key.Z) { _commands.Undo(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.Y) { _commands.Redo(); e.Handled = true; return; }

        if (e.Source is TextBox)
            return;

        if (ctrl && e.Key == Key.C) { OnCopyClick(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (ctrl && e.Key == Key.V) { OnPasteClick(this, new RoutedEventArgs()); e.Handled = true; return; }

        if (e.Key == Key.Delete)
        {
            if (shift) OnDeleteSelectedClick(this, new RoutedEventArgs());
            else OnMaskSelectedClick(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            CanvasControl.ActiveTool = null;
            StatusText.Text = "Select / Move mode";
            e.Handled = true;
            return;
        }

        if (!ctrl && !shift && _activeDiagram is not null)
        {
            var def = _registry.FindDiagramDefinition(_activeDiagram.DiagramType);
            var keyStr = e.Key.ToString();
            var match = def?.Palette.FirstOrDefault(p =>
                !p.IsRelation && string.Equals(p.IconGlyph, keyStr, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                ActivatePaletteItem(match);
                e.Handled = true;
            }
        }
    }

    private void OnCanvasSelectionChanged(DiagramNode? primary, IReadOnlyCollection<DiagramNode> all)
    {
        _selectedEdge = null;
        _selectedNode = primary;
        if (primary is not null)
            _selectedElement = _project.FindElement(primary.ElementId);
        if (all.Count > 1)
            StatusText.Text = $"Selected {all.Count} nodes";
        RefreshInspector();
    }

    private void OnEdgeSelectionChanged(DiagramEdge? edge)
    {
        _selectedEdge = edge;
        if (edge is not null)
            _selectedNode = null;
        RefreshInspector();
    }

    private void OnModelTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingUi)
            return;

        if (ModelTree.SelectedItem is ModelTreeNode treeNode)
        {
            if (treeNode.Diagram is not null)
            {
                SwitchActiveDiagram(treeNode.Diagram);
                return;
            }

            if (treeNode.Element is not null)
            {
                _selectedEdge = null;
                _selectedElement = treeNode.Element;
                _selectedNode = _activeDiagram?.Nodes.FirstOrDefault(n => n.ElementId == treeNode.Element.Id);
                CanvasControl.SelectByElementId(treeNode.Element.Id, raiseEvent: false);
                RefreshInspector();
            }
        }
    }

    private void OnAttributeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingUi || _selectedElement is null) return;
        var idx = AttributesList.SelectedIndex;
        if (idx < 0 || idx >= _selectedElement.Attributes.Count) return;

        var attr = _selectedElement.Attributes[idx];
        AttrVisBox.SelectedIndex = VisibilityToIndex(attr.Visibility);
        AttrNameBox.Text = attr.Name;
        AttrTypeBox.Text = attr.TypeName;
        AttrMultBox.Text = attr.Multiplicity;
        AttrStaticCheck.IsChecked = attr.IsStatic;
    }

    private void OnOperationSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingUi || _selectedElement is null) return;
        var idx = OperationsList.SelectedIndex;
        if (idx < 0 || idx >= _selectedElement.Operations.Count) return;

        var op = _selectedElement.Operations[idx];
        OpVisBox.SelectedIndex = VisibilityToIndex(op.Visibility);
        OpNameBox.Text = op.Name;
        OpRetBox.Text = op.ReturnType;
        OpParamsBox.Text = op.FormatParameters();
        OpStaticCheck.IsChecked = op.IsStatic;
        OpAbstractCheck.IsChecked = op.IsAbstract;
    }

    private void OnAddAttributeClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || string.IsNullOrWhiteSpace(AttrNameBox.Text)) return;
        var attr = new ModelAttribute
        {
            Name = AttrNameBox.Text.Trim(),
            TypeName = string.IsNullOrWhiteSpace(AttrTypeBox.Text) ? "string" : AttrTypeBox.Text.Trim(),
            Visibility = IndexToVisibility(AttrVisBox.SelectedIndex),
            Multiplicity = AttrMultBox.Text?.Trim() ?? string.Empty,
            IsStatic = AttrStaticCheck.IsChecked == true
        };
        _commands.Execute(new AddAttributeCommand(_selectedElement, attr));
        AdjustSelectedClassifierHeight();
        CanvasControl.InvalidateVisual();
        AttrNameBox.Text = string.Empty;
        AttrMultBox.Text = string.Empty;
    }

    private void OnUpdateAttributeClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null) return;
        var idx = AttributesList.SelectedIndex;
        if (idx < 0 || idx >= _selectedElement.Attributes.Count || string.IsNullOrWhiteSpace(AttrNameBox.Text)) return;

        var target = _selectedElement.Attributes[idx];
        _commands.Execute(new UpdateAttributeCommand(
            target,
            AttrNameBox.Text.Trim(),
            string.IsNullOrWhiteSpace(AttrTypeBox.Text) ? "string" : AttrTypeBox.Text.Trim(),
            IndexToVisibility(AttrVisBox.SelectedIndex),
            AttrMultBox.Text?.Trim() ?? string.Empty,
            AttrStaticCheck.IsChecked == true));
    }

    private void OnRemoveAttributeClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null) return;
        var idx = AttributesList.SelectedIndex;
        if (idx < 0 || idx >= _selectedElement.Attributes.Count) return;
        _commands.Execute(new RemoveAttributeCommand(_selectedElement, _selectedElement.Attributes[idx]));
    }

    private void OnAddOperationClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || string.IsNullOrWhiteSpace(OpNameBox.Text)) return;
        var op = new ModelOperation
        {
            Name = OpNameBox.Text.Trim(),
            ReturnType = string.IsNullOrWhiteSpace(OpRetBox.Text) ? "void" : OpRetBox.Text.Trim(),
            Visibility = IndexToVisibility(OpVisBox.SelectedIndex),
            Parameters = ModelOperation.ParseParameters(OpParamsBox.Text),
            IsStatic = OpStaticCheck.IsChecked == true,
            IsAbstract = OpAbstractCheck.IsChecked == true
        };
        _commands.Execute(new AddOperationCommand(_selectedElement, op));
        AdjustSelectedClassifierHeight();
        CanvasControl.InvalidateVisual();
        OpNameBox.Text = string.Empty;
        OpParamsBox.Text = string.Empty;
    }

    private void OnUpdateOperationClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null) return;
        var idx = OperationsList.SelectedIndex;
        if (idx < 0 || idx >= _selectedElement.Operations.Count || string.IsNullOrWhiteSpace(OpNameBox.Text)) return;

        var target = _selectedElement.Operations[idx];
        _commands.Execute(new UpdateOperationCommand(
            target,
            OpNameBox.Text.Trim(),
            string.IsNullOrWhiteSpace(OpRetBox.Text) ? "void" : OpRetBox.Text.Trim(),
            IndexToVisibility(OpVisBox.SelectedIndex),
            ModelOperation.ParseParameters(OpParamsBox.Text),
            OpStaticCheck.IsChecked == true,
            OpAbstractCheck.IsChecked == true));
    }

    private void OnRemoveOperationClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null) return;
        var idx = OperationsList.SelectedIndex;
        if (idx < 0 || idx >= _selectedElement.Operations.Count) return;
        _commands.Execute(new RemoveOperationCommand(_selectedElement, _selectedElement.Operations[idx]));
    }

    private void OnApplyRelationClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedEdge is null) return;
        var rel = _project.FindRelation(_selectedEdge.RelationId);
        if (rel is null) return;

        var nav = RelNavBox.SelectedItem is NavigabilityKind n ? n : rel.Navigability;
        var ortho = RelOrthogonalCheck.IsChecked == true;

        var cmds = new List<IModelCommand>
        {
            new UpdateRelationCommand(
                rel,
                RelNameBox.Text?.Trim() ?? string.Empty,
                RelStereoBox.Text?.Trim() ?? string.Empty,
                RelSrcRoleBox.Text?.Trim() ?? string.Empty,
                RelSrcMultBox.Text?.Trim() ?? string.Empty,
                IndexToVisibility(RelSrcVisBox.SelectedIndex),
                RelDstRoleBox.Text?.Trim() ?? string.Empty,
                RelDstMultBox.Text?.Trim() ?? string.Empty,
                IndexToVisibility(RelDstVisBox.SelectedIndex),
                nav)
        };

        if (_selectedEdge.IsOrthogonal != ortho)
            cmds.Add(new UpdateEdgeRoutingCommand(_selectedEdge, ortho, _selectedEdge.Waypoints));

        _commands.Execute(cmds.Count == 1 ? cmds[0] : new CompositeCommand("Update Relation", cmds));
        StatusText.Text = "Updated relation properties";
    }

    private void OnClearBendpointsClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedEdge is null) return;
        _commands.Execute(new UpdateEdgeRoutingCommand(_selectedEdge, _selectedEdge.IsOrthogonal, []));
        StatusText.Text = "Cleared link bendpoints";
    }

    private void OnToggleOrthogonalClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedEdge is null) return;
        _commands.Execute(new UpdateEdgeRoutingCommand(_selectedEdge, !_selectedEdge.IsOrthogonal, []));
        StatusText.Text = _selectedEdge.IsOrthogonal ? "Link routing: Orthogonal" : "Link routing: Straight";
    }

    private static int VisibilityToIndex(VisibilityKind v) => v switch
    {
        VisibilityKind.Public => 0,
        VisibilityKind.Private => 1,
        VisibilityKind.Protected => 2,
        _ => 3
    };

    private static VisibilityKind IndexToVisibility(int idx) => idx switch
    {
        0 => VisibilityKind.Public,
        1 => VisibilityKind.Private,
        2 => VisibilityKind.Protected,
        _ => VisibilityKind.Package
    };

    private void OnTreeSearchTextChanged(object? sender, TextChangedEventArgs e) => RefreshModelTree();
    private void OnTreeTypeFilterChanged(object? sender, SelectionChangedEventArgs e) => RefreshModelTree();

    private void OnDiagramSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingUi)
            return;

        var idx = DiagramsList.SelectedIndex;
        if (idx >= 0 && idx < _project.Diagrams.Count)
            SwitchActiveDiagram(_project.Diagrams[idx]);
    }

    private void OnSelectToolClick(object? sender, RoutedEventArgs e)
    {
        CanvasControl.ActiveTool = null;
        StatusText.Text = "Select / Move mode";
    }

    private void OnUndoClick(object? sender, RoutedEventArgs e) => _commands.Undo();
    private void OnRedoClick(object? sender, RoutedEventArgs e) => _commands.Redo();
    private void OnZoomInClick(object? sender, RoutedEventArgs e) => CanvasControl.ZoomBy(1.15);
    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => CanvasControl.ZoomBy(0.87);

    private void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        _clipboard.Clear();
        _pasteCount = 0;

        foreach (var node in CanvasControl.SelectedNodes)
        {
            var elem = _project.FindElement(node.ElementId);
            if (elem is not null)
                _clipboard.Add((elem, node));
        }

        if (_clipboard.Count > 0)
            StatusText.Text = $"Copied {_clipboard.Count} element(s)";
    }

    private void OnPasteClick(object? sender, RoutedEventArgs e)
    {
        if (_activeDiagram is null || _clipboard.Count == 0)
            return;

        _pasteCount++;
        var offset = 25 * _pasteCount;
        var cmds = new List<IModelCommand>();
        var newNodes = new List<DiagramNode>();
        var oldToNewNode = new Dictionary<Guid, DiagramNode>();

        foreach (var (origElem, origNode) in _clipboard)
        {
            var clonedElem = origElem.Clone(true);
            clonedElem.Name = $"{origElem.Name}Copy";
            var parentId = origElem.ParentId ?? _project.RootPackage.Id;
            if (_project.FindElement(parentId) is null)
                parentId = _project.RootPackage.Id;

            var clonedNode = new DiagramNode
            {
                ElementId = clonedElem.Id,
                X = origNode.X + offset,
                Y = origNode.Y + offset,
                Width = origNode.Width,
                Height = origNode.Height,
                ZIndex = origNode.ZIndex,
                Style = origNode.Style.Clone()
            };

            oldToNewNode[origNode.Id] = clonedNode;
            newNodes.Add(clonedNode);

            cmds.Add(new AddElementCommand(_project, parentId, clonedElem));
            cmds.Add(new AddNodeCommand(_activeDiagram, clonedNode));
        }

        foreach (var edge in _activeDiagram.Edges)
        {
            if (oldToNewNode.TryGetValue(edge.SourceNodeId, out var newSrcNode) &&
                oldToNewNode.TryGetValue(edge.TargetNodeId, out var newDstNode))
            {
                var origRel = _project.FindRelation(edge.RelationId);
                if (origRel is null) continue;
                var clonedRel = new ModelRelation
                {
                    Name = origRel.Name,
                    RelationType = origRel.RelationType,
                    SourceId = newSrcNode.ElementId,
                    TargetId = newDstNode.ElementId,
                    SourceRole = origRel.SourceRole,
                    TargetRole = origRel.TargetRole,
                    SourceVisibility = origRel.SourceVisibility,
                    TargetVisibility = origRel.TargetVisibility,
                    SourceMultiplicity = origRel.SourceMultiplicity,
                    TargetMultiplicity = origRel.TargetMultiplicity,
                    Navigability = origRel.Navigability,
                    Stereotype = origRel.Stereotype
                };
                var clonedEdge = new DiagramEdge
                {
                    RelationId = clonedRel.Id,
                    SourceNodeId = newSrcNode.Id,
                    TargetNodeId = newDstNode.Id,
                    IsOrthogonal = edge.IsOrthogonal,
                    Style = edge.Style.Clone()
                };
                cmds.Add(new AddRelationCommand(_project, clonedRel, _activeDiagram, clonedEdge));
            }
        }

        if (cmds.Count > 0)
        {
            _commands.Execute(new CompositeCommand($"Paste {newNodes.Count} Element(s)", cmds));
            CanvasControl.SetSelection(newNodes);
            StatusText.Text = $"Pasted {newNodes.Count} element(s)";
        }
    }

    private void OnMaskSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (_activeDiagram is null) return;

        if (CanvasControl.SelectedEdge is not null)
        {
            _commands.Execute(new RemoveEdgeCommand(_activeDiagram, CanvasControl.SelectedEdge));
            CanvasControl.ClearSelection();
            StatusText.Text = "Removed link from diagram (kept in model)";
            return;
        }

        if (CanvasControl.SelectedNodes.Count == 0) return;

        var nodes = CanvasControl.SelectedNodes.ToList();
        var cmds = nodes.Select(n => (IModelCommand)new RemoveNodeCommand(_activeDiagram, n)).ToList();
        _commands.Execute(cmds.Count == 1
            ? cmds[0]
            : new CompositeCommand($"Mask {cmds.Count} Nodes", cmds));
        CanvasControl.ClearSelection();
        StatusText.Text = $"Removed {nodes.Count} node(s) from diagram (kept in model)";
    }

    private void OnDeleteSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (CanvasControl.SelectedEdge is not null)
        {
            var rel = _project.FindRelation(CanvasControl.SelectedEdge.RelationId);
            if (rel is not null)
            {
                _commands.Execute(new RemoveRelationCommand(_project, rel));
                CanvasControl.ClearSelection();
                StatusText.Text = "Deleted relation from model";
            }
            return;
        }

        List<Guid> ids = CanvasControl.SelectedNodes.Count > 0
            ? CanvasControl.SelectedNodes.Select(n => n.ElementId).Distinct().ToList()
            : _selectedElement is not null ? [_selectedElement.Id] : [];

        ids.RemoveAll(id => id == _project.RootPackage.Id || _project.FindParent(id) is null);
        if (ids.Count == 0) return;

        var cmds = ids.Select(id => (IModelCommand)new RemoveElementCommand(_project, id)).ToList();
        _commands.Execute(cmds.Count == 1
            ? cmds[0]
            : new CompositeCommand($"Delete {cmds.Count} Elements", cmds));
        CanvasControl.ClearSelection();
        StatusText.Text = $"Deleted {ids.Count} element(s) from model";
    }

    private void OnCloneElementClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || _selectedElement.Id == _project.RootPackage.Id) return;
        var parent = _project.FindParent(_selectedElement.Id) ?? _project.RootPackage;
        var clone = _selectedElement.Clone(true);
        _commands.Execute(new AddElementCommand(_project, parent.Id, clone));
        StatusText.Text = $"Cloned '{clone.Name}'";
    }

    private void OnSiblingElementClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || _selectedElement.Id == _project.RootPackage.Id) return;
        var parent = _project.FindParent(_selectedElement.Id) ?? _project.RootPackage;
        var baseName = _selectedElement.Name.TrimEnd("0123456789".ToCharArray());
        if (string.IsNullOrEmpty(baseName)) baseName = _selectedElement.Name;
        var count = parent.Children.Count(c => c.ElementType == _selectedElement.ElementType);
        var sibling = new ModelElement
        {
            Name = $"{baseName}{count + 1}",
            ElementType = _selectedElement.ElementType,
            Stereotype = _selectedElement.Stereotype
        };
        _commands.Execute(new AddElementCommand(_project, parent.Id, sibling));
        StatusText.Text = $"Created sibling '{sibling.Name}'";
    }

    private void OnUnmaskElementClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || _activeDiagram is null) return;
        if (_activeDiagram.Nodes.Any(n => n.ElementId == _selectedElement.Id))
        {
            StatusText.Text = $"'{_selectedElement.Name}' is already on this diagram.";
            return;
        }

        var node = new DiagramNode
        {
            ElementId = _selectedElement.Id,
            X = 80 + _activeDiagram.Nodes.Count * 20,
            Y = 80 + _activeDiagram.Nodes.Count * 20,
            Style = _registry.GetDefaultStyle(_selectedElement.ElementType)
        };
        _commands.Execute(new AddNodeCommand(_activeDiagram, node));
        CanvasControl.SetSelection([node]);
        StatusText.Text = $"Unmasked '{_selectedElement.Name}' onto diagram.";
    }

    private void OnDeleteElementClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || _selectedElement.Id == _project.RootPackage.Id) return;
        if (_project.FindParent(_selectedElement.Id) is null) return;
        _commands.Execute(new RemoveElementCommand(_project, _selectedElement.Id));
        StatusText.Text = "Deleted element from model.";
    }

    private void OnApplyNameClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || string.IsNullOrWhiteSpace(PropNameBox.Text)) return;
        _commands.Execute(new RenameElementCommand(_selectedElement, PropNameBox.Text.Trim()));
    }

    private void OnConvertTypeClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || PropTypeBox.SelectedItem is not string newType) return;
        var linkedNodes = _project.Diagrams
            .SelectMany(d => d.Nodes)
            .Where(n => n.ElementId == _selectedElement.Id)
            .ToList();
        var style = _registry.GetDefaultStyle(newType);
        _commands.Execute(new ChangeElementTypeCommand(_selectedElement, newType, style, linkedNodes));
        StatusText.Text = $"Converted '{_selectedElement.Name}' to {newType}";
    }

    private void OnSaveMetadataClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null) return;
        _commands.Execute(new UpdateMetadataCommand(
            _selectedElement,
            PropStereoBox.Text?.Trim() ?? string.Empty,
            PropAbstractCheck.IsChecked == true,
            PropDocBox.Text ?? string.Empty));
    }

    private void OnApplySymbolClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedNode is null) return;
        var updated = _selectedNode.Style.Clone();
        if (!string.IsNullOrWhiteSpace(SymFillBox.Text)) updated.FillColor = SymFillBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(SymStrokeBox.Text)) updated.StrokeColor = SymStrokeBox.Text.Trim();
        if (double.TryParse(SymFontSizeBox.Text, out var fs) && fs >= 8) updated.FontSize = fs;
        updated.ShowAttributes = SymShowAttrCheck.IsChecked == true;
        updated.ShowOperations = SymShowOpsCheck.IsChecked == true;
        _commands.Execute(new UpdateSymbolStyleCommand(_selectedNode, updated));
    }

    private void OnLayoutTreeClick(object? sender, RoutedEventArgs e)
    {
        if (_activeDiagram is null) return;
        _commands.Execute(_layoutService.CreateLayoutCommand(_activeDiagram, LayoutMode.HierarchicalTree));
        StatusText.Text = "Applied Hierarchical Tree auto-layout.";
    }

    private void OnLayoutOverlapClick(object? sender, RoutedEventArgs e)
    {
        if (_activeDiagram is null) return;
        _commands.Execute(_layoutService.CreateLayoutCommand(_activeDiagram, LayoutMode.RemoveOverlapsOnly));
        StatusText.Text = "Removed overlapping nodes.";
    }

    private void OnFitToWindowClick(object? sender, RoutedEventArgs e) => CanvasControl.FitToWindow();

    private void OnGridToggleChanged(object? sender, RoutedEventArgs e)
    {
        CanvasControl.ShowGrid = GridToggleBtn.IsChecked == true;
        CanvasControl.InvalidateVisual();
    }

    private void OnSnapToggleChanged(object? sender, RoutedEventArgs e)
    {
        CanvasControl.SnapToGrid = SnapToggleBtn.IsChecked == true;
        StatusText.Text = CanvasControl.SnapToGrid ? "Grid Snap: ON" : "Grid Snap: OFF";
    }

    private void OnResetViewClick(object? sender, RoutedEventArgs e)
    {
        if (_activeDiagram is null) return;
        _activeDiagram.Zoom = 1.0;
        _activeDiagram.PanX = 0;
        _activeDiagram.PanY = 0;
        CanvasControl.InvalidateVisual();
        MinimapControl.InvalidateVisual();
    }

    private void OnToggleMinimapViewClick(object? sender, RoutedEventArgs e)
    {
        var show = !MinimapContainer.IsVisible;
        MinimapContainer.IsVisible = show;
        MinimapSplitter.IsVisible = show;
        LeftSplitGrid.RowDefinitions[1].Height = show ? new GridLength(4) : new GridLength(0);
        LeftSplitGrid.RowDefinitions[2].Height = show ? new GridLength(160) : new GridLength(0);
        UpdateViewMenuHeaders();
    }

    private void OnToggleQueryViewClick(object? sender, RoutedEventArgs e)
    {
        QueryTab.IsVisible = !QueryTab.IsVisible;
        if (QueryTab.IsVisible) BottomPane.SelectedItem = QueryTab;
        else if (BottomPane.SelectedItem == QueryTab) BottomPane.SelectedItem = AuditTab;
        UpdateViewMenuHeaders();
    }

    private void OnTogglePythonViewClick(object? sender, RoutedEventArgs e)
    {
        PythonTab.IsVisible = !PythonTab.IsVisible;
        if (PythonTab.IsVisible) BottomPane.SelectedItem = PythonTab;
        else if (BottomPane.SelectedItem == PythonTab) BottomPane.SelectedItem = AuditTab;
        UpdateViewMenuHeaders();
    }

    private void OnRunAuditClick(object? sender, RoutedEventArgs e)
    {
        _lastAuditIssues = _auditService.RunAudit(_project);
        AuditList.ItemsSource = _lastAuditIssues.Count == 0
            ? new[] { "No issues found. Model is consistent." }
            : _lastAuditIssues.Select(i => $"[{i.Severity}] {i.RuleId}: {i.Message}").ToList();
        BottomPane.SelectedItem = AuditTab;
        StatusText.Text = $"Audit finished: {_lastAuditIssues.Count} issue(s).";
    }

    private void OnAuditIssueSelected(object? sender, SelectionChangedEventArgs e)
    {
        var idx = AuditList.SelectedIndex;
        if (idx >= 0 && idx < _lastAuditIssues.Count && _lastAuditIssues[idx].ElementId is Guid id)
            JumpToElement(id);
    }

    private void JumpToElement(Guid elementId)
    {
        _selectedEdge = null;
        _selectedElement = _project.FindElement(elementId);
        var hostDiagram = _project.Diagrams.FirstOrDefault(d => d.Nodes.Any(n => n.ElementId == elementId));
        if (hostDiagram is not null && hostDiagram != _activeDiagram)
            SwitchActiveDiagram(hostDiagram);

        CanvasControl.SelectByElementId(elementId, raiseEvent: false);
        CanvasControl.CenterOnElement(elementId);
        _selectedNode = CanvasControl.SelectedNode;
        MinimapControl.InvalidateVisual();
        RefreshInspector();
    }

    private void OnRunQueryClick(object? sender, RoutedEventArgs e)
    {
        var filter = new VisualQueryFilter
        {
            ElementType = QueryTypeBox.Text,
            NamePattern = QueryNameBox.Text,
            UseRegex = QueryRegexCheck.IsChecked == true,
            RelationType = QueryRelBox.Text
        };

        try
        {
            _lastQueryResults = _queryService.Execute(_project, filter);
            QueryResultsList.ItemsSource = _lastQueryResults
                .Select(r => $"{r.Name} [{r.ElementType}] (Attrs: {r.Attributes.Count}, Ops: {r.Operations.Count})")
                .ToList();
            StatusText.Text = $"Visual Query matched {_lastQueryResults.Count} element(s).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Query error: {ex.Message}";
        }
    }

    private void OnQueryResultSelected(object? sender, SelectionChangedEventArgs e)
    {
        var idx = QueryResultsList.SelectedIndex;
        if (idx >= 0 && idx < _lastQueryResults.Count)
            JumpToElement(_lastQueryResults[idx].Id);
    }

    private void OnRunScriptClick(object? sender, RoutedEventArgs e)
    {
        var result = _pythonService.Execute(
            PythonCodeBox.Text ?? string.Empty,
            _project,
            _commands,
            _registry,
            _layoutService);

        PythonOutputBox.Text = result.Success
            ? (string.IsNullOrEmpty(result.Output) ? "[Executed with no output]" : result.Output)
            : $"{result.Output}\nERROR: {result.Error}";

        RefreshAllViews();
    }

    private async void OnSaveProjectClick(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_currentProjectPath))
        {
            try
            {
                ProjectSerializer.Save(_project, _currentProjectPath);
                StatusText.Text = $"Saved to {_currentProjectPath}";
                return;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Save failed: {ex.Message}";
                return;
            }
        }

        await SaveProjectAsAsync();
    }

    private async Task SaveProjectAsAsync()
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Project",
                SuggestedFileName = $"{_project.Name}.mproj",
                FileTypeChoices =
                [
                    new FilePickerFileType("ModelioClone Archive") { Patterns = ["*.mproj"] },
                    new FilePickerFileType("JSON Project") { Patterns = ["*.json"] }
                ]
            });
            if (file is null) return;
            _currentProjectPath = file.Path.LocalPath;
            ProjectSerializer.Save(_project, _currentProjectPath);
            Title = $"{_project.Name} - ModelioClone ({_currentProjectPath})";
            StatusText.Text = $"Saved to {_currentProjectPath}";
        }
        catch (Exception ex) { StatusText.Text = $"Save failed: {ex.Message}"; }
    }

    private async void OnOpenProjectClick(object? sender, RoutedEventArgs e) =>
        await OpenProjectAsync();

    private async Task<bool> OpenProjectAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open Project",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Projects") { Patterns = ["*.mproj", "*.json"] }]
            });
            if (files.Count == 0) return false;
            var path = files[0].Path.LocalPath;
            _hasActiveProject = true;
            StartupOverlay.IsVisible = false;
            LoadProject(ProjectSerializer.Load(path), path);
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Open failed: {ex.Message}";
            return false;
        }
    }

    private async void OnExportPngClick(object? sender, RoutedEventArgs e)
    {
        if (_activeDiagram is null) return;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Diagram as PNG",
                SuggestedFileName = $"{_activeDiagram.Name}.png",
                FileTypeChoices = [new FilePickerFileType("PNG Image") { Patterns = ["*.png"] }]
            });
            if (file is null) return;
            CanvasControl.ExportToPng(file.Path.LocalPath);
            StatusText.Text = $"Exported PNG: {file.Path.LocalPath}";
        }
        catch (Exception ex) { StatusText.Text = $"PNG export failed: {ex.Message}"; }
    }
}