using System.Xml.Linq;
using ModelioClone.Core.Model;
using ModelioClone.Core.Project;

namespace ModelioClone.Services.Exchange;

public sealed class XmiService
{
    private static readonly XNamespace Xmi = "http://www.omg.org/spec/XMI/20131001";
    private static readonly XNamespace Uml = "http://www.omg.org/spec/UML/20131001";

    public void Export(ProjectModel project, string filePath)
    {
        var modelNode = new XElement(Uml + "Model",
            new XAttribute(Xmi + "id", project.RootPackage.Id),
            new XAttribute("name", project.RootPackage.Name));

        foreach (var child in project.RootPackage.Children)
            modelNode.Add(SerializeElement(project, child));

        foreach (var rel in project.Relations.Where(r => r.RelationType is not ("uml:Generalization" or "uml:Realization")))
        {
            var relXml = new XElement("packagedElement",
                new XAttribute(Xmi + "type", rel.RelationType),
                new XAttribute(Xmi + "id", rel.Id),
                new XAttribute("name", rel.Name),
                new XAttribute("source", rel.SourceId),
                new XAttribute("target", rel.TargetId),
                new XAttribute("navigability", rel.Navigability.ToString()));

            if (!string.IsNullOrWhiteSpace(rel.Stereotype))
                relXml.Add(new XAttribute("stereotype", rel.Stereotype));

            relXml.Add(new XElement("ownedEnd",
                new XAttribute(Xmi + "id", $"{rel.Id}_src"),
                new XAttribute("type", rel.SourceId),
                new XAttribute("name", rel.SourceRole),
                new XAttribute("visibility", rel.SourceVisibility.ToString().ToLowerInvariant()),
                new XAttribute("multiplicity", rel.SourceMultiplicity)));

            relXml.Add(new XElement("ownedEnd",
                new XAttribute(Xmi + "id", $"{rel.Id}_dst"),
                new XAttribute("type", rel.TargetId),
                new XAttribute("name", rel.TargetRole),
                new XAttribute("visibility", rel.TargetVisibility.ToString().ToLowerInvariant()),
                new XAttribute("multiplicity", rel.TargetMultiplicity)));

            modelNode.Add(relXml);
        }

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement(Xmi + "XMI",
                new XAttribute(XNamespace.Xmlns + "xmi", Xmi),
                new XAttribute(XNamespace.Xmlns + "uml", Uml),
                modelNode));

        doc.Save(filePath);
    }

    public ProjectModel Import(string filePath)
    {
        var doc = XDocument.Load(filePath);
        var root = doc.Root ?? throw new InvalidDataException("Empty XMI document.");

        var modelNode = string.Equals(root.Name.LocalName, "Model", StringComparison.OrdinalIgnoreCase)
            ? root
            : root.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, "Model", StringComparison.OrdinalIgnoreCase))
              ?? throw new InvalidDataException("Missing UML Model element in XMI.");

        var project = new ProjectModel
        {
            Name = modelNode.Attribute("name")?.Value ?? Path.GetFileNameWithoutExtension(filePath)
        };
        project.RootPackage.Name = project.Name;

        var idMap = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var pendingRelations = new List<PendingRelation>();

        foreach (var node in modelNode.Elements().Where(e => e.Name.LocalName is "packagedElement" or "ownedMember"))
            ParsePackagedElement(node, project.RootPackage, idMap, pendingRelations);

        foreach (var pr in pendingRelations)
        {
            if (idMap.TryGetValue(pr.SourceRawId, out var srcId) && idMap.TryGetValue(pr.TargetRawId, out var dstId))
            {
                project.Relations.Add(new ModelRelation
                {
                    RelationType = pr.RelationType,
                    Name = pr.Name,
                    Stereotype = pr.Stereotype,
                    SourceId = srcId,
                    TargetId = dstId,
                    SourceRole = pr.SourceRole,
                    TargetRole = pr.TargetRole,
                    SourceVisibility = pr.SourceVisibility,
                    TargetVisibility = pr.TargetVisibility,
                    SourceMultiplicity = pr.SourceMultiplicity,
                    TargetMultiplicity = pr.TargetMultiplicity,
                    Navigability = pr.Navigability
                });
            }
        }

        return project;
    }

    private static XElement SerializeElement(ProjectModel project, ModelElement elem)
    {
        var xml = new XElement("packagedElement",
            new XAttribute(Xmi + "type", elem.ElementType),
            new XAttribute(Xmi + "id", elem.Id),
            new XAttribute("name", elem.Name),
            new XAttribute("visibility", elem.Visibility.ToString().ToLowerInvariant()));

        if (elem.IsAbstract)
            xml.Add(new XAttribute("isAbstract", "true"));
        if (!string.IsNullOrWhiteSpace(elem.Stereotype))
            xml.Add(new XAttribute("stereotype", elem.Stereotype));
        if (!string.IsNullOrWhiteSpace(elem.Documentation))
            xml.Add(new XElement("ownedComment", new XElement("body", elem.Documentation)));

        foreach (var attr in elem.Attributes)
        {
            var attrXml = new XElement("ownedAttribute",
                new XAttribute(Xmi + "id", attr.Id),
                new XAttribute("name", attr.Name),
                new XAttribute("type", attr.TypeName),
                new XAttribute("visibility", attr.Visibility.ToString().ToLowerInvariant()));
            if (!string.IsNullOrWhiteSpace(attr.Multiplicity))
                attrXml.Add(new XAttribute("multiplicity", attr.Multiplicity));
            if (attr.IsStatic)
                attrXml.Add(new XAttribute("isStatic", "true"));
            xml.Add(attrXml);
        }

        foreach (var op in elem.Operations)
        {
            var opXml = new XElement("ownedOperation",
                new XAttribute(Xmi + "id", op.Id),
                new XAttribute("name", op.Name),
                new XAttribute("visibility", op.Visibility.ToString().ToLowerInvariant()));
            if (op.IsStatic)
                opXml.Add(new XAttribute("isStatic", "true"));
            if (op.IsAbstract)
                opXml.Add(new XAttribute("isAbstract", "true"));

            foreach (var p in op.Parameters)
            {
                opXml.Add(new XElement("ownedParameter",
                    new XAttribute("name", p.Name),
                    new XAttribute("type", p.TypeName),
                    new XAttribute("direction", "in")));
            }

            opXml.Add(new XElement("ownedParameter",
                new XAttribute("name", "return"),
                new XAttribute("type", op.ReturnType),
                new XAttribute("direction", "return")));

            xml.Add(opXml);
        }

        foreach (var rel in project.Relations.Where(r => r.SourceId == elem.Id && r.RelationType == "uml:Generalization"))
        {
            xml.Add(new XElement("generalization",
                new XAttribute(Xmi + "id", rel.Id),
                new XAttribute("general", rel.TargetId)));
        }

        foreach (var rel in project.Relations.Where(r => r.SourceId == elem.Id && r.RelationType == "uml:Realization"))
        {
            xml.Add(new XElement("interfaceRealization",
                new XAttribute(Xmi + "id", rel.Id),
                new XAttribute("contract", rel.TargetId)));
        }

        foreach (var child in elem.Children)
            xml.Add(SerializeElement(project, child));

        return xml;
    }

    private static void ParsePackagedElement(
        XElement node,
        ModelElement parent,
        Dictionary<string, Guid> idMap,
        List<PendingRelation> pendingRelations)
    {
        var type = GetAttrByLocalName(node, "type") ?? "uml:Class";
        var rawId = GetAttrByLocalName(node, "id") ?? Guid.NewGuid().ToString();
        var name = node.Attribute("name")?.Value ?? "Unnamed";

        var ownedEnds = node.Elements().Where(e => e.Name.LocalName == "ownedEnd").ToList();
        var srcAttr = node.Attribute("source")?.Value ?? node.Attribute("client")?.Value;
        var dstAttr = node.Attribute("target")?.Value ?? node.Attribute("supplier")?.Value;

        if ((srcAttr is not null && dstAttr is not null) || ownedEnds.Count >= 2)
        {
            var srcId = srcAttr ?? ownedEnds[0].Attribute("type")?.Value ?? string.Empty;
            var dstId = dstAttr ?? ownedEnds[1].Attribute("type")?.Value ?? string.Empty;
            if (!string.IsNullOrEmpty(srcId) && !string.IsNullOrEmpty(dstId))
            {
                var nav = Enum.TryParse<NavigabilityKind>(node.Attribute("navigability")?.Value, true, out var parsedNav)
                    ? parsedNav
                    : NavigabilityKind.SourceToTarget;

                pendingRelations.Add(new PendingRelation(
                    type,
                    name == "Unnamed" ? string.Empty : name,
                    node.Attribute("stereotype")?.Value ?? string.Empty,
                    srcId,
                    dstId,
                    ownedEnds.Count >= 1 ? ownedEnds[0].Attribute("name")?.Value ?? string.Empty : string.Empty,
                    ownedEnds.Count >= 2 ? ownedEnds[1].Attribute("name")?.Value ?? string.Empty : string.Empty,
                    ownedEnds.Count >= 1 ? ParseVisibility(ownedEnds[0].Attribute("visibility")?.Value, VisibilityKind.Public) : VisibilityKind.Public,
                    ownedEnds.Count >= 2 ? ParseVisibility(ownedEnds[1].Attribute("visibility")?.Value, VisibilityKind.Public) : VisibilityKind.Public,
                    ownedEnds.Count >= 1 ? ReadMultiplicity(ownedEnds[0]) : string.Empty,
                    ownedEnds.Count >= 2 ? ReadMultiplicity(ownedEnds[1]) : string.Empty,
                    nav));
            }
            return;
        }

        var commentBody = node.Elements().FirstOrDefault(e => e.Name.LocalName == "ownedComment")?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "body")?.Value ?? string.Empty;

        var elem = new ModelElement
        {
            Name = name,
            ElementType = type,
            Stereotype = node.Attribute("stereotype")?.Value ?? string.Empty,
            Documentation = commentBody,
            Visibility = ParseVisibility(node.Attribute("visibility")?.Value, VisibilityKind.Public),
            IsAbstract = string.Equals(node.Attribute("isAbstract")?.Value, "true", StringComparison.OrdinalIgnoreCase),
            ParentId = parent.Id
        };
        idMap[rawId] = elem.Id;

        foreach (var attrXml in node.Elements().Where(e => e.Name.LocalName == "ownedAttribute"))
        {
            elem.Attributes.Add(new ModelAttribute
            {
                Name = attrXml.Attribute("name")?.Value ?? "attr",
                TypeName = attrXml.Attribute("type")?.Value ?? "string",
                Visibility = ParseVisibility(attrXml.Attribute("visibility")?.Value, VisibilityKind.Private),
                Multiplicity = ReadMultiplicity(attrXml),
                IsStatic = string.Equals(attrXml.Attribute("isStatic")?.Value, "true", StringComparison.OrdinalIgnoreCase)
            });
        }

        foreach (var opXml in node.Elements().Where(e => e.Name.LocalName == "ownedOperation"))
        {
            var parameters = new List<ModelParameter>();
            var returnType = opXml.Attribute("returnType")?.Value ?? "void";

            foreach (var p in opXml.Elements().Where(e => e.Name.LocalName == "ownedParameter"))
            {
                var dir = p.Attribute("direction")?.Value;
                var pType = p.Attribute("type")?.Value ?? "object";
                if (string.Equals(dir, "return", StringComparison.OrdinalIgnoreCase))
                    returnType = pType;
                else
                    parameters.Add(new ModelParameter { Name = p.Attribute("name")?.Value ?? "arg", TypeName = pType });
            }

            elem.Operations.Add(new ModelOperation
            {
                Name = opXml.Attribute("name")?.Value ?? "op",
                ReturnType = returnType,
                Visibility = ParseVisibility(opXml.Attribute("visibility")?.Value, VisibilityKind.Public),
                IsStatic = string.Equals(opXml.Attribute("isStatic")?.Value, "true", StringComparison.OrdinalIgnoreCase),
                IsAbstract = string.Equals(opXml.Attribute("isAbstract")?.Value, "true", StringComparison.OrdinalIgnoreCase),
                Parameters = parameters
            });
        }

        foreach (var gen in node.Elements().Where(e => e.Name.LocalName == "generalization"))
        {
            var target = gen.Attribute("general")?.Value;
            if (!string.IsNullOrEmpty(target))
                pendingRelations.Add(new PendingRelation("uml:Generalization", string.Empty, string.Empty, rawId, target, string.Empty, string.Empty, VisibilityKind.Public, VisibilityKind.Public, string.Empty, string.Empty, NavigabilityKind.SourceToTarget));
        }

        foreach (var real in node.Elements().Where(e => e.Name.LocalName == "interfaceRealization"))
        {
            var target = real.Attribute("contract")?.Value ?? real.Attribute("supplier")?.Value;
            if (!string.IsNullOrEmpty(target))
                pendingRelations.Add(new PendingRelation("uml:Realization", string.Empty, string.Empty, rawId, target, string.Empty, string.Empty, VisibilityKind.Public, VisibilityKind.Public, string.Empty, string.Empty, NavigabilityKind.SourceToTarget));
        }

        parent.Children.Add(elem);

        foreach (var child in node.Elements().Where(e => e.Name.LocalName is "packagedElement" or "ownedMember"))
            ParsePackagedElement(child, elem, idMap, pendingRelations);
    }

    private static string? GetAttrByLocalName(XElement elem, string localName) =>
        elem.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase))?.Value;

    private static string ReadMultiplicity(XElement elem)
    {
        var direct = elem.Attribute("multiplicity")?.Value;
        if (!string.IsNullOrWhiteSpace(direct)) return direct;
        var lower = elem.Elements().FirstOrDefault(e => e.Name.LocalName == "lowerValue")?.Attribute("value")?.Value;
        var upper = elem.Elements().FirstOrDefault(e => e.Name.LocalName == "upperValue")?.Attribute("value")?.Value;
        if (lower is null && upper is null) return string.Empty;
        return lower == upper ? (lower ?? string.Empty) : $"{lower ?? "0"}..{upper ?? "*"}";
    }

    private static VisibilityKind ParseVisibility(string? value, VisibilityKind fallback) => value?.ToLowerInvariant() switch
    {
        "public" => VisibilityKind.Public,
        "protected" => VisibilityKind.Protected,
        "package" => VisibilityKind.Package,
        "private" => VisibilityKind.Private,
        _ => fallback
    };

    private sealed record PendingRelation(
        string RelationType,
        string Name,
        string Stereotype,
        string SourceRawId,
        string TargetRawId,
        string SourceRole,
        string TargetRole,
        VisibilityKind SourceVisibility,
        VisibilityKind TargetVisibility,
        string SourceMultiplicity,
        string TargetMultiplicity,
        NavigabilityKind Navigability);
}