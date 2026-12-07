using Avalonia.Controls;
using Avalonia.Interactivity;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Project;

namespace ModelioClone.Desktop;

public partial class ElementEditionWindow : Window
{
    private readonly ProjectModel? _project;
    private readonly ModelElement _element;
    private readonly DiagramNode? _node;
    private readonly CommandManager _commands;
    private readonly Action _onChanged;
    private readonly List<string> _regions = [];
    private readonly List<string> _pins = [];
    private bool _committed;

    public ElementEditionWindow()
    {
        InitializeComponent();
        _element = new ModelElement();
        _commands = new CommandManager();
        _onChanged = () => { };
    }

    public ElementEditionWindow(
        ModelElement element,
        DiagramNode? node,
        CommandManager commands,
        Action onChanged,
        ProjectModel? project = null)
    {
        InitializeComponent();
        _project = project;
        _element = element;
        _node = node;
        _commands = commands;
        _onChanged = onChanged;

        ElementNameBox.Text = element.Name;
        ElementStereoBox.Text = element.Stereotype;
        ElementAbstractCheck.IsChecked = element.IsAbstract;

        var isClassifier = element.ElementType is "uml:Class" or "uml:Interface" or "uml:Enum" or "uml:DataType";
        var isState = element.ElementType is "uml:State" or "uml:CompositeState";
        var isAction = element.ElementType == "uml:Action";

        AttributesTab.IsVisible = isClassifier;
        OperationsTab.IsVisible = isClassifier;
        StateBehaviorTab.IsVisible = isState;
        CompositeRegionPanel.IsVisible = element.ElementType == "uml:CompositeState";
        ActionPinsTab.IsVisible = isAction;

        var docLines = (element.Documentation ?? string.Empty).Split('\n').Select(l => l.Trim()).ToList();
        StateEntryBox.Text = ExtractPrefixedLine(docLines, "entry /");
        StateDoBox.Text = ExtractPrefixedLine(docLines, "do /");
        StateExitBox.Text = ExtractPrefixedLine(docLines, "exit /");

        var remainingDoc = new List<string>();
        foreach (var line in docLines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.StartsWith("---", StringComparison.Ordinal))
            {
                var rName = line.Trim('-').Trim();
                _regions.Add(string.IsNullOrWhiteSpace(rName) ? $"Region {_regions.Count + 1}" : rName);
            }
            else if (line.StartsWith("inPin:", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("outPin:", StringComparison.OrdinalIgnoreCase))
            {
                _pins.Add(line);
            }
            else
            {
                remainingDoc.Add(line);
            }
        }

        ElementDocBox.Text = string.Join('\n', remainingDoc);
        RefreshRegionsList();
        RefreshPinsList();

        var visValues = Enum.GetValues<VisibilityKind>();
        AttrVisBox.ItemsSource = visValues;
        AttrVisBox.SelectedItem = VisibilityKind.Private;

        OpVisBox.ItemsSource = visValues;
        OpVisBox.SelectedItem = VisibilityKind.Public;

        var attrTypes = ModelTypeCatalog.GetAvailableTypes(_project, includeVoid: false);
        AttrTypeBox.ItemsSource = attrTypes;
        AttrTypeBox.SelectedItem = attrTypes.FirstOrDefault() ?? "string";

        var retTypes = ModelTypeCatalog.GetAvailableTypes(_project, includeVoid: true);
        OpReturnTypeBox.ItemsSource = retTypes;
        OpReturnTypeBox.SelectedItem = "void";

        ParamTypeBox.ItemsSource = attrTypes;
        ParamTypeBox.SelectedItem = attrTypes.FirstOrDefault() ?? "int";

        RefreshLists();
    }

    private static string ExtractPrefixedLine(List<string> lines, string prefix)
    {
        var match = lines.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (match is null) return string.Empty;
        lines.Remove(match);
        return match[prefix.Length..].Trim();
    }

    private void RefreshRegionsList()
    {
        RegionsList.ItemsSource = _regions.ToList();
    }

    private void RefreshPinsList()
    {
        PinsList.ItemsSource = _pins.ToList();
    }

    private void OnAddPinClick(object? sender, RoutedEventArgs e)
    {
        var name = string.IsNullOrWhiteSpace(PinNameBox.Text) ? "pin" : PinNameBox.Text.Trim();
        var isOut = PinDirectionBox.SelectedIndex == 1;
        _pins.Add(isOut ? $"outPin: {name}" : $"inPin: {name}");
        PinNameBox.Text = string.Empty;
        RefreshPinsList();
    }

    private void OnRemovePinClick(object? sender, RoutedEventArgs e)
    {
        var idx = PinsList.SelectedIndex;
        if (idx < 0 || idx >= _pins.Count) return;
        _pins.RemoveAt(idx);
        RefreshPinsList();
    }

    private void OnAddRegionClick(object? sender, RoutedEventArgs e)
    {
        var regName = string.IsNullOrWhiteSpace(RegionNameBox.Text)
            ? $"Region {_regions.Count + 1}"
            : RegionNameBox.Text.Trim();
        _regions.Add(regName);
        RegionNameBox.Text = string.Empty;
        RefreshRegionsList();
    }

    private void OnRemoveRegionClick(object? sender, RoutedEventArgs e)
    {
        var idx = RegionsList.SelectedIndex;
        if (idx < 0 || idx >= _regions.Count) return;
        _regions.RemoveAt(idx);
        RefreshRegionsList();
    }

    private void RefreshLists()
    {
        AttributesList.ItemsSource = _element.Attributes
            .Select(a => $"{(a.IsStatic ? "[static] " : string.Empty)}{a.FormatSignature()}")
            .ToList();

        OperationsList.ItemsSource = _element.Operations
            .Select(o => $"{(o.IsStatic ? "[static] " : string.Empty)}{o.FormatSignature()}")
            .ToList();
    }

    private void OnAddAttributeClick(object? sender, RoutedEventArgs e)
    {
        var name = AttrNameBox.Text?.Trim() ?? string.Empty;
        var typeName = (AttrTypeBox.SelectedItem as string ?? AttrTypeBox.Text)?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!ModelTypeCatalog.IsValidType(_project, typeName, allowVoid: false, allowEmpty: false)) return;

        var vis = AttrVisBox.SelectedItem is VisibilityKind v ? v : VisibilityKind.Private;
        var isStatic = AttrStaticCheck.IsChecked == true;

        var attr = new ModelAttribute
        {
            Name = name,
            TypeName = typeName,
            Visibility = vis,
            IsStatic = isStatic
        };

        _commands.Execute(new AddAttributeCommand(_element, attr));
        AttrNameBox.Text = string.Empty;
        AttrStaticCheck.IsChecked = false;
        RefreshLists();
        _onChanged();
    }

    private void OnRemoveAttributeClick(object? sender, RoutedEventArgs e)
    {
        var idx = AttributesList.SelectedIndex;
        if (idx < 0 || idx >= _element.Attributes.Count) return;
        _commands.Execute(new RemoveAttributeCommand(_element, _element.Attributes[idx]));
        RefreshLists();
        _onChanged();
    }

    private void OnAttributeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var idx = AttributesList.SelectedIndex;
        if (idx < 0 || idx >= _element.Attributes.Count) return;
        var attr = _element.Attributes[idx];
        AttrNameBox.Text = attr.Name;
        AttrTypeBox.SelectedItem = attr.TypeName;
        AttrVisBox.SelectedItem = attr.Visibility;
        AttrStaticCheck.IsChecked = attr.IsStatic;
    }

    private void OnAddParameterClick(object? sender, RoutedEventArgs e)
    {
        var selOpIdx = OperationsList.SelectedIndex;
        if (selOpIdx < 0 || selOpIdx >= _element.Operations.Count) return;

        var pName = ParamNameBox.Text?.Trim() ?? string.Empty;
        var pType = (ParamTypeBox.SelectedItem as string ?? ParamTypeBox.Text)?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(pName)) return;
        if (!ModelTypeCatalog.IsValidType(_project, pType, allowVoid: false, allowEmpty: false)) return;

        var targetOp = _element.Operations[selOpIdx];
        _commands.Execute(new RelayCommand("Add Method Parameter",
            () => targetOp.Parameters.Add(new ModelParameter { Name = pName, TypeName = pType }),
            () =>
            {
                if (targetOp.Parameters.Count > 0)
                    targetOp.Parameters.RemoveAt(targetOp.Parameters.Count - 1);
            }));

        ParamNameBox.Text = string.Empty;
        RefreshLists();
        OperationsList.SelectedIndex = selOpIdx;
        _onChanged();
    }

    private void OnAddOperationClick(object? sender, RoutedEventArgs e)
    {
        var name = OpNameBox.Text?.Trim() ?? string.Empty;
        var retType = (OpReturnTypeBox.SelectedItem as string ?? OpReturnTypeBox.Text)?.Trim() ?? "void";
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!ModelTypeCatalog.IsValidType(_project, retType, allowVoid: true, allowEmpty: false)) return;

        var vis = OpVisBox.SelectedItem is VisibilityKind v ? v : VisibilityKind.Public;
        var isStatic = OpStaticCheck.IsChecked == true;

        var op = new ModelOperation
        {
            Name = name,
            ReturnType = retType,
            Visibility = vis,
            IsStatic = isStatic
        };

        _commands.Execute(new AddOperationCommand(_element, op));
        OpNameBox.Text = string.Empty;
        OpStaticCheck.IsChecked = false;
        RefreshLists();
        _onChanged();
    }

    private void OnRemoveOperationClick(object? sender, RoutedEventArgs e)
    {
        var idx = OperationsList.SelectedIndex;
        if (idx < 0 || idx >= _element.Operations.Count) return;
        _commands.Execute(new RemoveOperationCommand(_element, _element.Operations[idx]));
        RefreshLists();
        _onChanged();
    }

    private void CommitGeneralChanges()
    {
        if (_committed) return;
        _committed = true;

        var nextName = ElementNameBox.Text?.Trim();
        var nextStereo = ElementStereoBox.Text?.Trim() ?? string.Empty;
        var nextAbstract = ElementAbstractCheck.IsChecked == true;

        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(StateEntryBox.Text))
            lines.Add($"entry / {StateEntryBox.Text.Trim()}");
        if (!string.IsNullOrWhiteSpace(StateDoBox.Text))
            lines.Add($"do / {StateDoBox.Text.Trim()}");
        if (!string.IsNullOrWhiteSpace(StateExitBox.Text))
            lines.Add($"exit / {StateExitBox.Text.Trim()}");

        var baseDoc = (ElementDocBox.Text ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(baseDoc))
            lines.Add(baseDoc);

        foreach (var reg in _regions)
            lines.Add($"--- {reg}");

        foreach (var pin in _pins)
            lines.Add(pin);

        var nextDoc = string.Join('\n', lines);

        var cmds = new List<IModelCommand>();
        if (!string.IsNullOrWhiteSpace(nextName) && nextName != _element.Name)
            cmds.Add(new RenameElementCommand(_element, nextName));

        if (nextStereo != _element.Stereotype || nextAbstract != _element.IsAbstract || nextDoc != _element.Documentation)
        {
            var prevStereo = _element.Stereotype;
            var prevAbstract = _element.IsAbstract;
            var prevDoc = _element.Documentation;
            cmds.Add(new RelayCommand("Edit Element Metadata",
                () =>
                {
                    _element.Stereotype = nextStereo;
                    _element.IsAbstract = nextAbstract;
                    _element.Documentation = nextDoc;
                },
                () =>
                {
                    _element.Stereotype = prevStereo;
                    _element.IsAbstract = prevAbstract;
                    _element.Documentation = prevDoc;
                }));
        }

        if (_node is not null)
        {
            var preferredH = Controls.DiagramCanvas.ComputePreferredClassifierHeight(_element, _node.Style);
            if (preferredH > _node.Height)
                cmds.Add(new ResizeNodeCommand(_node, _node.Width, preferredH));
        }

        if (cmds.Count == 1)
            _commands.Execute(cmds[0]);
        else if (cmds.Count > 1)
            _commands.Execute(new CompositeCommand("Edit Element", cmds));

        _onChanged();
    }

    private sealed class RelayCommand(string description, Action executeAction, Action undoAction) : IModelCommand
    {
        public string Description => description;
        public void Execute() => executeAction();
        public void Undo() => undoAction();
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        CommitGeneralChanges();
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        _committed = true;
        Close();
    }
}