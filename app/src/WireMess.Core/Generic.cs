using System.Text.RegularExpressions;

namespace WireMess.Core;

/// <summary>
/// Profiles built from the hardware reading when no real profile matches. They show what Windows can actually tell:
/// every USB controller port (USB 3 and USB 2 halves of one socket merged), one GPU output per monitor seen, and each
/// monitor's video input. Physical positions, labels and monitor hubs need a real profile.
/// </summary>
public static class Generic
{
    public const string Id = "generic";
    public static bool Is(Profile? p) => p?.Id.StartsWith(Id) == true;

    static bool Rx(string s, string p) => Regex.IsMatch(s, p, RegexOptions.IgnoreCase);

    /// <summary>CPU or Chipset from the controller's PCI id, where the vendor's numbering makes it clear.</summary>
    public static string? BusGuess(string pci) =>
        pci.StartsWith("1022:43", StringComparison.OrdinalIgnoreCase) ? "Chipset"   // AMD Promontory chipsets
        : pci.StartsWith("1022:15", StringComparison.OrdinalIgnoreCase) ? "CPU"     // AMD Ryzen on-die USB
        : null;

    public static string ControllerName(RootHub r)
    {
        var n = r.Name ?? "USB controller";
        n = Regex.Replace(n, @"\s*eXtensible Host Controller.*$", "", RegexOptions.IgnoreCase);
        return n.Length > 0 ? n : "USB controller";
    }

    public static Profile Board(HwState data)
    {
        var p = new Profile
        {
            Id = Id + "-board", Kind = "board", NodeId = "pc",
            Name = "PC" + (data.Board is { Product.Length: > 0 } b ? " · " + b.Product : ""),
            Sub = "no profile for this board yet: every USB controller port, as Windows reports it",
            Controllers = [], UsbMap = [], Texts = [],
        };
        const double pitch = 54, rowH = 68, top = 64;
        double width = 440;
        int row = 0;
        var roots = data.Roots.OrderBy(r => BusGuess(r.Pci) == "Chipset" ? 1 : 0).ThenBy(r => r.Pci).ThenBy(r => r.Ordinal).ToList();
        foreach (var r in roots)
        {
            var key = "c" + (row + 1);
            var bus = BusGuess(r.Pci);
            p.Controllers[key] = new ControllerDef { Pci = r.Ordinal > 1 ? $"{r.Pci}#{r.Ordinal}" : r.Pci, Bus = bus ?? "", Note = r.Name };
            var ports = data.RootPorts.Where(x => x.RootId == r.Id).OrderBy(x => x.Port).ToList();
            var seen = new HashSet<int>();
            double y = top + row * rowH;
            int i = 0;
            foreach (var q in ports)
            {
                if (!seen.Add(q.Port)) continue;
                var comp = q.Companion > 0 ? ports.FirstOrDefault(x => x.Port == q.Companion) : null;
                if (comp != null) seen.Add(comp.Port);
                bool usb3 = q.Usb3 || comp?.Usb3 == true, typeC = q.TypeC && (comp?.TypeC ?? true);
                int ss = q.Usb3 || comp == null ? q.Port : comp.Port;
                int? hs = comp == null ? null : q.Usb3 ? comp.Port : q.Port;
                var id = $"{key}p{ss}";
                p.Ports.Add(new ProfilePort
                {
                    Id = id, Label = hs is int h ? $"{ss}+{h}" : $"{ss}", Kind = typeC ? "usbC" : usb3 ? "usbA3" : "usbA2",
                    X = 40 + i * pitch, Y = y + 22, Dir = "up", Roles = ["host"], Limit = typeC ? 1500 : usb3 ? 900 : 500, Bus = bus,
                    Sp = $"{ControllerName(r)} port {ss}" + (hs is int hh ? $" (USB 3) and port {hh} (USB 2): one socket" : usb3 ? " (USB 3)" : " (USB 2)")
                        + (typeC ? "; firmware says Type-C" : ""),
                });
                p.UsbMap[$"{key}:{q.Port}"] = new MapEntry { s = id, ok = true };
                if (comp != null) p.UsbMap[$"{key}:{comp.Port}"] = new MapEntry { s = id, ok = true };
                i++;
            }
            p.Texts.Add(new ProfileText { X = 18, Y = y - 4, Text = $"{bus ?? "USB"} · {ControllerName(r)} · PCI {r.Pci}" });
            p.Cuts.Add([12, y + 2, Math.Max(i, 1) * pitch + 30, 48]);
            width = Math.Max(width, Math.Max(i, 1) * pitch + 60);
            row++;
        }
        // Bluetooth links start at the socket of the Bluetooth adapter, if one sits on a root port
        foreach (var e in data.Usb.Where(e => e.Cls.Contains("Bluetooth") && e.Hub.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase)))
        {
            var ri = roots.FindIndex(r => r.Id == e.Hub);
            if (ri >= 0 && p.UsbMap.TryGetValue($"c{ri + 1}:{e.Port}", out var bt)) { p.Bluetooth = bt.s; break; }
        }
        p.Size = [width, Math.Max(150, top + row * rowH + 6)];
        return p;
    }

    /// <summary>Monitors worth drawing: what Windows reports, minus software displays.</summary>
    public static IEnumerable<MonitorInfo> RealMonitors(HwState data) => data.Mon.Where(m => !m.Virtual);

    static string? FormOf(string conn) => conn.StartsWith("DisplayPort") ? "dp" : conn == "HDMI" ? "hdmi" : null;

    /// <summary>The discrete GPU (integrated and virtual adapters skipped), with one output per monitor Windows sees.</summary>
    public static Profile? Gpu(HwState data)
    {
        var name = data.Gpus.FirstOrDefault(g => !Rx(g, @"virtual|basic display|microsoft|radeon\(tm\) graphics|uhd graphics|iris|intel\(r\) graphics"));
        if (name == null) return null;
        var outs = RealMonitors(data).Select(m => FormOf(m.Conn)).OfType<string>().ToList();
        double w = Math.Max(260, 60 + outs.Count * 72);
        var p = new Profile
        {
            Id = Id + "-gpu", Kind = "gpu", NodeId = "gpu", Name = name,
            Sub = "no profile: one output per monitor Windows sees", Size = [w, 150], Cuts = [[16, 80, w - 32, 56]],
        };
        for (int i = 0; i < outs.Count; i++)
            p.Ports.Add(new ProfilePort { Id = $"gout{i + 1}", Label = $"{(outs[i] == "dp" ? "DP" : "HDMI")} {i + 1}", Kind = outs[i], X = 60 + i * 72, Y = 106, Dir = "up", Roles = ["vout"] });
        return p;
    }

    /// <summary>A monitor with no profile: its name and the one input Windows says it's connected by.</summary>
    public static Profile Monitor(MonitorInfo m)
    {
        var nid = "m-" + Regex.Replace((m.Mfg + m.Code).ToLowerInvariant(), "[^a-z0-9]", "");
        var form = FormOf(m.Conn) ?? "dp";
        return new Profile
        {
            Id = Id + "-" + nid, Kind = "monitor", NodeId = nid, Name = m.Name.Length > 0 ? m.Name : $"{m.Mfg} {m.Code}",
            Sub = "no profile: only the input Windows reports", Size = [340, 172], Cuts = [[18, 78, 304, 82]],
            Match = new ProfileMatch { EdidMfg = m.Mfg, EdidCode = m.Code },
            Ports = [new ProfilePort { Id = nid + "-in", Label = form == "dp" ? "DisplayPort in" : "HDMI in", Kind = form, X = 170, Y = 128, Dir = "down", Roles = ["vin"], Sp = $"Windows reports this monitor on {m.Conn}" }],
        };
    }
}
