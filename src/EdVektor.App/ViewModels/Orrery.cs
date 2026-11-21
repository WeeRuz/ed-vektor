using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// The orrery: the system seen from above, every body on its orbit round what it circles (a star, a planet or the
/// barycentre of a pair). Not to scale: orbits keep their order but are spaced evenly, so every moon can be seen. The
/// bodies stand where the journal's orbit angles put them now; <see cref="Update"/> moves them on.
/// </summary>
public sealed class Orrery
{
    /// <summary>Space between neighbouring orbits, in the orrery's own units (a disc is drawn the same size whatever the zoom).</summary>
    private const double Gap = 10;

    /// <summary>Room round the edge, for the outermost labels.</summary>
    private const double Margin = 40;

    private readonly Node _root;

    private Orrery(Node root, IReadOnlyList<OrreryItem> bodies, IReadOnlyList<OrreryItem> orbits)
    {
        _root = root;
        Bodies = bodies;
        Orbits = orbits;
        Size = 2 * (root.Extent + Margin);
    }

    public static Orrery Empty { get; } = new(new Node("root", null, null), [], []);

    /// <summary>Every body, to draw and click.</summary>
    public IReadOnlyList<OrreryItem> Bodies { get; }

    /// <summary>Every orbit (bodies and barycentres that circle something).</summary>
    public IReadOnlyList<OrreryItem> Orbits { get; }

    /// <summary>The body your ship is at, drawn with a little blue ship beside it; null when not known.</summary>
    public OrreryItem? Ship { get; private init; }

    /// <summary>Width and height of the drawing.</summary>
    public double Size { get; }

    public static Orrery Build(SystemScan sys, IEnumerable<BodyRowViewModel> rows)
    {
        var nodes = new Dictionary<string, Node>();
        Node Get(string key, BodyRowViewModel? row = null, Orbit? orbit = null)
        {
            if (!nodes.TryGetValue(key, out var n)) nodes[key] = n = new Node(key, row, orbit);
            n.Row ??= row;
            n.Orbit ??= orbit;
            return n;
        }
        static string Key((string Kind, int Id) p) => (p.Kind == "Null" ? "N" : "B") + p.Id;

        foreach (var row in rows)
        {
            var b = row.Body;
            var node = Get("B" + b.BodyId, row, b.Orbit);
            node.SortKey = b.Orbit?.SemiMajorAxisLs ?? b.SemiMajorAxisLs ?? b.DistanceLs;
            // What it circles, nearest first; a belt's ring is not a place, so the ring's owner stands in.
            var chain = b.Parents.Where(p => p.Kind != "Ring").ToList();
            if (chain.Count == 0) continue;
            node.ParentKey ??= Key(chain[0]);
            for (var i = 0; i + 1 < chain.Count; i++)
                if (chain[i].Kind == "Null")
                {
                    var bary = Get(Key(chain[i]), null, sys.Barycentres.GetValueOrDefault(chain[i].Id));
                    bary.ParentKey ??= Key(chain[i + 1]);
                }
            if (chain[^1].Kind == "Null") Get(Key(chain[^1]), null, sys.Barycentres.GetValueOrDefault(chain[^1].Id));
        }
        foreach (var n in nodes.Values.ToList())
            if (n.ParentKey is { } pk) Get(pk).Children.Add(n);
        foreach (var n in nodes.Values.Where(n => n.Row is null && n.Orbit is not null)) n.SortKey = n.Orbit!.SemiMajorAxisLs;
        foreach (var n in nodes.Values.Where(n => n.Row is null && n.Orbit is null && n.Children.Count > 0))
            n.SortKey = n.Children.Min(c => c.SortKey);

        var roots = nodes.Values.Where(n => n.ParentKey is null || !nodes.ContainsKey(n.ParentKey)).ToList();
        var root = roots.Count == 1 ? roots[0] : new Node("root", null, null);
        if (roots.Count != 1) root.Children.AddRange(roots);

        Lay(root);
        var bodies = nodes.Values.Where(n => n.Row is not null).Select(n => n.Item).ToList();
        var orbits = nodes.Values.Concat([root]).Distinct().Where(n => n.Radius > 0).Select(n => n.Item).ToList();
        var orrery = new Orrery(root, bodies, orbits)
        {
            Ship = sys.ShipBodyId is { } at && nodes.TryGetValue("B" + at, out var shipNode) && shipNode.Row is not null ? shipNode.Item : null,
        };
        orrery.Update(DateTimeOffset.UtcNow);
        return orrery;
    }

    /// <summary>The bodies moved (<see cref="Update"/>).</summary>
    public event Action? Moved;

    /// <summary>Puts every body where its orbit has taken it by now.</summary>
    public void Update(DateTimeOffset now)
    {
        Place(_root, 0, 0, now);
        Moved?.Invoke();
    }

    /// <summary>Orbit radii, innermost first, each leaving room for what circles the body inside it.</summary>
    private static void Lay(Node node)
    {
        var own = node.Row is { } row ? DiscSize(row) / 2 : 0;
        var reach = own;
        Node? before = null;
        foreach (var child in node.Children.OrderBy(c => c.SortKey))
        {
            Lay(child);
            child.Item.Inside = before?.Item;
            node.Item.Children.Add(child.Item);
            before = child;
            child.Radius = reach + Gap + child.Extent;
            reach = child.Radius + child.Extent;
        }
        node.Extent = Math.Max(reach, own + 6);
        // Bodies that circle a barycentre together are spread round it when the journal gave no angles.
        var spread = node.Children.Where(c => c.Orbit is null).ToList();
        for (var i = 0; i < spread.Count; i++) spread[i].Fallback = 90 + i * 360.0 / spread.Count + node.Key.Length * 37;
    }

    private static void Place(Node node, double x, double y, DateTimeOffset now)
    {
        foreach (var child in node.Children)
        {
            var deg = child.Orbit?.AngleAt(now) ?? child.Fallback;
            child.Item.Circle(node.Item, deg * Math.PI / 180, child.Radius);
            Place(child, 0, 0, now);
        }
    }

    /// <summary>A disc a little smaller than in the strip, so systems with many moons still fit.</summary>
    internal static double DiscSize(BodyRowViewModel row) => Math.Max(8, row.StripDiameter * (row.Body.IsStar ? 0.7 : 0.75));

    private sealed class Node(string key, BodyRowViewModel? row, Orbit? orbit)
    {
        public string Key { get; } = key;
        public BodyRowViewModel? Row { get; set; } = row;
        public Orbit? Orbit { get; set; } = orbit;
        public string? ParentKey { get; set; }
        public List<Node> Children { get; } = [];
        public double SortKey { get; set; }
        public double Radius { get; set; }
        public double Extent { get; set; }
        public double Fallback { get; set; }

        private OrreryItem? _item;
        public OrreryItem Item => _item ??= new OrreryItem(Row);
    }
}

/// <summary>A body or barycentre in the orrery: what it circles, how far out and where on the orbit it is now.</summary>
public sealed class OrreryItem(BodyRowViewModel? row)
{
    public BodyRowViewModel? Row { get; } = row;

    /// <summary>The disc's diameter on screen.</summary>
    public double Size { get; } = row is null ? 0 : Orrery.DiscSize(row);

    /// <summary>Moons have their names smaller than stars and planets.</summary>
    public bool IsMoonName => Row is { } r && (r.Body.IsMoon || r.Designation.IsMoon);

    /// <summary>The orbit is a barycentre's (drawn dashed).</summary>
    public bool IsBarycentre => Row is null;

    /// <summary>What it circles; null for the middle of the system.</summary>
    public OrreryItem? Parent { get; private set; }

    /// <summary>Where on its orbit it is, in radians, counter-clockwise from the right.</summary>
    public double Angle { get; private set; }

    /// <summary>What circles it.</summary>
    public List<OrreryItem> Children { get; } = [];

    /// <summary>The body on the next orbit in round the same parent, which it must stay outside of.</summary>
    public OrreryItem? Inside { get; internal set; }

    /// <summary>The orbit's radius in the orrery's units.</summary>
    public double OrbitRadius { get; private set; }

    /// <summary>
    /// A moon (or a barycentre of moons): hidden behind its planet until you zoom in far enough to tell them apart.
    /// Planets and stars are always shown, pushed out from their parent if need be.
    /// </summary>
    public bool IsMoon => Row is { } r ? r.Body.IsMoon || r.Designation.IsMoon : Parent?.Row is { Body.IsStar: false };

    /// <summary>How far from its parent's middle it has to stand to be seen beside it.</summary>
    public double MinDistance => ((Parent?.Size ?? 0) + Size) / 2 + (IsMoon ? 3 : 6);

    internal void Circle(OrreryItem parent, double angle, double radius) => (Parent, Angle, OrbitRadius) = (parent, angle, radius);
}
