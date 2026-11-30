using System.Globalization;
using System.Net;
using System.Text;
using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Project;

namespace ModelioClone.Services.Publishing;

public sealed class HtmlPublisherService
{
    public void ExportDiagramSvg(ProjectModel project, Diagram diagram, string filePath)
    {
        var svg = RenderDiagramSvg(project, diagram);
        File.WriteAllText(filePath, svg, Encoding.UTF8);
    }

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
        sb.AppendLine("th{background:#f1f5f9}svg{border:1px solid #cbd5e1;background:#fff;border-radius:6px;max-width:100%;height:auto}</style></head><body>");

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
                sb.AppendLine("<table><tr><th>Attribute</th><th>Type</th><th>Multiplicity</th><th>Visibility</th></tr>");
                foreach (var a in elem.Attributes)
                    sb.AppendLine($"<tr><td>{Esc(a.Name)}</td><td>{Esc(a.TypeName)}</td><td>{Esc(a.Multiplicity)}</td><td>{a.Visibility}</td></tr>");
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
        const double pad = 30;
        var minX = diagram.Nodes.Select(n => n.X).DefaultIfEmpty(0).Min() - pad;
        var minY = diagram.Nodes.Select(n => n.Y).DefaultIfEmpty(0).Min() - pad;
        var maxX = diagram.Nodes.Select(n => n.X + n.Width).DefaultIfEmpty(600).Max() + pad;
        var maxY = diagram.Nodes.Select(n => n.Y + n.Height).DefaultIfEmpty(360).Max() + pad;
        var width = Math.Max(400, maxX - minX);
        var height = Math.Max(260, maxY - minY);

        var sb = new StringBuilder();
        sb.AppendLine($"<svg xmlns='http://www.w3.org/2000/svg' width='{F(width)}' height='{F(height)}' viewBox='{F(minX)} {F(minY)} {F(width)} {F(height)}' font-family='Inter,Segoe UI,sans-serif'>");
        sb.AppendLine($"<rect x='{F(minX)}' y='{F(minY)}' width='{F(width)}' height='{F(height)}' fill='#ffffff'/>");

        foreach (var node in diagram.Nodes.OrderBy(n => n.ZIndex))
            AppendNodeSvg(sb, project, diagram, node);

        foreach (var edge in diagram.Edges)
            AppendEdgeSvg(sb, project, diagram, edge);

        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static void AppendNodeSvg(StringBuilder sb, ProjectModel project, Diagram diagram, DiagramNode node)
    {
        var elem = project.FindElement(node.ElementId);
        var fill = ToCssColor(node.Style.FillColor);
        var stroke = ToCssColor(node.Style.StrokeColor);
        var textColor = ToCssColor(node.Style.TextColor);
        var sw = F(node.Style.StrokeThickness);
        var type = elem?.ElementType ?? string.Empty;
        var cx = node.X + node.Width / 2;
        var cy = node.Y + node.Height / 2;

        switch (type)
        {
            case "uml:InitialState" or "uml:ActivityInitial":
                var rInit = Math.Min(node.Width, node.Height) / 2 - 4;
                sb.AppendLine($"<circle cx='{F(cx)}' cy='{F(cy)}' r='{F(rInit)}' fill='{stroke}'/>");
                break;

            case "uml:FinalState" or "uml:ActivityFinal":
                var rOut = Math.Min(node.Width, node.Height) / 2 - 2;
                sb.AppendLine($"<circle cx='{F(cx)}' cy='{F(cy)}' r='{F(rOut)}' fill='#ffffff' stroke='{stroke}' stroke-width='2.2'/>");
                sb.AppendLine($"<circle cx='{F(cx)}' cy='{F(cy)}' r='{F(rOut * 0.55)}' fill='{stroke}'/>");
                if (!string.IsNullOrWhiteSpace(elem?.Name))
                    sb.AppendLine($"<text x='{F(cx)}' y='{F(node.Y + node.Height + 14)}' text-anchor='middle' font-size='11' fill='{textColor}'>{Esc(elem.Name)}</text>");
                break;

            case "uml:Decision":
                var pts = $"{F(cx)},{F(node.Y)} {F(node.X + node.Width)},{F(cy)} {F(cx)},{F(node.Y + node.Height)} {F(node.X)},{F(cy)}";
                sb.AppendLine($"<polygon points='{pts}' fill='{fill}' stroke='{stroke}' stroke-width='{sw}'/>");
                if (!string.IsNullOrWhiteSpace(elem?.Name))
                    sb.AppendLine($"<text x='{F(cx)}' y='{F(node.Y + node.Height + 14)}' text-anchor='middle' font-size='11' fill='{textColor}'>{Esc(elem.Name)}</text>");
                break;

            case "uml:ForkJoin":
                sb.AppendLine($"<rect x='{F(node.X)}' y='{F(node.Y)}' width='{F(node.Width)}' height='{F(node.Height)}' rx='2' fill='{fill}'/>");
                break;

            case "uml:Lifeline":
                var headerH = Math.Min(38, node.Height * 0.3);
                sb.AppendLine($"<rect x='{F(node.X)}' y='{F(node.Y)}' width='{F(node.Width)}' height='{F(headerH)}' rx='2' fill='{fill}' stroke='{stroke}' stroke-width='{sw}'/>");
                sb.AppendLine($"<text x='{F(cx)}' y='{F(node.Y + headerH / 2 + 4)}' text-anchor='middle' font-size='12' font-weight='bold' fill='{textColor}'>{Esc(elem?.Name ?? "Lifeline")}</text>");
                sb.AppendLine($"<line x1='{F(cx)}' y1='{F(node.Y + headerH)}' x2='{F(cx)}' y2='{F(node.Y + node.Height)}' stroke='{stroke}' stroke-width='1.5' stroke-dasharray='6,4'/>");
                break;

            case "uml:Actor":
                var headAreaH = diagram.DiagramType == "uml:SequenceDiagram" ? Math.Min(82, node.Height * 0.4) : node.Height;
                var headR = Math.Min(11, headAreaH * 0.14);
                var headY = node.Y + headR + 4;
                sb.AppendLine($"<circle cx='{F(cx)}' cy='{F(headY)}' r='{F(headR)}' fill='#ffffff' stroke='{stroke}' stroke-width='{sw}'/>");
                sb.AppendLine($"<line x1='{F(cx)}' y1='{F(headY + headR)}' x2='{F(cx)}' y2='{F(node.Y + headAreaH * 0.54)}' stroke='{stroke}' stroke-width='{sw}'/>");
                sb.AppendLine($"<line x1='{F(cx - 16)}' y1='{F(node.Y + headAreaH * 0.36)}' x2='{F(cx + 16)}' y2='{F(node.Y + headAreaH * 0.36)}' stroke='{stroke}' stroke-width='{sw}'/>");
                sb.AppendLine($"<line x1='{F(cx)}' y1='{F(node.Y + headAreaH * 0.54)}' x2='{F(cx - 14)}' y2='{F(node.Y + headAreaH * 0.74)}' stroke='{stroke}' stroke-width='{sw}'/>");
                sb.AppendLine($"<line x1='{F(cx)}' y1='{F(node.Y + headAreaH * 0.54)}' x2='{F(cx + 14)}' y2='{F(node.Y + headAreaH * 0.74)}' stroke='{stroke}' stroke-width='{sw}'/>");
                sb.AppendLine($"<text x='{F(cx)}' y='{F(node.Y + headAreaH * 0.90)}' text-anchor='middle' font-size='12' font-weight='bold' fill='{textColor}'>{Esc(elem?.Name ?? "Actor")}</text>");
                if (diagram.DiagramType == "uml:SequenceDiagram")
                    sb.AppendLine($"<line x1='{F(cx)}' y1='{F(node.Y + headAreaH + 4)}' x2='{F(cx)}' y2='{F(node.Y + node.Height)}' stroke='{stroke}' stroke-width='1.5' stroke-dasharray='6,4'/>");
                break;

            case "uml:Action" or "uml:State":
                var rx = type == "uml:Action" ? "16" : "12";
                sb.AppendLine($"<rect x='{F(node.X)}' y='{F(node.Y)}' width='{F(node.Width)}' height='{F(node.Height)}' rx='{rx}' fill='{fill}' stroke='{stroke}' stroke-width='{sw}'/>");
                if (type == "uml:State" && !string.IsNullOrWhiteSpace(elem?.Documentation))
                {
                    sb.AppendLine($"<text x='{F(cx)}' y='{F(node.Y + 19)}' text-anchor='middle' font-size='12' font-weight='bold' fill='{textColor}'>{Esc(elem.Name)}</text>");
                    sb.AppendLine($"<line x1='{F(node.X)}' y1='{F(node.Y + 26)}' x2='{F(node.X + node.Width)}' y2='{F(node.Y + 26)}' stroke='{stroke}' stroke-width='1'/>");
                    var ly = node.Y + 42;
                    foreach (var line in elem.Documentation.Split('\n'))
                    {
                        if (ly > node.Y + node.Height - 4) break;
                        sb.AppendLine($"<text x='{F(node.X + 8)}' y='{F(ly)}' font-size='10.5' fill='{textColor}'>{Esc(line.Trim())}</text>");
                        ly += 14;
                    }
                }
                else
                {
                    sb.AppendLine($"<text x='{F(cx)}' y='{F(cy + 4)}' text-anchor='middle' font-size='12' font-weight='bold' fill='{textColor}'>{Esc(elem?.Name ?? type)}</text>");
                }
                break;

            case "uml:Note":
                const double fold = 14;
                var nPts = $"{F(node.X)},{F(node.Y)} {F(node.X + node.Width - fold)},{F(node.Y)} {F(node.X + node.Width)},{F(node.Y + fold)} {F(node.X + node.Width)},{F(node.Y + node.Height)} {F(node.X)},{F(node.Y + node.Height)}";
                sb.AppendLine($"<polygon points='{nPts}' fill='{fill}' stroke='{stroke}' stroke-width='{sw}'/>");
                sb.AppendLine($"<polyline points='{F(node.X + node.Width - fold)},{F(node.Y)} {F(node.X + node.Width - fold)},{F(node.Y + fold)} {F(node.X + node.Width)},{F(node.Y + fold)}' fill='none' stroke='{stroke}' stroke-width='1'/>");
                var noteText = !string.IsNullOrWhiteSpace(elem?.Documentation) ? elem.Documentation : elem?.Name ?? "Note";
                sb.AppendLine($"<text x='{F(node.X + 8)}' y='{F(node.Y + 22)}' font-size='11' fill='{textColor}'>{Esc(noteText)}</text>");
                break;

            default:
                sb.AppendLine($"<rect x='{F(node.X)}' y='{F(node.Y)}' width='{F(node.Width)}' height='{F(node.Height)}' rx='3' fill='{fill}' stroke='{stroke}' stroke-width='{sw}'/>");
                var y = node.Y + 16;
                var stereo = !string.IsNullOrWhiteSpace(elem?.Stereotype)
                    ? $"«{elem.Stereotype}»"
                    : type switch { "uml:Interface" => "«interface»", "uml:Enum" => "«enumeration»", _ => string.Empty };
                if (!string.IsNullOrEmpty(stereo))
                {
                    sb.AppendLine($"<text x='{F(cx)}' y='{F(y)}' text-anchor='middle' font-size='10' fill='{textColor}'>{Esc(stereo)}</text>");
                    y += 14;
                }
                var fontStyle = elem?.IsAbstract == true ? " font-style='italic'" : string.Empty;
                sb.AppendLine($"<text x='{F(cx)}' y='{F(y)}' text-anchor='middle' font-size='12' font-weight='bold'{fontStyle} fill='{textColor}'>{Esc(elem?.Name ?? "Node")}</text>");
                y += 8;

                if (elem is not null && type is "uml:Class" or "uml:Interface" or "uml:Enum")
                {
                    if (node.Style.ShowAttributes && y < node.Y + node.Height - 8)
                    {
                        sb.AppendLine($"<line x1='{F(node.X)}' y1='{F(y)}' x2='{F(node.X + node.Width)}' y2='{F(y)}' stroke='{stroke}' stroke-width='1'/>");
                        y += 14;
                        foreach (var a in elem.Attributes)
                        {
                            if (y > node.Y + node.Height - 4) break;
                            var deco = a.IsStatic ? " text-decoration='underline'" : string.Empty;
                            sb.AppendLine($"<text x='{F(node.X + 8)}' y='{F(y)}' font-size='11'{deco} fill='{textColor}'>{Esc(a.FormatSignature())}</text>");
                            y += 15;
                        }
                        if (elem.Attributes.Count == 0) y += 8;
                    }

                    if (node.Style.ShowOperations && y < node.Y + node.Height - 8)
                    {
                        sb.AppendLine($"<line x1='{F(node.X)}' y1='{F(y)}' x2='{F(node.X + node.Width)}' y2='{F(y)}' stroke='{stroke}' stroke-width='1'/>");
                        y += 14;
                        foreach (var o in elem.Operations)
                        {
                            if (y > node.Y + node.Height - 4) break;
                            var deco = o.IsStatic ? " text-decoration='underline'" : string.Empty;
                            var abs = o.IsAbstract ? " font-style='italic'" : string.Empty;
                            sb.AppendLine($"<text x='{F(node.X + 8)}' y='{F(y)}' font-size='11'{deco}{abs} fill='{textColor}'>{Esc(o.FormatSignature())}</text>");
                            y += 15;
                        }
                    }
                }
                break;
        }
    }

    private static void AppendEdgeSvg(StringBuilder sb, ProjectModel project, Diagram diagram, DiagramEdge edge)
    {
        var src = diagram.Nodes.FirstOrDefault(n => n.Id == edge.SourceNodeId);
        var dst = diagram.Nodes.FirstOrDefault(n => n.Id == edge.TargetNodeId);
        if (src is null || dst is null) return;

        var rel = project.FindRelation(edge.RelationId);
        var relType = rel?.RelationType ?? "uml:Association";
        var pts = ComputeEdgePoints(src, dst, edge, relType);
        if (pts.Count < 2) return;

        var stroke = ToCssColor(edge.Style.StrokeColor);
        var dashed = edge.Style.IsDashed || relType is "uml:Realization" or "uml:Dependency" or "uml:ReturnMessage";
        var dashAttr = dashed ? " stroke-dasharray='6,4'" : string.Empty;
        var poly = string.Join(" ", pts.Select(p => $"{F(p.X)},{F(p.Y)}"));
        sb.AppendLine($"<polyline points='{poly}' fill='none' stroke='{stroke}' stroke-width='1.5'{dashAttr}/>");

        var nav = rel?.Navigability ?? NavigabilityKind.SourceToTarget;
        if (relType is "uml:Generalization" or "uml:Realization")
            AppendTriangleSvg(sb, pts[^2], pts[^1], "#ffffff", stroke);
        else if (relType == "uml:Composition")
        {
            AppendDiamondSvg(sb, pts[1], pts[0], stroke, stroke);
            if (nav is NavigabilityKind.SourceToTarget or NavigabilityKind.Bidirectional)
                AppendOpenArrowSvg(sb, pts[^2], pts[^1], stroke);
        }
        else if (relType == "uml:Aggregation")
        {
            AppendDiamondSvg(sb, pts[1], pts[0], "#ffffff", stroke);
            if (nav is NavigabilityKind.SourceToTarget or NavigabilityKind.Bidirectional)
                AppendOpenArrowSvg(sb, pts[^2], pts[^1], stroke);
        }
        else if (relType == "uml:Association")
        {
            if (nav is NavigabilityKind.SourceToTarget or NavigabilityKind.Bidirectional)
                AppendOpenArrowSvg(sb, pts[^2], pts[^1], stroke);
            if (nav is NavigabilityKind.TargetToSource or NavigabilityKind.Bidirectional)
                AppendOpenArrowSvg(sb, pts[1], pts[0], stroke);
        }
        else if (relType == "uml:Message")
            AppendTriangleSvg(sb, pts[^2], pts[^1], stroke, stroke);
        else
            AppendOpenArrowSvg(sb, pts[^2], pts[^1], stroke);

        var centerLabel = !string.IsNullOrWhiteSpace(rel?.Stereotype)
            ? $"«{rel.Stereotype}» {rel.Name}".Trim()
            : rel?.Name ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(centerLabel))
        {
            var midIdx = (pts.Count - 1) / 2;
            var mx = (pts[midIdx].X + pts[midIdx + 1].X) / 2;
            var my = (pts[midIdx].Y + pts[midIdx + 1].Y) / 2 - 8;
            sb.AppendLine($"<text x='{F(mx)}' y='{F(my)}' text-anchor='middle' font-size='11' fill='#1e293b'>{Esc(centerLabel)}</text>");
        }

        if (rel is not null)
        {
            AppendEndAnnotationSvg(sb, pts[0], pts[1], rel.SourceRole, rel.SourceVisibility, rel.SourceMultiplicity);
            AppendEndAnnotationSvg(sb, pts[^1], pts[^2], rel.TargetRole, rel.TargetVisibility, rel.TargetMultiplicity);
        }
    }

    private static List<(double X, double Y)> ComputeEdgePoints(DiagramNode src, DiagramNode dst, DiagramEdge edge, string relType)
    {
        var c1 = (X: src.X + src.Width / 2, Y: src.Y + src.Height / 2);
        var c2 = (X: dst.X + dst.Width / 2, Y: dst.Y + dst.Height / 2);

        if (relType is "uml:Message" or "uml:AsyncMessage" or "uml:ReturnMessage")
        {
            var y = edge.Waypoints.Count > 0 ? edge.Waypoints[0].Y : (c1.Y + c2.Y) / 2;
            return [(c1.X, y), (c2.X, y)];
        }

        if (edge.Waypoints.Count > 0)
        {
            var pts = new List<(double, double)>
            {
                IntersectRect(src, (edge.Waypoints[0].X, edge.Waypoints[0].Y))
            };
            foreach (var wp in edge.Waypoints)
                pts.Add((wp.X, wp.Y));
            pts.Add(IntersectRect(dst, (edge.Waypoints[^1].X, edge.Waypoints[^1].Y)));
            return pts;
        }

        if (!edge.IsOrthogonal)
            return [IntersectRect(src, c2), IntersectRect(dst, c1)];

        var dx = c2.X - c1.X;
        var dy = c2.Y - c1.Y;
        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            var x1 = dx >= 0 ? src.X + src.Width : src.X;
            var x2 = dx >= 0 ? dst.X : dst.X + dst.Width;
            var midX = (x1 + x2) / 2;
            return Math.Abs(c1.Y - c2.Y) < 4
                ? [(x1, c1.Y), (x2, c1.Y)]
                : [(x1, c1.Y), (midX, c1.Y), (midX, c2.Y), (x2, c2.Y)];
        }

        var y1 = dy >= 0 ? src.Y + src.Height : src.Y;
        var y2 = dy >= 0 ? dst.Y : dst.Y + dst.Height;
        var midY = (y1 + y2) / 2;
        return Math.Abs(c1.X - c2.X) < 4
            ? [(c1.X, y1), (c1.X, y2)]
            : [(c1.X, y1), (c1.X, midY), (c2.X, midY), (c2.X, y2)];
    }

    private static (double X, double Y) IntersectRect(DiagramNode node, (double X, double Y) toward)
    {
        var cx = node.X + node.Width / 2;
        var cy = node.Y + node.Height / 2;
        var dx = toward.X - cx;
        var dy = toward.Y - cy;
        if (Math.Abs(dx) < 0.01 && Math.Abs(dy) < 0.01) return (cx, cy);
        var sx = Math.Abs(dx) > 0.01 ? (node.Width / 2) / Math.Abs(dx) : double.MaxValue;
        var sy = Math.Abs(dy) > 0.01 ? (node.Height / 2) / Math.Abs(dy) : double.MaxValue;
        var s = Math.Min(sx, sy);
        return (cx + dx * s, cy + dy * s);
    }

    private static void AppendOpenArrowSvg(StringBuilder sb, (double X, double Y) from, (double X, double Y) to, string stroke)
    {
        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        var p1 = (to.X - 10 * Math.Cos(angle - 0.45), to.Y - 10 * Math.Sin(angle - 0.45));
        var p2 = (to.X - 10 * Math.Cos(angle + 0.45), to.Y - 10 * Math.Sin(angle + 0.45));
        sb.AppendLine($"<polyline points='{F(p1.Item1)},{F(p1.Item2)} {F(to.X)},{F(to.Y)} {F(p2.Item1)},{F(p2.Item2)}' fill='none' stroke='{stroke}' stroke-width='1.5'/>");
    }

    private static void AppendTriangleSvg(StringBuilder sb, (double X, double Y) from, (double X, double Y) to, string fill, string stroke)
    {
        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        var p1 = (to.X - 13 * Math.Cos(angle - 0.42), to.Y - 13 * Math.Sin(angle - 0.42));
        var p2 = (to.X - 13 * Math.Cos(angle + 0.42), to.Y - 13 * Math.Sin(angle + 0.42));
        sb.AppendLine($"<polygon points='{F(to.X)},{F(to.Y)} {F(p1.Item1)},{F(p1.Item2)} {F(p2.Item1)},{F(p2.Item2)}' fill='{fill}' stroke='{stroke}' stroke-width='1.5'/>");
    }

    private static void AppendDiamondSvg(StringBuilder sb, (double X, double Y) from, (double X, double Y) to, string fill, string stroke)
    {
        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        var p1 = (to.X - 10 * Math.Cos(angle - 0.45), to.Y - 10 * Math.Sin(angle - 0.45));
        var p2 = (to.X - 18 * Math.Cos(angle), to.Y - 18 * Math.Sin(angle));
        var p3 = (to.X - 10 * Math.Cos(angle + 0.45), to.Y - 10 * Math.Sin(angle + 0.45));
        sb.AppendLine($"<polygon points='{F(to.X)},{F(to.Y)} {F(p1.Item1)},{F(p1.Item2)} {F(p2.Item1)},{F(p2.Item2)} {F(p3.Item1)},{F(p3.Item2)}' fill='{fill}' stroke='{stroke}' stroke-width='1.5'/>");
    }

    private static void AppendEndAnnotationSvg(
        StringBuilder sb,
        (double X, double Y) anchor,
        (double X, double Y) next,
        string role,
        VisibilityKind vis,
        string mult)
    {
        if (string.IsNullOrWhiteSpace(role) && string.IsNullOrWhiteSpace(mult)) return;
        var dx = next.X - anchor.X;
        var dy = next.Y - anchor.Y;
        var len = double.Hypot(dx, dy);
        if (len < 1) return;
        var ux = dx / len;
        var uy = dy / len;
        var bx = anchor.X + ux * 20;
        var by = anchor.Y + uy * 20;
        var nx = -uy;
        var ny = ux;

        if (!string.IsNullOrWhiteSpace(mult))
            sb.AppendLine($"<text x='{F(bx + nx * 12)}' y='{F(by + ny * 12 + 4)}' text-anchor='middle' font-size='10.5' fill='#1e293b'>{Esc(mult)}</text>");

        if (!string.IsNullOrWhiteSpace(role))
            sb.AppendLine($"<text x='{F(bx - nx * 14)}' y='{F(by - ny * 14 + 4)}' text-anchor='middle' font-size='10.5' fill='#1e293b'>{Esc($"{ModelAttribute.FormatVisibility(vis)} {role}")}</text>");
    }

    private static string Esc(string text) => WebUtility.HtmlEncode(text ?? string.Empty);
    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    private static string ToCssColor(string argb) => argb.Length == 9 && argb.StartsWith('#') ? $"#{argb[3..]}" : argb;
}