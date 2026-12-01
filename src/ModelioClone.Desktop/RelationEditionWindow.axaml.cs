using Avalonia.Controls;
using Avalonia.Interactivity;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Project;

namespace ModelioClone.Desktop;

public partial class RelationEditionWindow : Window
{
    private enum EditorMode
    {
        Association,
        Flow,
        Message,
        Transition,
        Generic
    }

    private static readonly string[] AssocTypes = ["Association", "Aggregation", "Composition"];
    private static readonly string[] MultChoices = ["", "0", "1", "2", "3", "*"];

    private readonly ModelRelation _relation;
    private readonly DiagramEdge _edge;
    private readonly CommandManager _commands;
    private readonly Action _onChanged;
    private readonly EditorMode _mode;
    private bool _committed;

    public RelationEditionWindow()
    {
        InitializeComponent();
        _relation = new ModelRelation();
        _edge = new DiagramEdge();
        _commands = new CommandManager();
        _onChanged = () => { };
        _mode = EditorMode.Generic;
    }

    public RelationEditionWindow(
        ProjectModel project,
        ModelRelation relation,
        DiagramEdge edge,
        CommandManager commands,
        Action onChanged)
    {
        InitializeComponent();
        _relation = relation;
        _edge = edge;
        _commands = commands;
        _onChanged = onChanged;

        var srcElem = project.FindElement(relation.SourceId);
        var dstElem = project.FindElement(relation.TargetId);
        var srcName = srcElem?.Name ?? "<null>";
        var dstName = dstElem?.Name ?? "<null>";

        _mode = relation.RelationType switch
        {
            "uml:Association" or "uml:Aggregation" or "uml:Composition" => EditorMode.Association,
            "uml:ControlFlow" or "uml:ObjectFlow" => EditorMode.Flow,
            "uml:Message" or "uml:AsyncMessage" or "uml:ReturnMessage"
                or "uml:CreateMessage" or "uml:DestroyMessage" or "uml:SelfMessage" => EditorMode.Message,
            "uml:Transition" => EditorMode.Transition,
            _ => EditorMode.Generic
        };

        var shortType = relation.RelationType.Contains(':')
            ? relation.RelationType.Split(':')[1]
            : relation.RelationType;

        HeaderIcon.IconKey = relation.RelationType;
        SideIcon.IconKey = relation.RelationType;
        PropDocBox.Text = relation.Documentation;
        ClearBendpointsBtn.IsVisible = _mode != EditorMode.Message && edge.Waypoints.Count > 0;

        switch (_mode)
        {
            case EditorMode.Association:
                HeaderTitleText.Text = string.IsNullOrWhiteSpace(relation.Name) ? "Edition" : $"Edition of {relation.Name}";
                HeaderSubtitleText.Text = "Association End";
                SideLabelText.Text = "UML - AssociationEnd";
                AssociationPanel.IsVisible = true;
                InitAssociationFields(srcElem, dstElem, srcName, dstName);
                break;

            case EditorMode.Flow:
                HeaderTitleText.Text = $"Edition of {(string.IsNullOrWhiteSpace(relation.Name) ? shortType : relation.Name)}";
                HeaderSubtitleText.Text = shortType;
                SideLabelText.Text = $"UML - {shortType}";
                SingleTablePanel.IsVisible = true;
                FlowRowsPanel.IsVisible = true;
                FlowNameBox.Text = relation.Name;
                FlowTargetIcon.IconKey = dstElem?.ElementType ?? "uml:Action";
                FlowTargetText.Text = dstName;
                FlowGuardBox.Text = relation.Guard;
                FlowWeightBox.Text = string.IsNullOrWhiteSpace(relation.Weight) ? "1" : relation.Weight;
                FlowOrthoCheck.IsChecked = edge.IsOrthogonal;
                break;

            case EditorMode.Message:
                HeaderTitleText.Text = string.IsNullOrWhiteSpace(relation.Name) ? "Edition" : $"Edition of {relation.Name}";
                HeaderSubtitleText.Text = shortType;
                SideLabelText.Text = $"UML - {shortType}";
                SingleTablePanel.IsVisible = true;
                MessageRowsPanel.IsVisible = true;
                MsgNameBox.Text = relation.Name;
                MsgTargetIcon.IconKey = dstElem?.ElementType ?? "uml:Lifeline";
                MsgTargetText.Text = dstName;
                MsgArgBox.Text = relation.Argument;
                MsgStereoBox.Text = relation.Stereotype;
                break;

            case EditorMode.Transition:
                HeaderTitleText.Text = $"Edition of {(string.IsNullOrWhiteSpace(relation.Name) ? "Transition" : relation.Name)}";
                HeaderSubtitleText.Text = "Transition";
                SideLabelText.Text = "UML - Transition";
                SingleTablePanel.IsVisible = true;
                TransitionRowsPanel.IsVisible = true;
                TransNameBox.Text = relation.Name;
                TransEventBox.Text = relation.ReceivedEvent;
                TransGuardBox.Text = relation.Guard;
                TransActionBox.Text = relation.ActionExpression;
                TransSentBox.Text = relation.SentSignal;
                TransPostBox.Text = relation.PostCondition;
                TransOrthoCheck.IsChecked = edge.IsOrthogonal;
                break;

            default:
                HeaderTitleText.Text = $"Edition of {(string.IsNullOrWhiteSpace(relation.Name) ? shortType : relation.Name)}";
                HeaderSubtitleText.Text = shortType;
                SideLabelText.Text = $"UML - {shortType}";
                SingleTablePanel.IsVisible = true;
                GenericRowsPanel.IsVisible = true;
                GenNameBox.Text = relation.Name;
                GenTargetIcon.IconKey = dstElem?.ElementType ?? "uml:Class";
                GenTargetText.Text = dstName;
                GenStereoBox.Text = relation.Stereotype;
                GenOrthoCheck.IsChecked = edge.IsOrthogonal;
                break;
        }
    }

    private void InitAssociationFields(ModelElement? srcElem, ModelElement? dstElem, string srcName, string dstName)
    {
        AssocFromHeader.Text = $"From: {srcName}";
        AssocToHeader.Text = $"To: {dstName}";
        AssocNameBox.Text = _relation.Name;

        AssocSrcNavCheck.IsChecked = _relation.Navigability is NavigabilityKind.TargetToSource or NavigabilityKind.Bidirectional;
        AssocDstNavCheck.IsChecked = _relation.Navigability is NavigabilityKind.SourceToTarget or NavigabilityKind.Bidirectional;

        AssocSrcRoleBox.Text = _relation.SourceRole;
        AssocDstRoleBox.Text = _relation.TargetRole;

        AssocSrcTargetIcon.IconKey = srcElem?.ElementType ?? "uml:Class";
        AssocSrcTargetText.Text = srcName;
        AssocDstTargetIcon.IconKey = dstElem?.ElementType ?? "uml:Class";
        AssocDstTargetText.Text = dstName;

        AssocTypeBox.ItemsSource = AssocTypes;
        AssocTypeBox.SelectedItem = _relation.RelationType switch
        {
            "uml:Aggregation" => "Aggregation",
            "uml:Composition" => "Composition",
            _ => "Association"
        };

        var (sMin, sMax) = SplitMultiplicity(_relation.SourceMultiplicity);
        var (dMin, dMax) = SplitMultiplicity(_relation.TargetMultiplicity);

        AssocSrcMinBox.ItemsSource = BuildMultList(sMin);
        AssocSrcMinBox.SelectedItem = sMin;
        AssocSrcMaxBox.ItemsSource = BuildMultList(sMax);
        AssocSrcMaxBox.SelectedItem = sMax;

        AssocDstMinBox.ItemsSource = BuildMultList(dMin);
        AssocDstMinBox.SelectedItem = dMin;
        AssocDstMaxBox.ItemsSource = BuildMultList(dMax);
        AssocDstMaxBox.SelectedItem = dMax;

        var visValues = Enum.GetValues<VisibilityKind>();
        AssocSrcVisBox.ItemsSource = visValues;
        AssocSrcVisBox.SelectedItem = _relation.SourceVisibility;
        AssocDstVisBox.ItemsSource = visValues;
        AssocDstVisBox.SelectedItem = _relation.TargetVisibility;

        AssocOrthoCheck.IsChecked = _edge.IsOrthogonal;
    }

    private static List<string> BuildMultList(string current)
    {
        var list = MultChoices.ToList();
        if (!string.IsNullOrEmpty(current) && !list.Contains(current))
            list.Add(current);
        return list;
    }

    private static (string Min, string Max) SplitMultiplicity(string mult)
    {
        var trimmed = (mult ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return ("", "");
        if (trimmed.Contains(".."))
        {
            var parts = trimmed.Split("..", 2);
            return (parts[0].Trim(), parts[1].Trim());
        }
        return trimmed == "*" ? ("", "*") : (trimmed, trimmed);
    }

    private static string FormatMultiplicity(string? min, string? max)
    {
        var a = (min ?? string.Empty).Trim();
        var b = (max ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b)) return string.Empty;
        if (string.IsNullOrEmpty(a)) return b;
        if (string.IsNullOrEmpty(b)) return a;
        return a == b ? a : $"{a}..{b}";
    }

    private void CommitChanges()
    {
        if (_committed) return;
        _committed = true;

        var prev = RelationDetailsSnapshot.From(_relation);
        var doc = PropDocBox.Text ?? string.Empty;
        bool nextOrtho = _edge.IsOrthogonal;
        RelationDetailsSnapshot next;

        switch (_mode)
        {
            case EditorMode.Association:
                var srcNav = AssocSrcNavCheck.IsChecked == true;
                var dstNav = AssocDstNavCheck.IsChecked == true;
                var nav = (srcNav, dstNav) switch
                {
                    (true, true) => NavigabilityKind.Bidirectional,
                    (false, true) => NavigabilityKind.SourceToTarget,
                    (true, false) => NavigabilityKind.TargetToSource,
                    _ => NavigabilityKind.None
                };
                var relType = (AssocTypeBox.SelectedItem as string) switch
                {
                    "Aggregation" => "uml:Aggregation",
                    "Composition" => "uml:Composition",
                    _ => "uml:Association"
                };
                var srcMult = FormatMultiplicity(AssocSrcMinBox.SelectedItem as string, AssocSrcMaxBox.SelectedItem as string);
                var dstMult = FormatMultiplicity(AssocDstMinBox.SelectedItem as string, AssocDstMaxBox.SelectedItem as string);
                var srcVis = AssocSrcVisBox.SelectedItem is VisibilityKind sv ? sv : _relation.SourceVisibility;
                var dstVis = AssocDstVisBox.SelectedItem is VisibilityKind dv ? dv : _relation.TargetVisibility;
                nextOrtho = AssocOrthoCheck.IsChecked == true;

                next = prev with
                {
                    Name = AssocNameBox.Text?.Trim() ?? string.Empty,
                    RelationType = relType,
                    SourceRole = AssocSrcRoleBox.Text?.Trim() ?? string.Empty,
                    SourceMultiplicity = srcMult,
                    SourceVisibility = srcVis,
                    TargetRole = AssocDstRoleBox.Text?.Trim() ?? string.Empty,
                    TargetMultiplicity = dstMult,
                    TargetVisibility = dstVis,
                    Navigability = nav,
                    Documentation = doc
                };
                break;

            case EditorMode.Flow:
                nextOrtho = FlowOrthoCheck.IsChecked == true;
                next = prev with
                {
                    Name = FlowNameBox.Text?.Trim() ?? string.Empty,
                    Guard = FlowGuardBox.Text?.Trim() ?? string.Empty,
                    Weight = string.IsNullOrWhiteSpace(FlowWeightBox.Text) ? "1" : FlowWeightBox.Text.Trim(),
                    Documentation = doc
                };
                break;

            case EditorMode.Message:
                next = prev with
                {
                    Name = MsgNameBox.Text?.Trim() ?? string.Empty,
                    Argument = MsgArgBox.Text?.Trim() ?? string.Empty,
                    Stereotype = MsgStereoBox.Text?.Trim() ?? string.Empty,
                    Documentation = doc
                };
                break;

            case EditorMode.Transition:
                nextOrtho = TransOrthoCheck.IsChecked == true;
                next = prev with
                {
                    Name = TransNameBox.Text?.Trim() ?? string.Empty,
                    ReceivedEvent = TransEventBox.Text?.Trim() ?? string.Empty,
                    Guard = TransGuardBox.Text?.Trim() ?? string.Empty,
                    ActionExpression = TransActionBox.Text?.Trim() ?? string.Empty,
                    SentSignal = TransSentBox.Text?.Trim() ?? string.Empty,
                    PostCondition = TransPostBox.Text?.Trim() ?? string.Empty,
                    Documentation = doc
                };
                break;

            default:
                nextOrtho = GenOrthoCheck.IsChecked == true;
                next = prev with
                {
                    Name = GenNameBox.Text?.Trim() ?? string.Empty,
                    Stereotype = GenStereoBox.Text?.Trim() ?? string.Empty,
                    Documentation = doc
                };
                break;
        }

        var cmds = new List<IModelCommand>();
        if (next != prev)
            cmds.Add(new EditRelationDetailsCommand(_relation, next));
        if (nextOrtho != _edge.IsOrthogonal)
            cmds.Add(new UpdateEdgeRoutingCommand(_edge, nextOrtho, _edge.Waypoints));

        if (cmds.Count == 1)
            _commands.Execute(cmds[0]);
        else if (cmds.Count > 1)
            _commands.Execute(new CompositeCommand("Edit Relation", cmds));

        _onChanged();
    }

    private void OnClearBendpointsClick(object? sender, RoutedEventArgs e)
    {
        if (_edge.Waypoints.Count == 0) return;
        _commands.Execute(new UpdateEdgeRoutingCommand(_edge, _edge.IsOrthogonal, []));
        ClearBendpointsBtn.IsVisible = false;
        _onChanged();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CommitChanges();
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        CommitChanges();
        base.OnClosing(e);
    }
}