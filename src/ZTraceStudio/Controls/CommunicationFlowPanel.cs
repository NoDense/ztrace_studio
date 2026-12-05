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
    private readonly List<GraphNode> _allNodes = new();
    private readonly List<GraphEdge> _allEdges = new();
    private readonly HashSet<string> _hiddenNodeKeys =
        new(StringComparer.Ordinal);
    private readonly ContextMenuStrip _nodeMenu = new();

    private DemoTrace _trace;
    private bool _actorsOnly;
    private double _zoom = 1.0;
    private GraphNode _hover;
    private HashSet<string> _selectedNodeKeys;
    private string _connectedNodeKey;
    private int _connectedSteps;
    private bool _connectedOnly;
    private double? _rangeStart;
    private double? _rangeEnd;

    public event EventHandler<TraceObject> ObjectActivated;
    public event EventHandler<TraceCommunicationEvent> ActorActivated;

    public CommunicationFlowPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = BackgroundColor;
        Cursor = Cursors.Hand;
        _nodeMenu.ShowImageMargin = false;
        _nodeMenu.RenderMode = ToolStripRenderMode.System;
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

    /// <summary>
    /// Shared Filter view state. Hidden kernel objects are omitted from the
    /// graph; actor visibility is handled by the lane/legend selection.
    /// </summary>
    public TraceFilter Filter { get; set; }

    public void RefreshFilter()
    {
        Rebuild();
        Invalidate();
    }

    public int NodeCount => _nodes.Count;
    public int EdgeCount => _edges.Count;
    public int AllNodeCount => _allNodes.Count;
    public IReadOnlyList<GraphNode> Nodes => _nodes;
    public IReadOnlyList<GraphNode> AllNodes => _allNodes;
    public (double Start, double End)? Range =>
        _rangeStart.HasValue && _rangeEnd.HasValue
            ? (_rangeStart.Value, _rangeEnd.Value)
            : ((double, double)?)null;

    /// <summary>
    /// Restricts the graph to communications inside [start, end]. Passing
    /// nulls restores the full-trace graph. Values are clamped to the trace.
    /// </summary>
    public void SetRange(double? start, double? end)
    {
        if (_trace == null || !start.HasValue || !end.HasValue ||
            !IsFinite(start.Value) || !IsFinite(end.Value))
        {
            _rangeStart = null;
            _rangeEnd = null;
        }
        else
        {
            double low = Math.Max(_trace.Start,
                Math.Min(start.Value, end.Value));
            double high = Math.Min(_trace.End,
                Math.Max(start.Value, end.Value));
            if (high < low)
            {
                _rangeStart = null;
                _rangeEnd = null;
            }
            else
            {
                _rangeStart = low;
                _rangeEnd = high;
            }
        }
        Rebuild();
        Invalidate();
    }

    public void UpdateTrace(DemoTrace trace, bool preserveState = false)
    {
        _trace = trace;
        if (!preserveState)
        {
            _zoom = 1.0;
            _hiddenNodeKeys.Clear();
            _selectedNodeKeys = null;
            _connectedNodeKey = null;
            _connectedSteps = 0;
            _connectedOnly = false;
            _rangeStart = null;
            _rangeEnd = null;
        }
        else if (_trace != null && _rangeStart.HasValue)
        {
            _rangeStart = Math.Max(_trace.Start, _rangeStart.Value);
            _rangeEnd = Math.Min(_trace.End, _rangeEnd.Value);
            if (_rangeEnd < _rangeStart)
            {
                _rangeStart = null;
                _rangeEnd = null;
            }
        }
        _hover = null;
        Rebuild();
        Invalidate();
    }

    /// <summary>Clears hidden nodes, the Select Objects filter and the
    /// connected-node view.</summary>
    public void ShowAll()
    {
        _hiddenNodeKeys.Clear();
        _selectedNodeKeys = null;
        _connectedNodeKey = null;
        _connectedSteps = 0;
        _connectedOnly = false;
        ApplyVisibility();
        Invalidate();
    }

    public void HideNode(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        _hiddenNodeKeys.Add(key);
        if (string.Equals(_connectedNodeKey, key,
                StringComparison.Ordinal))
        {
            _connectedNodeKey = null;
        }
        ApplyVisibility();
        Invalidate();
    }

    /// <summary>null restores all nodes; an empty set hides everything.</summary>
    public void SelectNodes(IEnumerable<string> keys)
    {
        _selectedNodeKeys = keys == null
            ? null
            : new HashSet<string>(keys, StringComparer.Ordinal);
        if (_selectedNodeKeys != null &&
            !string.IsNullOrEmpty(_connectedNodeKey) &&
            !_selectedNodeKeys.Contains(_connectedNodeKey))
        {
            _connectedNodeKey = null;
        }
        ApplyVisibility();
        Invalidate();
    }

    /// <summary>
    /// Shows the directed-communication neighbourhood of a node. steps=0
    /// means unlimited; only=true keeps just the traversed edges.
    /// </summary>
    public void ShowConnected(string key, int steps, bool only)
    {
        _connectedNodeKey = key;
        _connectedSteps = Math.Max(0, steps);
        _connectedOnly = only;
        ApplyVisibility();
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
        _allNodes.Clear();
        _allEdges.Clear();
        if (_trace == null)
        {
            ApplyVisibility();
            return;
        }

        var objects = new List<(TraceObject Object,
            List<TraceCommunicationEvent> Events)>();
        foreach (TraceObject candidate in _trace.Objects)
        {
            if (Filter != null && !Filter.IsObjectVisible(candidate.Key))
                continue;
            List<TraceCommunicationEvent> events =
                CommunicationsInRange(candidate);
            if (events.Count > 0)
                objects.Add((candidate, events));
        }

        var actorNodes = new Dictionary<string, GraphNode>(
            StringComparer.Ordinal);
        foreach (var entry in objects)
        {
            foreach (TraceCommunicationEvent ev in entry.Events)
            {
                if (string.IsNullOrEmpty(ev.ActorName)) continue;
                if (!actorNodes.TryGetValue(ev.ActorName,
                        out GraphNode node))
                {
                    node = new GraphNode
                    {
                        Kind = NodeKind.Actor,
                        Key = "Actor/" + ev.ActorName,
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
            foreach (var entry in objects)
            {
                TraceObject obj = entry.Object;
                if (IsBidirectional(obj)) continue;
                var senders = new HashSet<string>(StringComparer.Ordinal);
                var receivers = new HashSet<string>(StringComparer.Ordinal);
                foreach (TraceCommunicationEvent ev in entry.Events)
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
                if (used.Contains(actor.Name)) _allNodes.Add(actor);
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
            foreach (GraphNode actor in actorNodes.Values) _allNodes.Add(actor);
            foreach (var entry in objects)
            {
                TraceObject obj = entry.Object;
                var objectNode = new GraphNode
                {
                    Kind = IsBidirectional(obj)
                        ? NodeKind.BiObject : NodeKind.DirectionalObject,
                    Key = "Object/" + obj.Key,
                    Name = string.IsNullOrEmpty(obj.Name)
                        ? obj.Type : obj.Name,
                    Object = obj,
                    Color = Color.White,
                    ObjectType = obj.Type,
                };
                _allNodes.Add(objectNode);

                var senders = new Dictionary<string, TraceCommunicationEvent>(
                    StringComparer.Ordinal);
                var receivers = new Dictionary<string,
                    TraceCommunicationEvent>(StringComparer.Ordinal);
                var users = new Dictionary<string, TraceCommunicationEvent>(
                    StringComparer.Ordinal);
                foreach (TraceCommunicationEvent ev in entry.Events)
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

        ApplyVisibility();
    }

    private static bool IsFinite(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value);

    private List<TraceCommunicationEvent> CommunicationsInRange(
        TraceObject obj)
    {
        if (!_rangeStart.HasValue || !_rangeEnd.HasValue)
            return obj.Communications;
        double start = _rangeStart.Value;
        double end = _rangeEnd.Value;
        return obj.Communications.Where(ev =>
            ev.Time >= start && ev.Time <= end).ToList();
    }

    private void AddEdge(GraphNode from, GraphNode to, Color color,
        bool arrow)
    {
        foreach (GraphEdge edge in _allEdges)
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
        _allEdges.Add(new GraphEdge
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

    private static bool IsBidirectional(TraceObject obj)
    {
        string type = obj.Type ?? "";
        if (string.Equals(type, "Mutex", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(type, "Condvar",
                StringComparison.OrdinalIgnoreCase) ||
            string.Equals(type, "Futex", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(type, "Spinlock",
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        // Official IpcGraph: a semaphore used as a lock (the same actor
        // both gives and takes) is drawn as a hexagon; a semaphore used to
        // signal another actor stays directional (ellipse).
        if (!string.Equals(type, "Semaphore",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var senders = new HashSet<string>(StringComparer.Ordinal);
        var receivers = new HashSet<string>(StringComparer.Ordinal);
        foreach (TraceCommunicationEvent ev in obj.Communications)
        {
            if (ev.Kind == TraceCommunicationKind.Send)
                senders.Add(ev.ActorName);
            else if (ev.Kind == TraceCommunicationKind.Receive)
                receivers.Add(ev.ActorName);
        }
        return senders.Overlaps(receivers);
    }

    private void ApplyVisibility()
    {
        _nodes.Clear();
        _edges.Clear();
        var visible = new HashSet<GraphNode>();
        foreach (GraphNode node in _allNodes)
        {
            if (_selectedNodeKeys != null &&
                !_selectedNodeKeys.Contains(node.Key))
            {
                continue;
            }
            if (_hiddenNodeKeys.Contains(node.Key)) continue;
            visible.Add(node);
        }

        HashSet<GraphEdge> onlyEdges = null;
        if (!string.IsNullOrEmpty(_connectedNodeKey))
        {
            GraphNode start = _allNodes.FirstOrDefault(node =>
                string.Equals(node.Key, _connectedNodeKey,
                    StringComparison.Ordinal));
            if (start == null)
            {
                _connectedNodeKey = null;
            }
            else if (!visible.Contains(start))
            {
                visible.Clear();
            }
            else
            {
                visible = ComputeConnected(visible, start,
                    out HashSet<GraphEdge> treeEdges,
                    out HashSet<GraphEdge> undirectedEdges);
                if (_connectedOnly)
                {
                    onlyEdges = new HashSet<GraphEdge>(treeEdges);
                    foreach (GraphEdge edge in undirectedEdges)
                        onlyEdges.Add(edge);
                }
            }
        }

        foreach (GraphNode node in _allNodes)
        {
            if (visible.Contains(node)) _nodes.Add(node);
        }
        foreach (GraphEdge edge in _allEdges)
        {
            if (!visible.Contains(edge.From) ||
                !visible.Contains(edge.To))
            {
                continue;
            }
            if (onlyEdges != null && !onlyEdges.Contains(edge)) continue;
            _edges.Add(edge);
        }
        AssignLevels();
    }

    /// <summary>
    /// Directed-communication neighbourhood. Undirected mutex edges are
    /// not traversed, but mutex objects used by reached actors are shown.
    /// </summary>
    private HashSet<GraphNode> ComputeConnected(HashSet<GraphNode> allowed,
        GraphNode start, out HashSet<GraphEdge> treeEdges,
        out HashSet<GraphEdge> undirectedEdges)
    {
        treeEdges = new HashSet<GraphEdge>();
        undirectedEdges = new HashSet<GraphEdge>();
        var connected = new HashSet<GraphNode> { start };
        var frontier = new HashSet<GraphNode> { start };
        int depth = 0;
        while (frontier.Count > 0 &&
               (_connectedSteps <= 0 || depth < _connectedSteps))
        {
            var next = new HashSet<GraphNode>();
            foreach (GraphNode node in frontier)
            {
                foreach (GraphEdge edge in _allEdges)
                {
                    if (!edge.Arrow) continue;
                    GraphNode other = Adjacent(edge, node);
                    if (other == null || !allowed.Contains(other))
                        continue;
                    treeEdges.Add(edge);
                    if (connected.Add(other)) next.Add(other);
                }
            }
            frontier = next;
            depth++;
        }

        foreach (GraphNode node in connected.ToList())
        {
            if (node.Kind != NodeKind.Actor) continue;
            foreach (GraphEdge edge in _allEdges)
            {
                if (edge.Arrow) continue;
                GraphNode other = Adjacent(edge, node);
                if (other == null || other.Kind != NodeKind.BiObject ||
                    !allowed.Contains(other))
                {
                    continue;
                }
                undirectedEdges.Add(edge);
                connected.Add(other);
            }
        }
        return connected;
    }

    private static GraphNode Adjacent(GraphEdge edge, GraphNode node)
    {
        if (ReferenceEquals(edge.From, node)) return edge.To;
        if (ReferenceEquals(edge.To, node)) return edge.From;
        return null;
    }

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
            string message = _trace == null
                ? "No trace loaded"
                : _allNodes.Count == 0
                    ? "No communication in this trace."
                    : "No nodes match the current filter.";
            g.DrawString(message, _font, gray, 20, 20);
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

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Right) return;
        GraphNode node = HitTestNode(e.Location);
        BuildNodeMenu(node);
        _nodeMenu.Show(this, e.Location);
    }

    /// <summary>
    /// Builds (but does not show) the node context menu. Exposed through
    /// reflection in the probe so the menu actions can be exercised without
    /// a UI session.
    /// </summary>
    private void BuildNodeMenu(GraphNode node)
    {
        _nodeMenu.Items.Clear();
        if (node != null)
        {
            var hide = new ToolStripMenuItem("Hide " + node.Name);
            hide.Click += (_, _) => HideNode(node.Key);
            _nodeMenu.Items.Add(hide);
            _nodeMenu.Items.Add(BuildConnectedMenu(
                "Show All Connected", node.Key, only: false));
            _nodeMenu.Items.Add(BuildConnectedMenu(
                "Show All Connected Only", node.Key, only: true));
            _nodeMenu.Items.Add(new ToolStripSeparator());
        }
        var select = new ToolStripMenuItem("Select Objects...");
        select.Click += (_, _) => SelectObjects();
        var showAll = new ToolStripMenuItem("Show All");
        showAll.Click += (_, _) => ShowAll();
        _nodeMenu.Items.Add(select);
        _nodeMenu.Items.Add(showAll);
    }

    private ToolStripMenuItem BuildConnectedMenu(string text, string key,
        bool only)
    {
        var menu = new ToolStripMenuItem(text);
        AddConnectedItem(menu, "1 Step", key, 1, only);
        AddConnectedItem(menu, "2 Steps", key, 2, only);
        AddConnectedItem(menu, "Unlimited", key, 0, only);
        return menu;
    }

    private void AddConnectedItem(ToolStripMenuItem parent, string text,
        string key, int steps, bool only)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => ShowConnected(key, steps, only);
        parent.DropDownItems.Add(item);
    }

    public void SelectObjects()
    {
        using var dialog = new CommunicationFlowSelectForm(
            _allNodes, _selectedNodeKeys);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        var allKeys = new HashSet<string>(_allNodes.Select(n => n.Key),
            StringComparer.Ordinal);
        if (dialog.Result.Count == allKeys.Count &&
            allKeys.All(dialog.Result.Contains))
        {
            SelectNodes(null);
        }
        else
        {
            SelectNodes(dialog.Result);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font.Dispose();
            _fontSmall.Dispose();
            _nodeMenu.Dispose();
        }
        base.Dispose(disposing);
    }

    public sealed class GraphNode
    {
        public NodeKind Kind;
        public string Key = "";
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

/// <summary>
/// Internal Select Objects dialog for Communication Flow: one check box per
/// actor/object in the full graph. A null initial selection means all nodes
/// are checked.
/// </summary>
public sealed class CommunicationFlowSelectForm : Form
{
    private readonly CheckedListBox _list = new();

    public HashSet<string> Result { get; private set; } =
        new(StringComparer.Ordinal);

    public CommunicationFlowSelectForm(
        IEnumerable<CommunicationFlowPanel.GraphNode> nodes,
        HashSet<string> selected)
    {
        Text = "Select Objects";
        ClientSize = new Size(380, 480);
        MinimumSize = new Size(300, 320);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ShowIcon = false;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;

        _list.Dock = DockStyle.Fill;
        _list.CheckOnClick = true;
        _list.IntegralHeight = false;
        _list.BorderStyle = BorderStyle.FixedSingle;
        foreach (CommunicationFlowPanel.GraphNode node in (nodes ??
                     Enumerable.Empty<CommunicationFlowPanel.GraphNode>())
                 .OrderBy(n => n.Kind)
                 .ThenBy(Display, StringComparer.Ordinal))
        {
            int index = _list.Items.Add(new NodeItem(node.Key,
                Display(node)));
            _list.SetItemChecked(index,
                selected == null || selected.Contains(node.Key));
        }

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Height = 38,
            Padding = new Padding(8, 6, 8, 6),
        };
        var cancel = new Button
        {
            Text = "Cancel",
            Size = new Size(78, 26),
            Margin = new Padding(4, 0, 0, 0),
        };
        var ok = new Button
        {
            Text = "OK",
            Size = new Size(78, 26),
            Margin = new Padding(4, 0, 0, 0),
        };
        var clear = new Button
        {
            Text = "Clear",
            Size = new Size(78, 26),
            Margin = new Padding(4, 0, 0, 0),
        };
        var all = new Button
        {
            Text = "Select All",
            Size = new Size(78, 26),
            Margin = new Padding(4, 0, 0, 0),
        };
        cancel.DialogResult = DialogResult.Cancel;
        ok.Click += (_, _) =>
        {
            Result = Collect();
            DialogResult = DialogResult.OK;
            Close();
        };
        all.Click += (_, _) => SetAll(true);
        clear.Click += (_, _) => SetAll(false);
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        buttons.Controls.Add(clear);
        buttons.Controls.Add(all);

        Controls.Add(_list);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    private void SetAll(bool value)
    {
        for (int i = 0; i < _list.Items.Count; i++)
            _list.SetItemChecked(i, value);
    }

    private HashSet<string> Collect()
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (object item in _list.CheckedItems)
        {
            if (item is NodeItem node) result.Add(node.Key);
        }
        return result;
    }

    private static string Display(CommunicationFlowPanel.GraphNode node) =>
        node.Kind == CommunicationFlowPanel.NodeKind.Actor
            ? node.Name + " (Actor)"
            : node.ObjectType + ": " + node.Name;

    private sealed class NodeItem
    {
        public string Key { get; }
        public string Text { get; }

        public NodeItem(string key, string text)
        {
            Key = key;
            Text = text;
        }

        public override string ToString() => Text;
    }
}
