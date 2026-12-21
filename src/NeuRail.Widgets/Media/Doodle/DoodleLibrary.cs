using NeuRail.Core.Rendering.Doodle;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>
/// The built-in line doodles (M13.2 plan §12 D4): 16 simple drawings made by NeuRail's own code, each a few polylines in a
/// unit box, picked by keywords in a SHOW phrase. No third-party icon set is bundled.
/// </summary>
internal static class DoodleLibrary
{
    private static readonly (string Name, string[] Keywords)[] Index =
    [
        ("arrow-up", ["rising", "rise", "grow", "growth", "up", "increase", "higher", "upward"]),
        ("arrow-right", ["arrow", "next", "forward", "flow", "move", "points", "pointing"]),
        ("check", ["check", "tick", "done", "success", "approved", "yes", "complete"]),
        ("cross", ["cross", "fail", "wrong", "no", "stop", "error", "reject"]),
        ("people", ["people", "team", "customers", "users", "crowd", "staff"]),
        ("person", ["person", "customer", "user", "man", "woman", "someone", "happy"]),
        ("parcel", ["parcel", "package", "box", "delivery", "shipment", "order", "orders"]),
        ("clock", ["clock", "time", "days", "hours", "minutes", "fast", "seconds", "deadline"]),
        ("gear", ["gear", "settings", "process", "machine", "automation", "engine"]),
        ("database", ["database", "data", "erp", "storage", "records", "warehouse"]),
        ("cloud", ["cloud", "online", "internet", "saas", "platform"]),
        ("document", ["document", "report", "paper", "contract", "invoice", "file"]),
        ("chart-up", ["chart", "graph", "revenue", "sales", "trend", "bars"]),
        ("money", ["money", "cost", "budget", "dollars", "price", "spend", "savings", "cash"]),
        ("lightbulb", ["idea", "lightbulb", "bulb", "insight", "innovation", "think"]),
        ("warning", ["warning", "risk", "alert", "danger", "caution", "issue"]),
    ];

    /// <summary>The doodles' names.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Index.Select(entry => entry.Name)];

    /// <summary>The doodle whose keyword appears first in a SHOW phrase.</summary>
    /// <param name="show">The phrase.</param>
    /// <returns>The doodle's name, or null when none fits.</returns>
    public static string? Pick(string? show)
    {
        if (string.IsNullOrWhiteSpace(show))
        {
            return null;
        }

        var words = ScenePlanner.Words(show).Concat(show.ToLowerInvariant().Split([' ', ',', '.', '"', '“', '”'], StringSplitOptions.RemoveEmptyEntries)).ToList();
        return words.Select(word => Index.FirstOrDefault(entry => entry.Keywords.Contains(word)).Name).FirstOrDefault(name => name is not null);
    }

    /// <summary>A doodle's polylines in a unit box (0 to 1 both ways, y down).</summary>
    /// <param name="name">The doodle's name.</param>
    /// <returns>Its polylines, each with whether it is closed.</returns>
    public static IReadOnlyList<(DoodlePoint[] Points, bool Closed)> Shape(string name) => name switch
    {
        "arrow-up" => [(P(0.5, 0.95, 0.5, 0.08), false), (P(0.25, 0.32, 0.5, 0.06, 0.75, 0.32), false)],
        "arrow-right" => [(P(0.05, 0.5, 0.92, 0.5), false), (P(0.68, 0.25, 0.94, 0.5, 0.68, 0.75), false)],
        "check" => [(P(0.1, 0.55, 0.38, 0.85, 0.92, 0.15), false)],
        "cross" => [(P(0.15, 0.15, 0.85, 0.85), false), (P(0.85, 0.15, 0.15, 0.85), false)],
        "person" => [(Circle(0.5, 0.22, 0.14), true), (P(0.5, 0.36, 0.5, 0.68), false), (P(0.22, 0.5, 0.78, 0.5), false), (P(0.3, 0.95, 0.5, 0.68, 0.7, 0.95), false)],
        "people" => [(Circle(0.3, 0.25, 0.11), true), (P(0.1, 0.8, 0.12, 0.55, 0.3, 0.42, 0.48, 0.55, 0.5, 0.8), false), (Circle(0.7, 0.25, 0.11), true), (P(0.5, 0.8, 0.52, 0.55, 0.7, 0.42, 0.88, 0.55, 0.9, 0.8), false)],
        "parcel" => [(P(0.1, 0.35, 0.9, 0.35, 0.9, 0.9, 0.1, 0.9), true), (P(0.1, 0.35, 0.3, 0.12, 0.7, 0.12, 0.9, 0.35), false), (P(0.5, 0.35, 0.5, 0.9), false), (P(0.4, 0.12, 0.4, 0.35), false)],
        "clock" => [(Circle(0.5, 0.5, 0.42), true), (P(0.5, 0.5, 0.5, 0.22), false), (P(0.5, 0.5, 0.7, 0.6), false)],
        "gear" => [(Gear(), true), (Circle(0.5, 0.5, 0.14), true)],
        "database" => [(Ellipse(0.5, 0.18, 0.38, 0.1), true), (P(0.12, 0.18, 0.12, 0.82), false), (P(0.88, 0.18, 0.88, 0.82), false), (Arc(0.5, 0.5, 0.38, 0.1), false), (Arc(0.5, 0.82, 0.38, 0.1), false)],
        "cloud" => [(Cloud(), true)],
        "document" => [(P(0.2, 0.05, 0.65, 0.05, 0.82, 0.22, 0.82, 0.95, 0.2, 0.95), true), (P(0.65, 0.05, 0.65, 0.22, 0.82, 0.22), false), (P(0.32, 0.45, 0.7, 0.45), false), (P(0.32, 0.6, 0.7, 0.6), false), (P(0.32, 0.75, 0.58, 0.75), false)],
        "chart-up" => [(P(0.08, 0.05, 0.08, 0.92, 0.95, 0.92), false), (P(0.2, 0.92, 0.2, 0.65, 0.34, 0.65, 0.34, 0.92), true), (P(0.45, 0.92, 0.45, 0.45, 0.59, 0.45, 0.59, 0.92), true), (P(0.7, 0.92, 0.7, 0.22, 0.84, 0.22, 0.84, 0.92), true)],
        "money" => [(P(0.05, 0.25, 0.95, 0.25, 0.95, 0.75, 0.05, 0.75), true), (Circle(0.5, 0.5, 0.15), true), (P(0.14, 0.35, 0.14, 0.65), false), (P(0.86, 0.35, 0.86, 0.65), false)],
        "lightbulb" => [(Bulb(), false), (P(0.38, 0.78, 0.62, 0.78), false), (P(0.4, 0.88, 0.6, 0.88), false), (P(0.44, 0.97, 0.56, 0.97), false)],
        "warning" => [(P(0.5, 0.06, 0.95, 0.9, 0.05, 0.9), true), (P(0.5, 0.35, 0.5, 0.65), false), (P(0.5, 0.74, 0.5, 0.78), false)],
        _ => [],
    };

    private static DoodlePoint[] P(params double[] xy)
    {
        var points = new DoodlePoint[xy.Length / 2];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new DoodlePoint(xy[2 * i], xy[(2 * i) + 1]);
        }

        return points;
    }

    private static DoodlePoint[] Circle(double cx, double cy, double r) => Ellipse(cx, cy, r, r);

    private static DoodlePoint[] Ellipse(double cx, double cy, double rx, double ry) =>
        [.. Enumerable.Range(0, 32).Select(i => new DoodlePoint(cx + (rx * Math.Cos(i * Math.PI / 16)), cy + (ry * Math.Sin(i * Math.PI / 16))))];

    // The lower half of an ellipse, left to right.
    private static DoodlePoint[] Arc(double cx, double cy, double rx, double ry) =>
        [.. Enumerable.Range(0, 17).Select(i => new DoodlePoint(cx - (rx * Math.Cos(i * Math.PI / 16)), cy + (ry * Math.Sin(i * Math.PI / 16))))];

    private static DoodlePoint[] Gear() =>
        [.. Enumerable.Range(0, 48).Select(i =>
        {
            var angle = i * Math.PI / 24;
            var radius = (i / 3) % 2 == 0 ? 0.44 : 0.34;
            return new DoodlePoint(0.5 + (radius * Math.Cos(angle)), 0.5 + (radius * Math.Sin(angle)));
        })];

    private static DoodlePoint[] Cloud()
    {
        (double X, double Y, double R)[] bumps = [(0.28, 0.6, 0.18), (0.45, 0.42, 0.22), (0.68, 0.48, 0.2), (0.8, 0.64, 0.14)];
        var points = new List<DoodlePoint> { new(0.12, 0.78) };
        foreach (var (x, y, r) in bumps)
        {
            points.AddRange(Enumerable.Range(0, 9).Select(i => new DoodlePoint(x - (r * Math.Cos(i * Math.PI / 8)), y - (r * Math.Sin(i * Math.PI / 8)))));
        }

        points.Add(new DoodlePoint(0.94, 0.78));
        return [.. points];
    }

    private static DoodlePoint[] Bulb() =>
        [new(0.38, 0.78), .. Enumerable.Range(0, 25).Select(i =>
        {
            var angle = Math.PI * (0.75 + (i * 1.5 / 24));
            return new DoodlePoint(0.5 + (0.3 * Math.Cos(angle)), 0.38 + (0.3 * Math.Sin(angle)));
        }), new(0.62, 0.78)];
}
