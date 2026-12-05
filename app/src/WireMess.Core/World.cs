namespace WireMess.Core;

/// <summary>A device shown on the map: live (from the OS), manual (added by the user) or a monitor hub waiting in the tray.</summary>
public sealed class Dev
{
    public string Id = "";
    /// <summary>Logical position key: "R|rootHubId|port[.port]" or "monitor:port[.port]". Null for manual devices.</summary>
    public string? Key;
    public string Name = "";
    public string Vp = "";
    public int MA;
    /// <summary>Draw counted against the socket: own mA, or 0 for a self-powered hub, or hub + children for a bus-powered hub.</summary>
    public int Draw;
    public bool Self, IsHub, Ss, Wl, Live, Manual;
    public string? Mon;
    public string Speed = "";
    /// <summary>Estimated USB 2 bandwidth in Mbps.</summary>
    public double Bw;
    public List<Dev> Kids = [];
    public string? Sock;
    public bool Ok;
    public int Idx = -1;
    /// <summary>Manual devices: plug2, plug3 or plugJ.</summary>
    public string Plug = "plug2";
    /// <summary>Pill icon id worked out from the device (see DeviceTypes).</summary>
    public string Type = DeviceTypes.Question;
    /// <summary>Pill icon id the user chose; overrides Type.</summary>
    public string? Icon;
    /// <summary>Tray item standing for a monitor hub whose PC socket is unknown.</summary>
    public string? HubFor;
    public List<string> Keys = [];
    /// <summary>VID:PIDs of every live hub merged into this one (a USB 3 hub shows up as a USB 2 and a USB 3 half).</summary>
    public List<string> Vps = [];
}

/// <summary>A drawn connection. T: dev (live device), mdev (manual device), man (manual cable), hubup (monitor hub cable), bt.</summary>
public sealed class Link
{
    public string T = "";
    public string A = "", B = "";
    public bool OkA, OkB;
    public Dev? Dev;
    public bool Live, Off;
    public string? Mon;
    /// <summary>Index into Layout.cables for T = man.</summary>
    public int I = -1;
    public string? Src;
    public int Idx;
}

public sealed class HubSeen
{
    public List<string> Keys = [];
    public string? ParentMon;
    /// <summary>The hub reports itself as self-powered.</summary>
    public bool Self;
}

/// <summary>Everything placed on the map for one hardware state + layout.</summary>
public sealed class World
{
    public List<Dev> Devs = [], Tray = [], Internal = [];
    public Dictionary<string, HubSeen> Hubs = [];
    public List<Link> Links = [];
    public Dictionary<string, List<Link>> Occ = [];
    public List<BtInfo> Bt = [];
    public Dictionary<string, MonitorInfo> Mon = [];

    public static double EstimateBw(UsbConn e, string name)
    {
        var n = name + " " + string.Join(' ', e.Cls);
        if (e.Ss) return 0;
        if (e.Speed >= 2)
        {
            if (Rx(n, "cam|video|capture|image")) return 200;
            if (Rx(n, "disk|flash|storage|ssd|drive|reader|mass")) return 280;
            return 40;
        }
        if (e.Speed == 1) return Rx(n, "audio|media|mic|yeti|headset|dac") ? 3 : 1;
        return .1;
    }

    static bool Rx(string s, string pattern) => System.Text.RegularExpressions.Regex.IsMatch(s, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static World Build(HwState? data, Layout lay)
    {
        var w = new World();
        static bool Hidden(string s) => !Desk.Ports.ContainsKey(s);
        var usb = data?.Usb ?? [];
        var kids = usb.GroupBy(e => e.Hub).ToDictionary(g => g.Key, g => g.ToList());
        List<UsbConn> KidsOf(UsbConn e) => e.Id != null && kids.TryGetValue(e.Id, out var k) ? k : [];
        string? Ident(UsbConn e) => !e.IsHub ? null : lay.hubIdent.GetValueOrDefault(e.Vp) ?? Desk.Ident.GetValueOrDefault(e.Vp);
        IEnumerable<UsbConn> Flat(UsbConn e) => KidsOf(e).SelectMany(k => k.IsHub ? Flat(k) : [k]);

        Dev Mk(UsbConn e, string key, string? mon)
        {
            Desk.Known.TryGetValue(e.Vp, out var k);
            var name = k?.Name ?? e.Name ?? "USB device " + e.Vp;
            var d = new Dev
            {
                Id = e.Id ?? key, Key = key, Name = name, Vp = e.Vp, MA = e.MA, Self = e.Self, IsHub = e.IsHub, Ss = e.Ss,
                Wl = (k?.Wireless ?? false) || Rx(name, "receiver|dongle|wireless"), Live = true, Mon = mon,
                Speed = e.Ssp ? "10 Gbps" : e.Ss ? "5 Gbps" : e.Speed switch { 0 => "1.5 Mbps", 1 => "12 Mbps", _ => "480 Mbps" },
                Bw = k?.Bw ?? EstimateBw(e, name), Keys = [key], Vps = [e.Vp],
                Type = k?.Icon ?? DeviceTypes.Classify(name, e.Cls, e.IsHub, (k?.Wireless ?? false) || Rx(name, "receiver|dongle|wireless")),
            };
            d.Icon = lay.icons.GetValueOrDefault(e.Vp);
            if (e.IsHub)
            {
                d.Kids = Flat(e).Where(x => !Desk.Ignore.Contains(x.Vp)).Select(x => Mk(x, key, mon)).ToList();
                d.Bw = d.Kids.Sum(x => x.Bw);
                d.Draw = e.Self ? 0 : e.MA + d.Kids.Sum(x => x.MA);
            }
            else d.Draw = e.MA;
            return d;
        }

        void Place(UsbConn e, string key, string? mon)
        {
            if (Desk.Ignore.Contains(e.Vp)) return;
            if (e.IsHub && Desk.Transparent.Contains(e.Vp))
            {
                foreach (var k in KidsOf(e)) Place(k, key + "." + k.Port, mon);
                return;
            }
            var m = Ident(e);
            if (m != null && Desk.Hubs.ContainsKey(m))
            {
                if (!w.Hubs.TryGetValue(m, out var h)) w.Hubs[m] = h = new HubSeen { ParentMon = mon };
                if (!h.Keys.Contains(key)) h.Keys.Add(key);
                h.Self |= e.Self;
                foreach (var k in KidsOf(e)) Place(k, m + ":" + k.Port, m);
                return;
            }
            var d = Mk(e, key, mon);
            var ps = lay.portMap.GetValueOrDefault(key) ?? Desk.DefaultMap(key);
            if (ps != null && Desk.Ports.TryGetValue(ps.s, out var sp) && sp.Kind == "chip") { d.Sock = ps.s; w.Internal.Add(d); return; }
            if (ps != null && Desk.Ports.ContainsKey(ps.s) && !Hidden(ps.s))
            {
                d.Sock = ps.s; d.Ok = ps.ok;
                var same = w.Devs.FirstOrDefault(x => x.IsHub && d.IsHub && x.Sock == d.Sock && x.Vp[..4] == d.Vp[..4]);
                if (same != null) { same.Kids.AddRange(d.Kids); same.Keys.Add(key); same.Vps.AddRange(d.Vps.Except(same.Vps)); return; }
                w.Devs.Add(d);
            }
            else w.Tray.Add(d);
        }

        var rootIds = data?.Roots.Select(r => r.Id).ToHashSet() ?? [];
        foreach (var e in usb.Where(e => rootIds.Contains(e.Hub)))
            Place(e, Desk.RootKey(e.Hub, e.Port), null);

        for (int i = 0; i < lay.devs.Count; i++)
        {
            var md = lay.devs[i];
            var d = new Dev
            {
                Id = md.id, Manual = true, Idx = i, Name = md.name, MA = (int)md.mA, Draw = (int)md.mA, Bw = md.bw, Plug = md.kind,
                Ss = md.kind == "plug3", Speed = md.kind == "plugJ" ? "analog" : "",
                Type = md.kind == "plugJ" ? DeviceTypes.Audio : DeviceTypes.Classify(md.name, [], false, false), Icon = md.icon,
            };
            if (md.sock != null && Desk.Ports.ContainsKey(md.sock) && !Hidden(md.sock)) { d.Sock = md.sock; d.Ok = md.ok; w.Devs.Add(d); }
            else w.Tray.Add(d);
        }

        foreach (var (m, h) in w.Hubs)
        {
            var mp = h.Keys.Select(k => lay.portMap.GetValueOrDefault(k) ?? Desk.DefaultMap(k)).FirstOrDefault(x => x != null && Desk.Ports.ContainsKey(x.s));
            var up = Desk.HubUpOf(lay, m);
            if (mp != null) w.Links.Add(new Link { T = "hubup", Mon = m, A = mp.s, B = up.s, OkA = mp.ok, OkB = up.ok, Live = true });
            else w.Tray.Add(new Dev { Id = "hub:" + m, HubFor = m, Name = Desk.Hubs[m].Name + " USB hub", Keys = [.. h.Keys], Live = true, Type = DeviceTypes.Hub, Icon = lay.icons.GetValueOrDefault(m) });
        }

        for (int i = 0; i < lay.cables.Count; i++)
        {
            var c = lay.cables[i];
            if (!Desk.Ports.ContainsKey(c.a) || !Desk.Ports.ContainsKey(c.b) || Hidden(c.a) || Hidden(c.b)) continue;
            w.Links.Add(new Link { T = "man", I = i, A = c.a, B = c.b, OkA = c.okA, OkB = c.okB, Src = c.src });
        }
        foreach (var d in w.Devs)
            w.Links.Add(new Link { T = d.Manual ? "mdev" : "dev", A = d.Sock!, B = "dev:" + d.Id, OkA = d.Ok, OkB = true, Dev = d, Live = d.Live });

        var bts = data?.Bt ?? [];
        for (int i = 0; Desk.BluetoothPort != null && i < Math.Min(4, bts.Count); i++)
        {
            w.Bt.Add(bts[i]);
            w.Links.Add(new Link { T = "bt", A = Desk.BluetoothPort, B = "bt:" + i, OkA = true, OkB = true, Off = bts[i].Connected == false });
        }
        foreach (var m in data?.Mon ?? [])
        {
            foreach (var p in Desk.Monitors) if (Desk.MonitorMatches(p, m)) w.Mon[p.NodeId] = m;
        }
        for (int i = 0; i < w.Links.Count; i++)
        {
            var l = w.Links[i];
            l.Idx = i;
            foreach (var s in new[] { l.A, l.B })
            {
                if (!w.Occ.TryGetValue(s, out var list)) w.Occ[s] = list = [];
                list.Add(l);
            }
        }
        return w;
    }

    public static string OtherEnd(Link l, string s) => l.A == s ? l.B : l.A;

    public Dev? DevById(string id) => Devs.FirstOrDefault(d => d.Id == id) ?? Tray.FirstOrDefault(d => d.Id == id);
}
