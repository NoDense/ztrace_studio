using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official Communication Flow (IpcGraph): actors as rectangles, directional
/// objects (queues, semaphores) as ellipses and bi-directional objects
/// (mutexes) as hexagons. Edges are colored by the actor performing the
/// operation and show successful send/receive and lock/unlock events.
/// "Actors Only" aggregates directional object flows into direct actor
/// edges and hides mutex dependencies, matching the official View modes.
/// </summary>
public sealed class CommunicationFlowPanel : Control
{
    private static readonly Color MutedColor = Color.FromArgb(0x66, 0x66, 0x66);
    private static readonly Color TextColor = Color.FromArgb(0x33, 0x33, 0x33);
    private static readonly Color BackgroundColor =
        Color.FromArgb(0xF7, 0xF8, 0xFA);

    private readonly Font _font = new("Segoe UI", 8.5f);
    private readonly Font _fontSmall = new("Segoe UI", 8f);
    private readonly List<GraphNode> _nodes = new();
    private readonly List<GraphEdge> _edges = new();

    private DemoTrace _trace;
    private bool _actorsOnly;
    private double _zoom = 1.0;
    private GraphNode _hover;

    public event EventHandler<TraceObject> ObjectActivated;
    public event EventHandler<TraceCommunicationEvent> ActorActivated;

    public CommunicationFlowPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = BackgroundColor;
        Cursor = Cursors.Hand;
    }

    public bool ActorsOnly
    {
        get => _actorsOnly;
        set
        {
            if (_actorsOnly == value) return;
            _actorsOnly = value;
            Rebuild();
            Invalidate();
        }
    }

    public int NodeCount => _nodes.Count;
    public int EdgeCount => _edges.Count;

    public void UpdateTrace(DemoTrace trace, bool preserveState = false)
    {
        _trace = trace;
        if (!preserveState) _zoom = 1.0;
        _hover = null;
        Rebuild();
        Invalidate();
    }

    public void ZoomIn()
    {
        _zoom = Math.Min(2.5, _zoom * 1.2);
        Invalidate();
    }

    public void ZoomOut()
    {
        _zoom = Math.Max(0.4, _zoom / 1.2);
        Invalidate();
    }

    public void Fit()
    {
        _zoom = 1.0;
        Invalidate();
    }

    public GraphNode HitTestNode(Point location)
    {
        for (int i = _nodes.Count - 1; i >= 0; i--)
        {
            if (_nodes[i].Rect.Contains(location)) return _nodes[i];
        }
        return null;
    }

    public void ActivateNodeAt(Point location)
    {
        GraphNode node = HitTestNode(location);
        if (node == null) return;
        if (node.Object != null)
        {
            ObjectActivated?.Invoke(this, node.Object);
        }
        else if (node.FirstEvent != null)
        {
            ActorActivated?.Invoke(this, node.FirstEvent);
        }
    }

    private void Rebuild()
    {
        _nodes.Clear();
        _edges.Clear();
        if (_trace == null) return;

        List<TraceObject> objects = _trace.Objects
            .Where(obj => obj.Communications.Count > 0)
            .ToList();

        var actorNodes = new Dictionary<string, GraphNode>(
            StringComparer.Ordinal);
        foreach (TraceObject obj in objects)
        {
            foreach (TraceCommunicationEvent ev in obj.Communications)
            {
                if (string.IsNullOrEmpty(ev.ActorName)) continue;
                if (!actorNodes.TryGetValue(ev.ActorName,
                        out GraphNode node))
                {
                    node = new GraphNode
                    {
                        Kind = NodeKind.Actor,
                        Name = ev.ActorName,
                        Color = ActorColorFor(ev.ActorName,
                            ev.ActorColor),
                        FirstEvent = ev,
                    };
                    actorNodes[ev.ActorName] = node;
                }
            }
        }

        if (_actorsOnly)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            var flows = new List<(string Sender, string Receiver,
                Color Color)>();
            foreach (TraceObject obj in objects)
            {
                if (IsBidirectional(obj.Type)) continue;
                var senders = new HashSet<string>(StringComparer.Ordinal);
                var receivers = new HashSet<string>(StringComparer.Ordinal);
                foreach (TraceCommunicationEvent ev in obj.Communications)
                {
                    if (ev.Kind == TraceCommunicationKind.Send)
                        senders.Add(ev.ActorName);
                    else if (ev.Kind == TraceCommunicationKind.Receive)
                        receivers.Add(ev.ActorName);
                }
                foreach (string sender in senders)
                {
                    if (!actorNodes.TryGetValue(sender, out GraphNode from))
                        continue;
                    foreach (string receiver in receivers)
                    {
                        if (string.Equals(sender, receiver,
                                StringComparison.Ordinal))
                            continue;
                        if (!actorNodes.TryGetValue(receiver,
                                out GraphNode to))
                            continue;
                        used.Add(sender);
                        used.Add(receiver);
                        flows.Add((sender, receiver, from.Color));
                    }
                }
            }
            foreach (GraphNode actor in actorNodes.Values)
            {
                if (used.Contains(actor.Name)) _nodes.Add(actor);
            }
            foreach (var flow in flows)
            {
                if (!actorNodes.TryGetValue(flow.Sender,
                        out GraphNode from) ||
                    !actorNodes.TryGetValue(flow.Receiver,
                        out GraphNode to))
                    continue;
                AddEdge(from, to, flow.Color, arrow: true);
            }
        }
        else
        {
            foreach (GraphNode actor in actorNodes.Values) _nodes.Add(actor);
            foreach (TraceObject obj in objects)
            {
                var objectNode = new GraphNode
                {
                    Kind = IsBidirectional(obj.Type)
                        ? NodeKind.BiObject : NodeKind.DirectionalObject,
                    Name = string.IsNullOrEmpty(obj.Name)
                        ? obj.Type : obj.Name,
                    Object = obj,
                    Color = Color.White,
                    ObjectType = obj.Type,
                };
                _nodes.Add(objectNode);

                var senders = new Dictionary<string, TraceCommunicationEvent>(
                    StringComparer.Ordinal);
                var receivers = new Dictionary<string,
                    TraceCommunicationEvent>(StringComparer.Ordinal);
                var users = new Dictionary<string, TraceCommunicationEvent>(
                    StringComparer.Ordinal);
                foreach (TraceCommunicationEvent ev in obj.Communications)
                {
                    if (ev.Kind == TraceCommunicationKind.Send)
                        senders[ev.ActorName] = ev;
                    else if (ev.Kind == TraceCommunicationKind.Receive)
                        receivers[ev.ActorName] = ev;
                    else
                        users[ev.ActorName] = ev;
                }
                if (objectNode.Kind == NodeKind.BiObject)
                {
                    foreach (KeyValuePair<string, TraceCommunicationEvent>
                        pair in users)
                    {
                        if (!actorNodes.TryGetValue(pair.Key,
                                out GraphNode actor))
                            continue;
                        AddEdge(actor, objectNode, actor.Color,
                            arrow: false);
                    }
                }
                else
                {
                    foreach (KeyValuePair<string, TraceCommunicationEvent>
                        pair in senders)
                    {
                        if (!actorNodes.TryGetValue(pair.Key,
                                out GraphNode actor))
                            continue;
                        AddEdge(actor, objectNode, actor.Color,
                            arrow: true);
                    }
                    foreach (KeyValuePair<string, TraceCommunicationEvent>
                        pair in receivers)
                    {
                        if (!actorNodes.TryGetValue(pair.Key,
                                out GraphNode actor))
                            continue;
                        AddEdge(objectNode, actor, actor.Color,
                            arrow: true);
                    }
                }
            }
        }

        AssignLevels();
    }

    private void AddEdge(GraphNode from, GraphNode to, Color color,
        bool arrow)
    {
        foreach (GraphEdge edge in _edges)
        {
            if (ReferenceEquals(edge.From, from) &&
                ReferenceEquals(edge.To, to))
            {
                return;
            }
            // Actor-only flows can be reciprocal (two semaphores in
            // opposite directions). Merge them into one double-headed edge
            // instead of drawing a backward curve over both nodes.
            if (_actorsOnly && arrow && edge.Arrow &&
                ReferenceEquals(edge.From, to) &&
                ReferenceEquals(edge.To, from))
            {
                edge.Both = true;
                return;
            }
        }
        _edges.Add(new GraphEdge
        {
            From = from,
            To = to,
            Color = color,
            Arrow = arrow,
        });
    }

    private Color ActorColorFor(string name, Color fallback)
    {
        if (_trace != null && !string.IsNullOrEmpty(name))
        {
            TraceActor actor = _trace.Actors.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, name,
                    StringComparison.Ordinal));
            if (actor != null) return actor.Color;
        }
        return fallback;
    }

    private static bool IsBidirectional(string type) =>
        string.Equals(type, "Mutex", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(type, "Condvar", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(type, "Futex", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(type, "Spinlock", StringComparison.OrdinalIgnoreCase);

    private void AssignLevels()
    {
        foreach (GraphNode node in _nodes)
        {
            node.Level = 0;
            node.Visited = false;
        }
        var adjacency = new Dictionary<GraphNode, List<GraphNode>>();
        foreach (GraphNode node in _nodes)
            adjacency[node] = new List<GraphNode>();
        foreach (GraphEdge edge in _edges)
        {
            if (!adjacency.TryGetValue(edge.From, out var list))
                continue;
            list.Add(edge.To);
        }

        // BFS over directed edges; cycles are cut by the visited set.
        int baseLevel = 0;
        while (true)
        {
            GraphNode root = null;
            foreach (GraphNode node in _nodes)
            {
                if (node.Visited) continue;
                if (root == null ||
                    (node.Kind == NodeKind.Actor &&
                     root.Kind != NodeKind.Actor))
                {
                    root = node;
                }
                if (node.Kind == NodeKind.Actor) break;
            }
            if (root == null) break;
            var queue = new Queue<GraphNode>();
            root.Visited = true;
            root.Level = baseLevel;
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                GraphNode current = queue.Dequeue();
                foreach (GraphNode next in adjacency[current])
                {
                    if (next.Visited) continue;
                    next.Visited = true;
                    next.Level = current.Level + 1;
                    queue.Enqueue(next);
                }
            }
            baseLevel = 0;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.Clear(BackgroundColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint =
            System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        if (_trace == null || _nodes.Count == 0)
        {
            using var gray = new SolidBrush(MutedColor);
            g.DrawString(_trace == null
                ? "No trace loaded"
                : "No communication in this trace.", _font, gray, 20, 20);
            return;
        }

        LayoutNodes();
        DrawEdges(g);
        foreach (GraphNode node in _nodes) DrawNode(g, node);
    }

    private void LayoutNodes()
    {
        int levels = 1;
        foreach (GraphNode node in _nodes)
        {
            if (node.Level >= levels) levels = node.Level + 1;
        }
        levels = Math.Min(levels, 8);
        foreach (GraphNode node in _nodes)
        {
            if (node.Level >= levels) node.Level = levels - 1;
        }

        var columns = new List<List<GraphNode>>();
        for (int i = 0; i < levels; i++)
            columns.Add(new List<GraphNode>());
        foreach (GraphNode node in _nodes)
            columns[node.Level].Add(node);
        foreach (List<GraphNode> column in columns)
        {
            column.Sort((a, b) =>
            {
                int byKind = a.Kind.CompareTo(b.Kind);
                return byKind != 0 ? byKind
                    : string.Compare(a.Name, b.Name,
                        StringComparison.Ordinal);
            });
        }

        float margin = 28;
        float usableWidth = Math.Max(80, Width - margin * 2);
        float usableHeight = Math.Max(80, Height - margin * 2);
        float columnWidth = usableWidth / levels;
        float maxColumnHeight = 0;
        foreach (List<GraphNode> column in columns)
        {
            float height = column.Count * 66;
            if (height > maxColumnHeight) maxColumnHeight = height;
        }
        double autoFit = 1.0;
        if (maxColumnHeight > usableHeight)
            autoFit = Math.Max(0.35, usableHeight / maxColumnHeight);
        double scale = Math.Min(2.5, autoFit * _zoom);

        for (int i = 0; i < columns.Count; i++)
        {
            List<GraphNode> column = columns[i];
            float x = margin + columnWidth * i + columnWidth / 2f;
            float total = column.Count * 66f * (float)scale;
            float y = (Height - total) / 2f;
            foreach (GraphNode node in column)
            {
                float width = 130;
                float height = node.Kind == NodeKind.Actor ? 34 : 48;
                node.Rect = new RectangleF(
                    x - width * (float)scale / 2f,
                    y,
                    width * (float)scale,
                    height * (float)scale);
                y += 66f * (float)scale;
            }
        }
    }

    private void DrawEdges(Graphics g)
    {
        foreach (GraphEdge edge in _edges)
        {
            PointF start = RightCenter(edge.From);
            PointF end = LeftCenter(edge.To);
            using var pen = new Pen(edge.Color, 1.6f);
            using var path = new GraphicsPath();
            float control = Math.Max(30f,
                Math.Abs(end.X - start.X) * 0.5f);
            path.AddBezier(start,
                new PointF(start.X + control, start.Y),
                new PointF(end.X - control, end.Y), end);
            g.DrawPath(pen, path);
            if (edge.Arrow) DrawArrow(g, edge.Color, end, start);
            if (edge.Both) DrawArrow(g, edge.Color, start, end);
        }
    }

    private static void DrawArrow(Graphics g, Color color, PointF tip,
        PointF from)
    {
        double angle = Math.Atan2(tip.Y - from.Y, tip.X - from.X);
        const float size = 8f;
        var points = new[]
        {
            tip,
            new PointF(
                tip.X - (float)(size * Math.Cos(angle - 0.45)),
                tip.Y - (float)(size * Math.Sin(angle - 0.45))),
            new PointF(
                tip.X - (float)(size * Math.Cos(angle + 0.45)),
                tip.Y - (float)(size * Math.Sin(angle + 0.45))),
        };
        using var brush = new SolidBrush(color);
        g.FillPolygon(brush, points);
    }

    private static PointF RightCenter(GraphNode node) =>
        new(node.Rect.Right, node.Rect.Top + node.Rect.Height / 2);

    private static PointF LeftCenter(GraphNode node) =>
        new(node.Rect.Left, node.Rect.Top + node.Rect.Height / 2);

    private void DrawNode(Graphics g, GraphNode node)
    {
        bool hover = ReferenceEquals(node, _hover);
        using var border = new Pen(hover ? Color.DodgerBlue : Color.Black,
            hover ? 2f : 1f);
        using var fill = new SolidBrush(Color.White);
        using var text = new SolidBrush(TextColor);
        if (node.Kind == NodeKind.Actor)
        {
            g.FillRectangle(fill, node.Rect);
            g.DrawRectangle(border, node.Rect.X, node.Rect.Y,
                node.Rect.Width, node.Rect.Height);
            using (var chip = new SolidBrush(node.Color))
            {
                g.FillRectangle(chip,
                    node.Rect.X + 6, node.Rect.Y + 8,
                    10, node.Rect.Height - 16);
            }
            DrawCentered(g, node.Name, text,
                new RectangleF(node.Rect.X + 22, node.Rect.Y,
                    node.Rect.Width - 26, node.Rect.Height));
        }
        else if (node.Kind == NodeKind.BiObject)
        {
            using var path = HexagonPath(node.Rect);
            g.FillPath(fill, path);
            g.DrawPath(border, path);
            DrawCentered(g, node.Name, text, node.Rect);
        }
        else
        {
            g.FillEllipse(fill, node.Rect);
            g.DrawEllipse(border, node.Rect);
            DrawCentered(g, node.Name, text, node.Rect);
        }
    }

    private static GraphicsPath HexagonPath(RectangleF rect)
    {
        float inset = rect.Width * 0.18f;
        var path = new GraphicsPath();
        path.AddPolygon(new[]
        {
            new PointF(rect.Left + inset, rect.Top),
            new PointF(rect.Right - inset, rect.Top),
            new PointF(rect.Right, rect.Top + rect.Height / 2),
            new PointF(rect.Right - inset, rect.Bottom),
            new PointF(rect.Left + inset, rect.Bottom),
            new PointF(rect.Left, rect.Top + rect.Height / 2),
        });
        return path;
    }

    private void DrawCentered(Graphics g, string value, Brush brush,
        RectangleF rect)
    {
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };
        g.DrawString(value ?? "", _fontSmall, brush, rect, format);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        GraphNode hover = HitTestNode(e.Location);
        if (ReferenceEquals(hover, _hover)) return;
        _hover = hover;
        Cursor = hover == null ? Cursors.Hand : Cursors.Arrow;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left) ActivateNodeAt(e.Location);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font.Dispose();
            _fontSmall.Dispose();
        }
        base.Dispose(disposing);
    }

    public sealed class GraphNode
    {
        public NodeKind Kind;
        public string Name = "";
        public string ObjectType = "";
        public Color Color;
        public TraceObject Object;
        public TraceCommunicationEvent FirstEvent;
        public int Level;
        public bool Visited;
        public RectangleF Rect;

        public override string ToString() => Name;
    }

    public enum NodeKind
    {
        Actor,
        DirectionalObject,
        BiObject,
    }

    private sealed class GraphEdge
    {
        public GraphNode From;
        public GraphNode To;
        public Color Color;
        public bool Arrow;
        public bool Both;
    }
}
