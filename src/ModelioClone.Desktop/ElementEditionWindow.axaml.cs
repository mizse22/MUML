using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Desktop.Controls;

namespace ModelioClone.Desktop;

public partial class ElementEditionWindow : Window
{
    private static readonly string[] VisibilitySymbols = ["+", "-", "#", "~"];
    private static readonly string[] FillPalette =
        ["#FFFFFCE8", "#FFFFF3C4", "#FFEDF5FF", "#FFF2FAF2", "#FFFDF2F8", "#FFF3E8FF", "#FFFFFFFF", "#FFF1F5F9"];
    private static readonly string[] StrokePalette =
        ["#FF9C7A2C", "#FF3B73B9", "#FF3E7B3E", "#FF9D174D", "#FF6B21A8", "#FF334155", "#FFDC2626", "#FF0F172A"];

    private readonly ModelElement _element;
    private readonly DiagramNode? _node;
    private readonly CommandManager _commands;
    private readonly Action _onChanged;

    public ElementEditionWindow()
    {
        InitializeComponent();
        _element = new ModelElement();
        _commands = new CommandManager();
        _onChanged = () => { };
    }

    public ElementEditionWindow(ModelElement element, DiagramNode? node, CommandManager commands, Action onChanged)
    {
        InitializeComponent();
        _element = element;
        _node = node;
        _commands = commands;
        _onChanged = onChanged;

        var shortType = _element.ElementType.Contains(':')
            ? _element.ElementType.Split(':')[1]
            : _element.ElementType;

        HeaderIcon.IconKey = _element.ElementType;
        SideIcon.IconKey = _element.ElementType;
        HeaderTitleText.Text = $"Edition of {shortType}";
        HeaderSubtitleText.Text = _element.Name;
        SideLabelText.Text = $"UML - {shortType}";

        PropVisBox.ItemsSource = Enum.GetValues<VisibilityKind>();
        PropVisBox.SelectedItem = _element.Visibility;
        PropNameBox.Text = _element.Name;
        PropAbstractCheck.IsChecked = _element.IsAbstract;
        PropStereoBox.Text = _element.Stereotype;
        PropDocBox.Text = _element.Documentation;

        AttrVisBox.ItemsSource = VisibilitySymbols;
        AttrVisBox.SelectedIndex = 1;
        OpVisBox.ItemsSource = VisibilitySymbols;
        OpVisBox.SelectedIndex = 0;

        var isClassifier = _element.ElementType is "uml:Class" or "uml:Interface" or "uml:Enum" or "uml:DataType";
        AttributesTab.IsVisible = isClassifier;
        OperationsTab.IsVisible = isClassifier;
        SymbolTab.IsVisible = _node is not null;

        BuildColorSwatches();
        RefreshMembers();
        RefreshSymbolFields();
    }

    private void BuildColorSwatches()
    {
        FillSwatchesPanel.Children.Clear();
        foreach (var hex in FillPalette)
        {
            var colorHex = hex;
            var btn = new Button
            {
                Width = 26,
                Height = 22,
                Margin = new Thickness(0, 0, 4, 4),
                Padding = new Thickness(0),
                Background = SolidColorBrush.Parse(colorHex),
                BorderBrush = SolidColorBrush.Parse("#FF94A3B8"),
                BorderThickness = new Thickness(1)
            };
            ToolTip.SetTip(btn, colorHex);
            btn.Click += (_, _) =>
            {
                SymFillBox.Text = colorHex;
                ApplySymbolStyle();
            };
            FillSwatchesPanel.Children.Add(btn);
        }

        StrokeSwatchesPanel.Children.Clear();
        foreach (var hex in StrokePalette)
        {
            var colorHex = hex;
            var btn = new Button
            {
                Width = 26,
                Height = 22,
                Margin = new Thickness(0, 0, 4, 4),
                Padding = new Thickness(0),
                Background = SolidColorBrush.Parse(colorHex),
                BorderBrush = SolidColorBrush.Parse("#FF475569"),
                BorderThickness = new Thickness(1)
            };
            ToolTip.SetTip(btn, colorHex);
            btn.Click += (_, _) =>
            {
                SymStrokeBox.Text = colorHex;
                ApplySymbolStyle();
            };
            StrokeSwatchesPanel.Children.Add(btn);
        }
    }

    private void RefreshMembers()
    {
        AttributesList.ItemsSource = _element.Attributes.Select(a => a.FormatSignature()).ToList();
        OperationsList.ItemsSource = _element.Operations.Select(o => o.FormatSignature()).ToList();
    }

    private void RefreshSymbolFields()
    {
        if (_node is null) return;
        SymFillBox.Text = _node.Style.FillColor;
        SymStrokeBox.Text = _node.Style.StrokeColor;
        SymFontSizeBox.Text = _node.Style.FontSize.ToString("0.#");
        SymShowAttrCheck.IsChecked = _node.Style.ShowAttributes;
        SymShowOpsCheck.IsChecked = _node.Style.ShowOperations;
    }

    private void AdjustClassifierHeight()
    {
        if (_node is null) return;
        if (_element.ElementType is not ("uml:Class" or "uml:Interface" or "uml:Enum" or "uml:DataType")) return;
        var preferred = DiagramCanvas.ComputePreferredClassifierHeight(_element, _node.Style);
        if (preferred > _node.Height)
            _node.Height = preferred;
    }

    private void CommitPropertyChanges()
    {
        var cmds = new List<IModelCommand>();
        var newName = PropNameBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(newName) && newName != _element.Name)
            cmds.Add(new RenameElementCommand(_element, newName));

        var newStereo = PropStereoBox.Text?.Trim() ?? string.Empty;
        var newAbstract = PropAbstractCheck.IsChecked == true;
        var newDoc = PropDocBox.Text ?? string.Empty;

        if (newStereo != _element.Stereotype || newAbstract != _element.IsAbstract || newDoc != _element.Documentation)
            cmds.Add(new UpdateMetadataCommand(_element, newStereo, newAbstract, newDoc));

        if (PropVisBox.SelectedItem is VisibilityKind vis)
            _element.Visibility = vis;

        if (cmds.Count == 1)
            _commands.Execute(cmds[0]);
        else if (cmds.Count > 1)
            _commands.Execute(new CompositeCommand("Edit Properties", cmds));

        AdjustClassifierHeight();
        _onChanged();
    }

    private void OnAttributeSelected(object? sender, SelectionChangedEventArgs e)
    {
        var idx = AttributesList.SelectedIndex;
        if (idx < 0 || idx >= _element.Attributes.Count) return;
        var attr = _element.Attributes[idx];
        AttrVisBox.SelectedIndex = VisibilityToIndex(attr.Visibility);
        AttrNameBox.Text = attr.Name;
        AttrTypeBox.Text = attr.TypeName;
        AttrMultBox.Text = attr.Multiplicity;
        AttrStaticCheck.IsChecked = attr.IsStatic;
    }

    private void OnOperationSelected(object? sender, SelectionChangedEventArgs e)
    {
        var idx = OperationsList.SelectedIndex;
        if (idx < 0 || idx >= _element.Operations.Count) return;
        var op = _element.Operations[idx];
        OpVisBox.SelectedIndex = VisibilityToIndex(op.Visibility);
        OpNameBox.Text = op.Name;
        OpRetBox.Text = op.ReturnType;
        OpParamsBox.Text = op.FormatParameters();
        OpStaticCheck.IsChecked = op.IsStatic;
        OpAbstractCheck.IsChecked = op.IsAbstract;
    }

    private void OnAddAttributeClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AttrNameBox.Text)) return;
        var attr = new ModelAttribute
        {
            Name = AttrNameBox.Text.Trim(),
            TypeName = string.IsNullOrWhiteSpace(AttrTypeBox.Text) ? "string" : AttrTypeBox.Text.Trim(),
            Visibility = IndexToVisibility(AttrVisBox.SelectedIndex),
            Multiplicity = AttrMultBox.Text?.Trim() ?? string.Empty,
            IsStatic = AttrStaticCheck.IsChecked == true
        };
        _commands.Execute(new AddAttributeCommand(_element, attr));
        AttrNameBox.Text = string.Empty;
        AttrMultBox.Text = string.Empty;
        AdjustClassifierHeight();
        RefreshMembers();
        _onChanged();
    }

    private void OnUpdateAttributeClick(object? sender, RoutedEventArgs e)
    {
        var idx = AttributesList.SelectedIndex;
        if (idx < 0 || idx >= _element.Attributes.Count || string.IsNullOrWhiteSpace(AttrNameBox.Text)) return;
        _commands.Execute(new UpdateAttributeCommand(
            _element.Attributes[idx],
            AttrNameBox.Text.Trim(),
            string.IsNullOrWhiteSpace(AttrTypeBox.Text) ? "string" : AttrTypeBox.Text.Trim(),
            IndexToVisibility(AttrVisBox.SelectedIndex),
            AttrMultBox.Text?.Trim() ?? string.Empty,
            AttrStaticCheck.IsChecked == true));
        RefreshMembers();
        _onChanged();
    }

    private void OnRemoveAttributeClick(object? sender, RoutedEventArgs e)
    {
        var idx = AttributesList.SelectedIndex;
        if (idx < 0 || idx >= _element.Attributes.Count) return;
        _commands.Execute(new RemoveAttributeCommand(_element, _element.Attributes[idx]));
        RefreshMembers();
        _onChanged();
    }

    private void OnAddOperationClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(OpNameBox.Text)) return;
        var op = new ModelOperation
        {
            Name = OpNameBox.Text.Trim(),
            ReturnType = string.IsNullOrWhiteSpace(OpRetBox.Text) ? "void" : OpRetBox.Text.Trim(),
            Visibility = IndexToVisibility(OpVisBox.SelectedIndex),
            Parameters = ModelOperation.ParseParameters(OpParamsBox.Text),
            IsStatic = OpStaticCheck.IsChecked == true,
            IsAbstract = OpAbstractCheck.IsChecked == true
        };
        _commands.Execute(new AddOperationCommand(_element, op));
        OpNameBox.Text = string.Empty;
        OpParamsBox.Text = string.Empty;
        AdjustClassifierHeight();
        RefreshMembers();
        _onChanged();
    }

    private void OnUpdateOperationClick(object? sender, RoutedEventArgs e)
    {
        var idx = OperationsList.SelectedIndex;
        if (idx < 0 || idx >= _element.Operations.Count || string.IsNullOrWhiteSpace(OpNameBox.Text)) return;
        _commands.Execute(new UpdateOperationCommand(
            _element.Operations[idx],
            OpNameBox.Text.Trim(),
            string.IsNullOrWhiteSpace(OpRetBox.Text) ? "void" : OpRetBox.Text.Trim(),
            IndexToVisibility(OpVisBox.SelectedIndex),
            ModelOperation.ParseParameters(OpParamsBox.Text),
            OpStaticCheck.IsChecked == true,
            OpAbstractCheck.IsChecked == true));
        RefreshMembers();
        _onChanged();
    }

    private void OnRemoveOperationClick(object? sender, RoutedEventArgs e)
    {
        var idx = OperationsList.SelectedIndex;
        if (idx < 0 || idx >= _element.Operations.Count) return;
        _commands.Execute(new RemoveOperationCommand(_element, _element.Operations[idx]));
        RefreshMembers();
        _onChanged();
    }

    private void OnApplySymbolClick(object? sender, RoutedEventArgs e) => ApplySymbolStyle();

    private void ApplySymbolStyle()
    {
        if (_node is null) return;
        var updated = _node.Style.Clone();
        if (!string.IsNullOrWhiteSpace(SymFillBox.Text)) updated.FillColor = SymFillBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(SymStrokeBox.Text)) updated.StrokeColor = SymStrokeBox.Text.Trim();
        if (double.TryParse(SymFontSizeBox.Text, out var fs) && fs >= 8) updated.FontSize = fs;
        updated.ShowAttributes = SymShowAttrCheck.IsChecked == true;
        updated.ShowOperations = SymShowOpsCheck.IsChecked == true;
        _commands.Execute(new UpdateSymbolStyleCommand(_node, updated));
        _onChanged();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CommitPropertyChanges();
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        CommitPropertyChanges();
        base.OnClosing(e);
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
}