using System.Globalization;
using System.Net;
using System.Text;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Project;

namespace ModelioClone.Services.Publishing;

public sealed class HtmlPublisherService
{
    public string Publish(ProjectModel project, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var htmlPath = Path.Combine(outputDir, "index.html");
        var sb = new StringBuilder();

        sb.AppendLine("<!DOCTYPE html><html lang='en'><head><meta charset='utf-8'>");
        sb.AppendLine($"<title>{Esc(project.Name)} - Model Documentation</title>");
        sb.AppendLine("<style>body{font-family:Inter,Segoe UI,sans-serif;margin:0;display:flex;color:#1e293b;background:#f8fafc}");
        sb.AppendLine("nav{width:260px;background:#0f172a;color:#e2e8f0;padding:20px;min-height:100vh;box-sizing:border-box}");
        sb.AppendLine("nav a{display:block;color:#93c5fd;text-decoration:none;margin:6px 0;font-size:14px}nav a:hover{text-decoration:underline}");
        sb.AppendLine("main{flex:1;padding:30px;max-width:1100px}.card{background:#fff;border:1px solid #e2e8f0;border-radius:8px;padding:18px;margin-bottom:20px}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;margin-top:8px}th,td{border:1px solid #cbd5e1;padding:6px 10px;text-align:left;font-size:13px}");
        sb.AppendLine("th{background:#f1f5f9}svg{border:1px solid #cbd5e1;background:#fff;border-radius:6px;max-width:100%}</style></head><body>");

        sb.AppendLine("<nav>");
        sb.AppendLine($"<h2>{Esc(project.Name)}</h2>");
        sb.AppendLine("<h4>Diagrams</h4>");
        foreach (var d in project.Diagrams)
            sb.AppendLine($"<a href='#diag-{d.Id}'>{Esc(d.Name)}</a>");
        sb.AppendLine("<h4>Elements</h4>");
        foreach (var e in project.GetAllElements())
            sb.AppendLine($"<a href='#elem-{e.Id}'>{Esc(e.Name)} <small>({Esc(e.ElementType)})</small></a>");
        sb.AppendLine("</nav>");

        sb.AppendLine("<main>");
        sb.AppendLine($"<h1>{Esc(project.Name)}</h1><p>{Esc(project.Description)}</p>");

        sb.AppendLine("<h2>Diagrams</h2>");
        foreach (var diagram in project.Diagrams)
        {
            sb.AppendLine($"<div class='card' id='diag-{diagram.Id}'>");
            sb.AppendLine($"<h3>{Esc(diagram.Name)} <small>({Esc(diagram.DiagramType)})</small></h3>");
            sb.AppendLine(RenderDiagramSvg(project, diagram));
            sb.AppendLine("</div>");
        }

        sb.AppendLine("<h2>Model Elements</h2>");
        foreach (var elem in project.GetAllElements())
        {
            sb.AppendLine($"<div class='card' id='elem-{elem.Id}'>");
            sb.AppendLine($"<h3>{Esc(elem.Name)} <small>[{Esc(elem.ElementType)}]</small></h3>");
            if (!string.IsNullOrWhiteSpace(elem.Documentation))
                sb.AppendLine($"<p>{Esc(elem.Documentation)}</p>");

            if (elem.Attributes.Count > 0)
            {
                sb.AppendLine("<table><tr><th>Attribute</th><th>Type</th><th>Visibility</th></tr>");
                foreach (var a in elem.Attributes)
                    sb.AppendLine($"<tr><td>{Esc(a.Name)}</td><td>{Esc(a.TypeName)}</td><td>{a.Visibility}</td></tr>");
                sb.AppendLine("</table>");
            }

            if (elem.Operations.Count > 0)
            {
                sb.AppendLine("<table><tr><th>Operation</th><th>Return</th><th>Visibility</th></tr>");
                foreach (var o in elem.Operations)
                    sb.AppendLine($"<tr><td>{Esc(o.FormatSignature())}</td><td>{Esc(o.ReturnType)}</td><td>{o.Visibility}</td></tr>");
                sb.AppendLine("</table>");
            }

            sb.AppendLine("</div>");
        }

        sb.AppendLine("</main></body></html>");
        File.WriteAllText(htmlPath, sb.ToString(), Encoding.UTF8);
        return htmlPath;
    }

    public string RenderDiagramSvg(ProjectModel project, Diagram diagram)
    {
        var width = Math.Max(600, diagram.Nodes.Select(n => n.X + n.Width + 40).DefaultIfEmpty(600).Max());
        var height = Math.Max(360, diagram.Nodes.Select(n => n.Y + n.Height + 40).DefaultIfEmpty(360).Max());
        var sb = new StringBuilder();
        sb.AppendLine($"<svg xmlns='http://www.w3.org/2000/svg' width='{F(width)}' height='{F(height)}' viewBox='0 0 {F(width)} {F(height)}'>");

        foreach (var edge in diagram.Edges)
        {
            var src = diagram.Nodes.FirstOrDefault(n => n.Id == edge.SourceNodeId);
            var dst = diagram.Nodes.FirstOrDefault(n => n.Id == edge.TargetNodeId);
            if (src is null || dst is null) continue;

            var x1 = src.X + src.Width / 2;
            var y1 = src.Y + src.Height / 2;
            var x2 = dst.X + dst.Width / 2;
            var y2 = dst.Y + dst.Height / 2;
            var stroke = ToCssColor(edge.Style.StrokeColor);
            var dash = edge.Style.IsDashed ? " stroke-dasharray='6,4'" : string.Empty;
            sb.AppendLine($"<line x1='{F(x1)}' y1='{F(y1)}' x2='{F(x2)}' y2='{F(y2)}' stroke='{stroke}' stroke-width='1.5'{dash}/>");
        }

        foreach (var node in diagram.Nodes)
        {
            var elem = project.FindElement(node.ElementId);
            var fill = ToCssColor(node.Style.FillColor);
            var stroke = ToCssColor(node.Style.StrokeColor);
            var textColor = ToCssColor(node.Style.TextColor);

            sb.AppendLine($"<rect x='{F(node.X)}' y='{F(node.Y)}' width='{F(node.Width)}' height='{F(node.Height)}' rx='4' fill='{fill}' stroke='{stroke}' stroke-width='{F(node.Style.StrokeThickness)}'/>");
            sb.AppendLine($"<text x='{F(node.X + node.Width / 2)}' y='{F(node.Y + 20)}' text-anchor='middle' font-size='12' font-weight='bold' fill='{textColor}'>{Esc(elem?.Name ?? "Node")}</text>");

            if (elem is not null && (elem.Attributes.Count > 0 || elem.Operations.Count > 0))
            {
                var y = node.Y + 30;
                sb.AppendLine($"<line x1='{F(node.X)}' y1='{F(y)}' x2='{F(node.X + node.Width)}' y2='{F(y)}' stroke='{stroke}' stroke-width='1'/>");
                y += 16;
                foreach (var a in elem.Attributes.Take(5))
                {
                    sb.AppendLine($"<text x='{F(node.X + 8)}' y='{F(y)}' font-size='11' fill='{textColor}'>{Esc(a.FormatSignature())}</text>");
                    y += 15;
                }
                foreach (var o in elem.Operations.Take(5))
                {
                    sb.AppendLine($"<text x='{F(node.X + 8)}' y='{F(y)}' font-size='11' fill='{textColor}'>{Esc(o.FormatSignature())}</text>");
                    y += 15;
                }
            }
        }

        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static string Esc(string text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string ToCssColor(string argb) =>
        argb.Length == 9 && argb.StartsWith('#') ? $"#{argb[3..]}" : argb;
}