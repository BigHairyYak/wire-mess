using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using WireMess.Core;

namespace WireMess.Ui;

/// <summary>What is selected: T is c (cable, Id = link index), p (port), n (node), d (device pill), b (Bluetooth pill).</summary>
public sealed record Selection(string T, string Id);

/// <summary>
/// The wiring diagram. Draws in a fixed 1500 x 1000 coordinate space scaled to the control's width,
/// and turns pointer input into selections, guess confirmations and proposals.
/// </summary>
public sealed class MapView : Control
{
    public Model? Md;
    public Selection? Sel;
    public HashSet<string> NewIds = [];
    /// <summary>Things a check is about (port ids, or "n:" + node id), outlined until the next click.</summary>
    public string[]? Highlight;
    public event Action<Selection?>? SelectionChanged;
    public event Action<Proposal>? Propose;
    public event Action<Link, string>? ConfirmGuess;
    /// <summary>Minimise or restore a panel (node id).</summary>
    public event Action<string>? ToggleHidden;

    List<(Link l, List<Pt> pts)> routes = [];
    readonly List<(Link l, string end, Pt c, double r)> rings = [];
    /// <summary>
    /// Cables to a minimised panel are drawn only as two short dashed stubs, one at each end. From is where the cable
    /// meets its socket (or the minimised bar), To is the loose end; clicking a stub restores Node.
    /// </summary>
    readonly List<(Link L, Pt From, Pt To, string Node)> terms = [];
    bool Cut(Link l) => terms.Any(t => t.L == l);

    // ---------------- minimised panels ----------------

    bool Hid(string? node) => node != null && Md?.Lay.hidden.Contains(node) == true;
    bool HidPort(string id) => Desk.Ports.TryGetValue(id, out var p) && Hid(p.Node);

    /// <summary>A minimised panel shrinks to a bar on the side its cables come from.</summary>
    static Rect ChipOf(Node n)
    {
        var ps = Desk.Ports.Values.Where(p => p.Node == n.Id).ToList();
        bool facesDown = ps.Count > 0 && ps.Count(p => p.Dir == Desk.D) * 2 > ps.Count;
        return facesDown ? new Rect(n.X, n.Y + n.H - 40, n.W, 40) : new Rect(n.X, n.Y, n.W, 40);
    }

    static Rect MinBox(Node n) => new(n.X + n.W - 28, n.Y + 9, 18, 18);

    /// <summary>Devices and Bluetooth pills belong to their panel: hidden with it.</summary>
    bool PillHidden(Port q) =>
        (q.Tray == null && q.Dev?.Sock is string s && HidPort(s)) || (q.Bt != null && Desk.BluetoothPort is string bp && HidPort(bp));

    /// <summary>Stops a cable at the edge of a minimised panel's bar instead of running into the empty space.</summary>
    List<Pt> Trim(Link l, List<Pt> pts)
    {
        if (pts.Count < 2) return pts;
        var r = new List<Pt>(pts);
        foreach (var (id, first) in new[] { (l.A, true), (l.B, false) })
        {
            if (!Desk.Ports.TryGetValue(id, out var p) || !Hid(p.Node)) continue;
            var chip = ChipOf(Desk.Nodes[p.Node!]);
            int i = first ? 0 : r.Count - 1;
            var nb = first ? r[1] : r[^2];
            var end = r[i];
            if (Math.Abs(nb.X - end.X) < .5) r[i] = new Pt(end.X, nb.Y < end.Y ? chip.Top - 2 : chip.Bottom + 2);
            else if (Math.Abs(nb.Y - end.Y) < .5) r[i] = new Pt(nb.X < end.X ? chip.Left - 2 : chip.Right + 2, end.Y);
        }
        // a stub at each end of the cable, pointing along it
        var hidden = new[] { l.A, l.B }.Select(id => Desk.Ports.TryGetValue(id, out var hp) ? hp.Node : null).FirstOrDefault(Hid);
        if (hidden != null)
            foreach (var first in new[] { true, false })
            {
                var at = first ? r[0] : r[^1];
                var nb = first ? r[1] : r[^2];
                // a socket on a visible panel: start where the cable comes out of the panel, so the stub isn't drawn under it
                if (Desk.Ports.TryGetValue(first ? l.A : l.B, out var ep) && !Hid(ep.Node) && ep.Node != null && Desk.Nodes.TryGetValue(ep.Node, out var en))
                {
                    if (Math.Abs(nb.X - at.X) < .5 && en.Bounds.Contains(at.X, at.Y)) at = new Pt(at.X, nb.Y < at.Y ? en.Y - 1 : en.Y + en.H + 1);
                    else if (Math.Abs(nb.Y - at.Y) < .5 && en.Bounds.Contains(at.X, at.Y)) at = new Pt(nb.X < at.X ? en.X - 1 : en.X + en.W + 1, at.Y);
                }
                double dx = nb.X - at.X, dy = nb.Y - at.Y, len = Math.Sqrt(dx * dx + dy * dy);
                double k = len > 0 ? Math.Min(30, len * .45) / len : 0;
                terms.Add((l, at, new Pt(at.X + dx * k, at.Y + dy * k), hidden));
            }
        return r;
    }

    public MapView()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    /// <summary>Pixels per canvas unit. The map is drawn at this fixed size and scrolls; it does not stretch with the window.</summary>
    public double Zoom
    {
        get => zoom;
        set { zoom = Math.Clamp(value, MinZoom, MaxZoom); InvalidateMeasure(); InvalidateVisual(); }
    }
    double zoom = 1;
    public const double MinZoom = 0.5, MaxZoom = 2;

    /// <summary>Ctrl + mouse wheel over the map: positive = zoom in.</summary>
    public event Action<double>? ZoomWheel;

    double Scale => zoom;

    protected override Size MeasureOverride(Size avail) => new(Desk.Width * zoom, Desk.Height * zoom);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        ZoomWheel?.Invoke(e.Delta.Y);
        e.Handled = true;
    }

    // ---------------- text ----------------

    static FormattedText Ft(string s, double size, IBrush brush, bool semi = false) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, semi ? Pal.Semi : Pal.Regular, size, brush);

    /// <summary>Draws text with its baseline at y; anchor 0 left, 0.5 centre, 1 right.</summary>
    static void Text(DrawingContext c, string s, double x, double y, double size, IBrush brush, double anchor = 0, bool semi = false)
    {
        var ft = Ft(s, size, brush, semi);
        c.DrawText(ft, new Point(x - ft.Width * anchor, y - ft.Baseline));
    }

    static double TextWidth(string s) => Ft(s, 11.5, Pal.Ink, true).Width;

    // ---------------- shapes ----------------

    static readonly Dictionary<string, Geometry> Paths = [];
    static Geometry Path(string d) => Paths.TryGetValue(d, out var g) ? g : Paths[d] = Geometry.Parse(d);
    static void R(DrawingContext c, double x, double y, double w, double h, double r, IBrush fill, IPen? pen = null) =>
        c.DrawRectangle(fill, pen, new Rect(x, y, w, h), r, r);
    static void Circ(DrawingContext c, double r, IBrush fill, IPen? pen = null) => c.DrawEllipse(fill, pen, new Point(0, 0), r, r);
    static readonly IPen EdgePen = new Pen(Pal.Edge, 1);

    static void Shape(DrawingContext c, Port p)
    {
        var m = Pal.Metal;
        switch (p.Kind)
        {
            case "usbA3" or "usbA3r" or "usbA2":
                R(c, -19, -8, 38, 16, 2, m);
                R(c, -14, -3, 28, 5, 0, p.Kind == "usbA3" ? Pal.Usb3 : p.Kind == "usbA3r" ? Pal.Red : Pal.Dark);
                break;
            case "usbC" or "tb": R(c, -14, -6, 28, 12, 6, m); R(c, -8, -1.5, 16, 3, 1.5, Pal.Dark); break;
            case "hdmi": c.DrawGeometry(m, null, Path("M-24 -8 H24 V2 L18 8 H-18 L-24 2 Z")); R(c, -17, -3, 34, 4, 0, Pal.Dark); break;
            case "dp": c.DrawGeometry(m, null, Path("M-22 -8 H22 V8 H-15 L-22 1 Z")); R(c, -15, -3, 30, 4, 0, Pal.Dark); break;
            case "rj45": R(c, -17, -15, 34, 30, 2, m); c.DrawGeometry(Pal.Dark, null, Path("M-12 -10 H12 V6 H6 V10 H-6 V6 H-12 Z")); break;
            case "jackG" or "jackP" or "jackK":
                Circ(c, 11, p.Kind == "jackG" ? Pal.JackG : p.Kind == "jackP" ? Pal.JackP : Pal.JackK); Circ(c, 4.5, Pal.Black); break;
            case "sma": Circ(c, 11, Pal.Gold); Circ(c, 4, Pal.GoldDark); break;
            case "btn": R(c, -11, -11, 22, 22, 3, Pal.JackK); Circ(c, 5, Pal.Mute); break;
            case "lock": R(c, -7, -4, 14, 8, 2, Pal.Black, EdgePen); break;
            case "magsafe": R(c, -13, -5, 26, 10, 5, Pal.Black, EdgePen); break;
            case "usbB3": R(c, -12, -12, 24, 24, 0, m); c.DrawGeometry(Pal.Usb3, null, Path("M-7 -7 H7 V1 H3 V7 H-3 V1 H-7 Z")); break;
            case "usbB2": c.DrawGeometry(m, null, Path("M-11 -10 H7 L11 -6 V10 H-11 Z")); R(c, -6, -5, 12, 10, 0, Pal.Dark); break;
            case "ac":
                R(c, -17, -13, 34, 26, 4, Pal.Black, EdgePen);
                R(c, -9, -4, 3, 8, 0, Pal.Mute); R(c, 6, -4, 3, 8, 0, Pal.Mute); R(c, -1.5, -10, 3, 5, 0, Pal.Mute); break;
            case "chip":
                R(c, -64, -18, 128, 36, 4, Pal.Chip, new Pen(Pal.ChipEdge, 1));
                Text(c, p.Label, 0, 5, 12.5, Pal.OnBody, .5); break;
            default: R(c, -14, -7, 28, 14, 2, Pal.Dark, new Pen(m, 1)); break;
        }
    }

    // ---------------- selection relations ----------------

    void AddHighlight(World W, HashSet<string> s, Action<Link> add)
    {
        foreach (var h in Highlight ?? [])
            if (h.StartsWith("n:"))
            {
                var node = h[2..];
                foreach (var p in Desk.Ports.Values.Where(p => p.Node == node)) s.Add(p.Id);
                foreach (var l in W.Links) if (new[] { l.A, l.B }.Any(x => Desk.Ports.TryGetValue(x, out var p) && p.Node == node)) add(l);
            }
            else { s.Add(h); foreach (var l in W.Occ.GetValueOrDefault(h, [])) add(l); }
    }

    /// <summary>The canvas area covering the given focus ids, for scrolling it into view.</summary>
    public Rect? FocusBounds(IEnumerable<string> ids)
    {
        Rect? r = null;
        foreach (var h in ids)
        {
            Rect b;
            if (h.StartsWith("n:") && Desk.Nodes.TryGetValue(h[2..], out var n)) b = new Rect(n.X, n.Y, n.W, n.H);
            else if (Desk.Ports.TryGetValue(h, out var p)) b = new Rect(p.X - 30, p.Y - 30, 60, 60);
            else continue;
            r = r == null ? b : r.Value.Union(b);
        }
        return r;
    }

    (HashSet<string> s, HashSet<int> c)? Rel()
    {
        if ((Sel == null && Highlight == null) || Md == null) return null;
        var W = Md.W;
        HashSet<string> s = []; HashSet<int> cs = [];
        void Add(Link l) { cs.Add(l.Idx); s.Add(l.A); s.Add(l.B); }
        switch (Sel?.T)
        {
            case "c" when int.TryParse(Sel!.Id, out var i) && i < W.Links.Count: Add(W.Links[i]); break;
            case "p" or "d": foreach (var l in W.Occ.GetValueOrDefault(Sel!.Id, [])) Add(l); s.Add(Sel.Id); break;
            case "n": foreach (var l in W.Links) if (new[] { l.A, l.B }.Any(x => Desk.Ports.TryGetValue(x, out var p) && p.Node == Sel!.Id)) Add(l); break;
        }
        AddHighlight(W, s, Add);
        return (s, cs);
    }

    // ---------------- drawing ----------------

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Pal.Panel, new Rect(Bounds.Size));
        var md = Md;
        if (md == null) return;
        var W = md.W;
        using var _ = ctx.PushTransform(Matrix.CreateScale(Scale, Scale));
        var rel = Rel();

        var slots = new Dictionary<string, int>();
        terms.Clear();
        routes = W.Links.Where(l => md.GetP(l.A) != null && md.GetP(l.B) != null && !((l.Dev != null || l.T == "bt") && HidPort(l.A)))
            .OrderBy(l => Math.Min(md.GetP(l.A)!.X, md.GetP(l.B)!.X))
            .Select(l => (l, Trim(l, Routing.Route(md, l, slots)))).ToList();
        var labels = Routing.PlaceLabels(md, routes.Where(r => !Cut(r.l)).ToList(), TextWidth);

        // cables
        foreach (var (l, pts) in routes)
        {
            var kind = Routing.Kind(md, l);
            var brush = Pal.Cable(kind);
            bool dim = l.Off || (l.T == "man" && md.Live && VideoUnseen(md, l));
            double op = rel != null && !rel.Value.c.Contains(l.Idx) ? .13 : dim ? .4 : 1;
            using var o = ctx.PushOpacity(op);
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(pts[0].X, pts[0].Y), false);
                foreach (var p in pts.Skip(1)) g.LineTo(new Point(p.X, p.Y));
                g.EndFigure(false);
            }
            if (Cut(l))
            {
                // the cable itself is hidden; short dashed stubs at both ends say it's still there
                foreach (var st in terms.Where(x => x.L == l))
                {
                    ctx.DrawLine(new Pen(brush, 3.5, new DashStyle([1.1, 1.1], 0)), new Point(st.From.X, st.From.Y), new Point(st.To.X, st.To.Y));
                    ctx.DrawEllipse(Pal.Panel, new Pen(brush, 2), new Point(st.To.X, st.To.Y), 4.5, 4.5);
                }
                continue;
            }
            ctx.DrawGeometry(null, new Pen(Pal.Panel, 9, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round), geo);
            ctx.DrawGeometry(null, new Pen(brush, 4.5, kind == "bt" ? new DashStyle([0.45, 1.8], 0) : null, PenLineCap.Round, PenLineJoin.Round), geo);
            var ordered = Routing.SourceEnd(md, l) == "b" ? Enumerable.Reverse(pts).ToList() : pts;
            foreach (var (at, deg) in Routing.Arrows(ordered))
                using (ctx.PushTransform(Matrix.CreateRotation(deg * Math.PI / 180) * Matrix.CreateTranslation(at.X, at.Y)))
                    ctx.DrawGeometry(brush, new Pen(Pal.Panel, 1.5), Path("M-6 -7 L7 0 L-6 7 L-3 0 Z"));
            if (labels.TryGetValue(l, out var lb)) DrawLabel(ctx, lb, brush);
        }

        // panels
        foreach (var n in Desk.Nodes.Values)
        {
            if (Hid(n.Id))
            {
                var c = ChipOf(n);
                R(ctx, c.X, c.Y, c.Width, c.Height, 8, Pal.Body, new Pen(Pal.PillEdge, 1.4, new DashStyle([4, 3], 0)));
                Text(ctx, (n.Group != null ? n.Group + " · " : "") + n.Name, c.X + 14, c.Y + 25, 14, Pal.OnBody, 0, true);
                Text(ctx, "minimised · click to show", c.Right - 14, c.Y + 25, 12, Pal.OnBody2, 1);
                continue;
            }
            R(ctx, n.X, n.Y, n.W, n.H, 8, Pal.Body);
            var mb = MinBox(n);
            R(ctx, mb.X, mb.Y, mb.Width, mb.Height, 4, Pal.Body2);
            ctx.DrawLine(new Pen(Pal.OnBody2, 1.6), new Point(mb.X + 5, mb.Center.Y), new Point(mb.Right - 5, mb.Center.Y));
            foreach (var c in n.Cut) R(ctx, c.X, c.Y, c.W, c.H, 6, Pal.Cut);
            Text(ctx, n.Name, n.X + 16, n.Y + 26, 16, Pal.OnBody, 0, true);
            Text(ctx, n.Sub, n.X + 16, n.Y + 45, 13, Pal.OnBody2);
            if (n.Kind == "monitor" && md.Live)
                Text(ctx, (W.Mon.TryGetValue(n.Id, out var mon) ? "seen on " + mon.Conn : "not seen by Windows") + (Desk.Hubs.ContainsKey(n.Id) ? " · " + (W.Hubs.ContainsKey(n.Id) ? "USB hub on PC" : "USB hub not on PC") : ""),
                    n.X + n.W - 38, n.Y + 26, 12.5, Pal.OnBody2, 1);
        }
        foreach (var (tx, ty, tt) in Desk.Texts)
            if (!Desk.Nodes.Values.Any(n => Hid(n.Id) && n.Bounds.Contains(tx, ty))) Text(ctx, tt, tx, ty, 13, Pal.OnBody2);
        // a coloured bar along the top of each PC's panels ties its board, graphics card and case together
        IBrush[] groupColours = [Pal.Usb3, Pal.Bt, Pal.Up, Pal.UsbC, Pal.Audio];
        foreach (var (pcName, pcNodes) in Desk.Pcs)
        {
            var ns = pcNodes.Where(Desk.Nodes.ContainsKey).Select(id => Desk.Nodes[id]).ToList();
            if (ns.Count == 0) continue;
            var col = groupColours[Desk.Pcs.FindIndex(x => x.Name == pcName) % groupColours.Length];
            double gx1 = ns.Min(n => n.X), gx2 = ns.Max(n => n.X + n.W);
            ctx.DrawRectangle(col, null, new Rect(gx1, Desk.BottomRowY - 5, gx2 - gx1, 3), 1.5, 1.5);
            var gl = Ft(pcName, 12.5, col, true);
            var gorigin = new Point(gx1 + 2, Desk.BottomRowY - 9 - gl.Height);
            if (gl.BuildGeometry(gorigin) is { } gg) ctx.DrawGeometry(null, new Pen(Pal.Panel, 5, lineJoin: PenLineJoin.Round), gg);
            ctx.DrawText(gl, gorigin);
        }

        // ports
        foreach (var p in Desk.Ports.Values)
        {
            if (Hid(p.Node)) continue;
            bool fade = rel != null && !rel.Value.s.Contains(p.Id) && !(Sel?.T == "n" && p.Node == Sel.Id);
            using var o = ctx.PushOpacity(fade ? .13 : 1);
            using (ctx.PushTransform(Matrix.CreateRotation(p.Rot * Math.PI / 180) * Matrix.CreateTranslation(p.X, p.Y))) Shape(ctx, p);
            if (p.Kind != "chip" && p.Label.Length > 0)
            {
                double ly = p.Dir == Desk.D ? (p.Rot != 0 ? -28 : Desk.Ports.Values.Any(o => o != p && o.Node == p.Node && o.X == p.X) ? -14 : -22)
                    : p.Kind == "rj45" ? 29 : p.Kind.StartsWith("jack") || p.Kind is "sma" or "btn" ? 26 : 23;
                Text(ctx, p.Kind == "ac" ? "Power" : p.Label, p.X, p.Y + ly, 11, Pal.OnBody2, .5);
            }
        }

        // ▲ computer / ▼ devices brackets
        foreach (var g in Desk.DirGroups)
        {
            if (Hid(g.Node)) continue;
            var xs = g.Ports.Select(s => Desk.Ports[s].X).ToList();
            // below ports that face down (monitors), above ports that face up (bottom-row devices); ticks point at the ports
            var gp = g.Ports.Select(s => Desk.Ports[s]).ToList();
            bool down = gp[0].Dir == Desk.D;
            // one baseline per panel: under all of a down-facing panel's ports (clear of stacked ones), above an up-facing panel's ports
            var gn = Desk.Nodes[g.Node];
            var nodePorts = Desk.Ports.Values.Where(q => q.Node == g.Node).ToList();
            double x1 = xs.Min() - 16, x2 = xs.Max() + 16,
                y = down ? Math.Min(gn.Y + gn.H - 16, nodePorts.Max(q => q.Y) + 28) : nodePorts.Min(q => q.Y) - 26, tick = down ? -4 : 4;
            var pen = new Pen(g.Up ? Pal.Up : Pal.Down, 2);
            ctx.DrawLine(pen, new Point(x1, y), new Point(x2, y));
            ctx.DrawLine(pen, new Point(x1, y + tick), new Point(x1, y));
            ctx.DrawLine(pen, new Point(x2, y + tick), new Point(x2, y));
            // full label when it fits the bracket, otherwise just the arrow (the legend explains it)
            var label = g.Up ? "▲ computer" : "▼ devices";
            if (Ft(label, 11, Pal.Ink, true).Width > x2 - x1 + 6) label = g.Up ? "▲" : "▼";
            Text(ctx, label, (x1 + x2) / 2, down ? y + 12 : y - 4, 11, g.Up ? Pal.Up : Pal.Down, .5, true);
        }

        // guessed-socket rings
        rings.Clear();
        var ringPen = new Pen(Pal.Guess, 1.6, new DashStyle([2, 2], 0));
        foreach (var l in W.Links)
        {
            if (l.T == "bt") continue;
            foreach (var (end, ok) in new[] { ("a", l.OkA), ("b", l.OkB) })
            {
                if (ok || !Desk.Ports.TryGetValue(end == "a" ? l.A : l.B, out var p) || Hid(p.Node)) continue;
                double r = p.Kind == "rj45" ? 24 : p.Rot != 0 ? 20 : p.Kind is "hdmi" or "dp" ? 27 : p.Kind.StartsWith("usbA") ? 23 : 18;
                ctx.DrawEllipse(null, ringPen, new Point(p.X, p.Y), r, r);
                rings.Add((l, end, new Pt(p.X, p.Y), r));
            }
        }

        // device, tray and Bluetooth pills
        foreach (var q in md.S.Dyn.Values)
        {
            if (PillHidden(q)) continue;
            var b = q.PillBox;
            var o = q.Dev ?? q.Tray;
            bool isNew = o != null && NewIds.Contains(o.Id);
            bool fade = rel != null && !rel.Value.s.Contains(q.Id) && (Sel?.T != "d" || q.Id != Sel.Id) && (Sel?.T != "n" || !rel.Value.s.Any(sid => sid.StartsWith("dev:") && sid.Substring(4) == (o?.Id ?? "")));
            using var op = ctx.PushOpacity(q.Bt?.Connected == false ? .55 : (fade ? .13 : 1));
            IPen pen = isNew ? new Pen(Pal.Ok, 2) : o?.Manual == true ? new Pen(Pal.PillEdge, 1, new DashStyle([4, 3], 0)) : new Pen(Pal.PillEdge, 1);
            R(ctx, b.X, b.Y, b.W, b.H, 7, Pal.Body2, pen);
            Icons.Draw(ctx, q.Bt != null ? DeviceTypes.Bt : o?.Icon ?? o?.Type ?? DeviceTypes.Question, b.X + 20, b.Y + b.H / 2, 16, Pal.OnBody2);
            var t1 = q.Bt?.Name ?? o!.Name;
            int marks = o == null ? 0 : (o.IsHub ? 1 : 0) + (o.Ss ? 1 : 0) + (o.Wl ? 1 : 0) + (o.Self ? 1 : 0);
            int max = Math.Max(6, (int)((b.W - 34 - (marks > 0 ? marks * 18 + 8 : 12)) / 6.6));
            if (t1.Length > max) t1 = t1[..(max - 1)] + "…";
            var t2 = q.Bt != null ? (q.Bt.Connected == false ? "paired, not connected" : q.Bt.Connected == true ? "connected" : "paired")
                : q.Tray != null ? (q.Tray.HubFor != null ? "drag to its PC socket" : "drag onto its socket")
                : string.Join(" · ", new[] { o!.Speed, o.Draw + " mA" }.Where(s => s.Length > 0));
            Text(ctx, t1, b.X + 34, b.Y + 13, 12.5, Pal.OnBody);
            Text(ctx, t2, b.X + 34, b.Y + 26, 11, Pal.OnBody2);
            if (o != null) DrawDeviceIcon(ctx, b, o);
        }
        Text(ctx, W.Tray.Count > 0 ? "Not placed yet: drag each onto the socket it's in" : "Everything Windows sees is placed.", Desk.TrayX - 2, 838, 14, Pal.Mute);

        // a check's subject, outlined
        if (Highlight != null)
        {
            var hp = new Pen(Pal.Ink, 2.5);
            var glow = new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 209, 102)), 9);
            foreach (var h in Highlight)
                if (h.StartsWith("n:") && Desk.Nodes.TryGetValue(h[2..], out var hn))
                {
                    var r = new Rect(hn.X - 6, hn.Y - 6, hn.W + 12, hn.H + 12);
                    ctx.DrawRectangle(null, glow, r, 12, 12);
                    ctx.DrawRectangle(null, hp, r, 12, 12);
                }
                else if (Desk.Ports.TryGetValue(h, out var hpt))
                {
                    ctx.DrawEllipse(null, glow, new Point(hpt.X, hpt.Y), 30, 30);
                    ctx.DrawEllipse(null, hp, new Point(hpt.X, hpt.Y), 30, 30);
                }
        }

        // drag feedback
        if (drag != null)
        {
            var f = drag.Fixed;
            var to = drag.Target != null ? new Point(drag.Target.X, drag.Target.Y) : drag.Cursor;
            ctx.DrawLine(new Pen(Pal.Ink, 3, new DashStyle([2, 1.6], 0)), new Point(f.X, f.Y), to);
            if (drag.Target != null) ctx.DrawEllipse(null, new Pen(drag.Valid ? Pal.Ok : Pal.Bad, 3), to, 22, 22);
        }
    }

    static bool VideoUnseen(Model md, Link l)
    {
        var a = Desk.Ports[l.A]; var b = Desk.Ports[l.B];
        var v = a.Has("vin") ? a : b.Has("vin") ? b : null;
        var s = a.Has("vout") ? a : b.Has("vout") ? b : null;
        return v != null && s != null && (Desk.KindOf(s.Node) is "gpu" or "board") && Desk.OnThisPc(s.Node) && !md.W.Mon.ContainsKey(v.Node!);
    }

    static void DrawLabel(DrawingContext c, LabelSpot lb, IBrush brush)
    {
        var ft = Ft(lb.Text, 11.5, brush, true);
        var origin = new Point(-ft.Width / 2, -ft.Height / 2);
        var m = lb.Vertical ? Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(lb.X, lb.Y) : Matrix.CreateTranslation(lb.X, lb.Y);
        using var t = c.PushTransform(m);
        var geo = ft.BuildGeometry(origin);
        if (geo != null) c.DrawGeometry(null, new Pen(Pal.Panel, 4, lineJoin: PenLineJoin.Round), geo);
        c.DrawText(ft, origin);
    }

    // ---------------- hit testing ----------------

    string? HitTest(Point v)
    {
        var md = Md!;
        foreach (var st in terms)
            if (SegDist(v, st.From, st.To) < 9) return "u:" + st.Node;
        foreach (var n in Desk.Nodes.Values)
        {
            if (Hid(n.Id)) { if (ChipOf(n).Contains(v)) return "u:" + n.Id; }
            else if (MinBox(n).Inflate(3).Contains(v)) return "m:" + n.Id;
        }
        foreach (var (l, end, c, r) in rings)
            if (Math.Abs(Math.Sqrt(Math.Pow(v.X - c.X, 2) + Math.Pow(v.Y - c.Y, 2)) - r) < 5) return $"g:{l.Idx}:{end}";
        foreach (var q in md.S.Dyn.Values)
            if (!PillHidden(q) && q.PillBox.Contains(v.X, v.Y)) return (q.Bt != null ? "b:" : "d:") + q.Id;
        Port? best = null; double bd = 18;
        foreach (var p in Desk.Ports.Values)
        {
            if (Hid(p.Node)) continue;
            if (p.Kind == "chip") { if (Math.Abs(v.X - p.X) < 64 && Math.Abs(v.Y - p.Y) < 18) return "p:" + p.Id; continue; }
            var d = Math.Sqrt(Math.Pow(v.X - p.X, 2) + Math.Pow(v.Y - p.Y, 2));
            if (d < bd) { bd = d; best = p; }
        }
        if (best != null) return "p:" + best.Id;
        foreach (var (l, pts) in routes.Where(r => !Cut(r.l)))
            for (int i = 0; i < pts.Count - 1; i++)
                if (SegDist(v, pts[i], pts[i + 1]) < 8) return "c:" + l.Idx;
        foreach (var n in Desk.Nodes.Values)
            if (!Hid(n.Id) && n.Bounds.Contains(v.X, v.Y)) return "n:" + n.Id;
        return null;
    }

    static double SegDist(Point p, Pt a, Pt b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
        double t = l2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
        return Math.Sqrt(Math.Pow(p.X - (a.X + t * dx), 2) + Math.Pow(p.Y - (a.Y + t * dy), 2));
    }

    // ---------------- pointer input ----------------

    sealed class Drag
    {
        public string Mode = "";
        public Link? Link;
        public string? End, From;
        public Dev? Dev;
        public Port Fixed = null!;
        public Port? Target;
        public bool Valid;
        public Point Cursor;
    }

    string? downHit;
    Point downAt;
    Drag? drag;

    Point ToView(PointerEventArgs e) { var p = e.GetPosition(this); return new Point(p.X / Scale, p.Y / Scale); }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Md == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        downHit = HitTest(ToView(e));
        downAt = e.GetPosition(this);
        if (downHit != null) e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (downHit == null) return;
        var pos = e.GetPosition(this);
        if (drag == null)
        {
            if (Math.Sqrt(Math.Pow(pos.X - downAt.X, 2) + Math.Pow(pos.Y - downAt.Y, 2)) < 6) return;
            drag = StartDrag(downHit);
            if (drag == null) { downHit = null; return; }
            Sel = null;
        }
        var v = ToView(e);
        drag.Cursor = v;
        Port? best = null; double bd = 30;
        foreach (var q in Desk.Ports.Values)
        {
            if (q.Nc || q.Kind == "chip" || Hid(q.Node)) continue;
            var d = Math.Sqrt(Math.Pow(q.X - v.X, 2) + Math.Pow(q.Y - v.Y, 2));
            if (d < bd) { bd = d; best = q; }
        }
        if (drag.Mode == "new")
            foreach (var q in Md!.S.Dyn.Values.Where(q => q.Dev != null && q.Tray == null))
            {
                var d = Math.Sqrt(Math.Pow(q.X - v.X, 2) + Math.Pow(q.Y - v.Y, 2));
                if (d < bd) { bd = d; best = q; }
            }
        drag.Target = best != null && best.Id != drag.From ? best : null;
        drag.Valid = drag.Target != null && QuickValid(drag);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var d = drag; var h = downHit;
        drag = null; downHit = null;
        e.Pointer.Capture(null);
        if (d != null) { InvalidateVisual(); if (d.Target != null) Finish(d); return; }
        if (h != null) Click(h);
    }

    Drag? StartDrag(string h)
    {
        var md = Md!;
        var parts = h.Split(':', 2);
        var (t, id) = (parts[0], parts[1]);
        if (t == "g")
        {
            var gp = id.Split(':');
            var l = md.W.Links[int.Parse(gp[0])];
            var end = gp[1];
            var other = end == "a" ? l.B : l.A;
            return l.Dev != null ? new Drag { Mode = "dev", Dev = l.Dev, Fixed = md.GetP(other)! } : new Drag { Mode = "move", Link = l, End = end, Fixed = md.GetP(other)! };
        }
        if (t == "p")
        {
            var p = Desk.Ports[id];
            if (p.Nc || p.Kind == "chip") return null;
            var ls = md.W.Occ.GetValueOrDefault(id, []).Where(l => l.T != "bt").ToList();
            if (ls.Count > 0)
            {
                var l = ls[0];
                if (l.Dev != null) return new Drag { Mode = "dev", Dev = l.Dev, Fixed = md.GetP(l.B)! };
                var end = l.A == id ? "a" : "b";
                return new Drag { Mode = "move", Link = l, End = end, Fixed = md.GetP(end == "a" ? l.B : l.A)! };
            }
            return new Drag { Mode = "new", From = id, Fixed = p };
        }
        if (t == "d" && md.S.Dyn.TryGetValue(id, out var q))
        {
            if (q.Tray?.HubFor != null) return new Drag { Mode = "hub", Dev = q.Tray, Fixed = q };
            return new Drag { Mode = "dev", Dev = q.Dev ?? q.Tray, Fixed = q };
        }
        return null;
    }

    bool QuickValid(Drag d)
    {
        var md = Md!;
        var t = d.Target!;
        PairResult r = d.Mode switch
        {
            "new" => Checks.Pair(md, md.GetP(d.From!), t),
            "move" => Checks.Pair(md, d.Fixed, t),
            "hub" => Checks.Pair(md, t, Desk.Ports[md.Lay.hubUp.GetValueOrDefault(d.Dev!.HubFor!)?.s ?? Desk.Hubs[d.Dev!.HubFor!].Ups[0]]),
            _ => Checks.Pair(md, new Port { Id = "x", Dev = d.Dev, F = d.Dev!.Plug == "plugJ" ? "J" : "A", R = ["dev"], Kind = d.Dev.Plug }, t),
        };
        return r.Blk.Count == 0;
    }

    void Finish(Drag d)
    {
        var to = d.Target!.Id;
        switch (d.Mode)
        {
            case "new": Propose?.Invoke(new Proposal("new", to, From: d.From)); break;
            case "move":
                if ((d.End == "a" ? d.Link!.A : d.Link!.B) != to) Propose?.Invoke(new Proposal("move", to, Link: d.Link, End: d.End));
                break;
            case "hub": Propose?.Invoke(new Proposal("hub", to, Dev: d.Dev)); break;
            default: if (d.Dev!.Sock != to) Propose?.Invoke(new Proposal("dev", to, Dev: d.Dev)); break;
        }
    }

    void Click(string h)
    {
        var parts = h.Split(':', 2);
        if (parts[0] == "g")
        {
            var gp = parts[1].Split(':');
            ConfirmGuess?.Invoke(Md!.W.Links[int.Parse(gp[0])], gp[1]);
            return;
        }
        Highlight = null;
        if (parts[0] is "m" or "u") { ToggleHidden?.Invoke(parts[1]); return; }
        var next = new Selection(parts[0], parts[1]);
        Sel = Sel == next ? null : next;
        SelectionChanged?.Invoke(Sel);
        InvalidateVisual();
    }

    static readonly IPen IconPen = new Pen(Pal.PillEdge, 2.5);

    /// <summary>The little badges on the right of a device pill (hub / SuperSpeed / wireless / this machine), one row, right-aligned.</summary>
    void DrawDeviceIcon(DrawingContext ctx, Box b, Dev o)
    {
        double x = b.X + b.W - 15, cy = b.Y + b.H / 2;
        void Mark(Action<DrawingContext> draw)
        {
            using var _t = ctx.PushTransform(Matrix.CreateScale(.6, .6) * Matrix.CreateTranslation(x, cy));
            draw(ctx);
            x -= 18;
        }
        if (o.IsHub) Mark(DrawHubIcon);
        if (o.Ss) Mark(DrawSsIcon);
        if (o.Wl) Mark(DrawWlIcon);
        if (o.Self) Mark(DrawSelfIcon);
    }

    static void DrawHubIcon(DrawingContext ctx)
    {
        var m = Pal.Metal;
        ctx.DrawGeometry(m, IconPen, Path("M-10 -10 H10 V10 H-10 Z"));
        ctx.DrawGeometry(Pal.Dark, null, Path("M-6 -6 H6 V6 H-6 Z"));
        ctx.DrawGeometry(m, IconPen, Path("M-8 0 H8"));
        ctx.DrawGeometry(m, IconPen, Path("M0 -8 V8"));
    }

    static void DrawSsIcon(DrawingContext ctx)
    {
        ctx.DrawGeometry(Pal.Usb3, IconPen, Path("M-7 -7 H7 V1 H3 V7 H-3 V1 H-7 Z"));
    }

    static void DrawWlIcon(DrawingContext ctx)
    {
        var p1 = Path("M0 -9 C6 -9 10 -5 10 0 C10 5 6 9 0 9");
        var p2 = Path("M0 -6 C5 -6 8 -3 8 0 C8 3 5 6 0 6");
        var p3 = Path("M0 -3 C4 -3 6 -1 6 0 C6 1 4 3 0 3");
        ctx.DrawGeometry(Pal.PillEdge, IconPen, p1);
        ctx.DrawGeometry(Pal.PillEdge, IconPen, p2);
        ctx.DrawGeometry(Pal.PillEdge, IconPen, p3);
    }

    static void DrawSelfIcon(DrawingContext ctx)
    {
        var p = Path("M-6 -6 H6 V6 H-6 Z M-3 -3 H3 V3 H-3 Z");
        ctx.DrawGeometry(Pal.PillEdge, IconPen, p);
    }
}
