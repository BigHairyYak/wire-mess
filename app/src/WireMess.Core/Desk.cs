namespace WireMess.Core;

/// <summary>A drawn hardware panel, placed on the canvas by <see cref="Desk.Compose"/>.</summary>
public sealed class Node
{
    public required string Id { get; init; }
    /// <summary>board, gpu, case, monitor or computer ("laptop" is the old spelling of computer).</summary>
    public required string Kind { get; init; }
    public required string Name { get; init; }
    public string Sub { get; set; } = "";
    /// <summary>From a profile whose layout hasn't been checked against the manual.</summary>
    public bool Unverified { get; init; }
    /// <summary>The PC this panel belongs to (board, graphics card, case), or null.</summary>
    public string? Group { get; init; }
    /// <summary>0 for the PC this app runs on, 1+ for PCs added by hand. -1 when not part of a PC.</summary>
    public int GroupIndex { get; init; } = -1;
    public double X { get; init; }
    public double Y { get; init; }
    public double W { get; init; }
    public double H { get; init; }
    /// <summary>Darker cut-outs drawn inside the panel, in canvas coordinates.</summary>
    public Box[] Cut { get; init; } = [];
    public Box Bounds => new(X, Y, W, H);
}

/// <summary>
/// A connector. Static ports come from profiles and belong to a Node. Dynamic ports (device plugs, tray items,
/// Bluetooth pills) are created per frame by <see cref="Scene"/> and carry Dev/Tray/Bt.
/// </summary>
public sealed class Port
{
    public required string Id { get; init; }
    public string? Node { get; init; }
    public string Label { get; init; } = "";
    /// <summary>Shape: usbA2 usbA3 usbA3r usbB2 usbB3 usbC tb dp hdmi rj45 jackG jackP jackK sma btn lock magsafe ac chip plug2 plug3 plugJ radio.</summary>
    public string Kind { get; init; } = "";
    public double X { get; init; }
    public double Y { get; init; }
    /// <summary>Direction a cable leaves the port.</summary>
    public Pt Dir { get; init; }
    /// <summary>Roles: host (USB downstream/computer), up (USB upstream), vout, vin, aout, ain, dev (device plug).</summary>
    public HashSet<string> R { get; init; } = [];
    public int Limit { get; init; }
    /// <summary>Monitor node id when this is one of that monitor's downstream ports.</summary>
    public string? Hub { get; init; }
    public string? Sp { get; init; }
    public string? Bus { get; init; }
    public string? Info { get; init; }
    public string? Full { get; init; }
    public int Rot { get; init; }
    public bool Nc { get; init; }
    /// <summary>Connector form: A, B, C, DP, HDMI, J (3.5 mm) or N (none).</summary>
    public string F { get; init; } = "N";

    // dynamic ports only
    public Dev? Dev { get; init; }
    public Dev? Tray { get; init; }
    public BtInfo? Bt { get; init; }
    public Box PillBox { get; init; }

    public bool Has(string role) => R.Contains(role);
    public string DisplayLabel => Full ?? (Label.Length > 0 ? Label : Id);
}

public sealed record HubDef(string Name, string[] Ups, string[] Downs, bool Usb2, Dictionary<string, int> Tiers, string DefaultUp,
    string Selection, Dictionary<string, string> UsbMap, string? AdjacentRule);

/// <summary>Bracket drawn under a group of monitor ports: ▲ computer (upstream) or ▼ devices (downstream).</summary>
public sealed record DirGroup(string Node, string[] Ports, bool Up);

public sealed record KnownDev(string Name, bool Wireless = false, double? Bw = null, string? Icon = null);

/// <summary>Which profile fills each slot. null = pick automatically (board, GPU, monitors; a generic profile is built when none matches) or none (case, computer); "none" = leave empty; "generic" = always the generic profile.</summary>
public sealed class HwSelection
{
    public string? board { get; set; }
    public string? gpu { get; set; }
    public string? @case { get; set; }
    public string? computer { get; set; }
    /// <summary>Old name of <see cref="computer"/> in files written before the rename. Read for compatibility; cleared on load so saves use the new spelling.</summary>
    public string? laptop { get; set; }
    /// <summary>Monitor profile ids, left to right. null = the monitors Windows sees, in the order it reports them.</summary>
    public List<string>? monitors { get; set; }
    /// <summary>Extra devices on the map (Raspberry Pi, hubs, docks): profile ids, "id#2" for a second copy.</summary>
    public List<string>? devices { get; set; }
    /// <summary>Name of the PC this app runs on, shown on its panels. null = "This PC".</summary>
    public string? name { get; set; }
    /// <summary>Other PCs, added by hand. Windows on this PC can't see their devices.</summary>
    public List<PcSelection>? pcs { get; set; }
}

/// <summary>A PC added by hand: a name and the profiles of its parts.</summary>
public sealed class PcSelection
{
    public string name { get; set; } = "PC";
    public string? board { get; set; }
    public string? gpu { get; set; }
    public string? @case { get; set; }
}

/// <summary>
/// The hardware currently on the map, composed from profiles. Everything here is rebuilt by <see cref="Compose"/>;
/// the rest of the app reads it as if it were fixed.
/// </summary>
public static class Desk
{
    public const double Height = 1000, TopRowY = 30, BottomRowY = 640;
    public static double Width { get; private set; } = 1500;
    public static readonly Pt U = new(0, -1), D = new(0, 1), L = new(-1, 0), R = new(1, 0);

    public static Catalog Catalog { get; set; } = new();
    public static Profile? Board, Gpu, Case, Computer;
    public static List<Profile> Monitors = [];
    /// <summary>Extra devices placed on the map, with their node id (profile nodeId plus "-2" etc. for copies).</summary>
    public static List<(Profile P, string Node)> Devices = [];
    /// <summary>Name of the PC this app runs on.</summary>
    public static string MainPcName = "This PC";
    /// <summary>PCs on the map: index 0 is this PC, then the ones added by hand, with their panel node ids.</summary>
    public static List<(string Name, List<string> Nodes)> Pcs = [];

    public static readonly Dictionary<string, Node> Nodes = [];
    public static readonly Dictionary<string, Port> Ports = [];
    public static readonly Dictionary<string, HubDef> Hubs = [];
    public static readonly Dictionary<string, string[]> Adjacent = [];
    public static readonly List<DirGroup> DirGroups = [];
    /// <summary>Hub VID:PID to monitor node id.</summary>
    public static readonly Dictionary<string, string> Ident = [];
    public static readonly HashSet<string> Transparent = [], Ignore = [];
    public static Dictionary<string, KnownDev> Known => Catalog.Devices;
    public static readonly Dictionary<string, PortSpec> Specs = [];
    public static readonly Dictionary<string, NativeMode> Native = [];
    public static readonly List<(double X, double Y, string Text)> Texts = [];
    /// <summary>The board's Bluetooth chip port, where Bluetooth links start.</summary>
    public static string? BluetoothPort;
    public static double BtX = 700, TrayX = 908;
    /// <summary>Root hub instance id to the board profile's controller key (chipset, cpu0, …).</summary>
    public static readonly Dictionary<string, string> RootController = [];

    public static string GpuName => Gpu?.Name ?? "the graphics card";
    /// <summary>Board profile names start "PC · "; drop it where the PC's own name is shown instead.</summary>
    public static string StripPc(string name) => name.StartsWith("PC · ") ? name[5..] : name == "PC" ? "motherboard" : name;
    public static string RootKey(string root, int port) => "R|" + root + "|" + port;

    /// <summary>The computer a port's panel belongs to: its PC's name, or the computer/device name. Null for monitors.</summary>
    public static string? ComputerName(string? nodeId) =>
        nodeId == null || !Nodes.TryGetValue(nodeId, out var n) ? null : n.Group ?? (n.Kind is "computer" or "laptop" or "device" ? n.Name : null);

    /// <summary>True when the panel belongs to the PC this app runs on (so Windows sees what it sees).</summary>
    public static bool OnThisPc(string? nodeId) => nodeId != null && Nodes.TryGetValue(nodeId, out var n) && n.GroupIndex == 0;

    static readonly Dictionary<string, string> Form = new()
    {
        ["usbA2"] = "A", ["usbA3"] = "A", ["usbA3r"] = "A", ["usbB2"] = "B", ["usbB3"] = "B", ["usbC"] = "C", ["tb"] = "C",
        ["dp"] = "DP", ["hdmi"] = "HDMI", ["jackG"] = "J", ["jackP"] = "J", ["jackK"] = "J", ["plug2"] = "A", ["plug3"] = "A", ["plugJ"] = "J",
    };
    public static string FormOf(string kind) => Form.GetValueOrDefault(kind, "N");

    public static string? KindOf(string? nodeId) => nodeId != null && Nodes.TryGetValue(nodeId, out var n) ? n.Kind : null;

    /// <summary>"laptop" is the old spelling of the "computer" kind; both names mean the same panel.</summary>
    public static bool IsComputerKind(string? kind) => kind is "computer" or "laptop";

    /// <summary>Monitor node id owning a port.</summary>
    public static string? MonitorOf(string id)
    {
        foreach (var (m, h) in Hubs)
            if (h.Ups.Contains(id) || h.Downs.Contains(id)) return m;
        return Ports.TryGetValue(id, out var p) && KindOf(p.Node) == "monitor" ? p.Node : null;
    }

    /// <summary>CPU or Chipset for a root hub, from the board profile's controller list.</summary>
    public static string? Controller(string rootId) =>
        RootController.TryGetValue(rootId, out var c) && Board?.Controllers?.TryGetValue(c, out var d) == true ? d!.Bus : null;

    /// <summary>The profile's default socket for a logical key, used when the layout has no mapping for it.</summary>
    public static MapEntry? DefaultMap(string key)
    {
        string? sock = null; bool ok = false;
        if (key.StartsWith("R|"))
        {
            var parts = key.Split('|');
            if (RootController.TryGetValue(parts[1], out var ctl) && Board?.UsbMap?.TryGetValue(ctl + ":" + parts[2], out var e) == true)
            { sock = e!.s; ok = e.ok; }
        }
        else if (key.Split(':', 2) is [var m, var path] && Hubs.TryGetValue(m, out var h))
            sock = h.UsbMap.GetValueOrDefault(path);
        return sock != null && Ports.ContainsKey(sock) ? new MapEntry { s = sock, ok = ok } : null;
    }

    /// <summary>The profile defaults for every key with a given prefix ("R|root|" or "dell:"), for materialising before a swap.</summary>
    public static IEnumerable<(string key, MapEntry e)> DefaultKeys(string prefix)
    {
        if (prefix.StartsWith("R|"))
        {
            var root = prefix.Split('|')[1];
            if (RootController.TryGetValue(root, out var ctl) && Board?.UsbMap != null)
                foreach (var (k, e) in Board.UsbMap)
                    if (k.StartsWith(ctl + ":")) yield return ($"R|{root}|{k[(ctl.Length + 1)..]}", new MapEntry { s = e.s, ok = e.ok });
        }
        else if (Hubs.TryGetValue(prefix.TrimEnd(':'), out var h))
            foreach (var (path, s) in h.UsbMap) yield return (prefix + path, new MapEntry { s = s });
    }

    public static MapEntry HubUpOf(Layout lay, string m) => lay.hubUp.GetValueOrDefault(m) ?? new MapEntry { s = Hubs[m].DefaultUp };

    static bool Has(string? hay, string? needle) => needle == null || (hay != null && hay.Contains(needle, StringComparison.OrdinalIgnoreCase));

    /// <summary>Match against the primary string or any variant (family templates list sibling model names in `variants`).
    /// No candidates at all means the field matches anything, as before.</summary>
    static bool AnyHas(string? hay, string? primary, List<string>? variants)
    {
        List<string?> cands = [primary, .. variants ?? []];
        return cands.All(c => c == null) || cands.Any(c => Has(hay, c));
    }

    public static bool Matches(Profile p, HwState? data)
    {
        var m = p.Match;
        if (m == null || data == null) return false;
        return p.Kind switch
        {
            "board" => data.Board != null && Has(data.Board.Manufacturer, m.Manufacturer) && AnyHas(data.Board.Product, m.Product, m.Variants),
            "gpu" => data.Gpus.Any(g => (m.GpuName != null || m.Variants is { Count: > 0 }) && AnyHas(g, m.GpuName, m.Variants)),
            "monitor" => data.Mon.Any(x => MonitorMatches(p, x)),
            _ => false,
        };
    }

    public static bool MonitorMatches(Profile p, MonitorInfo x) => p.Match is { } m &&
        ((m.EdidMfg != null && m.EdidCode != null && x.Mfg.Equals(m.EdidMfg, StringComparison.OrdinalIgnoreCase) && x.Code.Equals(m.EdidCode, StringComparison.OrdinalIgnoreCase))
         || (m.Name != null && Has(x.Name, m.Name)));

    /// <summary>Picks a profile for a slot: explicit id, "none", or auto (the most specific matching profile).</summary>
    public static Profile? Resolve(string? choice, string kind, HwState? data, bool auto) =>
        choice == "none" ? null : choice != null ? Catalog.Get(choice) : auto ? Catalog.OfKind(kind).Where(p => Matches(p, data)).MaxBy(p => Specificity(p, data)) : null;

    /// <summary>Longer matched strings are more specific: "RTX 4070 Ti" beats "RTX 4070" for an RTX 4070 Ti, and a
    /// per-model profile beats a family template whose `variants` also matched.</summary>
    static int Specificity(Profile p, HwState? data)
    {
        if (p.Match is not { } m) return 0;
        int Longest(string? hay, string? primary, List<string>? variants)
        {
            IEnumerable<string?> src = [primary, .. variants ?? []];
            var hit = src.Where(c => hay != null && c != null && hay.Contains(c, StringComparison.OrdinalIgnoreCase));
            return hit.Any() ? hit.Max(c => c!.Length) : 0;
        }
        return p.Kind switch
        {
            "board" when data?.Board is { } b => Longest(b.Product, m.Product, m.Variants) + (m.Manufacturer?.Length ?? 0),
            "gpu" when data != null => data.Gpus.Select(g => Longest(g, m.GpuName, m.Variants)).DefaultIfEmpty(0).Max(),
            _ => (m.GpuName?.Length ?? 0) + (m.Product?.Length ?? 0) + (m.Manufacturer?.Length ?? 0),
        };
    }

    public static List<Profile> ResolveMonitors(HwSelection sel, HwState? data) =>
        sel.monitors != null
            ? sel.monitors.Select(Catalog.Get).OfType<Profile>().ToList()
            : data == null ? [] : Generic.RealMonitors(data).Select(x => Catalog.OfKind("monitor").FirstOrDefault(p => MonitorMatches(p, x)) ?? Generic.Monitor(x)).DistinctBy(p => p.NodeId).ToList();

    /// <summary>Rebuilds every table from the selected profiles. Monitors go in the top row; board, GPU, case and computer in the bottom row.</summary>
    public static void Compose(HwSelection sel, HwState? data)
    {
        Nodes.Clear(); Ports.Clear(); Hubs.Clear(); Adjacent.Clear(); DirGroups.Clear(); Ident.Clear(); Transparent.Clear(); Ignore.Clear();
        Specs.Clear(); Native.Clear(); Texts.Clear(); RootController.Clear(); BluetoothPort = null;

        // "generic", or auto with no matching profile: build one from the reading
        Board = sel.board == Generic.Id ? (data != null ? Generic.Board(data) : null)
            : Resolve(sel.board, "board", data, true) ?? (sel.board == null && data != null ? Generic.Board(data) : null);
        Gpu = sel.gpu == Generic.Id ? (data != null ? Generic.Gpu(data) : null)
            : Resolve(sel.gpu, "gpu", data, true) ?? (sel.gpu == null && data != null ? Generic.Gpu(data) : null);
        Case = Resolve(sel.@case, "case", data, false);
        Computer = Resolve(sel.computer ?? sel.laptop, "computer", data, false);
        Monitors = ResolveMonitors(sel, data);

        double x = 30, right = 0;
        foreach (var m in Monitors) { Add(m, x, TopRowY); x += m.Size[0] + 40; }
        right = x;
        x = 30;
        MainPcName = string.IsNullOrWhiteSpace(sel.name) ? "This PC" : sel.name.Trim();
        Pcs = [(MainPcName, [])];
        foreach (var p in new[] { Board, Gpu, Case })
        {
            if (p == null) continue;
            Add(p, x, BottomRowY, "", MainPcName, 0);
            Pcs[0].Nodes.Add(p.NodeId);
            x += p.Size[0] + 30;
            if (p == Board) BtX = x;
        }
        if (Computer != null) { Add(Computer, x, BottomRowY); x += Computer.Size[0] + 30; }
        Devices = [];
        foreach (var entry in sel.devices ?? [])
        {
            var parts = entry.Split('#');
            var dp = Catalog.Get(parts[0]);
            if (dp == null) continue;
            var copy = parts.Length > 1 && int.TryParse(parts[1], out var cn) && cn > 1 ? "-" + cn : "";
            if (Nodes.ContainsKey(dp.NodeId + copy)) continue;
            Add(dp, x, BottomRowY, copy);
            Devices.Add((dp, dp.NodeId + copy));
            x += dp.Size[0] + 30;
        }
        var pcs = sel.pcs ?? [];
        for (int i = 0; i < pcs.Count; i++)
        {
            var name = string.IsNullOrWhiteSpace(pcs[i].name) ? $"PC {i + 2}" : pcs[i].name.Trim();
            var nodes = new List<string>();
            foreach (var p in new[] { Catalog.Get(pcs[i].board), Catalog.Get(pcs[i].gpu), Catalog.Get(pcs[i].@case) })
            {
                if (p == null) continue;
                var suffix = $"-pc{i + 2}";
                Add(p, x, BottomRowY, suffix, name, i + 1);
                nodes.Add(p.NodeId + suffix);
                x += p.Size[0] + 30;
            }
            Pcs.Add((name, nodes));
        }
        if (Board == null) BtX = 700;
        TrayX = BtX + 208;
        Width = Math.Max(1500, Math.Max(Math.Max(right, x), TrayX + 3 * 194) + 10);

        // root hubs -> board controller keys (by PCI VEN:DEV and order among identical controllers)
        if (Board?.Controllers != null && data != null)
            foreach (var (key, def) in Board.Controllers)
            {
                var parts = def.Pci.Split('#');
                int nth = parts.Length > 1 && int.TryParse(parts[1], out var n) ? n : 1;
                var root = data.Roots.Where(r => r.Pci.Equals(parts[0], StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Ordinal).ElementAtOrDefault(nth - 1);
                if (root != null) RootController[root.Id] = key;
            }
    }

    /// <summary>Places a profile on the canvas. suffix makes a second copy's node and port ids unique ("-2").</summary>
    static void Add(Profile p, double ox, double oy, string suffix = "", string? group = null, int groupIndex = -1)
    {
        var hub = p.Hub;
        var nid = p.NodeId + suffix;
        string S(string id) => id + suffix;
        Nodes[nid] = new Node
        {
            Id = nid, Kind = p.Kind, Name = group != null ? StripPc(p.Name) : p.Name + (suffix.Length > 0 ? $" ({suffix.TrimStart('-')})" : ""), Sub = p.Sub, X = ox, Y = oy, W = p.Size[0], H = p.Size[1],
            Cut = [.. p.Cuts.Select(c => new Box(ox + c[0], oy + c[1], c[2], c[3]))],
            Unverified = p.Unverified, Group = group, GroupIndex = groupIndex,
        };
        foreach (var q in p.Ports)
        {
            var f = FormOf(q.Kind);
            Ports[S(q.Id)] = new Port
            {
                Id = S(q.Id), Node = nid, Label = q.Label, Kind = q.Kind, X = ox + q.X, Y = oy + q.Y,
                Dir = q.Dir switch { "down" => D, "left" => L, "right" => R, _ => U },
                R = [.. q.Roles], Limit = q.Limit, Sp = q.Sp, Bus = q.Bus, Info = q.Info, Full = q.Full, Rot = q.Rot,
                Hub = hub != null && hub.Downs.Contains(q.Id) ? nid : null, F = f, Nc = f == "N" && q.Kind != "chip",
            };
            if (q.Spec != null) Specs[S(q.Id)] = q.Spec.ToSpec();
        }
        foreach (var s in p.Transparent ?? []) Transparent.Add(s);
        foreach (var s in p.Ignore ?? []) Ignore.Add(s);
        foreach (var t in p.Texts ?? []) Texts.Add((ox + t.X, oy + t.Y, t.Text));
        if (p.Kind == "board" && groupIndex == 0) BluetoothPort = p.Bluetooth;
        if (hub != null)
        {
            Hubs[nid] = new HubDef(hub.Name.Length > 0 ? hub.Name : p.Name, [.. hub.Ups.Select(S)], [.. hub.Downs.Select(S)], hub.Usb2,
                hub.Tiers.ToDictionary(kv => S(kv.Key), kv => kv.Value), S(hub.DefaultUp ?? hub.Ups.FirstOrDefault() ?? ""), hub.Selection,
                hub.UsbMap.ToDictionary(kv => kv.Key, kv => S(kv.Value)), hub.AdjacentRule);
            foreach (var (k, v) in hub.Adjacent) Adjacent[S(k)] = [.. v.Select(S)];
            foreach (var id in hub.Ids) Ident[id] = nid;
            foreach (var s in hub.Transparent) Transparent.Add(s);
            foreach (var s in hub.Ignore) Ignore.Add(s);
        }
        foreach (var g in p.DirGroups ?? []) DirGroups.Add(new DirGroup(nid, [.. g.Ports.Select(S)], g.Up));
        if (p.Native != null) Native[nid] = p.Native;
    }
    /// <summary>A new layout: nothing mapped yet; the profiles supply defaults until the user confirms or moves things.</summary>
    public static Layout DefaultLayout() => new() { v = 3, hw = new HwSelection() };

    /// <summary>
    /// First-run guesses for video cables Windows can't attribute to a GPU socket: each monitor seen over DisplayPort
    /// or HDMI gets a cable from the next free GPU output of that type to the monitor's first input of that type.
    /// </summary>
    public static List<Cable> GuessVideoCables(HwState data)
    {
        var res = new List<Cable>();
        if (Gpu == null) return res;
        var used = new HashSet<string>();
        foreach (var m in Monitors)
        {
            var seen = data.Mon.FirstOrDefault(x => MonitorMatches(m, x));
            if (seen == null) continue;
            var form = seen.Conn.StartsWith("DisplayPort") ? "DP" : seen.Conn == "HDMI" ? "HDMI" : null;
            if (form == null) continue;
            var src = Ports.Values.FirstOrDefault(p => p.Node == Gpu.NodeId && p.F == form && !used.Contains(p.Id));
            var dst = Ports.Values.FirstOrDefault(p => p.Node == m.NodeId && p.F == form && p.Has("vin"));
            if (src == null || dst == null) continue;
            used.Add(src.Id);
            res.Add(new Cable { a = src.Id, b = dst.Id, okB = true, src = $"Windows sees the {m.Name} on {seen.Conn}" });
        }
        return res;
    }
}
