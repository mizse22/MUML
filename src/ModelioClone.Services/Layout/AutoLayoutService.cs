using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Layout;
using Microsoft.Msagl.Layout.Layered;
using ModelioClone.Core.Commands;
using ModelioClone.Core.Diagrams;

namespace ModelioClone.Services.Layout;

public enum LayoutMode
{
    HierarchicalTree,
    RemoveOverlapsOnly
}

public sealed class AutoLayoutService
{
    public IModelCommand CreateLayoutCommand(Diagram diagram, LayoutMode mode, double margin = 40, double spacing = 40)
    {
        var targets = mode == LayoutMode.HierarchicalTree
            ? ComputeHierarchicalLayout(diagram, margin, spacing)
            : ComputeOverlapRemoval(diagram, spacing);

        var commands = targets
            .Select(kv => (IModelCommand)new MoveNodeCommand(kv.Key, Math.Round(kv.Value.X, 1), Math.Round(kv.Value.Y, 1)))
            .ToList();

        return new CompositeCommand($"Auto-Layout ({mode})", commands);
    }

    private static Dictionary<DiagramNode, (double X, double Y)> ComputeHierarchicalLayout(
        Diagram diagram, double margin, double spacing)
    {
        var result = new Dictionary<DiagramNode, (double X, double Y)>();
        if (diagram.Nodes.Count == 0)
            return result;

        var graph = new GeometryGraph();
        var map = new Dictionary<Guid, Node>();

        foreach (var node in diagram.Nodes)
        {
            var rect = CurveFactory.CreateRectangle(node.Width, node.Height, new Point());
            var msaglNode = new Node(rect, node);
            graph.Nodes.Add(msaglNode);
            map[node.Id] = msaglNode;
        }

        foreach (var edge in diagram.Edges)
        {
            if (map.TryGetValue(edge.SourceNodeId, out var src) &&
                map.TryGetValue(edge.TargetNodeId, out var dst) &&
                src != dst)
            {
                graph.Edges.Add(new Edge(src, dst));
            }
        }

        var settings = new SugiyamaLayoutSettings
        {
            NodeSeparation = spacing,
            LayerSeparation = spacing * 1.5
        };

        var layout = new LayeredLayout(graph, settings);
        layout.Run();
        graph.UpdateBoundingBox();

        var minX = graph.Nodes.Min(n => n.Center.X - n.Width / 2);
        var maxY = graph.Nodes.Max(n => n.Center.Y + n.Height / 2);

        foreach (var msaglNode in graph.Nodes)
        {
            var dNode = (DiagramNode)msaglNode.UserData;
            var x = (msaglNode.Center.X - msaglNode.Width / 2) - minX + margin;
            var y = (maxY - (msaglNode.Center.Y + msaglNode.Height / 2)) + margin;
            result[dNode] = (x, y);
        }

        return result;
    }

    private static Dictionary<DiagramNode, (double X, double Y)> ComputeOverlapRemoval(
        Diagram diagram, double spacing)
    {
        var positions = diagram.Nodes.ToDictionary(n => n, n => (X: n.X, Y: n.Y));

        for (int iter = 0; iter < 50; iter++)
        {
            bool moved = false;
            for (int i = 0; i < diagram.Nodes.Count; i++)
            {
                for (int j = i + 1; j < diagram.Nodes.Count; j++)
                {
                    var a = diagram.Nodes[i];
                    var b = diagram.Nodes[j];
                    var pa = positions[a];
                    var pb = positions[b];

                    var dx = (pb.X + b.Width / 2) - (pa.X + a.Width / 2);
                    var dy = (pb.Y + b.Height / 2) - (pa.Y + a.Height / 2);
                    var overlapX = (a.Width + b.Width) / 2 + spacing - Math.Abs(dx);
                    var overlapY = (a.Height + b.Height) / 2 + spacing - Math.Abs(dy);

                    if (overlapX > 0 && overlapY > 0)
                    {
                        moved = true;
                        if (overlapX < overlapY)
                        {
                            var shift = overlapX / 2 * (dx >= 0 ? 1 : -1);
                            positions[a] = (Math.Max(10, pa.X - shift), pa.Y);
                            positions[b] = (Math.Max(10, pb.X + shift), pb.Y);
                        }
                        else
                        {
                            var shift = overlapY / 2 * (dy >= 0 ? 1 : -1);
                            positions[a] = (pa.X, Math.Max(10, pa.Y - shift));
                            positions[b] = (pb.X, Math.Max(10, pb.Y + shift));
                        }
                    }
                }
            }

            if (!moved)
                break;
        }

        return positions;
    }
}