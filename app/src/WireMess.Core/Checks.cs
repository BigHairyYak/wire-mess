namespace WireMess.Core;

public enum Level { Bad, Warn, Info, Ok }
/// <summary>Which section a warning is shown in: Data (USB links, bandwidth, interference), Power, or Compatibility (what can be connected and how).</summary>
public enum Category { Data, Power, Compatibility }

/// <param name="Focus">What the warning is about, for locating it on the map: port ids, or "n:" + node id for a whole panel.</param>
public sealed record Warning(Level Lvl, string Msg, Category Cat = Category.Compatibility, string[]? Focus = null);

public sealed class PairResult
{
    public List<string> Blk = [], Warn = [], Note = [];
    public string Name = "";
    /// <summary>Set when a hub plug is dropped on a monitor's upstream port: that monitor's id.</summary>
    public string? Ident;
}

/// <summary>A change the user is proposing by dragging. Mode: new, move, dev, hub.</summary>
public sealed record Proposal(string Mode, string To, string? From = null, Link? Link = null, string? End = null, Dev? Dev = null);

public sealed class EvalResult
{
    public List<string> Blk = [], Bad = [], Warn = [], Info = [], Note = [];
    public string Title = "", From = "", To = "", Name = "";
    public Action<Layout, bool>? Apply;
}

public static class Checks
{
    static string Lbl(string id) => Desk.Ports[id].Label;

    /// <summary>Links feeding monitor m's hub: one end an upstream port of m, the other a USB host port.</summary>
    public static List<Link> UpLinks(Model md, World w, string m)
    {
        var ups = Desk.Hubs[m].Ups;
        return w.Links.Where(l => l.T != "bt" && !l.B.StartsWith("dev:") && (ups.Contains(l.A) || ups.Contains(l.B))
            && (md.GetP(ups.Contains(l.A) ? l.B : l.A)?.Has("host") ?? false)).ToList();
    }

    public static List<Warning> Warnings(Model md, World w)
    {
        var o = new List<Warning>();
        void Add(Level l, string m, Category c, params string[] focus) => o.Add(new(l, m, c, focus.Length > 0 ? focus : null));
        string Pn(string id) => md.Pn(id, w);

        var load = new Dictionary<string, int>();
        foreach (var x in w.Devs) load[x.Sock!] = load.GetValueOrDefault(x.Sock!) + x.Draw;
        foreach (var (s, all) in w.Occ)
        {
            if (!Desk.Ports.TryGetValue(s, out var p) || p.Kind == "chip") continue;
            var ls = all.Where(l => l.T != "bt").ToList(); // Bluetooth links share the adapter's socket
            if (ls.Count > 1) Add(Level.Bad, $"{Pn(s)}: {ls.Count} plugs in one socket ({string.Join(", ", ls.Select(l => Pn(World.OtherEnd(l, s))))}).", Category.Compatibility, s);
        }
        foreach (var (s, v) in load)
        {
            if (!Desk.Ports.TryGetValue(s, out var p) || p.Limit == 0) continue;
            if (v > p.Limit) Add(Level.Bad, $"{Pn(s)}: {v} of {p.Limit} mA, over the limit.", Category.Power, s);
            else if (v > p.Limit * .8) Add(Level.Warn, $"{Pn(s)}: {v} of {p.Limit} mA, above 80%.", Category.Power, s);
        }
        foreach (var x in w.Devs)
        {
            if (!x.Wl || !Desk.Adjacent.TryGetValue(x.Sock!, out var adj)) continue;
            var nb = adj.Where(s => w.Occ.TryGetValue(s, out var l) && l.Count > 0).ToList();
            if (nb.Count > 0)
                Add(Level.Warn, $"{x.Name} (wireless) in {Pn(x.Sock!)} is next to {string.Join(" and ", nb.Select(s => Pn(World.OtherEnd(w.Occ[s][0], s))))}. Keep its neighbours free.", Category.Data, [x.Sock!, .. nb]);
        }

        // which monitor hub feeds which
        var parent = new Dictionary<string, string>();
        var hosts = new Dictionary<string, List<(string h, string u)>>();
        foreach (var m in Desk.Hubs.Keys)
        {
            var ups = Desk.Hubs[m].Ups;
            hosts[m] = UpLinks(md, w, m).Select(l => ups.Contains(l.A) ? (l.B, l.A) : (l.A, l.B)).ToList();
            var from = hosts[m].Select(x => Desk.MonitorOf(x.h)).FirstOrDefault(x => x != null && x != m);
            if (from != null) parent[m] = from;
            if (hosts[m].Any(x => Desk.MonitorOf(x.h) == m)) Add(Level.Bad, $"{Desk.Hubs[m].Name}: hub plugged into itself.", Category.Compatibility, "n:" + m);
        }
        string? Root(string m)
        {
            var seen = new HashSet<string>();
            while (parent.TryGetValue(m, out var p)) { if (!seen.Add(m)) return null; m = p; }
            return m;
        }
        foreach (var m in parent.Keys)
            if (Root(m) == null) Add(Level.Bad, "Two hubs feed each other in a loop.", Category.Compatibility);

        foreach (var m in Desk.Hubs.Keys)
        {
            var H = Desk.Hubs[m];
            var used = w.Devs.Count(x => H.Downs.Contains(x.Sock));
            if (used > 0 && hosts[m].Count == 0)
                Add(Level.Bad, $"{H.Name}: {used} device{(used > 1 ? "s" : "")}, but no cable to a computer.", Category.Compatibility, "n:" + m);
            var cs = hosts[m].Select(x => (c: Desk.ComputerName(Desk.Ports[x.h].Node) ?? (Desk.MonitorOf(x.h) is string pm && Desk.Hubs.ContainsKey(pm) ? Desk.Hubs[pm].Name : "a computer"), u: Lbl(x.u))).ToList();
            if (cs.Count > 1)
                Add(Level.Info, $"{H.Name}: hub cabled to {string.Join(" and ", cs.Select(c => c.c))}; its {H.Selection} picks one.", Category.Data, [.. hosts[m].Select(x => x.u)]);
        }
        foreach (var (child, par) in parent)
            if (Desk.Hubs[par].Usb2 && !Desk.Hubs[child].Usb2)
                Add(Level.Warn, $"{Desk.Hubs[child].Name}: runs at USB 2 behind {Desk.Hubs[par].Name}.", Category.Data, "n:" + child, "n:" + par);

        // USB 2 links back to the computer
        var lanes = new Dictionary<string, (List<string> mons, double bw)>();
        foreach (var m in Desk.Hubs.Keys)
        {
            var r = Root(m);
            if (r == null) continue;
            if (!lanes.TryGetValue(r, out var ln)) ln = ([], 0);
            ln.mons.Add(m);
            ln.bw += w.Devs.Where(x => Desk.Hubs[m].Downs.Contains(x.Sock) && !x.Ss).Sum(x => x.Bw);
            lanes[r] = ln;
        }
        foreach (var (r, ln) in lanes)
        {
            var bw = (int)Math.Round(ln.bw);
            if (ln.mons.Count > 1)
                Add(Level.Warn, $"{string.Join(" and ", ln.mons.Select(m => Desk.Hubs[m].Name))} share one USB 2 link (~{bw} of 480 Mbps).", Category.Data, [.. ln.mons.Select(m => "n:" + m)]);
            if (bw > 480) Add(Level.Bad, $"{Desk.Hubs[r].Name}: USB 2 devices need ~{bw} of 480 Mbps.", Category.Data, "n:" + r);
            else if (bw > 384) Add(Level.Warn, $"{Desk.Hubs[r].Name}: USB 2 link at ~{bw} of 480 Mbps.", Category.Data, "n:" + r);
        }

        // hub depth
        foreach (var x in w.Devs)
        {
            var m = Desk.MonitorOf(x.Sock!);
            m = m != null && Desk.Hubs.ContainsKey(m) ? m : null;
            int t = 0, g = 0;
            var s = x.Sock!;
            while (m != null && g++ < 4)
            {
                t += Desk.Hubs[m].Tiers.GetValueOrDefault(s, 1);
                if (hosts[m].Count == 0) break;
                s = hosts[m][0].h;
                m = Desk.MonitorOf(s);
                m = m != null && Desk.Hubs.ContainsKey(m) ? m : null;
            }
            if (t > 5) Add(Level.Bad, $"{x.Name}: {t} hubs deep (USB allows 5).", Category.Compatibility, x.Sock!);
        }

        // video
        foreach (var l in w.Links.Where(l => l.T == "man"))
        {
            Port a = Desk.Ports[l.A], b = Desk.Ports[l.B];
            var src = a.Has("vout") ? a : b.Has("vout") ? b : null;
            if (src == null) continue;
            var dst = src == a ? b : a;
            if (!dst.Has("vin")) continue;
            var m = dst.Node!;
            var srcKind = Desk.KindOf(src.Node);
            if (srcKind == "board") Add(Level.Info, $"{Pn(dst.Id)}: fed by the CPU's graphics, not {Desk.GpuName}.", Category.Compatibility, dst.Id, src.Id);
            bool fromPc = srcKind is "gpu" or "board" && Desk.OnThisPc(src.Node);
            if (md.Live && fromPc && !w.Mon.ContainsKey(m))
                Add(Level.Warn, $"{Desk.Nodes[m].Name}: cabled to this PC, but Windows doesn't see it.", Category.Compatibility, dst.Id, src.Id);
            if (md.Live && fromPc && w.Mon.TryGetValue(m, out var mon))
            {
                var f = dst.F is "C" or "DP" ? "DisplayPort" : "HDMI";
                if (mon.Conn != "other" && !mon.Conn.StartsWith(f))
                    Add(Level.Warn, $"{Desk.Nodes[m].Name}: Windows says {mon.Conn}, cable drawn to {dst.Label}.", Category.Compatibility, dst.Id, src.Id);
            }
        }
        // power-only inputs (a Raspberry Pi's USB-C) fed from a port that can't supply enough
        foreach (var l in w.Links.Where(l => l.T == "man"))
        {
            Port a = Desk.Ports[l.A], b = Desk.Ports[l.B];
            var pin = a.Has("pin") ? a : b.Has("pin") ? b : null;
            if (pin == null) continue;
            var src = pin == a ? b : a;
            double need = Capabilities.SpecOf(pin).PowerInW, have = Capabilities.SpecOf(src).PowerOutW;
            if (need > 0 && have < need)
                Add(Level.Warn, $"{Pn(pin.Id)}: needs ~{need:0.#} W, {Pn(src.Id)} gives ~{have:0.#} W.", Category.Power, pin.Id, src.Id);
        }
        bool IsComputer(string s) => Desk.IsComputerKind(Desk.KindOf(Desk.Ports[s].Node));
        bool IsMonC(string s) => Desk.Ports[s] is { F: "C" } q && q.Has("up") && q.Has("vin");
        var compC = w.Links.Count(l => l.T == "man" && (IsComputer(l.A) && IsMonC(l.B) || IsComputer(l.B) && IsMonC(l.A)));
        if (compC > 1) Add(Level.Info, $"{Desk.Computer?.Name ?? "The computer"}: charges from one monitor at a time.", Category.Power, Desk.Computer != null ? ["n:" + Desk.Computer.NodeId] : []);
        var guesses = w.Links.Where(l => l.T != "bt").Sum(l => (Desk.Ports.ContainsKey(l.A) && !l.OkA ? 1 : 0) + (Desk.Ports.ContainsKey(l.B) && !l.OkB ? 1 : 0));
        if (guesses > 0)
            Add(Level.Info, $"{guesses} guessed cable end{(guesses > 1 ? "s" : "")}: click a gold ring to confirm.", Category.Compatibility,
                [.. w.Links.Where(l => l.T != "bt").SelectMany(l => new[] { (l.A, l.OkA), (l.B, l.OkB) }).Where(e => !e.Item2 && Desk.Ports.ContainsKey(e.Item1)).Select(e => e.Item1).Distinct()]);
        return o.DistinctBy(x => x.Msg).ToList();
    }

    /// <summary>Can p and q be joined by a real cable? Blk = physically impossible.</summary>
    public static PairResult Pair(Model md, Port? p, Port? q)
    {
        var r = new PairResult();
        string Nm(Port x) => x.Dev?.Name ?? md.Pn(x.Id);
        if (p == null || q == null) { r.Blk.Add("Pick a socket."); return r; }
        if (p.Id == q.Id) { r.Blk.Add("Both ends are the same socket."); return r; }
        foreach (var x in new[] { p, q })
            if (x.Nc || x.Kind == "chip") { r.Blk.Add($"{Nm(x)} isn't a connector a cable goes into."); return r; }

        var dv = p.Dev != null ? p : q.Dev != null ? q : null;
        if (dv != null)
        {
            var s = dv == p ? q : p;
            var d = dv.Dev!;
            var sm = Desk.MonitorOf(s.Id);
            var hm = sm != null && Desk.Hubs.ContainsKey(sm) ? sm : null;
            if (d.IsHub && !d.Manual && hm != null && Desk.Hubs[hm].Ups.Contains(s.Id))
            {
                r.Name = "hub";
                r.Note.Add(Desk.KindOf(hm) == "monitor" ? $"This tells the map that this hub ({string.Join(", ", d.Vps.DefaultIfEmpty(d.Vp))}) is the {Desk.Hubs[hm].Name}'s built-in hub. Devices on it will show on that monitor's ports from now on." : $"This tells the map that this hub ({string.Join(", ", d.Vps.DefaultIfEmpty(d.Vp))}) is the {Desk.Hubs[hm].Name}. Devices on it will show on its ports from now on.");
                r.Ident = hm;
                return r;
            }
            if (dv.F == "J")
            {
                if (!s.Has("aout") && !s.Has("ain")) r.Blk.Add("A 3.5 mm plug needs an audio jack.");
                r.Name = "3.5 mm";
                return r;
            }
            r.Name = "USB plug";
            if (s.Has("up") && hm != null)
            {
                r.Blk.Add($"{s.DisplayLabel} is a ▲ upstream port: it's where the {Desk.Hubs[hm].Name} connects to a computer, so data and power only flow into the monitor there. {d.Name} would get nothing. Plug it into one of the ▼ devices ports ({string.Join(", ", Desk.Hubs[hm].Downs.Select(x => Desk.Ports[x].DisplayLabel))}).");
                return r;
            }
            if (!s.Has("host"))
                r.Blk.Add($"{d.Name} needs a USB port that supplies power and data (a computer's port or a monitor's downstream port). {s.DisplayLabel} is {(s.Has("up") ? "an upstream port: it connects the monitor to a computer" : "not a USB host port")}.");
            if (s.F == "C") r.Note.Add("Needs a USB-A to USB-C adapter.");
            return r;
        }

        string[] usbF = ["A", "B", "C"], vidF = ["DP", "HDMI", "C"];
        bool pv = p.Has("vout") || p.Has("vin"), qv = q.Has("vout") || q.Has("vin");
        bool pu = p.Has("host") || p.Has("up"), qu = q.Has("host") || q.Has("up");

        // a power-only input (e.g. a Raspberry Pi's USB-C) takes power from a USB host port
        if (p.Has("pin") || q.Has("pin"))
        {
            var pin = p.Has("pin") ? p : q;
            var src = pin == p ? q : p;
            if (!src.Has("host") || src.F is not ("A" or "C"))
            {
                r.Blk.Add($"{pin.DisplayLabel} is a power input. It needs a USB port or a charger that supplies power; {src.DisplayLabel} doesn't.");
                return r;
            }
            r.Name = src.F == "C" ? "USB-C power" : "USB-A to C power";
            double need = Capabilities.SpecOf(pin).PowerInW, have = Capabilities.SpecOf(src).PowerOutW;
            if (need > 0 && have < need)
                r.Warn.Add($"{Nm(pin)} needs about {need:0.#} W; {Nm(src)} supplies about {have:0.#} W. It may not boot, or may brown out under load. Use its own power supply.");
            else r.Note.Add($"Power only: {have:0.#} W available, {need:0.#} W needed.");
            return r;
        }
        if (p.F == "J" || q.F == "J")
        {
            if (p.F != q.F) { r.Blk.Add("An audio jack only takes a 3.5 mm plug."); return r; }
            r.Name = "3.5 mm audio";
            int outs = new[] { p, q }.Count(x => x.Has("aout")), ins = new[] { p, q }.Count(x => x.Has("ain"));
            if (outs == 2 && ins == 0) r.Warn.Add("Both ends are audio outputs. Connecting two outputs does nothing useful and can strain them.");
            return r;
        }
        if (p.F == "C" && q.F == "C")
        {
            var host = p.Has("host") ? p : q.Has("host") ? q : null;
            var dev = host == p ? q : p;
            if (host == null || !dev.Has("up"))
            {
                r.Blk.Add(host != null ? "Both ends are computer-side USB-C ports. Two hosts can't talk over a plain USB-C cable." : "Neither end is a computer or hub port.");
                return r;
            }
            bool video = host.Has("vout") && dev.Has("vin");
            r.Name = video ? "USB-C · video, USB, 90 W" : "USB-C";
            if (video)
            {
                var hm = Desk.MonitorOf(dev.Id)!;
                r.Note.Add($"Carries the picture (DisplayPort Alt Mode), the monitor's USB hub and up to 90 W of charging from the {Desk.Hubs[hm].Name}'s own supply.");
                if (Desk.KindOf(host.Node) == "board") r.Note.Add($"The picture would come from the CPU's integrated graphics, not {Desk.GpuName}.");
                if (Desk.IsComputerKind(Desk.KindOf(host.Node))) r.Note.Add("Use a USB-C cable rated for video (USB 3/4 or Thunderbolt); a charge-only cable carries power but no picture.");
            }
            return r;
        }
        if (pv && qv && vidF.Contains(p.F) && vidF.Contains(q.F))
        {
            var o = p.Has("vout") ? p : q.Has("vout") ? q : null;
            var i = p.Has("vin") ? p : q.Has("vin") ? q : null;
            if (o == null || i == null || o == i)
            {
                r.Blk.Add(o != null ? "Both ends are video outputs; one end must be a monitor input." : "Both ends are monitor inputs. Neither monitor has a video output to daisy-chain from.");
                return r;
            }
            var f = string.Join("-", new[] { o.F, i.F }.Order(StringComparer.Ordinal));
            r.Name = f switch { "DP-DP" => "DisplayPort", "HDMI-HDMI" => "HDMI 2.1", "C-DP" => "USB-C to DisplayPort", "C-HDMI" => "USB-C to HDMI", "DP-HDMI" => "DP to HDMI adapter", _ => "video" };
            if (f == "DP-HDMI")
                r.Warn.Add(o.F == "DP" ? "DisplayPort to HDMI needs an active adapter for 5120×1440 at high refresh rates; cheap passive ones often cap at 60 Hz or lower." : "HDMI out to a DisplayPort input needs an active converter; it won't work with a plain cable.");
            if (Desk.KindOf(o.Node) == "board") r.Note.Add($"This output uses the CPU's integrated graphics, not {Desk.GpuName}. Fine for desktop work, slow for games.");
            return r;
        }
        if (pu && qu && usbF.Contains(p.F) && usbF.Contains(q.F))
        {
            if (p.F == "A" && q.F == "A") { r.Blk.Add("USB-A to USB-A isn't a standard cable. Joining two host ports can short their 5 V supplies."); return r; }
            if (p.F == "B" && q.F == "B") { r.Blk.Add("Both ends are USB-B upstream ports. Upstream ports plug into a computer or a hub's downstream port; two of them can't talk to each other. To chain the monitors' hubs, run a USB-A to USB-B cable from one monitor's USB-A port to the other's USB-B."); return r; }
            var host = p.Has("host") ? p : q.Has("host") ? q : null;
            var dev = host == p ? q : p;
            if (host == null) { r.Blk.Add("Both ends are upstream (device-side) ports. One end must be a computer's USB port or a hub's downstream port."); return r; }
            if (!dev.Has("up")) { r.Blk.Add($"Both ends are host ports ({p.DisplayLabel} and {q.DisplayLabel}). One end must be a monitor's upstream port."); return r; }
            string? hm = Desk.MonitorOf(host.Id), dm = Desk.MonitorOf(dev.Id);
            bool fast = new[] { host.Kind, dev.Kind }.All(k => k is "usbA3" or "usbA3r" or "usbB3" or "usbC" or "tb");
            r.Name = $"USB {host.F}–{dev.F}" + (fast ? " · 5 Gbps" : " · USB 2.0");
            if (hm != null && hm == dm) r.Blk.Add($"That connects the {Desk.Hubs[hm].Name}'s hub to itself, a loop USB can't use.");
            if (dev.F == "C" && host.F == "A") r.Note.Add("A USB-A to USB-C cable gives the monitor's hub a USB connection only: no picture and no charging.");
            return r;
        }
        r.Blk.Add($"{p.DisplayLabel} and {q.DisplayLabel} don't go together: {p.F} and {q.F} connectors carry different things.");
        return r;
    }

    /// <summary>Checks a proposed change and returns what it would cause, plus how to apply it.</summary>
    public static EvalResult Evaluate(Model md, Proposal pr)
    {
        var res = new EvalResult { To = md.Pn(pr.To) };
        var tp = md.GetP(pr.To);
        List<Link> OccAt(string s, Link? except = null) => md.W.Occ.GetValueOrDefault(s, []).Where(l => l != except && l.T != "bt").ToList();
        PairResult Merge(PairResult c) { res.Blk.AddRange(c.Blk); res.Warn.AddRange(c.Warn); res.Note.AddRange(c.Note); res.Name = c.Name; return c; }

        if (pr.Mode == "new" && (md.GetP(pr.From!)?.Dev != null || tp?.Dev != null))
        {
            var d = md.GetP(pr.From!)!.Dev != null ? md.GetP(pr.From!)! : tp!;
            var s = d == tp ? pr.From! : pr.To;
            return Evaluate(md, new Proposal("dev", s, Dev: d.Dev));
        }
        if (pr.Mode == "move" && pr.Link!.T is "dev" or "mdev") return Evaluate(md, new Proposal("dev", pr.To, Dev: pr.Link.Dev));

        if (pr.Mode == "new")
        {
            res.Title = "Add a cable";
            res.From = md.Pn(pr.From!);
            Merge(Pair(md, md.GetP(pr.From!), tp));
            var rep = OccAt(pr.From!).Concat(OccAt(pr.To)).ToList();
            foreach (var l in rep)
                if (l.T == "man") res.Warn.Add($"Replaces the cable at {md.Pn(l.A)} ↔ {md.Pn(l.B)}.");
                else res.Blk.Add($"{md.Pn(World.OtherEnd(l, l.A == pr.To || l.B == pr.To ? pr.To : pr.From!))} is plugged in there right now (Windows sees it). Unplug it first, or drag it to where it really is.");
            res.Apply = (ly, ok) =>
            {
                var kill = rep.Where(l => l.T == "man").Select(l => l.I).ToHashSet();
                ly.cables = ly.cables.Where((c, i) => !kill.Contains(i)).ToList();
                ly.cables.Add(new Cable { a = pr.From!, b = pr.To, okA = ok, okB = ok, src = "Added by you" });
            };
        }
        else if (pr.Mode == "move")
        {
            var l = pr.Link!;
            var fixedId = pr.End == "a" ? l.B : l.A;
            res.From = md.Pn(fixedId);
            res.Title = "Move a cable end";
            if (l.T == "hubup" && pr.End == "b" && !Desk.Hubs[l.Mon!].Ups.Contains(pr.To))
                res.Blk.Add($"This is the {Desk.Hubs[l.Mon!].Name}'s USB hub cable; its monitor end has to be one of that monitor's upstream ports ({string.Join(", ", Desk.Hubs[l.Mon!].Ups.Select(Lbl))}).");
            Merge(Pair(md, md.GetP(fixedId), tp));
            var rep = OccAt(pr.To, l);
            foreach (var o in rep)
                if (o.T == "man") res.Warn.Add($"Replaces the cable at {md.Pn(o.A)} ↔ {md.Pn(o.B)}.");
                else res.Blk.Add($"{md.Pn(World.OtherEnd(o, pr.To))} is in {md.Pn(pr.To)} right now (Windows sees it). Drag that one first.");
            var hubKeys = l.Mon != null && md.W.Hubs.TryGetValue(l.Mon, out var hs) ? hs.Keys.ToList() : [];
            res.Apply = (ly, ok) =>
            {
                if (l.T == "man")
                {
                    var c = ly.cables[l.I];
                    if (pr.End == "a") { c.a = pr.To; c.okA = ok; } else { c.b = pr.To; c.okB = ok; }
                    var kill = rep.Where(o => o.T == "man").Select(o => o.I).ToHashSet();
                    ly.cables = ly.cables.Where((x, i) => !kill.Contains(i)).ToList();
                }
                else if (l.T == "hubup")
                {
                    if (pr.End == "b") ly.hubUp[l.Mon!] = new MapEntry { s = pr.To, ok = ok };
                    else foreach (var k in hubKeys) ly.portMap[k] = new MapEntry { s = pr.To, ok = ok };
                }
            };
        }
        else if (pr.Mode == "dev")
        {
            var dv = pr.Dev!;
            res.Title = dv.Sock != null ? "Move a device" : "Place a device";
            res.From = dv.Name;
            var plug = new Port { Id = "dev:" + dv.Id, Dev = dv, F = dv.Plug == "plugJ" ? "J" : "A", R = ["dev"], Kind = dv.Plug };
            var c = Merge(Pair(md, plug, tp));
            if (c.Ident != null)
            {
                res.Title = "Identify a hub";
                res.Apply = (ly, ok) => { foreach (var vp in dv.Vps.DefaultIfEmpty(dv.Vp)) ly.hubIdent[vp] = c.Ident; ly.hubUp[c.Ident] = new MapEntry { s = pr.To, ok = ok }; };
            }
            else
            {
                var others = OccAt(pr.To).Where(o => o.Dev != dv).ToList();
                foreach (var o in others)
                    if (o.Dev != null) res.Warn.Add($"{o.Dev.Name} is mapped to {md.Pn(pr.To)} now; it swaps to {(dv.Sock != null ? md.Pn(dv.Sock) : "the “not placed” tray")}.");
                    else if (o.T == "man") res.Warn.Add($"Replaces the cable at {md.Pn(o.A)} ↔ {md.Pn(o.B)}.");
                    else res.Blk.Add($"{md.Pn(World.OtherEnd(o, pr.To))} is in {md.Pn(pr.To)} right now (Windows sees it). Drag that one first.");
                if (dv.Key != null && dv.Key.StartsWith("R|") && tp?.Bus != null)
                {
                    var ctl = Desk.Controller(dv.Key.Split('|')[1]);
                    var tb = tp.Bus.Replace(" via hub", "");
                    if (ctl != null && ctl != tb)
                        res.Warn.Add($"Windows sees {dv.Name} on the {(ctl == "CPU" ? "CPU's" : "chipset's")} USB controller, but {md.Pn(pr.To)} is wired to the {(tb == "CPU" ? "CPU" : "chipset")}. It's probably in a different socket.");
                }
                if (dv.Live && dv.Key != null)
                {
                    var where = dv.Key.StartsWith("R|") ? "a PC USB controller port" : $"{Desk.Hubs[dv.Key.Split(':')[0]].Name} hub port {dv.Key.Split(':')[1]}";
                    res.Note.Add($"Windows reports this on {where}. The map will remember that this hub port is {md.Pn(pr.To)}, for anything plugged in there later.");
                }
                res.Apply = (ly, ok) =>
                {
                    static string Pre(string k) => k.StartsWith("R|") ? string.Join('|', k.Split('|').Take(2)) + "|" : k.Split(':')[0] + ":";
                    void SetDev(Dev x, string? s, bool okk)
                    {
                        if (x.Manual) { ly.devs[x.Idx].sock = s; ly.devs[x.Idx].ok = okk; return; }
                        // profile defaults aren't in the layout; write them in so the swap below sees every key on this hub
                        foreach (var (dk, de) in Desk.DefaultKeys(Pre(x.Key!))) ly.portMap.TryAdd(dk, de);
                        var old = (ly.portMap.GetValueOrDefault(x.Key!) ?? Desk.DefaultMap(x.Key!))?.s ?? x.Sock;
                        if (s != null)
                            foreach (var k in ly.portMap.Keys.ToList())
                                if (k != x.Key && Pre(k) == Pre(x.Key!) && ly.portMap[k].s == s)
                                {
                                    if (old != null) ly.portMap[k] = new MapEntry { s = old };
                                    else ly.portMap.Remove(k);
                                }
                        if (s != null) ly.portMap[x.Key!] = new MapEntry { s = s, ok = okk };
                        else ly.portMap.Remove(x.Key!);
                    }
                    var kill = new HashSet<int>();
                    foreach (var o in others)
                        if (o.Dev != null) SetDev(o.Dev, dv.Sock, false);
                        else if (o.T == "man") kill.Add(o.I);
                    ly.cables = ly.cables.Where((x, i) => !kill.Contains(i)).ToList();
                    SetDev(dv, pr.To, ok);
                };
            }
        }
        else if (pr.Mode == "hub")
        {
            var m = pr.Dev!.HubFor!;
            res.Title = $"Place the {Desk.Hubs[m].Name} hub";
            res.From = Desk.Hubs[m].Name + " USB hub";
            var up = Desk.HubUpOf(md.Lay, m).s;
            Merge(Pair(md, tp, Desk.Ports[up]));
            var keys = pr.Dev.Keys.ToList();
            res.Apply = (ly, ok) => { foreach (var k in keys) ly.portMap[k] = new MapEntry { s = pr.To, ok = ok }; };
        }

        if (res.Apply != null && res.Blk.Count == 0)
        {
            var before = Warnings(md, md.W).Select(x => x.Msg).ToHashSet();
            var l2 = Model.Clone(md.Lay);
            res.Apply(l2, true);
            foreach (var x in Warnings(md, World.Build(md.Data, l2)).Where(x => !before.Contains(x.Msg) && !x.Msg.Contains("guess")))
                (x.Lvl == Level.Bad ? res.Bad : x.Lvl == Level.Warn ? res.Warn : res.Info).Add(x.Msg);
        }
        return res;
    }
}
