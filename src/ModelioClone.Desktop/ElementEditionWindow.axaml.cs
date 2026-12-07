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
        ElementDocBox.Text = element.Documentation;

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
        var nextDoc = ElementDocBox.Text ?? string.Empty;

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

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CommitGeneralChanges();
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        CommitGeneralChanges();
        base.OnClosing(e);
    }
}