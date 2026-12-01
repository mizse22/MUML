using ModelioClone.Core.Model;

namespace ModelioClone.Core.Commands;

public sealed record RelationDetailsSnapshot(
    string Name,
    string RelationType,
    string Stereotype,
    string SourceRole,
    string SourceMultiplicity,
    VisibilityKind SourceVisibility,
    string TargetRole,
    string TargetMultiplicity,
    VisibilityKind TargetVisibility,
    NavigabilityKind Navigability,
    string Guard,
    string Weight,
    string Argument,
    string ReceivedEvent,
    string ActionExpression,
    string SentSignal,
    string PostCondition,
    string Documentation)
{
    public static RelationDetailsSnapshot From(ModelRelation r) => new(
        r.Name,
        r.RelationType,
        r.Stereotype,
        r.SourceRole,
        r.SourceMultiplicity,
        r.SourceVisibility,
        r.TargetRole,
        r.TargetMultiplicity,
        r.TargetVisibility,
        r.Navigability,
        r.Guard,
        r.Weight,
        r.Argument,
        r.ReceivedEvent,
        r.ActionExpression,
        r.SentSignal,
        r.PostCondition,
        r.Documentation);

    public void ApplyTo(ModelRelation r)
    {
        r.Name = Name;
        r.RelationType = RelationType;
        r.Stereotype = Stereotype;
        r.SourceRole = SourceRole;
        r.SourceMultiplicity = SourceMultiplicity;
        r.SourceVisibility = SourceVisibility;
        r.TargetRole = TargetRole;
        r.TargetMultiplicity = TargetMultiplicity;
        r.TargetVisibility = TargetVisibility;
        r.Navigability = Navigability;
        r.Guard = Guard;
        r.Weight = Weight;
        r.Argument = Argument;
        r.ReceivedEvent = ReceivedEvent;
        r.ActionExpression = ActionExpression;
        r.SentSignal = SentSignal;
        r.PostCondition = PostCondition;
        r.Documentation = Documentation;
    }
}

public sealed class EditRelationDetailsCommand(ModelRelation relation, RelationDetailsSnapshot updated) : IModelCommand
{
    private readonly RelationDetailsSnapshot _previous = RelationDetailsSnapshot.From(relation);

    public string Description => "Edit Relation Properties";

    public void Execute() => updated.ApplyTo(relation);

    public void Undo() => _previous.ApplyTo(relation);
}