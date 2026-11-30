using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;
using ModelioClone.Services.Layout;

namespace ModelioClone.Services.CodeGen;

public sealed partial class ReverseEngineeringService(ModuleRegistry registry, AutoLayoutService layoutService)
{
    public Diagram ReverseDirectory(ProjectModel project, string directoryPath, string diagramName = "Reversed Class Diagram")
    {
        var created = new Dictionary<string, ModelElement>(StringComparer.OrdinalIgnoreCase);
        var pendingLinks = new List<(ModelElement Source, string TargetName, string RelationType)>();

        foreach (var csFile in Directory.EnumerateFiles(directoryPath, "*.cs", SearchOption.AllDirectories))
            ParseCSharp(File.ReadAllText(csFile), project, created, pendingLinks);

        foreach (var javaFile in Directory.EnumerateFiles(directoryPath, "*.java", SearchOption.AllDirectories))
            ParseJava(File.ReadAllText(javaFile), project, created, pendingLinks);

        var diagram = new Diagram
        {
            Name = diagramName,
            DiagramType = "uml:ClassDiagram",
            OwnerElementId = project.RootPackage.Id
        };

        var nodeMap = new Dictionary<Guid, DiagramNode>();
        foreach (var elem in created.Values)
        {
            var node = new DiagramNode
            {
                ElementId = elem.Id,
                Width = 200,
                Height = Math.Max(90, 50 + (elem.Attributes.Count + elem.Operations.Count) * 18),
                Style = registry.GetDefaultStyle(elem.ElementType)
            };
            diagram.Nodes.Add(node);
            nodeMap[elem.Id] = node;
        }

        foreach (var (source, targetName, relType) in pendingLinks)
        {
            if (!created.TryGetValue(targetName, out var target) || source.Id == target.Id)
                continue;

            var rel = new ModelRelation
            {
                RelationType = relType,
                SourceId = source.Id,
                TargetId = target.Id
            };
            project.Relations.Add(rel);
            diagram.Edges.Add(new DiagramEdge
            {
                RelationId = rel.Id,
                SourceNodeId = nodeMap[source.Id].Id,
                TargetNodeId = nodeMap[target.Id].Id
            });
        }

        project.Diagrams.Add(diagram);
        layoutService.CreateLayoutCommand(diagram, LayoutMode.HierarchicalTree).Execute();
        return diagram;
    }

    private static void ParseCSharp(
        string sourceCode,
        ProjectModel project,
        Dictionary<string, ModelElement> created,
        List<(ModelElement, string, string)> pendingLinks)
    {
        var root = CSharpSyntaxTree.ParseText(sourceCode).GetCompilationUnitRoot();

        foreach (var typeDecl in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
        {
            var elemType = typeDecl switch
            {
                InterfaceDeclarationSyntax => "uml:Interface",
                EnumDeclarationSyntax => "uml:Enum",
                _ => "uml:Class"
            };

            var elem = new ModelElement
            {
                Name = typeDecl.Identifier.Text,
                ElementType = elemType,
                IsAbstract = typeDecl.Modifiers.Any(m => m.IsKind(SyntaxKind.AbstractKeyword))
            };

            if (typeDecl is EnumDeclarationSyntax enumDecl)
            {
                foreach (var member in enumDecl.Members)
                    elem.Attributes.Add(new ModelAttribute { Name = member.Identifier.Text, TypeName = elem.Name, Visibility = VisibilityKind.Public });
            }
            else if (typeDecl is TypeDeclarationSyntax td)
            {
                foreach (var field in td.Members.OfType<FieldDeclarationSyntax>())
                {
                    var vis = ParseCSharpVisibility(field.Modifiers);
                    foreach (var v in field.Declaration.Variables)
                    {
                        elem.Attributes.Add(new ModelAttribute
                        {
                            Name = v.Identifier.Text,
                            TypeName = field.Declaration.Type.ToString(),
                            Visibility = vis,
                            IsStatic = field.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                        });
                    }
                }

                foreach (var prop in td.Members.OfType<PropertyDeclarationSyntax>())
                {
                    elem.Attributes.Add(new ModelAttribute
                    {
                        Name = prop.Identifier.Text,
                        TypeName = prop.Type.ToString(),
                        Visibility = ParseCSharpVisibility(prop.Modifiers),
                        IsStatic = prop.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    });
                }

                foreach (var method in td.Members.OfType<MethodDeclarationSyntax>())
                {
                    elem.Operations.Add(new ModelOperation
                    {
                        Name = method.Identifier.Text,
                        ReturnType = method.ReturnType.ToString(),
                        Visibility = ParseCSharpVisibility(method.Modifiers),
                        IsStatic = method.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)),
                        IsAbstract = method.Modifiers.Any(m => m.IsKind(SyntaxKind.AbstractKeyword)),
                        Parameters = method.ParameterList.Parameters
                            .Select(p => new ModelParameter
                            {
                                Name = p.Identifier.Text,
                                TypeName = p.Type?.ToString() ?? "object"
                            }).ToList()
                    });
                }

                if (td.BaseList is not null)
                {
                    foreach (var baseType in td.BaseList.Types)
                    {
                        var baseName = baseType.Type.ToString().Split('<')[0].Trim();
                        var relType = baseName.StartsWith('I') && baseName.Length > 1 && char.IsUpper(baseName[1])
                            ? "uml:Realization"
                            : "uml:Generalization";
                        pendingLinks.Add((elem, baseName, relType));
                    }
                }
            }

            project.AddElement(project.RootPackage.Id, elem);
            created[elem.Name] = elem;
        }
    }

    private static void ParseJava(
        string sourceCode,
        ProjectModel project,
        Dictionary<string, ModelElement> created,
        List<(ModelElement, string, string)> pendingLinks)
    {
        var typeMatch = JavaTypeRegex().Match(sourceCode);
        if (!typeMatch.Success)
            return;

        var kind = typeMatch.Groups["kind"].Value;
        var name = typeMatch.Groups["name"].Value;
        var elem = new ModelElement
        {
            Name = name,
            ElementType = kind switch
            {
                "interface" => "uml:Interface",
                "enum" => "uml:Enum",
                _ => "uml:Class"
            },
            IsAbstract = typeMatch.Value.Contains("abstract")
        };

        var ext = typeMatch.Groups["extends"].Value.Trim();
        if (!string.IsNullOrEmpty(ext))
            pendingLinks.Add((elem, ext.Split('<')[0].Trim(), "uml:Generalization"));

        var impl = typeMatch.Groups["implements"].Value.Trim();
        if (!string.IsNullOrEmpty(impl))
        {
            foreach (var iface in impl.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                pendingLinks.Add((elem, iface.Split('<')[0].Trim(), "uml:Realization"));
        }

        foreach (Match m in JavaFieldRegex().Matches(sourceCode))
        {
            elem.Attributes.Add(new ModelAttribute
            {
                Visibility = ParseJavaVisibility(m.Groups["vis"].Value),
                TypeName = m.Groups["type"].Value,
                Name = m.Groups["name"].Value
            });
        }

        foreach (Match m in JavaMethodRegex().Matches(sourceCode))
        {
            var opName = m.Groups["name"].Value;
            if (opName is "if" or "for" or "while" or "switch" or "catch")
                continue;

            var rawParams = m.Groups["params"].Value.Trim();
            var parameters = new List<ModelParameter>();
            if (!string.IsNullOrEmpty(rawParams))
            {
                foreach (var p in rawParams.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var parts = p.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2)
                        parameters.Add(new ModelParameter { TypeName = parts[^2], Name = parts[^1] });
                }
            }

            elem.Operations.Add(new ModelOperation
            {
                Visibility = ParseJavaVisibility(m.Groups["vis"].Value),
                ReturnType = m.Groups["ret"].Value,
                Name = opName,
                Parameters = parameters
            });
        }

        project.AddElement(project.RootPackage.Id, elem);
        created[elem.Name] = elem;
    }

    private static VisibilityKind ParseCSharpVisibility(SyntaxTokenList modifiers)
    {
        if (modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))) return VisibilityKind.Public;
        if (modifiers.Any(m => m.IsKind(SyntaxKind.ProtectedKeyword))) return VisibilityKind.Protected;
        if (modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))) return VisibilityKind.Package;
        return VisibilityKind.Private;
    }

    private static VisibilityKind ParseJavaVisibility(string vis) => vis switch
    {
        "public" => VisibilityKind.Public,
        "protected" => VisibilityKind.Protected,
        "private" => VisibilityKind.Private,
        _ => VisibilityKind.Package
    };

    [GeneratedRegex(@"(?:public|private|protected)?\s*(?:abstract\s+)?(?<kind>class|interface|enum)\s+(?<name>\w+)(?:\s+extends\s+(?<extends>[\w<>]+))?(?:\s+implements\s+(?<implements>[\w<>,\s]+))?")]
    private static partial Regex JavaTypeRegex();

    [GeneratedRegex(@"(?<vis>public|private|protected)\s+(?:static\s+)?(?:final\s+)?(?<type>[\w<>\[\]]+)\s+(?<name>\w+)\s*(?:=[^;]+)?;")]
    private static partial Regex JavaFieldRegex();

    [GeneratedRegex(@"(?<vis>public|private|protected)\s+(?:static\s+)?(?:abstract\s+)?(?<ret>[\w<>\[\]]+)\s+(?<name>\w+)\s*\((?<params>[^)]*)\)")]
    private static partial Regex JavaMethodRegex();
}