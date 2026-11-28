namespace WireMess.Core;

/// <summary>A cable label: text centred at (X, Y); Vertical means rotated -90°.</summary>
public sealed record LabelSpot(double X, double Y, bool Vertical, string Text);

/// <summary>Cable kinds, routing, direction arrows and label placement.</summary>
public static class Routing
{
    public const double MidLaneTop = 440, MidLaneGap = 19;

    /// <summary>usb3, usb2, video, usbc (USB-C video+USB+power), audio, bt.</summary>
    public static string Kind(Model md, Link l)
    {
        if (l.T == "bt") return "bt";
        if (l.Dev != null) return l.Dev.Plug == "plugJ" ? "audio" : l.Dev.Ss ? "usb3" : "usb2";
        var a = md.GetP(l.A); var b = md.GetP(l.B);
        if (a == null || b == null) return "usb2";
        if (a.F == "J") return "audio";
        if (a.F == "C" && b.F == "C" && (a.Has("vin") || b.Has("vin"))) return "usbc";
        if (a.F is "DP" or "HDMI" || b.F is "DP" or "HDMI") return "video";
        return new[] { a.Kind, b.Kind }.All(k => k is "usbA3" or "usbA3r" or "usbB3" or "usbC" or "tb") ? "usb3" : "usb2";
    }

    /// <summary>Text printed along the cable, like the spec on a real cable jacket.</summary>
    public static string Printed(Model md, Link l)
    {
        if (l.T == "bt") return "Bluetooth";
        if (l.Dev != null) return l.Dev.Plug == "plugJ" ? "3.5 mm" : "USB · " + l.Dev.Speed;
        var n = Checks.Pair(md, md.GetP(l.A), md.GetP(l.B)).Name;
        return n.Length > 0 ? n : "cable";
    }

    /// <summary>The end data and power come from (computer or video source): "a" or "b".</summary>
    public static string SourceEnd(Model md, Link l)
    {
        if (l.T is "bt" or "hubup" || l.Dev != null) return "a";
        var a = md.GetP(l.A); var b = md.GetP(l.B);
        foreach (var r in new[] { "host", "vout", "aout" })
        {
            if (a?.Has(r) == true) return "a";
            if (b?.Has(r) == true) return "b";
        }
        return "a";
    }

    /// <summary>Orthogonal route. Opposite-facing ports share horizontal lanes in the middle band.</summary>
    public static List<Pt> Route(Model md, Link l, Dictionary<string, int> slots)
    {
        var a = md.GetP(l.A)!; var b = md.GetP(l.B)!;
        if (l.Dev != null) return [new(a.X, a.Y), new(b.X, b.Y)];
        int Next(string k) { var v = slots.GetValueOrDefault(k); slots[k] = v + 1; return v; }
        if (l.T == "bt")
        {
            // each Bluetooth line leaves at its own device's height: the vertical part runs behind the board panel,
            // so what shows is one separate horizontal line per device
            int k = Next("bt");
            double vx = a.X + k * 6;
            return [new(a.X, a.Y), new(vx, a.Y), new(vx, b.Y), new(b.X, b.Y)];
        }
        bool av = a.Dir.X == 0, bv = b.Dir.X == 0;
        if (av && bv)
        {
            if (a.Dir.Y == b.Dir.Y)
            {
                var k = Next("same") + 1;
                // both down: under the device pills; both up: just above the bottom row of panels, so the run isn't hidden behind them
                var ly = a.Dir.Y > 0 ? Math.Max(a.Y, b.Y) + 250 + k * 7 : Desk.BottomRowY - 14 - k * 7;
                return [new(a.X, a.Y), new(a.X, ly), new(b.X, ly), new(b.X, b.Y)];
            }
            if (Math.Abs(a.X - b.X) < 1) return [new(a.X, a.Y), new(b.X, b.Y)];
            var y = MidLaneTop + Next("mid") * MidLaneGap;
            return [new(a.X, a.Y), new(a.X, y), new(b.X, y), new(b.X, b.Y)];
        }
        if (!av && !bv)
        {
            var k = Next("h") + 1;
            var lx = Math.Max(a.X, b.X) - 14 - k * 5;
            return [new(a.X, a.Y), new(lx, a.Y), new(lx, b.Y), new(b.X, b.Y)];
        }
        return av ? [new(a.X, a.Y), new(a.X, b.Y), new(b.X, b.Y)] : [new(a.X, a.Y), new(b.X, a.Y), new(b.X, b.Y)];
    }

    static bool InNode(double x, double y) => Desk.Nodes.Values.Any(n => x > n.X && x < n.X + n.W && y > n.Y && y < n.Y + n.H);

    /// <summary>Arrowhead positions and angles (degrees) along a route ordered source to sink.</summary>
    public static IEnumerable<(Pt at, double deg)> Arrows(List<Pt> pts)
    {
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var (p1, p2) = (pts[i], pts[i + 1]);
            var len = Math.Sqrt(Math.Pow(p2.X - p1.X, 2) + Math.Pow(p2.Y - p1.Y, 2));
            if (len < 44) continue;
            int n = Math.Max(1, (int)(len / 120));
            var deg = Math.Atan2(p2.Y - p1.Y, p2.X - p1.X) * 180 / Math.PI;
            for (int k = 1; k <= n; k++)
            {
                double t = (double)k / (n + 1), x = p1.X + (p2.X - p1.X) * t, y = p1.Y + (p2.Y - p1.Y) * t;
                if (!InNode(x, y)) yield return (new Pt(x, y), deg);
            }
        }
    }

    /// <summary>
    /// Places cable labels. Tries spots along every segment on both sides of the line. Labels never touch each
    /// other, a panel or a device box; among valid spots the one crossing the fewest other cables wins.
    /// Cables with no valid spot get no label.
    /// </summary>
    public static Dictionary<Link, LabelSpot> PlaceLabels(Model md, List<(Link l, List<Pt> pts)> routes, Func<string, double> textWidth)
    {
        var outp = new Dictionary<Link, LabelSpot>();
        var taken = new List<Box>();
        const double G = 3;
        var solid = Desk.Nodes.Values.Select(n => n.Bounds).Concat(md.S.Dyn.Values.Select(q => q.PillBox)).ToList();
        var segs = new List<(int ci, Box b)>();
        for (int ci = 0; ci < routes.Count; ci++)
        {
            var pts = routes[ci].pts;
            for (int i = 0; i < pts.Count - 1; i++)
                segs.Add((ci, new Box(Math.Min(pts[i].X, pts[i + 1].X) - 3, Math.Min(pts[i].Y, pts[i + 1].Y) - 3, Math.Abs(pts[i + 1].X - pts[i].X) + 6, Math.Abs(pts[i + 1].Y - pts[i].Y) + 6)));
        }
        var todo = routes.Select((r, ci) => (r.l, r.pts, ci, txt: r.l.Dev != null ? "" : Printed(md, r.l)))
            .Where(o => o.txt.Length > 0).OrderByDescending(o => o.txt.Length).ToList();
        foreach (var o in todo)
        {
            double w = textWidth(o.txt) + 8;
            (double cost, Box box, LabelSpot spot)? best = null;
            for (int i = 0; i < o.pts.Count - 1; i++)
            {
                var (p1, p2) = (o.pts[i], o.pts[i + 1]);
                var len = Math.Sqrt(Math.Pow(p2.X - p1.X, 2) + Math.Pow(p2.Y - p1.Y, 2));
                bool hz = p1.Y == p2.Y;
                if (len < w + 16) continue;
                foreach (var t in new[] { .5, .35, .65, .2, .8, .1, .9 })
                {
                    double cx = p1.X + (p2.X - p1.X) * t, cy = p1.Y + (p2.Y - p1.Y) * t;
                    if (len * Math.Min(t, 1 - t) < w / 2 + 6) continue;
                    foreach (var side in new[] { -1, 1 })
                    {
                        var box = hz ? new Box(cx - w / 2, side < 0 ? cy - 19 : cy + 5, w, 14) : new Box(side < 0 ? cx - 19 : cx + 5, cy - w / 2, 14, w);
                        var pad = new Box(box.X - G, box.Y - G, box.W + 2 * G, box.H + 2 * G);
                        if (taken.Any(b => pad.Hits(b)) || solid.Any(b => box.Hits(b))) continue;
                        var cost = segs.Count(s => s.ci != o.ci && box.Hits(s.b)) * 10 + Math.Abs(t - .5) * 4 + (side > 0 ? .5 : 0);
                        if (best == null || cost < best.Value.cost)
                            best = (cost, box, hz ? new LabelSpot(cx, side < 0 ? cy - 12 : cy + 12, false, o.txt) : new LabelSpot(side < 0 ? cx - 12 : cx + 12, cy, true, o.txt));
                    }
                }
            }
            if (best != null) { taken.Add(best.Value.box); outp[o.l] = best.Value.spot; }
        }
        return outp;
    }
}
