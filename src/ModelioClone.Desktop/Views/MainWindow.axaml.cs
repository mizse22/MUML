using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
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

public sealed class ModelTreeNode : INotifyPropertyChanged
{
    private readonly Action<Guid, bool>? _onExpandedChanged;
    private bool _isExpanded;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid NodeKey { get; init; }
    public bool IsRoot { get; init; }
    public ModelElement? Element { get; init; }
    public Diagram? Diagram { get; init; }
    public Diagram? ParentDiagram { get; init; }
    public required string Name { get; init; }
    public required string IconKey { get; init; }
    public List<ModelTreeNode> Children { get; init; } = [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            if (NodeKey != Guid.Empty)
                _onExpandedChanged?.Invoke(NodeKey, value);
        }
    }

    public ModelTreeNode(bool isExpanded = false, Action<Guid, bool>? onExpandedChanged = null)
    {
        _isExpanded = isExpanded;
        _onExpandedChanged = onExpandedChanged;
    }
}

public partial class MainWindow : Window
{
    private enum UnsavedChoice
    {
        Save,
        DontSave,
        Cancel
    }

    private static readonly Guid UnassignedFolderKey = new("11111111-1111-1111-1111-111111111111");

    private readonly ModuleRegistry _registry = new();
    private readonly CommandManager _commands = new();
    private readonly WorkspaceManager _workspace = new();
    private readonly AuditService _auditService;
    private readonly VisualQueryService _queryService = new();
    private readonly AutoLayoutService _layoutService = new();
    private readonly PythonScriptingService _pythonService = new();
    private readonly List<DiagramDefinition> _startupDiagramDefs;
    private readonly Dictionary<PaletteItem, Button> _paletteButtons = [];
    private readonly HashSet<Guid> _expandedNodeIds = [];

    private ProjectModel _project = new();
    private List<Diagram> _openDiagrams = [];
    private Diagram? _activeDiagram;
    private ModelElement? _selectedElement;
    private DiagramNode? _selectedNode;
    private DiagramEdge? _selectedEdge;
    private DiagramNode? _renamingNode;
    private ModelElement? _renamingElement;
    private Diagram? _diagramBeingRenamed;
    private IReadOnlyList<AuditIssue> _lastAuditIssues = [];
    private IReadOnlyList<ModelElement> _lastQueryResults = [];
    private List<(ModelElement Element, DiagramNode Node)> _clipboard = [];
    private TaskCompletionSource<UnsavedChoice>? _unsavedPromptTcs;
    private int _pasteCount;
    private bool _isRefreshingUi;
    private bool _hasActiveProject;
    private bool _isDirty;
    private bool _allowClose;
    private string? _currentProjectPath;

    public MainWindow()
    {
        InitializeComponent();

        _registry.Register(new UmlModule());
        _startupDiagramDefs = _registry.GetDiagrams(["uml"]).ToList();
        _auditService = new AuditService(_registry);

        _commands.StateChanged += () =>
        {
            if (!_hasActiveProject) return;
            _project.ModifiedUtc = DateTime.UtcNow;
            MarkDirty(true);
            ValidateActiveState();
            UpdateUndoRedoUi();
            RefreshAllViews();
        };

        CanvasControl.CommandManager = _commands;
        CanvasControl.Registry = _registry;
        CanvasControl.SelectionChanged += OnCanvasSelectionChanged;
        CanvasControl.EdgeSelectionChanged += OnEdgeSelectionChanged;
        CanvasControl.NodeRenameRequested += OnNodeDoubleClicked;
        CanvasControl.EdgeEditRequested += OnEdgeDoubleClicked;
        CanvasControl.InvalidRelationAttempted += OnInvalidRelationAttempted;
        CanvasControl.ActiveToolChanged += UpdatePaletteHighlight;
        CanvasControl.ModelMutated += RefreshAllViews;
        CanvasControl.ViewportChanged += () => MinimapControl.InvalidateVisual();
        CanvasControl.SizeChanged += (_, _) => MinimapControl.InvalidateVisual();
        CanvasControl.StatusChanged += msg => StatusText.Text = msg;

        ModelTree.AddHandler(InputElement.PointerPressedEvent, OnModelTreeTunnelPointerPressed, RoutingStrategies.Tunnel);
        DiagramsList.AddHandler(InputElement.PointerPressedEvent, OnDiagramsListTunnelPointerPressed, RoutingStrategies.Tunnel);
        WorkspaceProjectsList.AddHandler(InputElement.PointerPressedEvent, OnWorkspaceListTunnelPointerPressed, RoutingStrategies.Tunnel);

        MinimapControl.TargetCanvas = CanvasControl;

        StartupDiagramTypeBox.ItemsSource = _startupDiagramDefs.Select(d => d.DisplayName).ToList();
        if (_startupDiagramDefs.Count > 0)
            StartupDiagramTypeBox.SelectedIndex = 0;

        PythonCodeBox.Text = """
            classes = model.find_by_type("uml:Class")
            print("Classes found:", len(classes))
            for c in classes:
                print(" -", c.Name)
            """;

        _workspace.Load();
        StartupFolderBox.Text = _workspace.WorkspaceFolder;

        UpdateViewMenuHeaders();
        CloseActiveProject();
        RefreshWorkspaceList();
    }

    private IEnumerable<(string ClassName, string MethodSignature)> GetDefinedClassesAndMethods()
    {
        foreach (var cls in _project.GetAllElements().Where(e => e.ElementType == "uml:Class"))
        {
            if (cls.Operations.Count == 0)
            {
                yield return (cls.Name, string.Empty);
                continue;
            }

            foreach (var op in cls.Operations)
                yield return (cls.Name, op.FormatSignature());
        }
    }

    private void MarkDirty(bool dirty)
    {
        if (_isDirty == dirty && _hasActiveProject)
        {
            UpdateWindowTitle();
            return;
        }
        _isDirty = _hasActiveProject && dirty;
        UpdateWindowTitle();
    }

    private void UpdateWindowTitle()
    {
        if (!_hasActiveProject)
        {
            Title = "ModelioClone";
            return;
        }

        var star = _isDirty ? "*" : string.Empty;
        ModelTab.Header = $"{star}{_project.Name}";
        var displayLocation = !string.IsNullOrWhiteSpace(_currentProjectPath)
            ? Path.GetDirectoryName(_currentProjectPath)
            : null;
        Title = string.IsNullOrWhiteSpace(displayLocation)
            ? $"{star}{_project.Name} - ModelioClone"
            : $"{star}{_project.Name} - ModelioClone ({displayLocation})";
    }

    private async Task<bool> ConfirmSaveIfDirtyAsync(string actionDescription)
    {
        if (!_hasActiveProject || !_isDirty)
            return true;

        if (_unsavedPromptTcs is not null)
            return false;

        UnsavedChangesMessage.Text = $"Save changes to '{_project.Name}' before {actionDescription}?";
        UnsavedChangesOverlay.IsVisible = true;
        _unsavedPromptTcs = new TaskCompletionSource<UnsavedChoice>();
        var choice = await _unsavedPromptTcs.Task;
        _unsavedPromptTcs = null;
        UnsavedChangesOverlay.IsVisible = false;

        return choice switch
        {
            UnsavedChoice.Save => await SaveCurrentProjectAsync(),
            UnsavedChoice.DontSave => true,
            _ => false
        };
    }

    private void OnUnsavedSaveClick(object? sender, RoutedEventArgs e) =>
        _unsavedPromptTcs?.TrySetResult(UnsavedChoice.Save);

    private void OnUnsavedDontSaveClick(object? sender, RoutedEventArgs e) =>
        _unsavedPromptTcs?.TrySetResult(UnsavedChoice.DontSave);

    private void OnUnsavedCancelClick(object? sender, RoutedEventArgs e) =>
        _unsavedPromptTcs?.TrySetResult(UnsavedChoice.Cancel);

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_allowClose || !_hasActiveProject || !_isDirty)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        HandleWindowClosingAsync();
    }

    private async void HandleWindowClosingAsync()
    {
        if (await ConfirmSaveIfDirtyAsync("exiting ModelioClone"))
        {
            _allowClose = true;
            Close();
        }
    }

    private void OnTreeNodeExpandedChanged(Guid nodeKey, bool isExpanded)
    {
        if (_isRefreshingUi) return;
        if (isExpanded) _expandedNodeIds.Add(nodeKey);
        else _expandedNodeIds.Remove(nodeKey);
    }

    private void OnTreeNodeContentPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: ModelTreeNode node }) return;
        if (!e.GetCurrentPoint(sender as Visual).Properties.IsLeftButtonPressed) return;
        if (node.Children.Count == 0) return;

        if (node.Diagram is not null)
        {
            if (node.Diagram == _activeDiagram)
                node.IsExpanded = !node.IsExpanded;
            else
                node.IsExpanded = true;
        }
        else
        {
            node.IsExpanded = !node.IsExpanded;
        }
    }

    private void RefreshWorkspaceList()
    {
        WorkspaceProjectsList.ItemsSource = _workspace.Projects.ToList();
        WorkspaceEmptyText.IsVisible = _workspace.Projects.Count == 0;
    }

    private void OnWorkspaceListTunnelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(WorkspaceProjectsList).Properties.IsRightButtonPressed &&
            e.Source is StyledElement { DataContext: WorkspaceProjectEntry entry })
        {
            WorkspaceProjectsList.SelectedItem = entry;
        }
    }

    private async void OnWorkspaceProjectDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (WorkspaceProjectsList.SelectedItem is WorkspaceProjectEntry entry)
            await OpenProjectFromPathAsync(entry.FilePath);
    }

    private async void OnWorkspaceOpenSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (WorkspaceProjectsList.SelectedItem is WorkspaceProjectEntry entry)
            await OpenProjectFromPathAsync(entry.FilePath);
    }

    private void OnWorkspaceRemoveSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (WorkspaceProjectsList.SelectedItem is not WorkspaceProjectEntry entry) return;
        _workspace.RemoveProject(entry, deleteFromDisk: false);
        RefreshWorkspaceList();
        StatusText.Text = $"Removed '{entry.Name}' from workspace";
    }

    private void OnWorkspaceDeleteSelectedClick(object? sender, RoutedEventArgs e)
    {
        if (WorkspaceProjectsList.SelectedItem is not WorkspaceProjectEntry entry) return;
        var isOpen = !string.IsNullOrWhiteSpace(_currentProjectPath) &&
            string.Equals(Path.GetFullPath(_currentProjectPath), Path.GetFullPath(entry.FilePath), StringComparison.OrdinalIgnoreCase);

        try
        {
            _workspace.RemoveProject(entry, deleteFromDisk: true);
            if (isOpen)
                CloseActiveProject();
            RefreshWorkspaceList();
            StatusText.Text = $"Deleted project '{entry.Name}'";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Delete failed: {ex.Message}";
        }
    }

    private void OnWorkspaceRefreshClick(object? sender, RoutedEventArgs e)
    {
        _workspace.Refresh();
        RefreshWorkspaceList();
        StatusText.Text = $"Workspace refreshed ({_workspace.Projects.Count} project(s))";
    }

    private async Task OpenProjectFromPathAsync(string path)
    {
        if (!string.IsNullOrWhiteSpace(_currentProjectPath) &&
            string.Equals(Path.GetFullPath(_currentProjectPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            LeftPane.SelectedItem = ModelTab;
            return;
        }

        if (!await ConfirmSaveIfDirtyAsync("opening another project"))
            return;

        try
        {
            if (!File.Exists(path))
            {
                _workspace.Refresh();
                RefreshWorkspaceList();
                StatusText.Text = $"Project file not found: {path}";
                return;
            }

            var loaded = ProjectSerializer.Load(path);
            _workspace.RegisterProject(loaded.Name, path);
            RefreshWorkspaceList();
            StartupOverlay.IsVisible = false;
            LoadProject(loaded, path);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Open failed: {ex.Message}";
        }
    }

    private void CloseActiveProject()
    {
        CommitInlineRename(false);
        _hasActiveProject = false;
        _isDirty = false;
        _currentProjectPath = null;
        _project = new ProjectModel();
        _commands.Clear();
        _expandedNodeIds.Clear();
        _openDiagrams = [];
        _activeDiagram = null;
        _selectedElement = null;
        _selectedNode = null;
        _selectedEdge = null;
        _clipboard.Clear();

        CanvasControl.Project = null;
        CanvasControl.Diagram = null;
        CanvasControl.ActiveTool = null;
        CanvasControl.ClearSelection(false);
        MinimapControl.Project = null;
        MinimapControl.Diagram = null;

        ModelTab.IsVisible = false;
        DiagramsTab.IsVisible = false;
        LeftPane.SelectedItem = WorkspaceTab;

        UpdateWindowTitle();
        UpdateProjectActionState();
        RefreshAllViews();
        BuildPalette();
        StatusText.Text = "Workspace ready — double-click a project to open.";
    }

    private void UpdateProjectActionState()
    {
        SaveBtn.IsEnabled = _hasActiveProject;
        NewDiagramBtn.IsEnabled = _hasActiveProject;
        LayoutBtn.IsEnabled = _hasActiveProject;
        SaveProjectMenuItem.IsEnabled = _hasActiveProject;
        CloseProjectMenuItem.IsEnabled = _hasActiveProject;
        ExportPngMenuItem.IsEnabled = _hasActiveProject;
    }

    private async void OnCloseProjectClick(object? sender, RoutedEventArgs e)
    {
        if (await ConfirmSaveIfDirtyAsync("closing the project"))
            CloseActiveProject();
    }

    private async void OnNodeDoubleClicked(DiagramNode node, ModelElement? targetElement, Rect? targetScreenRect)
    {
        var elem = targetElement ?? _project.FindElement(node.ElementId);
        if (elem is null) return;

        if (targetElement is null &&
            elem.ElementType is "uml:Class" or "uml:Interface" or "uml:Enum" or "uml:DataType"
                or "uml:State" or "uml:CompositeState" or "uml:Action")
        {
            await OpenElementEditionAsync(elem, node);
            return;
        }

        if (targetElement is null && elem.ElementType == "uml:Lifeline")
        {
            var classes = _project.GetAllElements()
                .Where(e => e.ElementType == "uml:Class")
                .Select(e => e.Name)
                .Distinct()
                .ToList();

            if (classes.Count > 0)
            {
                var chosen = await ShowClassPickerDialogAsync(classes, elem.Name);
                if (!string.IsNullOrWhiteSpace(chosen) && chosen != elem.Name)
                {
                    _commands.Execute(new RenameElementCommand(elem, chosen));
                    StatusText.Text = $"Lifeline set to '{chosen}'";
                }
                return;
            }
        }

        if (targetElement is null && elem.ElementType == "uml:CombinedFragment")
        {
            await EditCombinedFragmentAsync(elem);
            return;
        }

        BeginInlineRename(node, targetElement, targetScreenRect);
    }

    private async Task EditCombinedFragmentAsync(ModelElement fragElem)
    {
        var currentOp = DiagramCanvas.NormalizeFragmentOperator(fragElem.Name);
        var currentGuard = string.Empty;
        var operands = new List<string>();

        foreach (var rawLine in (fragElem.Documentation ?? string.Empty).Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            if (trimmed.StartsWith("---", StringComparison.Ordinal))
                operands.Add(trimmed);
            else if (string.IsNullOrEmpty(currentGuard))
                currentGuard = trimmed.Trim('[', ']');
        }

        var opCombo = new ComboBox
        {
            ItemsSource = DiagramCanvas.ValidFragmentOperators,
            SelectedItem = currentOp,
            Width = 140
        };
        var guardBox = new TextBox
        {
            Text = currentGuard,
            Watermark = "pl. x > 0",
            Width = 220
        };

        bool saved = false;
        var saveBtn = new Button { Content = "Save", Width = 84, Padding = new Thickness(10, 5) };
        var cancelBtn = new Button { Content = "Cancel", Width = 84, Padding = new Thickness(10, 5) };

        var dialog = new Window
        {
            Title = "Fragment Operator & Guard",
            Width = 340,
            Height = 200,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.White
        };

        saveBtn.Click += (_, _) => { saved = true; dialog.Close(); };
        cancelBtn.Click += (_, _) => dialog.Close();

        var form = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(14),
            Children =
            {
                new TextBlock { Text = "Operator", FontWeight = FontWeight.SemiBold },
                opCombo,
                new TextBlock { Text = "Guard condition", FontWeight = FontWeight.SemiBold },
                guardBox,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Spacing = 8,
                    Margin = new Thickness(0, 8, 0, 0),
                    Children = { saveBtn, cancelBtn }
                }
            }
        };

        dialog.Content = form;
        await dialog.ShowDialog(this);

        if (!saved) return;

        var nextOp = DiagramCanvas.NormalizeFragmentOperator(opCombo.SelectedItem as string);
        var nextGuard = (guardBox.Text ?? string.Empty).Trim().Trim('[', ']');

        var docLines = new List<string>();
        if (!string.IsNullOrWhiteSpace(nextGuard))
            docLines.Add(nextGuard);
        docLines.AddRange(operands);
        var nextDoc = string.Join('\n', docLines);

        if (nextOp != fragElem.Name || nextDoc != fragElem.Documentation)
        {
            var prevName = fragElem.Name;
            var prevDoc = fragElem.Documentation;
            _commands.Execute(new RelayCommand("Update Fragment",
                () =>
                {
                    fragElem.Name = nextOp;
                    fragElem.Documentation = nextDoc;
                },
                () =>
                {
                    fragElem.Name = prevName;
                    fragElem.Documentation = prevDoc;
                }));
            StatusText.Text = string.IsNullOrWhiteSpace(nextGuard)
                ? $"Fragment set to '{nextOp}'"
                : $"Fragment set to '{nextOp} [{nextGuard}]'";
        }
    }

    private async Task<string?> ShowClassPickerDialogAsync(List<string> classNames, string currentName)
    {
        string? result = null;
        var listBox = new ListBox
        {
            ItemsSource = classNames,
            SelectedItem = classNames.Contains(currentName) ? currentName : classNames.FirstOrDefault(),
            MinHeight = 120
        };

        var selectBtn = new Button
        {
            Content = "Select",
            Width = 84,
            Padding = new Thickness(10, 5)
        };
        var cancelBtn = new Button
        {
            Content = "Cancel",
            Width = 84,
            Padding = new Thickness(10, 5)
        };

        var dialog = new Window
        {
            Title = "Select Class for Lifeline",
            Width = 300,
            Height = 230,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.White
        };

        selectBtn.Click += (_, _) =>
        {
            result = listBox.SelectedItem as string;
            dialog.Close();
        };
        cancelBtn.Click += (_, _) => dialog.Close();
        listBox.DoubleTapped += (_, _) =>
        {
            result = listBox.SelectedItem as string;
            dialog.Close();
        };

        var buttons = new StackPanel
        {
            [DockPanel.DockProperty] = Dock.Bottom,
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 10, 0, 0),
            Children = { selectBtn, cancelBtn }
        };

        var label = new TextBlock
        {
            [DockPanel.DockProperty] = Dock.Top,
            Text = "Classes in model:",
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        };

        dialog.Content = new DockPanel
        {
            Margin = new Thickness(14),
            Children = { buttons, label, listBox }
        };

        await dialog.ShowDialog(this);
        return result;
    }

    private async void OnEdgeDoubleClicked(DiagramEdge edge)
    {
        var rel = _project.FindRelation(edge.RelationId);
        if (rel is null) return;

        if (rel.RelationType is "uml:Message" or "uml:AsyncMessage" or "uml:CreateMessage" or "uml:SelfMessage")
        {
            var methods = GetDefinedClassesAndMethods()
                .Where(m => !string.IsNullOrWhiteSpace(m.MethodSignature))
                .Select(m => $"{m.ClassName}.{m.MethodSignature}")
                .Distinct()
                .ToList();

            if (methods.Count > 0)
            {
                var chosenMethod = await ShowMethodPickerDialogAsync(methods, rel.Name);
                if (!string.IsNullOrWhiteSpace(chosenMethod) && chosenMethod != rel.Name)
                {
                    var oldName = rel.Name;
                    _commands.Execute(new RelayCommand("Bind Method to Message",
                        () => rel.Name = chosenMethod,
                        () => rel.Name = oldName));
                    StatusText.Text = $"Message bound to '{chosenMethod}'";
                    return;
                }
            }
        }

        await OpenRelationEditionAsync(edge);
    }

    private async Task<string?> ShowMethodPickerDialogAsync(List<string> methodSignatures, string currentName)
    {
        string? result = null;
        var listBox = new ListBox
        {
            ItemsSource = methodSignatures,
            SelectedItem = methodSignatures.Contains(currentName) ? currentName : methodSignatures.FirstOrDefault(),
            MinHeight = 120
        };

        var selectBtn = new Button { Content = "Use Method", Width = 96, Padding = new Thickness(10, 5) };
        var editBtn = new Button { Content = "Custom...", Width = 84, Padding = new Thickness(10, 5) };

        var dialog = new Window
        {
            Title = "Select Class Method",
            Width = 340,
            Height = 230,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.White
        };

        selectBtn.Click += (_, _) => { result = listBox.SelectedItem as string; dialog.Close(); };
        editBtn.Click += (_, _) => { result = null; dialog.Close(); };
        listBox.DoubleTapped += (_, _) => { result = listBox.SelectedItem as string; dialog.Close(); };

        dialog.Content = new DockPanel
        {
            Margin = new Thickness(14),
            Children =
            {
                new StackPanel
                {
                    [DockPanel.DockProperty] = Dock.Bottom,
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Spacing = 8,
                    Margin = new Thickness(0, 10, 0, 0),
                    Children = { selectBtn, editBtn }
                },
                new TextBlock
                {
                    [DockPanel.DockProperty] = Dock.Top,
                    Text = "Methods defined on classes:",
                    FontWeight = FontWeight.SemiBold,
                    Margin = new Thickness(0, 0, 0, 6)
                },
                listBox
            }
        };

        await dialog.ShowDialog(this);
        return result;
    }

    private sealed class RelayCommand(string description, Action executeAction, Action undoAction) : IModelCommand
    {
        public string Description => description;
        public void Execute() => executeAction();
        public void Undo() => undoAction();
    }

    private async void OnInvalidRelationAttempted(string reason)
    {
        var dialog = new Window
        {
            Title = "Invalid Relation",
            Width = 420,
            Height = 165,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.White,
            Content = new DockPanel
            {
                Margin = new Thickness(18),
                Children =
                {
                    new Button
                    {
                        [DockPanel.DockProperty] = Dock.Bottom,
                        Content = "OK",
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                        Width = 84,
                        Padding = new Thickness(10, 5)
                    },
                    new TextBlock
                    {
                        Text = reason,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13,
                        Foreground = SolidColorBrush.Parse("#FF1E293B"),
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                    }
                }
            }
        };

        if (dialog.Content is DockPanel dp && dp.Children[0] is Button okBtn)
            okBtn.Click += (_, _) => dialog.Close();

        await dialog.ShowDialog(this);
    }

    private async Task OpenElementEditionAsync(ModelElement element, DiagramNode? node)
    {
        var dialog = new ElementEditionWindow(element, node, _commands, RefreshAllViews, _project);
        await dialog.ShowDialog(this);
        RefreshAllViews();
    }

    private async Task OpenRelationEditionAsync(DiagramEdge edge)
    {
        var rel = _project.FindRelation(edge.RelationId);
        if (rel is null) return;
        var dialog = new RelationEditionWindow(_project, rel, edge, _commands, RefreshAllViews);
        await dialog.ShowDialog(this);
        RefreshAllViews();
    }

    private async void OnTreeEditElementClick(object? sender, RoutedEventArgs e)
    {
        if (!_hasActiveProject || _selectedElement is null) return;
        var node = FindNodeForElement(_activeDiagram, _selectedElement);
        await OpenElementEditionAsync(_selectedElement, node);
    }

    private void OnModelTreeTunnelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(ModelTree).Properties.IsRightButtonPressed &&
            e.Source is StyledElement { DataContext: ModelTreeNode node })
        {
            ModelTree.SelectedItem = node;
        }
    }

    private void OnDiagramsListTunnelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(DiagramsList).Properties.IsRightButtonPressed &&
            e.Source is StyledElement { DataContext: string diagName })
        {
            var idx = _project.Diagrams.FindIndex(d => d.Name == diagName);
            if (idx >= 0) DiagramsList.SelectedIndex = idx;
        }
    }

    private void BeginInlineRename(DiagramNode node, ModelElement? targetElement = null, Rect? targetScreenRect = null)
    {
        var elem = targetElement ?? _project.FindElement(node.ElementId);
        if (elem is null) return;

        _renamingNode = node;
        _renamingElement = elem;
        var rect = targetScreenRect ?? CanvasControl.GetNodeScreenBounds(node);
        var boxW = Math.Clamp(rect.Width, 130, 260);
        var x = Math.Clamp(rect.X, 4, Math.Max(4, CanvasControl.Bounds.Width - boxW - 4));
        var y = Math.Clamp(rect.Y + 2, 4, Math.Max(4, CanvasControl.Bounds.Height - 36));

        var initialText = elem.Name;
        if (elem.ElementType == "uml:Lifeline" && string.Equals(elem.Name, "Lifeline", StringComparison.OrdinalIgnoreCase))
        {
            var firstClass = _project.GetAllElements().FirstOrDefault(e => e.ElementType == "uml:Class");
            if (firstClass is not null)
                initialText = firstClass.Name;
        }
        else if (elem.ElementType == "uml:CombinedFragment")
        {
            initialText = DiagramCanvas.NormalizeFragmentOperator(elem.Name);
        }

        InlineRenameBox.Width = boxW;
        InlineRenameBox.Text = initialText;
        Canvas.SetLeft(InlineRenameBox, x);
        Canvas.SetTop(InlineRenameBox, y);
        InlineRenameLayer.IsVisible = true;

        Dispatcher.UIThread.Post(() =>
        {
            InlineRenameBox.Focus();
            InlineRenameBox.SelectAll();
        });
    }

    private void CommitInlineRename(bool apply)
    {
        if (_renamingNode is null) return;

        var elem = _renamingElement ?? _project.FindElement(_renamingNode.ElementId);
        _renamingNode = null;
        _renamingElement = null;
        InlineRenameLayer.IsVisible = false;

        if (apply && elem is not null)
        {
            var rawName = InlineRenameBox.Text?.Trim() ?? string.Empty;
            var newName = elem.ElementType == "uml:CombinedFragment"
                ? DiagramCanvas.NormalizeFragmentOperator(rawName)
                : rawName;

            if (!string.IsNullOrWhiteSpace(newName) && newName != elem.Name)
            {
                _commands.Execute(new RenameElementCommand(elem, newName));
                StatusText.Text = $"Renamed to '{newName}'";
            }
        }

        CanvasControl.Focus();
    }

    private void OnInlineRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitInlineRename(true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CommitInlineRename(false);
            e.Handled = true;
        }
    }

    private void OnInlineRenameLostFocus(object? sender, RoutedEventArgs e) =>
        CommitInlineRename(true);

    private void OnInlineRenameBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source == InlineRenameLayer)
            CommitInlineRename(true);
    }

    private void OpenRenameDiagramOverlay(Diagram diagram)
    {
        _diagramBeingRenamed = diagram;
        RenameDiagramBox.Text = diagram.Name;
        RenameDiagramOverlay.IsVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            RenameDiagramBox.Focus();
            RenameDiagramBox.SelectAll();
        });
    }

    private void CloseRenameDiagramOverlay(bool apply)
    {
        var diag = _diagramBeingRenamed;
        _diagramBeingRenamed = null;
        RenameDiagramOverlay.IsVisible = false;

        if (apply && diag is not null)
        {
            var newName = RenameDiagramBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(newName) && newName != diag.Name)
            {
                _commands.Execute(new RenameDiagramCommand(diag, newName));
                StatusText.Text = $"Renamed diagram to '{newName}'";
            }
        }
    }

    private void OnRenameDiagramKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CloseRenameDiagramOverlay(true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseRenameDiagramOverlay(false);
            e.Handled = true;
        }
    }

    private void OnRenameDiagramConfirmClick(object? sender, RoutedEventArgs e) =>
        CloseRenameDiagramOverlay(true);

    private void OnRenameDiagramCancelClick(object? sender, RoutedEventArgs e) =>
        CloseRenameDiagramOverlay(false);

    private void DeleteDiagram(Diagram diagram)
    {
        _commands.Execute(new RemoveDiagramCommand(_project, diagram));
        StatusText.Text = $"Deleted diagram '{diagram.Name}'";
    }

    private void OnModelTreeContextMenuOpening(object? sender, CancelEventArgs e)
    {
        if (ModelTree.SelectedItem is not ModelTreeNode node)
        {
            e.Cancel = true;
            return;
        }

        var isDiagram = node.Diagram is not null;
        var isEditableElement = node.Element is not null && !node.IsRoot;

        if (!isDiagram && !isEditableElement)
        {
            e.Cancel = true;
            return;
        }

        TreeRenameDiagItem.IsVisible = isDiagram;
        TreeDeleteDiagItem.IsVisible = isDiagram;
        TreeEditElemItem.IsVisible = isEditableElement;
        TreeUnmaskItem.IsVisible = isEditableElement && _activeDiagram is not null &&
            !_activeDiagram.Nodes.Any(n => n.ElementId == node.Element!.Id);
        TreeSep1.IsVisible = isEditableElement;
        TreeCloneItem.IsVisible = isEditableElement;
        TreeSiblingItem.IsVisible = isEditableElement;
        TreeSep2.IsVisible = isEditableElement;
        TreeDeleteElemItem.IsVisible = isEditableElement;
    }

    private void OnTreeRenameDiagramClick(object? sender, RoutedEventArgs e)
    {
        if (ModelTree.SelectedItem is ModelTreeNode { Diagram: { } diag })
            OpenRenameDiagramOverlay(diag);
    }

    private void OnTreeDeleteDiagramClick(object? sender, RoutedEventArgs e)
    {
        if (ModelTree.SelectedItem is ModelTreeNode { Diagram: { } diag })
            DeleteDiagram(diag);
    }

    private void OnListRenameDiagramClick(object? sender, RoutedEventArgs e)
    {
        var idx = DiagramsList.SelectedIndex;
        if (idx >= 0 && idx < _project.Diagrams.Count)
            OpenRenameDiagramOverlay(_project.Diagrams[idx]);
    }

    private void OnListDeleteDiagramClick(object? sender, RoutedEventArgs e)
    {
        var idx = DiagramsList.SelectedIndex;
        if (idx >= 0 && idx < _project.Diagrams.Count)
            DeleteDiagram(_project.Diagrams[idx]);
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

    private string SuggestNextProjectName()
    {
        var idx = 1;
        while (_workspace.Projects.Any(p => string.Equals(p.Name, $"Project{idx}", StringComparison.OrdinalIgnoreCase)))
            idx++;
        return $"Project{idx}";
    }

    private void ShowNewProjectOverlay()
    {
        StartupErrorText.IsVisible = false;
        StartupProjectNameBox.Text = SuggestNextProjectName();
        StartupFolderBox.Text = _workspace.WorkspaceFolder;
        StartupOverlay.IsVisible = true;
    }

    private async void OnBrowseStartupFolderClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Parent Folder"
        });
        if (folders.Count > 0)
        {
            StartupFolderBox.Text = folders[0].Path.LocalPath;
            StartupErrorText.IsVisible = false;
        }
    }

    private async void OnStartupCreateClick(object? sender, RoutedEventArgs e)
    {
        var rawName = StartupProjectNameBox.Text?.Trim();
        var projectName = string.IsNullOrWhiteSpace(rawName) ? SuggestNextProjectName() : rawName;
        var baseFolder = string.IsNullOrWhiteSpace(StartupFolderBox.Text)
            ? _workspace.WorkspaceFolder
            : StartupFolderBox.Text.Trim();

        try
        {
            var safeFolderName = string.Concat(projectName.Split(Path.GetInvalidFileNameChars())).Trim();
            if (string.IsNullOrWhiteSpace(safeFolderName))
                safeFolderName = "Project1";

            var projectFolder = Path.Combine(baseFolder, safeFolderName);
            var filePath = Path.Combine(projectFolder, WorkspaceManager.ProjectFileName);

            if (File.Exists(filePath))
            {
                StartupErrorText.Text = $"A project folder named '{safeFolderName}' already exists here.";
                StartupErrorText.IsVisible = true;
                return;
            }

            if (!await ConfirmSaveIfDirtyAsync("creating a new project"))
                return;

            Directory.CreateDirectory(projectFolder);

            var idx = Math.Clamp(StartupDiagramTypeBox.SelectedIndex, 0, Math.Max(0, _startupDiagramDefs.Count - 1));
            var diagramType = _startupDiagramDefs.Count > 0
                ? _startupDiagramDefs[idx].DiagramType
                : "uml:ClassDiagram";

            var project = CreateEmptyProject(projectName, diagramType);
            ProjectSerializer.Save(project, filePath);

            _workspace.RegisterProject(projectName, filePath);
            RefreshWorkspaceList();

            StartupOverlay.IsVisible = false;
            LoadProject(project, filePath);
            StatusText.Text = $"Created project folder '{projectFolder}'";
        }
        catch (Exception ex)
        {
            StartupErrorText.Text = $"Could not create project: {ex.Message}";
            StartupErrorText.IsVisible = true;
        }
    }

    private void OnStartupCancelClick(object? sender, RoutedEventArgs e) =>
        StartupOverlay.IsVisible = false;

    private void OnStartupCloseClick(object? sender, RoutedEventArgs e) =>
        StartupOverlay.IsVisible = false;

    private void OnNewProjectClick(object? sender, RoutedEventArgs e) =>
        ShowNewProjectOverlay();

    private void LoadProject(ProjectModel project, string? projectPath = null)
    {
        CommitInlineRename(false);
        _hasActiveProject = false;
        _commands.Clear();
        _hasActiveProject = true;
        _isDirty = false;
        _project = project;
        _currentProjectPath = projectPath;
        _expandedNodeIds.Clear();
        _expandedNodeIds.Add(_project.RootPackage.Id);
        _openDiagrams = _project.Diagrams.ToList();
        _activeDiagram = _openDiagrams.FirstOrDefault();
        if (_activeDiagram is not null)
            _expandedNodeIds.Add(_activeDiagram.Id);

        _selectedElement = _project.RootPackage;
        _selectedNode = null;
        _selectedEdge = null;
        _clipboard.Clear();

        CanvasControl.Project = _project;
        CanvasControl.Diagram = _activeDiagram;
        CanvasControl.ClearSelection(false);
        MinimapControl.Project = _project;
        MinimapControl.Diagram = _activeDiagram;

        ModelTab.IsVisible = true;
        DiagramsTab.IsVisible = true;
        LeftPane.SelectedItem = ModelTab;

        UpdateWindowTitle();
        UpdateProjectActionState();
        RefreshDiagramTypesBox();
        RefreshAllViews();
        BuildPalette();
        StatusText.Text = $"Loaded project '{_project.Name}'";
    }

    private void ValidateActiveState()
    {
        if (!_hasActiveProject) return;

        _openDiagrams.RemoveAll(d => !_project.Diagrams.Contains(d));

        if ((_activeDiagram is not null && !_project.Diagrams.Contains(_activeDiagram)) ||
            (_activeDiagram is null && _project.Diagrams.Count > 0))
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

    private void RefreshAllViews() => RefreshAllViews(refreshTree: true);

    private void RefreshAllViews(bool refreshTree)
    {
        if (_isRefreshingUi)
            return;

        _isRefreshingUi = true;
        try
        {
            if (!_hasActiveProject)
            {
                ModelTree.ItemsSource = Array.Empty<ModelTreeNode>();
                DiagramsList.ItemsSource = Array.Empty<string>();
                DiagramTabsPanel.Children.Clear();
                CanvasControl.Project = null;
                CanvasControl.Diagram = null;
                CanvasControl.InvalidateVisual();
                MinimapControl.Project = null;
                MinimapControl.Diagram = null;
                MinimapControl.InvalidateVisual();
                UpdateUndoRedoUi();
                ProjectSummaryText.Text = $"Workspace: {_workspace.Projects.Count} project(s)";
                return;
            }

            if (refreshTree)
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
        "uml:UseCaseDiagram" => "diagram:UseCase",
        "uml:ActivityDiagram" => "diagram:Activity",
        "uml:SequenceDiagram" => "diagram:Sequence",
        "uml:StateDiagram" => "diagram:State",
        _ => "diagram:Class"
    };

    private static int GetElementSortOrder(string elementType) => elementType switch
    {
        "uml:Package" or "uml:Partition" or "uml:HorizontalPartition"
            or "uml:SystemBoundary" or "uml:CombinedFragment" or "uml:CompositeState" => 0,
        "uml:Note" or "uml:Constraint" => 2,
        _ => 1
    };

    private static DiagramNode? FindNodeForElement(Diagram? diagram, ModelElement element)
    {
        if (diagram is null) return null;
        var direct = diagram.Nodes.FirstOrDefault(n => n.ElementId == element.Id);
        if (direct is not null) return direct;
        return element.ParentId is Guid pid
            ? diagram.Nodes.FirstOrDefault(n => n.ElementId == pid)
            : null;
    }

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

            var renameItem = new MenuItem { Header = "Rename Diagram..." };
            renameItem.Click += (_, _) => OpenRenameDiagramOverlay(captured);
            var closeItem = new MenuItem { Header = "Close Tab" };
            closeItem.Click += (_, _) => CloseDiagramTab(captured);
            var deleteItem = new MenuItem { Header = "Delete Diagram" };
            deleteItem.Click += (_, _) => DeleteDiagram(captured);

            var tabBtn = new Button
            {
                Content = tabContent,
                Padding = new Thickness(8, 4),
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                Background = isActive ? Brushes.White : SolidColorBrush.Parse("#FFE2E8F0"),
                BorderBrush = isActive ? SolidColorBrush.Parse("#FF2563EB") : SolidColorBrush.Parse("#FFCBD5E1"),
                BorderThickness = isActive ? new Thickness(1, 2, 1, 0) : new Thickness(1, 1, 1, 0),
                ContextMenu = new ContextMenu
                {
                    Items = { renameItem, closeItem, new Separator(), deleteItem }
                }
            };

            tabBtn.Click += (_, _) => SwitchActiveDiagram(captured);
            DiagramTabsPanel.Children.Add(tabBtn);
        }
    }

    private void CloseDiagramTab(Diagram diagram)
    {
        CommitInlineRename(false);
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
        RefreshAllViews(refreshTree: false);
    }

    private void SwitchActiveDiagram(Diagram diagram)
    {
        CommitInlineRename(false);
        if (!_openDiagrams.Contains(diagram))
            _openDiagrams.Add(diagram);

        if (_activeDiagram == diagram)
        {
            RefreshAllViews(refreshTree: false);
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
        RefreshAllViews(refreshTree: false);
        StatusText.Text = diagram.Name;
    }

    private void RefreshModelTree()
    {
        var placedIds = new HashSet<Guid>();
        var rootChildren = new List<ModelTreeNode>();

        foreach (var diag in _project.Diagrams)
        {
            var seenOnDiagram = new HashSet<Guid>();
            var diagramElements = new List<ModelElement>();

            foreach (var node in diag.Nodes)
            {
                if (!seenOnDiagram.Add(node.ElementId)) continue;
                var elem = _project.FindElement(node.ElementId);
                if (elem is null || elem.Id == _project.RootPackage.Id) continue;
                diagramElements.Add(elem);
                MarkElementAndDescendants(elem, placedIds);
            }

            var elementNodes = diagramElements
                .OrderBy(e => GetElementSortOrder(e.ElementType))
                .Select(e => BuildElementTreeNode(e, diag))
                .ToList();

            rootChildren.Add(new ModelTreeNode(_expandedNodeIds.Contains(diag.Id), OnTreeNodeExpandedChanged)
            {
                NodeKey = diag.Id,
                Diagram = diag,
                Name = diag.Name,
                IconKey = GetDiagramIconKey(diag.DiagramType),
                Children = elementNodes
            });
        }

        var unassignedNodes = _project.RootPackage.Children
            .Where(c => !placedIds.Contains(c.Id))
            .OrderBy(e => GetElementSortOrder(e.ElementType))
            .Select(e => BuildElementTreeNode(e, null))
            .ToList();

        if (unassignedNodes.Count > 0)
        {
            rootChildren.Add(new ModelTreeNode(_expandedNodeIds.Contains(UnassignedFolderKey), OnTreeNodeExpandedChanged)
            {
                NodeKey = UnassignedFolderKey,
                Name = "Unassigned",
                IconKey = "folder",
                Children = unassignedNodes
            });
        }

        var rootNode = new ModelTreeNode(_expandedNodeIds.Contains(_project.RootPackage.Id), OnTreeNodeExpandedChanged)
        {
            NodeKey = _project.RootPackage.Id,
            IsRoot = true,
            Element = _project.RootPackage,
            Name = _project.RootPackage.Name,
            IconKey = "project",
            Children = rootChildren
        };

        ModelTree.ItemsSource = new[] { rootNode };
    }

    private static void MarkElementAndDescendants(ModelElement elem, HashSet<Guid> visited)
    {
        if (!visited.Add(elem.Id)) return;
        foreach (var child in elem.Children)
            MarkElementAndDescendants(child, visited);
    }

    private ModelTreeNode BuildElementTreeNode(ModelElement elem, Diagram? parentDiagram)
    {
        var childNodes = elem.Children
            .Select(c => BuildElementTreeNode(c, parentDiagram))
            .ToList();

        return new ModelTreeNode(_expandedNodeIds.Contains(elem.Id), OnTreeNodeExpandedChanged)
        {
            NodeKey = elem.Id,
            Element = elem,
            ParentDiagram = parentDiagram,
            Name = elem.Name,
            IconKey = elem.ElementType,
            Children = childNodes
        };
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
        if (!_hasActiveProject) return;
        var diag = new Diagram
        {
            Name = $"{displayName} {_project.Diagrams.Count + 1}",
            DiagramType = type,
            OwnerElementId = _project.RootPackage.Id
        };
        _expandedNodeIds.Add(_project.RootPackage.Id);
        _expandedNodeIds.Add(diag.Id);
        _commands.Execute(new AddDiagramCommand(_project, diag));
        SwitchActiveDiagram(diag);
        StatusText.Text = $"Created {diag.Name}";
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

        var paletteItems = def.Palette
            .Where(p => !(_activeDiagram.DiagramType == "uml:ActivityDiagram" && p.TargetType == "uml:ObjectNode"))
            .ToList();

        foreach (var group in paletteItems.GroupBy(p => p.Category))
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
                    Width = 34,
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

            var headerGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto")
            };

            var folderIcon = new ModelioIcon
            {
                IconKey = "folder",
                Width = 14,
                Height = 14,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            };
            Grid.SetColumn(folderIcon, 0);

            var titleText = new TextBlock
            {
                Text = group.Key,
                FontSize = 11.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = SolidColorBrush.Parse("#FF334155"),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(titleText, 1);

            var chevron = new TextBlock
            {
                Text = "▾",
                FontSize = 11,
                Foreground = SolidColorBrush.Parse("#FF475569"),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };
            Grid.SetColumn(chevron, 2);

            headerGrid.Children.Add(folderIcon);
            headerGrid.Children.Add(titleText);
            headerGrid.Children.Add(chevron);

            var headerBtn = new Button
            {
                Content = headerGrid,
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
        if (_activeDiagram?.DiagramType == "uml:SequenceDiagram" && !item.IsRelation)
        {
            var classCount = _project.GetAllElements().Count(e => e.ElementType == "uml:Class");
            var methodCount = _project.GetAllElements()
                .Where(e => e.ElementType == "uml:Class")
                .Sum(e => e.Operations.Count);
            if (classCount > 0)
            {
                StatusText.Text = $"Create tool '{item.Label}': {classCount} class(es), {methodCount} method(s) available in model.";
                return;
            }
        }
        StatusText.Text = item.IsRelation
            ? $"Link tool '{item.Label}': click source node, then target node."
            : $"Create tool '{item.Label}': click on canvas to place.";
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (UnsavedChangesOverlay.IsVisible)
        {
            if (e.Key == Key.Escape)
            {
                _unsavedPromptTcs?.TrySetResult(UnsavedChoice.Cancel);
                e.Handled = true;
            }
            return;
        }

        if (StartupOverlay.IsVisible || RenameDiagramOverlay.IsVisible || InlineRenameLayer.IsVisible)
            return;

        if (!_hasActiveProject)
            return;

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl && e.Key == Key.S) { await SaveCurrentProjectAsync(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.Z) { _commands.Undo(); e.Handled = true; return; }
        if (ctrl && e.Key == Key.Y) { _commands.Redo(); e.Handled = true; return; }

        if (e.Source is TextBox)
            return;

        if (!ctrl && !shift && e.Key == Key.R && CanvasControl.RotateSelectedForkJoin())
        {
            e.Handled = true;
            return;
        }

        if (e.Key is Key.F2 or Key.Enter && _selectedEdge is not null)
        {
            e.Handled = true;
            await OpenRelationEditionAsync(_selectedEdge);
            return;
        }

        if (e.Key == Key.F2)
        {
            if (_selectedNode is not null)
            {
                BeginInlineRename(_selectedNode);
                e.Handled = true;
                return;
            }
            if (ModelTree.SelectedItem is ModelTreeNode { Diagram: { } diag })
            {
                OpenRenameDiagramOverlay(diag);
                e.Handled = true;
                return;
            }
        }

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
    }

    private void OnEdgeSelectionChanged(DiagramEdge? edge)
    {
        _selectedEdge = edge;
        if (edge is not null)
            _selectedNode = null;
    }

    private void OnModelTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingUi || !_hasActiveProject)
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
                if (treeNode.ParentDiagram is not null && treeNode.ParentDiagram != _activeDiagram)
                    SwitchActiveDiagram(treeNode.ParentDiagram);

                _selectedEdge = null;
                _selectedElement = treeNode.Element;
                _selectedNode = FindNodeForElement(_activeDiagram, treeNode.Element);
                if (_selectedNode is not null)
                    CanvasControl.SelectByElementId(_selectedNode.ElementId, raiseEvent: false);
            }
        }
    }

    private void OnDiagramSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingUi || !_hasActiveProject)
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
        if (!_hasActiveProject) return;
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
        if (!_hasActiveProject || _activeDiagram is null || _clipboard.Count == 0)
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
                    Stereotype = origRel.Stereotype,
                    Guard = origRel.Guard,
                    Weight = origRel.Weight,
                    Argument = origRel.Argument,
                    ReceivedEvent = origRel.ReceivedEvent,
                    ActionExpression = origRel.ActionExpression,
                    SentSignal = origRel.SentSignal,
                    PostCondition = origRel.PostCondition,
                    Documentation = origRel.Documentation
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
        if (!_hasActiveProject || _activeDiagram is null) return;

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
        if (!_hasActiveProject) return;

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
        if (!_hasActiveProject || _selectedElement is null || _selectedElement.Id == _project.RootPackage.Id) return;
        var parent = _project.FindParent(_selectedElement.Id) ?? _project.RootPackage;
        var clone = _selectedElement.Clone(true);
        _commands.Execute(new AddElementCommand(_project, parent.Id, clone));
        StatusText.Text = $"Cloned '{clone.Name}'";
    }

    private void OnSiblingElementClick(object? sender, RoutedEventArgs e)
    {
        if (!_hasActiveProject || _selectedElement is null || _selectedElement.Id == _project.RootPackage.Id) return;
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
        if (!_hasActiveProject || _selectedElement is null || _activeDiagram is null) return;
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
        if (!_hasActiveProject || _selectedElement is null || _selectedElement.Id == _project.RootPackage.Id) return;
        if (_project.FindParent(_selectedElement.Id) is null) return;
        _commands.Execute(new RemoveElementCommand(_project, _selectedElement.Id));
        StatusText.Text = "Deleted element from model.";
    }

    private void OnLayoutTreeClick(object? sender, RoutedEventArgs e)
    {
        if (!_hasActiveProject || _activeDiagram is null) return;
        _commands.Execute(_layoutService.CreateLayoutCommand(_activeDiagram, LayoutMode.HierarchicalTree));
        StatusText.Text = "Applied Hierarchical Tree auto-layout.";
    }

    private void OnLayoutOverlapClick(object? sender, RoutedEventArgs e)
    {
        if (!_hasActiveProject || _activeDiagram is null) return;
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
        if (!_hasActiveProject) return;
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
        if (!_hasActiveProject) return;
        _selectedEdge = null;
        _selectedElement = _project.FindElement(elementId);
        var hostDiagram = _project.Diagrams.FirstOrDefault(d => d.Nodes.Any(n => n.ElementId == elementId));
        if (hostDiagram is not null && hostDiagram != _activeDiagram)
            SwitchActiveDiagram(hostDiagram);

        CanvasControl.SelectByElementId(elementId, raiseEvent: false);
        CanvasControl.CenterOnElement(elementId);
        _selectedNode = CanvasControl.SelectedNode;
        MinimapControl.InvalidateVisual();
    }

    private void OnRunQueryClick(object? sender, RoutedEventArgs e)
    {
        if (!_hasActiveProject) return;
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
        if (!_hasActiveProject) return;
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

    private async void OnSaveProjectClick(object? sender, RoutedEventArgs e) =>
        await SaveCurrentProjectAsync();

    private async Task<bool> SaveCurrentProjectAsync()
    {
        if (!_hasActiveProject) return false;

        if (!string.IsNullOrWhiteSpace(_currentProjectPath))
        {
            try
            {
                ProjectSerializer.Save(_project, _currentProjectPath);
                _workspace.RegisterProject(_project.Name, _currentProjectPath);
                RefreshWorkspaceList();
                MarkDirty(false);
                StatusText.Text = $"Saved to {Path.GetDirectoryName(_currentProjectPath)}";
                return true;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Save failed: {ex.Message}";
                return false;
            }
        }

        return await SaveProjectAsFolderAsync();
    }

    private async Task<bool> SaveProjectAsFolderAsync()
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select Folder to Save Project"
            });
            if (folders.Count == 0) return false;

            var chosen = folders[0].Path.LocalPath;
            var safeName = string.Concat(_project.Name.Split(Path.GetInvalidFileNameChars())).Trim();
            if (string.IsNullOrWhiteSpace(safeName))
                safeName = "Project1";

            var isEmptyDir = Directory.Exists(chosen) && !Directory.EnumerateFileSystemEntries(chosen).Any();
            var projectFolder = isEmptyDir ? chosen : Path.Combine(chosen, safeName);
            Directory.CreateDirectory(projectFolder);

            _currentProjectPath = Path.Combine(projectFolder, WorkspaceManager.ProjectFileName);
            ProjectSerializer.Save(_project, _currentProjectPath);
            _workspace.RegisterProject(_project.Name, _currentProjectPath);
            RefreshWorkspaceList();
            MarkDirty(false);
            StatusText.Text = $"Saved project to {projectFolder}";
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Save failed: {ex.Message}";
            return false;
        }
    }

    private async void OnOpenProjectClick(object? sender, RoutedEventArgs e) =>
        await OpenProjectFolderAsync();

    private async Task<bool> OpenProjectFolderAsync()
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Open Project Folder or Workspace Folder",
                AllowMultiple = false
            });
            if (folders.Count == 0) return false;

            var selectedFolder = folders[0].Path.LocalPath;
            var directProjectFile = WorkspaceManager.FindProjectFileInFolder(selectedFolder);
            if (directProjectFile is not null)
            {
                await OpenProjectFromPathAsync(directProjectFile);
                return _hasActiveProject;
            }

            var importedCount = _workspace.ImportProjectsFromFolder(selectedFolder);
            if (importedCount > 0)
            {
                RefreshWorkspaceList();
                LeftPane.SelectedItem = WorkspaceTab;
                ProjectSummaryText.Text = $"Workspace: {_workspace.Projects.Count} project(s)";
                StatusText.Text = $"Loaded {importedCount} project(s) from {selectedFolder}";
                return true;
            }

            StatusText.Text = $"No project found in '{selectedFolder}'.";
            return false;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Open failed: {ex.Message}";
            return false;
        }
    }

    private async void OnExportPngClick(object? sender, RoutedEventArgs e)
    {
        if (!_hasActiveProject || _activeDiagram is null) return;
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