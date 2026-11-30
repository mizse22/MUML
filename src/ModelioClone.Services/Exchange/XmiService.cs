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
            modelNode.Add(new XElement("packagedElement",
                new XAttribute(Xmi + "type", rel.RelationType),
                new XAttribute(Xmi + "id", rel.Id),
                new XAttribute("name", rel.Name),
                new XAttribute("source", rel.SourceId),
                new XAttribute("target", rel.TargetId)));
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
        var modelNode = doc.Root?.Element(Uml + "Model")
            ?? throw new InvalidDataException("Missing uml:Model root element.");

        var project = new ProjectModel
        {
            Name = modelNode.Attribute("name")?.Value ?? "ImportedXmiProject"
        };
        project.RootPackage.Name = project.Name;

        var idMap = new Dictionary<string, Guid>();
        var pendingRelations = new List<(string Type, string Name, string Src, string Dst)>();

        foreach (var node in modelNode.Elements("packagedElement"))
            ParsePackagedElement(node, project.RootPackage, idMap, pendingRelations);

        foreach (var (type, name, src, dst) in pendingRelations)
        {
            if (idMap.TryGetValue(src, out var srcId) && idMap.TryGetValue(dst, out var dstId))
            {
                project.Relations.Add(new ModelRelation
                {
                    RelationType = type,
                    Name = name,
                    SourceId = srcId,
                    TargetId = dstId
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
            new XAttribute("name", elem.Name));

        if (elem.IsAbstract)
            xml.Add(new XAttribute("isAbstract", "true"));

        foreach (var attr in elem.Attributes)
        {
            xml.Add(new XElement("ownedAttribute",
                new XAttribute(Xmi + "id", attr.Id),
                new XAttribute("name", attr.Name),
                new XAttribute("type", attr.TypeName),
                new XAttribute("visibility", attr.Visibility.ToString().ToLowerInvariant())));
        }

        foreach (var op in elem.Operations)
        {
            var opXml = new XElement("ownedOperation",
                new XAttribute(Xmi + "id", op.Id),
                new XAttribute("name", op.Name),
                new XAttribute("returnType", op.ReturnType),
                new XAttribute("visibility", op.Visibility.ToString().ToLowerInvariant()));

            foreach (var p in op.Parameters)
            {
                opXml.Add(new XElement("ownedParameter",
                    new XAttribute("name", p.Name),
                    new XAttribute("type", p.TypeName)));
            }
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
        List<(string Type, string Name, string Src, string Dst)> pendingRelations)
    {
        var type = node.Attribute(Xmi + "type")?.Value ?? "uml:Class";
        var rawId = node.Attribute(Xmi + "id")?.Value ?? Guid.NewGuid().ToString();
        var name = node.Attribute("name")?.Value ?? "Unnamed";

        if (node.Attribute("source") is not null && node.Attribute("target") is not null)
        {
            pendingRelations.Add((type, name, node.Attribute("source")!.Value, node.Attribute("target")!.Value));
            return;
        }

        var elem = new ModelElement
        {
            Name = name,
            ElementType = type,
            IsAbstract = string.Equals(node.Attribute("isAbstract")?.Value, "true", StringComparison.OrdinalIgnoreCase),
            ParentId = parent.Id
        };
        idMap[rawId] = elem.Id;

        foreach (var attrXml in node.Elements("ownedAttribute"))
        {
            elem.Attributes.Add(new ModelAttribute
            {
                Name = attrXml.Attribute("name")?.Value ?? "attr",
                TypeName = attrXml.Attribute("type")?.Value ?? "string",
                Visibility = ParseVisibility(attrXml.Attribute("visibility")?.Value)
            });
        }

        foreach (var opXml in node.Elements("ownedOperation"))
        {
            elem.Operations.Add(new ModelOperation
            {
                Name = opXml.Attribute("name")?.Value ?? "op",
                ReturnType = opXml.Attribute("returnType")?.Value ?? "void",
                Visibility = ParseVisibility(opXml.Attribute("visibility")?.Value),
                Parameters = opXml.Elements("ownedParameter")
                    .Select(p => new ModelParameter
                    {
                        Name = p.Attribute("name")?.Value ?? "arg",
                        TypeName = p.Attribute("type")?.Value ?? "object"
                    }).ToList()
            });
        }

        foreach (var gen in node.Elements("generalization"))
        {
            var target = gen.Attribute("general")?.Value;
            if (!string.IsNullOrEmpty(target))
                pendingRelations.Add(("uml:Generalization", string.Empty, rawId, target));
        }

        foreach (var real in node.Elements("interfaceRealization"))
        {
            var target = real.Attribute("contract")?.Value;
            if (!string.IsNullOrEmpty(target))
                pendingRelations.Add(("uml:Realization", string.Empty, rawId, target));
        }

        parent.Children.Add(elem);

        foreach (var child in node.Elements("packagedElement"))
            ParsePackagedElement(child, elem, idMap, pendingRelations);
    }

    private static VisibilityKind ParseVisibility(string? value) => value?.ToLowerInvariant() switch
    {
        "public" => VisibilityKind.Public,
        "protected" => VisibilityKind.Protected,
        "package" => VisibilityKind.Package,
        _ => VisibilityKind.Private
    };
}