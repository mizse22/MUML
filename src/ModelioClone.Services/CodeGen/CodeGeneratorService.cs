using System.Text;
using ModelioClone.Core.Model;
using ModelioClone.Core.Project;

namespace ModelioClone.Services.CodeGen;

public enum TargetLanguage
{
    Java,
    CSharp
}

public sealed class CodeGeneratorService
{
    public Dictionary<string, string> GenerateAll(ProjectModel project, TargetLanguage language)
    {
        var files = new Dictionary<string, string>();
        var ext = language == TargetLanguage.Java ? ".java" : ".cs";

        foreach (var elem in project.GetAllElements())
        {
            if (elem.ElementType is not ("uml:Class" or "uml:Interface" or "uml:Enum"))
                continue;

            var ns = ResolveNamespace(project, elem);
            var code = language == TargetLanguage.Java
                ? GenerateJava(project, elem, ns)
                : GenerateCSharp(project, elem, ns);

            var relDir = string.IsNullOrEmpty(ns) ? string.Empty : ns.Replace('.', Path.DirectorySeparatorChar);
            var path = Path.Combine(relDir, $"{SanitizeIdentifier(elem.Name)}{ext}");
            files[path] = code;
        }

        return files;
    }

    public int ExportToDirectory(ProjectModel project, TargetLanguage language, string outputDir)
    {
        var files = GenerateAll(project, language);
        foreach (var (relPath, content) in files)
        {
            var fullPath = Path.Combine(outputDir, relPath);
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(fullPath, content, Encoding.UTF8);
        }
        return files.Count;
    }

    private static string GenerateJava(ProjectModel project, ModelElement elem, string packageName)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(packageName))
            sb.AppendLine($"package {packageName.ToLowerInvariant()};").AppendLine();

        var keyword = elem.ElementType switch
        {
            "uml:Interface" => "interface",
            "uml:Enum" => "enum",
            _ => elem.IsAbstract ? "abstract class" : "class"
        };

        var extendsList = project.Relations
            .Where(r => r.SourceId == elem.Id && r.RelationType == "uml:Generalization")
            .Select(r => project.FindElement(r.TargetId)?.Name)
            .Where(n => !string.IsNullOrEmpty(n))
            .ToList();

        var implementsList = project.Relations
            .Where(r => r.SourceId == elem.Id && r.RelationType == "uml:Realization")
            .Select(r => project.FindElement(r.TargetId)?.Name)
            .Where(n => !string.IsNullOrEmpty(n))
            .ToList();

        sb.Append($"public {keyword} {SanitizeIdentifier(elem.Name)}");
        if (extendsList.Count > 0)
            sb.Append($" extends {extendsList[0]}");
        if (implementsList.Count > 0)
            sb.Append($" implements {string.Join(", ", implementsList)}");
        sb.AppendLine(" {");

        if (elem.ElementType == "uml:Enum")
        {
            var literals = elem.Attributes.Select(a => SanitizeIdentifier(a.Name).ToUpperInvariant()).ToList();
            if (literals.Count > 0)
                sb.AppendLine($"    {string.Join(", ", literals)};");
        }
        else
        {
            foreach (var attr in elem.Attributes)
            {
                var vis = ToJavaVisibility(attr.Visibility);
                var stat = attr.IsStatic ? "static " : string.Empty;
                var type = MapType(attr.TypeName, TargetLanguage.Java);
                var init = string.IsNullOrWhiteSpace(attr.DefaultValue) ? string.Empty : $" = {attr.DefaultValue}";
                sb.AppendLine($"    {vis}{stat}{type} {SanitizeIdentifier(attr.Name)}{init};");
            }

            if (elem.Attributes.Count > 0 && elem.Operations.Count > 0)
                sb.AppendLine();

            foreach (var op in elem.Operations)
            {
                var vis = elem.ElementType == "uml:Interface" ? string.Empty : ToJavaVisibility(op.Visibility);
                var stat = op.IsStatic ? "static " : string.Empty;
                var abs = op.IsAbstract && elem.ElementType != "uml:Interface" ? "abstract " : string.Empty;
                var ret = MapType(op.ReturnType, TargetLanguage.Java);
                var args = string.Join(", ", op.Parameters.Select(p => $"{MapType(p.TypeName, TargetLanguage.Java)} {SanitizeIdentifier(p.Name)}"));
                if (elem.ElementType == "uml:Interface" || op.IsAbstract)
                    sb.AppendLine($"    {vis}{stat}{abs}{ret} {SanitizeIdentifier(op.Name)}({args});");
                else
                    sb.AppendLine($"    {vis}{stat}{ret} {SanitizeIdentifier(op.Name)}({args}) {{\n        throw new UnsupportedOperationException();\n    }}");
            }
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string GenerateCSharp(ProjectModel project, ModelElement elem, string ns)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(ns))
            sb.AppendLine($"namespace {ns};").AppendLine();

        var keyword = elem.ElementType switch
        {
            "uml:Interface" => "interface",
            "uml:Enum" => "enum",
            _ => elem.IsAbstract ? "abstract class" : "class"
        };

        var bases = project.Relations
            .Where(r => r.SourceId == elem.Id && r.RelationType is "uml:Generalization" or "uml:Realization")
            .Select(r => project.FindElement(r.TargetId)?.Name)
            .Where(n => !string.IsNullOrEmpty(n))
            .ToList();

        sb.Append($"public {keyword} {SanitizeIdentifier(elem.Name)}");
        if (bases.Count > 0)
            sb.Append($" : {string.Join(", ", bases)}");
        sb.AppendLine("\n{");

        if (elem.ElementType == "uml:Enum")
        {
            foreach (var attr in elem.Attributes)
                sb.AppendLine($"    {SanitizeIdentifier(attr.Name)},");
        }
        else
        {
            foreach (var attr in elem.Attributes)
            {
                var vis = ToCSharpVisibility(attr.Visibility);
                var stat = attr.IsStatic ? "static " : string.Empty;
                var type = MapType(attr.TypeName, TargetLanguage.CSharp);
                var init = string.IsNullOrWhiteSpace(attr.DefaultValue) ? string.Empty : $" = {attr.DefaultValue};";
                sb.AppendLine($"    {vis} {stat}{type} {SanitizeIdentifier(attr.Name)} {{ get; set; }}{init}");
            }

            if (elem.Attributes.Count > 0 && elem.Operations.Count > 0)
                sb.AppendLine();

            foreach (var op in elem.Operations)
            {
                var vis = elem.ElementType == "uml:Interface" ? string.Empty : $"{ToCSharpVisibility(op.Visibility)} ";
                var stat = op.IsStatic ? "static " : string.Empty;
                var abs = op.IsAbstract && elem.ElementType != "uml:Interface" ? "abstract " : string.Empty;
                var ret = MapType(op.ReturnType, TargetLanguage.CSharp);
                var args = string.Join(", ", op.Parameters.Select(p => $"{MapType(p.TypeName, TargetLanguage.CSharp)} {SanitizeIdentifier(p.Name)}"));
                if (elem.ElementType == "uml:Interface" || op.IsAbstract)
                    sb.AppendLine($"    {vis}{stat}{abs}{ret} {SanitizeIdentifier(op.Name)}({args});");
                else
                    sb.AppendLine($"    {vis}{stat}{ret} {SanitizeIdentifier(op.Name)}({args}) => throw new NotImplementedException();");
            }
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string ResolveNamespace(ProjectModel project, ModelElement element)
    {
        var parts = new Stack<string>();
        var current = project.FindParent(element.Id);
        while (current is not null && current.Id != project.RootPackage.Id)
        {
            parts.Push(SanitizeIdentifier(current.Name));
            current = project.FindParent(current.Id);
        }
        return string.Join(".", parts);
    }

    private static string ToJavaVisibility(VisibilityKind v) => v switch
    {
        VisibilityKind.Public => "public ",
        VisibilityKind.Private => "private ",
        VisibilityKind.Protected => "protected ",
        _ => string.Empty
    };

    private static string ToCSharpVisibility(VisibilityKind v) => v switch
    {
        VisibilityKind.Public => "public",
        VisibilityKind.Private => "private",
        VisibilityKind.Protected => "protected",
        _ => "internal"
    };

    private static string MapType(string typeName, TargetLanguage lang)
    {
        var t = string.IsNullOrWhiteSpace(typeName) ? "void" : typeName.Trim();
        if (lang == TargetLanguage.Java)
        {
            return t.ToLowerInvariant() switch
            {
                "string" => "String",
                "bool" => "boolean",
                "object" => "Object",
                _ => t
            };
        }

        return t switch
        {
            "String" => "string",
            "boolean" => "bool",
            "Object" => "object",
            _ => t
        };
    }

    private static string SanitizeIdentifier(string raw)
    {
        var clean = new string(raw.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        return string.IsNullOrEmpty(clean) ? "Unnamed" : clean;
    }
}