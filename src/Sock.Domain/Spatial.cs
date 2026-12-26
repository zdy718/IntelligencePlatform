namespace Sock.Domain;

public readonly record struct Point(double X, double Y);

/// <summary>
/// Floor-plan polygons in normalized coordinates (0–1 on both axes). The geometry only
/// places zones relative to each other; it makes no claim of centimeter accuracy.
/// </summary>
public static class Geometry
{
    public const int MaxPoints = 64;
    public const double MinArea = 1e-4;

    public static IReadOnlyList<Point> Validate(IReadOnlyList<double[]>? raw)
    {
        if (raw is null || raw.Count < 3) throw new ArgumentException("A polygon needs at least three points.");
        if (raw.Count > MaxPoints) throw new ArgumentException($"A polygon has at most {MaxPoints} points.");
        var pts = new List<Point>(raw.Count);
        foreach (var p in raw)
        {
            if (p is null || p.Length != 2) throw new ArgumentException("Each point is [x, y].");
            if (!double.IsFinite(p[0]) || !double.IsFinite(p[1]) || p[0] is < 0 or > 1 || p[1] is < 0 or > 1)
                throw new ArgumentException("Coordinates are fractions of the floor plan, between 0 and 1.");
            pts.Add(new Point(p[0], p[1]));
        }
        if (Area(pts) < MinArea) throw new ArgumentException("The polygon has no meaningful area.");
        if (SelfIntersects(pts)) throw new ArgumentException("The polygon's edges cross each other.");
        return pts;
    }

    public static double SignedArea(IReadOnlyList<Point> p)
    {
        double s = 0;
        for (var i = 0; i < p.Count; i++)
        {
            var a = p[i];
            var b = p[(i + 1) % p.Count];
            s += a.X * b.Y - b.X * a.Y;
        }
        return s / 2;
    }

    public static double Area(IReadOnlyList<Point> p) => Math.Abs(SignedArea(p));

    public static Point Centroid(IReadOnlyList<Point> p)
    {
        var a = SignedArea(p);
        if (Math.Abs(a) < 1e-12) return new(p.Average(x => x.X), p.Average(x => x.Y));
        double cx = 0, cy = 0;
        for (var i = 0; i < p.Count; i++)
        {
            var u = p[i];
            var v = p[(i + 1) % p.Count];
            var cross = u.X * v.Y - v.X * u.Y;
            cx += (u.X + v.X) * cross;
            cy += (u.Y + v.Y) * cross;
        }
        return new(cx / (6 * a), cy / (6 * a));
    }

    public static bool Contains(IReadOnlyList<Point> poly, Point q)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var (a, b) = (poly[i], poly[j]);
            if ((a.Y > q.Y) != (b.Y > q.Y) && q.X < (b.X - a.X) * (q.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    static bool SelfIntersects(IReadOnlyList<Point> p)
    {
        var n = p.Count;
        for (var i = 0; i < n; i++)
            for (var j = i + 1; j < n; j++)
            {
                if (j == i + 1 || (i == 0 && j == n - 1)) continue; // adjacent edges share a vertex
                if (Cross(p[i], p[(i + 1) % n], p[j], p[(j + 1) % n])) return true;
            }
        return false;
    }

    static bool Cross(Point a, Point b, Point c, Point d)
    {
        static double O(Point p, Point q, Point r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        var (o1, o2, o3, o4) = (O(a, b, c), O(a, b, d), O(c, d, a), O(c, d, b));
        return o1 * o2 < 0 && o3 * o4 < 0;
    }
}

/// <summary>An undirected walking link between two inspection points, with its cost in seconds.</summary>
public sealed record Link(string A, string B, double Seconds);

public sealed record Route(string Target, double Seconds, IReadOnlyList<string> Path);

/// <summary>Shortest walking routes over the household's navigation graph (§8).</summary>
public static class Navigation
{
    public static IReadOnlyDictionary<string, Route> ShortestPaths(string origin, IEnumerable<Link> links)
    {
        var adj = new Dictionary<string, List<(string To, double Cost)>>();
        foreach (var l in links)
        {
            if (!double.IsFinite(l.Seconds) || l.Seconds < 0) throw new ArgumentException("Walking time must be zero or positive.");
            (adj.TryGetValue(l.A, out var a) ? a : adj[l.A] = []).Add((l.B, l.Seconds));
            (adj.TryGetValue(l.B, out var b) ? b : adj[l.B] = []).Add((l.A, l.Seconds));
        }
        var dist = new Dictionary<string, double> { [origin] = 0 };
        var prev = new Dictionary<string, string>();
        var queue = new PriorityQueue<string, double>();
        queue.Enqueue(origin, 0);
        var done = new HashSet<string>();
        while (queue.TryDequeue(out var u, out var d))
        {
            if (!done.Add(u)) continue;
            foreach (var (v, cost) in adj.GetValueOrDefault(u) ?? [])
            {
                var nd = d + cost;
                if (dist.TryGetValue(v, out var cur) && cur <= nd) continue;
                dist[v] = nd;
                prev[v] = u;
                queue.Enqueue(v, nd);
            }
        }
        return dist.ToDictionary(kv => kv.Key, kv =>
        {
            var path = new List<string> { kv.Key };
            for (var cur = kv.Key; prev.TryGetValue(cur, out var p); cur = p) path.Add(p);
            path.Reverse();
            return new Route(kv.Key, kv.Value, path);
        });
    }
}
