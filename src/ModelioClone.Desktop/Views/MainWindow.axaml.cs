using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;
using ModelioClone.Desktop.Services;
using ModelioClone.Modules.Archimate;
using ModelioClone.Modules.Bpmn;
using ModelioClone.Modules.Uml;
using ModelioClone.Services.Audit;
using ModelioClone.Services.CodeGen;
using ModelioClone.Services.Exchange;
using ModelioClone.Services.Layout;
using ModelioClone.Services.Publishing;
using ModelioClone.Services.Query;
using ModelioClone.Services.Scripting;

namespace ModelioClone.Desktop;

public partial class MainWindow : Window
{
    private readonly ModuleRegistry _registry = new();
    private readonly CommandManager _commands = new();
    private readonly AuditService _auditService;
    private readonly VisualQueryService _queryService = new();
    private readonly AutoLayoutService _layoutService = new();
    private readonly PythonScriptingService _pythonService = new();
    private readonly CodeGeneratorService _codeGenService = new();
    private readonly ReverseEngineeringService _reverseService;
    private readonly XmiService _xmiService = new();
    private readonly HtmlPublisherService _htmlPublisher = new();

    private ProjectModel _project = new();
    private Diagram? _activeDiagram;
    private ModelElement? _selectedElement;
    private DiagramNode? _selectedNode;
    private IReadOnlyList<AuditIssue> _lastAuditIssues = [];
    private IReadOnlyList<ModelElement> _lastQueryResults = [];

    public MainWindow()
    {
        InitializeComponent();

        _registry.Register(new UmlModule());
        _registry.Register(new BpmnModule());
        _registry.Register(new ArchimateModule());

        _auditService = new AuditService(_registry);
        _reverseService = new ReverseEngineeringService(_registry, _layoutService);

        _commands.StateChanged += () =>
        {
            UpdateUndoRedoUi();
            RefreshAllViews();
        };

        CanvasControl.CommandManager = _commands;
        CanvasControl.Registry = _registry;
        CanvasControl.SelectionChanged += OnCanvasSelectionChanged;
        CanvasControl.ModelMutated += RefreshAllViews;
        CanvasControl.StatusChanged += msg => StatusText.Text = msg;

        PythonCodeBox.Text = """
            classes = model.find_by_type("uml:Class")
            print("Classes found:", len(classes))
            for c in classes:
                print(" -", c.Name)
            """;

        LoadProject(SampleProjectFactory.CreateShoppingCartDemo(_registry));
    }

    private void LoadProject(ProjectModel project)
    {
        _project = project;
        _commands.Clear();
        _activeDiagram = _project.Diagrams.FirstOrDefault();
        _selectedElement = _project.RootPackage;
        _selectedNode = null;

        CanvasControl.Project = _project;
        CanvasControl.Diagram = _activeDiagram;
        CanvasControl.SelectedNode = null;

        BuildModulesPanel();
        RefreshDiagramTypesBox();
        RefreshAllTypeChoices();
        RefreshAllViews();
        BuildPalette();
        StatusText.Text = $"Loaded project '{_project.Name}'";
    }

    private void RefreshAllViews()
    {
        ModelTree.ItemsSource = null;
        ModelTree.ItemsSource = new[] { _project.RootPackage };

        DiagramsList.ItemsSource = _project.Diagrams.Select(d => $"{d.Name} ({d.DiagramType})").ToList();
        if (_activeDiagram is not null)
        {
            var idx = _project.Diagrams.IndexOf(_activeDiagram);
            if (idx >= 0) DiagramsList.SelectedIndex = idx;
        }

        CanvasControl.Project = _project;
        CanvasControl.Diagram = _activeDiagram;
        CanvasControl.InvalidateVisual();

        RefreshInspector();
        UpdateUndoRedoUi();
        ProjectSummaryText.Text = $"{_project.Name} | Elements: {_project.GetAllElements().Count()} | Relations: {_project.Relations.Count} | Diagrams: {_project.Diagrams.Count}";
    }

    private void UpdateUndoRedoUi()
    {
        UndoBtn.IsEnabled = _commands.CanUndo;
        RedoBtn.IsEnabled = _commands.CanRedo;
        UndoMenuItem.IsEnabled = _commands.CanUndo;
        RedoMenuItem.IsEnabled = _commands.CanRedo;
        UndoBtn.Content = _commands.CanUndo ? $"Undo ({_commands.NextUndoDescription})" : "Undo";
        RedoBtn.Content = _commands.CanRedo ? $"Redo ({_commands.NextRedoDescription})" : "Redo";
    }

    private void BuildModulesPanel()
    {
        ModulesPanel.Children.Clear();
        foreach (var mod in _registry.Modules)
        {
            var cb = new CheckBox
            {
                Content = $"{mod.Name} v{mod.Version}",
                IsChecked = _project.EnabledModules.Contains(mod.Id, StringComparer.OrdinalIgnoreCase)
            };
            cb.IsCheckedChanged += (_, _) =>
            {
                if (cb.IsChecked == true && !_project.EnabledModules.Contains(mod.Id))
                    _project.EnabledModules.Add(mod.Id);
                else if (cb.IsChecked == false)
                    _project.EnabledModules.RemoveAll(id => string.Equals(id, mod.Id, StringComparison.OrdinalIgnoreCase));

                RefreshDiagramTypesBox();
                RefreshAllTypeChoices();
            };
            ModulesPanel.Children.Add(cb);
        }
    }

    private void RefreshDiagramTypesBox()
    {
        var defs = _registry.GetDiagrams(_project.EnabledModules).ToList();
        NewDiagramTypeBox.ItemsSource = defs.Select(d => d.DiagramType).ToList();
        if (defs.Count > 0) NewDiagramTypeBox.SelectedIndex = 0;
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
        if (_activeDiagram is null) return;

        var def = _registry.FindDiagramDefinition(_activeDiagram.DiagramType);
        if (def is null) return;

        foreach (var group in def.Palette.GroupBy(p => p.Category))
        {
            PalettePanel.Children.Add(new TextBlock
            {
                Text = group.Key,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                FontSize = 11,
                Margin = new Avalonia.Thickness(0, 6, 0, 2)
            });

            foreach (var item in group)
            {
                var btn = new Button
                {
                    Content = $"{item.IconGlyph}  {item.Label}",
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                    FontSize = 12
                };
                btn.Click += (_, _) =>
                {
                    CanvasControl.ActiveTool = item;
                    StatusText.Text = item.IsRelation
                        ? $"Link tool '{item.Label}': click source node, then target node."
                        : $"Create tool '{item.Label}': click anywhere on canvas.";
                };
                PalettePanel.Children.Add(btn);
            }
        }
    }

    private void RefreshInspector()
    {
        if (_selectedElement is not null)
        {
            PropNameBox.Text = _selectedElement.Name;
            PropTypeBox.SelectedItem = _selectedElement.ElementType;
            PropStereoBox.Text = _selectedElement.Stereotype;
            PropAbstractCheck.IsChecked = _selectedElement.IsAbstract;
            PropDocBox.Text = _selectedElement.Documentation;
            AttributesList.ItemsSource = _selectedElement.Attributes.Select(a => a.FormatSignature()).ToList();
            OperationsList.ItemsSource = _selectedElement.Operations.Select(o => o.FormatSignature()).ToList();
        }

        if (_selectedNode is not null)
        {
            SymFillBox.Text = _selectedNode.Style.FillColor;
            SymStrokeBox.Text = _selectedNode.Style.StrokeColor;
            SymFontSizeBox.Text = _selectedNode.Style.FontSize.ToString("0.#");
            SymShowAttrCheck.IsChecked = _selectedNode.Style.ShowAttributes;
            SymShowOpsCheck.IsChecked = _selectedNode.Style.ShowOperations;
        }
    }

    private void OnCanvasSelectionChanged(DiagramNode? node)
    {
        _selectedNode = node;
        _selectedElement = node is not null ? _project.FindElement(node.ElementId) : null;
        RefreshInspector();
    }

    private void OnModelTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ModelTree.SelectedItem is ModelElement elem)
        {
            _selectedElement = elem;
            _selectedNode = _activeDiagram?.Nodes.FirstOrDefault(n => n.ElementId == elem.Id);
            CanvasControl.SelectByElementId(elem.Id);
            RefreshInspector();
        }
    }

    private void OnDiagramSelected(object? sender, SelectionChangedEventArgs e)
    {
        var idx = DiagramsList.SelectedIndex;
        if (idx >= 0 && idx < _project.Diagrams.Count)
        {
            _activeDiagram = _project.Diagrams[idx];
            CanvasControl.Diagram = _activeDiagram;
            CanvasControl.SelectedNode = null;
            BuildPalette();
            CanvasControl.InvalidateVisual();
        }
    }

    private void OnSelectToolClick(object? sender, RoutedEventArgs e)
    {
        CanvasControl.ActiveTool = null;
        StatusText.Text = "Select / Move mode";
    }

    private void OnUndoClick(object? sender, RoutedEventArgs e) => _commands.Undo();
    private void OnRedoClick(object? sender, RoutedEventArgs e) => _commands.Redo();

    private void OnCreateDiagramClick(object? sender, RoutedEventArgs e)
    {
        var type = NewDiagramTypeBox.SelectedItem as string ?? "uml:ClassDiagram";
        var ownerId = _selectedElement?.Id ?? _project.RootPackage.Id;
        var diag = new Diagram
        {
            Name = $"{type.Split(':').Last()} {_project.Diagrams.Count + 1}",
            DiagramType = type,
            OwnerElementId = ownerId
        };
        _project.Diagrams.Add(diag);
        _activeDiagram = diag;
        BuildPalette();
        RefreshAllViews();
        StatusText.Text = $"Created diagram '{diag.Name}'";
    }

    private void OnCloneElementClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || _selectedElement.Id == _project.RootPackage.Id) return;
        var clone = _project.CloneElement(_selectedElement.Id);
        RefreshAllViews();
        StatusText.Text = $"Cloned '{clone.Name}'";
    }

    private void OnSiblingElementClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || _selectedElement.Id == _project.RootPackage.Id) return;
        var sibling = _project.CreateSibling(_selectedElement.Id);
        RefreshAllViews();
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
        StatusText.Text = $"Unmasked '{_selectedElement.Name}' onto diagram.";
    }

    private void OnDeleteElementClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || _selectedElement.Id == _project.RootPackage.Id) return;
        _commands.Execute(new RemoveElementCommand(_project, _selectedElement.Id));
        _selectedElement = _project.RootPackage;
        _selectedNode = null;
        RefreshAllViews();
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
        _selectedElement.Stereotype = PropStereoBox.Text?.Trim() ?? string.Empty;
        _selectedElement.IsAbstract = PropAbstractCheck.IsChecked == true;
        _selectedElement.Documentation = PropDocBox.Text ?? string.Empty;
        RefreshAllViews();
    }

    private void OnAddAttributeClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || string.IsNullOrWhiteSpace(QuickAttrBox.Text)) return;
        var parts = QuickAttrBox.Text.Split(':', StringSplitOptions.TrimEntries);
        _selectedElement.Attributes.Add(new ModelAttribute
        {
            Name = parts[0],
            TypeName = parts.Length > 1 ? parts[1] : "string"
        });
        QuickAttrBox.Text = string.Empty;
        RefreshAllViews();
    }

    private void OnAddOperationClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedElement is null || string.IsNullOrWhiteSpace(QuickOpBox.Text)) return;
        var parts = QuickOpBox.Text.Split(':', StringSplitOptions.TrimEntries);
        var namePart = parts[0].Replace("()", string.Empty).Trim();
        _selectedElement.Operations.Add(new ModelOperation
        {
            Name = namePart,
            ReturnType = parts.Length > 1 ? parts[1] : "void"
        });
        QuickOpBox.Text = string.Empty;
        RefreshAllViews();
    }

    private void OnApplySymbolClick(object? sender, RoutedEventArgs e)
    {
        if (_selectedNode is null) return;
        if (!string.IsNullOrWhiteSpace(SymFillBox.Text)) _selectedNode.Style.FillColor = SymFillBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(SymStrokeBox.Text)) _selectedNode.Style.StrokeColor = SymStrokeBox.Text.Trim();
        if (double.TryParse(SymFontSizeBox.Text, out var fs) && fs >= 8) _selectedNode.Style.FontSize = fs;
        _selectedNode.Style.ShowAttributes = SymShowAttrCheck.IsChecked == true;
        _selectedNode.Style.ShowOperations = SymShowOpsCheck.IsChecked == true;
        CanvasControl.InvalidateVisual();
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

    private void OnResetViewClick(object? sender, RoutedEventArgs e)
    {
        if (_activeDiagram is null) return;
        _activeDiagram.Zoom = 1.0;
        _activeDiagram.PanX = 0;
        _activeDiagram.PanY = 0;
        CanvasControl.InvalidateVisual();
    }

    private void OnRunAuditClick(object? sender, RoutedEventArgs e)
    {
        _lastAuditIssues = _auditService.RunAudit(_project);
        AuditList.ItemsSource = _lastAuditIssues.Count == 0
            ? new[] { "No issues found. Model is consistent." }
            : _lastAuditIssues.Select(i => $"[{i.Severity}] {i.RuleId}: {i.Message}").ToList();
        BottomPane.SelectedIndex = 0;
        StatusText.Text = $"Audit finished: {_lastAuditIssues.Count} issue(s).";
    }

    private void OnAuditIssueSelected(object? sender, SelectionChangedEventArgs e)
    {
        var idx = AuditList.SelectedIndex;
        if (idx >= 0 && idx < _lastAuditIssues.Count && _lastAuditIssues[idx].ElementId is Guid id)
        {
            _selectedElement = _project.FindElement(id);
            CanvasControl.SelectByElementId(id);
            RefreshInspector();
        }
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
        {
            _selectedElement = _lastQueryResults[idx];
            CanvasControl.SelectByElementId(_selectedElement.Id);
            RefreshInspector();
        }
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
            ? result.Output
            : $"{result.Output}{Environment.NewLine}{result.Error}";
        StatusText.Text = result.Success ? "Script completed." : $"Script failed: {result.Error}";
    }

    private void OnNewDemoClick(object? sender, RoutedEventArgs e) =>
        LoadProject(SampleProjectFactory.CreateDemoProject(_registry));

    private async void OnOpenProjectClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open Project",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Projects") { Patterns = ["*.mproj", "*.json"] }]
            });
            if (files.Count == 0) return;
            LoadProject(ProjectSerializer.Load(files[0].Path.LocalPath));
        }
        catch (Exception ex) { StatusText.Text = $"Open failed: {ex.Message}"; }
    }

    private async void OnSaveProjectClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save Project",
                SuggestedFileName = $"{_project.Name}.mproj",
                FileTypeChoices = [new FilePickerFileType("Modelio Project") { Patterns = ["*.mproj", "*.json"] }]
            });
            if (file is null) return;
            ProjectSerializer.Save(_project, file.Path.LocalPath);
            StatusText.Text = $"Saved project to {file.Path.LocalPath}";
        }
        catch (Exception ex) { StatusText.Text = $"Save failed: {ex.Message}"; }
    }

    private async void OnExportXmiClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export XMI",
                SuggestedFileName = $"{_project.Name}.xmi",
                FileTypeChoices = [new FilePickerFileType("XMI File") { Patterns = ["*.xmi", "*.xml"] }]
            });
            if (file is null) return;
            _xmiService.Export(_project, file.Path.LocalPath);
            StatusText.Text = $"Exported XMI to {file.Path.LocalPath}";
        }
        catch (Exception ex) { StatusText.Text = $"XMI export failed: {ex.Message}"; }
    }

    private async void OnImportXmiClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import XMI",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("XMI") { Patterns = ["*.xmi", "*.xml"] }]
            });
            if (files.Count == 0) return;
            LoadProject(_xmiService.Import(files[0].Path.LocalPath));
        }
        catch (Exception ex) { StatusText.Text = $"XMI import failed: {ex.Message}"; }
    }

    private async void OnGenerateJavaClick(object? sender, RoutedEventArgs e) =>
        await ExportCodeAsync(TargetLanguage.Java);

    private async void OnGenerateCSharpClick(object? sender, RoutedEventArgs e) =>
        await ExportCodeAsync(TargetLanguage.CSharp);

    private async Task ExportCodeAsync(TargetLanguage language)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = $"Select Output Folder for {language} Code"
            });
            if (folders.Count == 0) return;
            var count = _codeGenService.ExportToDirectory(_project, language, folders[0].Path.LocalPath);
            StatusText.Text = $"Generated {count} {language} file(s) in {folders[0].Path.LocalPath}";
        }
        catch (Exception ex) { StatusText.Text = $"CodeGen failed: {ex.Message}"; }
    }

    private async void OnReverseCodeClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select Source Folder (C# / Java)"
            });
            if (folders.Count == 0) return;
            var diag = _reverseService.ReverseDirectory(_project, folders[0].Path.LocalPath);
            _activeDiagram = diag;
            BuildPalette();
            RefreshAllViews();
            StatusText.Text = $"Reversed code into '{diag.Name}' ({diag.Nodes.Count} types).";
        }
        catch (Exception ex) { StatusText.Text = $"Reverse failed: {ex.Message}"; }
    }

    private async void OnPublishHtmlClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select Folder for HTML Documentation"
            });
            if (folders.Count == 0) return;
            var path = _htmlPublisher.Publish(_project, folders[0].Path.LocalPath);
            StatusText.Text = $"Published HTML docs: {path}";
        }
        catch (Exception ex) { StatusText.Text = $"HTML publish failed: {ex.Message}"; }
    }

    private void OnPerspectiveModelingClick(object? sender, RoutedEventArgs e)
    {
        WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(260);
        WorkspaceGrid.ColumnDefinitions[4].Width = new GridLength(290);
        MainVerticalGrid.RowDefinitions[2].Height = new GridLength(230);
    }

    private void OnPerspectiveFocusClick(object? sender, RoutedEventArgs e)
    {
        WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(0);
        WorkspaceGrid.ColumnDefinitions[4].Width = new GridLength(0);
        MainVerticalGrid.RowDefinitions[2].Height = new GridLength(0);
    }

    private void OnPerspectiveScriptingClick(object? sender, RoutedEventArgs e)
    {
        WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(240);
        WorkspaceGrid.ColumnDefinitions[4].Width = new GridLength(0);
        MainVerticalGrid.RowDefinitions[2].Height = new GridLength(360);
        BottomPane.SelectedIndex = 2;
    }
}