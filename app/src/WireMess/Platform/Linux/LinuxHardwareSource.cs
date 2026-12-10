using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using WireMess.Core;

namespace WireMess.Platform.Linux;

/// <summary>
/// Reads the USB tree, PCI graphics, board (DMI), monitors (DRM), Bluetooth adapters and network links from sysfs.
/// Needs no elevated access. sysfs exposes no Type-C or companion-port data, so those flags come back false/0,
/// and a SuperSpeed device can appear on its own bus next to the same socket's USB 2 side. Polls every second;
/// raises Updated only when the state changed.
/// </summary>
public sealed class LinuxHardwareSource : IHardwareSource
{
    public event Action<HwState>? Updated;
    Timer? poll;
    string last = "";
    readonly object gate = new();

    public void Start() => poll = new Timer(_ => Scan(), null, 0, 1000);

    public void Dispose() => poll?.Dispose();

    void Scan()
    {
        lock (gate)
        {
            HwState s;
            try { s = Read(); } catch (Exception) { return; }
            var json = JsonSerializer.Serialize(s);
            if (json == last) return;
            last = json;
            Updated?.Invoke(s);
        }
    }

    const string SysUsb = "/sys/bus/usb/devices", SysPci = "/sys/bus/pci/devices";

    public static HwState Read()
    {
        var usb = ReadUsb(out var roots, out var rootPorts);
        return new() { Board = ReadBoard(), Gpus = ReadGpus(), Roots = roots, RootPorts = rootPorts, Usb = usb, Mon = ReadMonitors(), Bt = ReadBluetooth(), Net = UnixNet.ReadNet() };
    }

    // ---------------- USB ----------------

    static List<UsbConn> ReadUsb(out List<RootHub> roots, out List<RootPort> rootPorts)
    {
        roots = [];
        rootPorts = [];
        var res = new List<UsbConn>();
        var dirs = SafeDirs(SysUsb);

        // Root hubs are "usbN" and sit under a PCI function: that's their controller's VEN:DEV, and they get named for it.
        var rootDirs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var d in dirs)
        {
            var name = Path.GetFileName(d);
            if (!Regex.IsMatch(name, @"^usb\d+$")) continue;
            rootDirs[name] = d;
        }
        var hubInfo = rootDirs.ToDictionary(x => x.Key, x =>
        {
            var pci = Path.GetFullPath(Path.Combine(x.Value, ".."));
            var ven = Hex4(SafeText(Path.Combine(pci, "vendor")));
            var dev = Hex4(SafeText(Path.Combine(pci, "device")));
            return new RootHub(x.Key, ven + ":" + dev, 0, ven == "0000" ? null : "USB controller " + ven + ":" + dev);
        });
        foreach (var g in hubInfo.Values.GroupBy(r => r.Pci, StringComparer.OrdinalIgnoreCase))
            foreach (var (r, i) in g.OrderBy(r => r.Id, StringComparer.Ordinal).Select((r, i) => (r, i)))
                hubInfo[r.Id] = r with { Ordinal = i + 1 };
        roots = hubInfo.Values.OrderBy(r => ParseBus(r.Id)).ToList();

        // Connected devices are the "bus-port(.port)*" directories; the directory above one is the hub it plugs into,
        // so a device's Id (the directory name) is what the devices under it give as their Hub.
        foreach (var d in dirs)
        {
            var name = Path.GetFileName(d);
            if (name.StartsWith("usb", StringComparison.Ordinal) || name.Contains(':') || !Regex.IsMatch(name, @"^\d+-\d+(\.\d+)*$")) continue;
            var vid = Hex4(SafeText(Path.Combine(d, "idVendor")));
            var pid = Hex4(SafeText(Path.Combine(d, "idProduct")));
            if (vid == "0000" && pid == "0000") continue;
            var mbps = ParseDouble(SafeText(Path.Combine(d, "speed")));
            res.Add(new UsbConn
            {
                Hub = Path.GetFileName(Path.GetFullPath(Path.Combine(d, ".."))),
                Port = ParseInt(SafeText(Path.Combine(d, "port"))),
                Vid = vid, Pid = pid,
                Speed = mbps < 10 ? 0 : mbps < 100 ? 1 : 2,
                Ss = mbps >= 5000, Ssp = mbps >= 10000,
                IsHub = Hex4(SafeText(Path.Combine(d, "bDeviceClass"))) == "0009" || Directory.Exists(Path.Combine(d, "ports")),
                MA = ParseInt(Regex.Match(SafeText(Path.Combine(d, "bMaxPower")) ?? "", @"\d+").Value),
                Id = name,
                Name = SafeText(Path.Combine(d, "product")) ?? SafeText(Path.Combine(d, "manufacturer")),
                Cls = InterfaceClasses(d),
            });
        }

        foreach (var (name, dir) in rootDirs)
        {
            // Ports sysfs lists (portN with a mode of "usb3"/"usb2"), plus anything plugged in that it doesn't list
            var ports = SafeDirs(dir).Select(Path.GetFileName).Where(p => Regex.IsMatch(p ?? "", @"^port\d+$"))
                .ToDictionary(p => int.Parse(p![4..], CultureInfo.InvariantCulture), p => p!);
            foreach (var c in res.Where(c => c.Hub == name && !ports.ContainsKey(c.Port))) ports[c.Port] = "";
            foreach (var (port, portDir) in ports)
                rootPorts.Add(new RootPort(name, port,
                    portDir.Length > 0 && SafeText(Path.Combine(dir, portDir, "mode")) == "usb3",
                    portDir.Length > 0 && Directory.Exists(Path.Combine(dir, portDir, "typec")), 0, true));
        }
        return res;
    }

    static int ParseBus(string rootId) => ParseInt(rootId[3..]);

    static readonly Dictionary<string, string> BaseCls = new()
    {
        ["0001"] = "Audio", ["0002"] = "CDC Control", ["0003"] = "HID", ["0005"] = "Physical", ["0006"] = "Still Image",
        ["0007"] = "Printer", ["0008"] = "Mass Storage", ["0009"] = "Hub", ["000A"] = "CDC Data", ["000B"] = "Chip/Smart Card",
        ["000D"] = "Video", ["000E"] = "Audio Device", ["0010"] = "CDC Audio", ["0011"] = "Content Security",
        ["00DC"] = "Diagnostic", ["00E0"] = "Vendor-specific", ["00E1"] = "CCID (smart card)", ["00FE"] = "Application-specific", ["00FF"] = "Vendor-specific",
    };

    static string[] InterfaceClasses(string deviceDir)
    {
        var set = new List<string>();
        foreach (var iface in SafeDirs(deviceDir))
        {
            if (!Path.GetFileName(iface).Contains(':')) continue;
            var cls = Hex4(SafeText(Path.Combine(iface, "bInterfaceClass")));
            if (cls == "0000") continue;
            if (cls == "00E0" && Hex4(SafeText(Path.Combine(iface, "bInterfaceSubClass"))) == "0001" && Hex4(SafeText(Path.Combine(iface, "bInterfaceProtocol"))) == "0001") set.Add("Bluetooth");
            else if (BaseCls.TryGetValue(cls, out var n)) set.Add(n);
        }
        return [.. set.Distinct()];
    }

    // ---------------- board, graphics, monitors, Bluetooth ----------------

    static BoardInfo? ReadBoard()
    {
        string? Get(string file) => SafeText(Path.Combine("/sys/class/dmi/id", file))?.Trim();
        var man = Get("board_vendor") is { Length: > 0 } bv ? bv : Get("sys_vendor");
        var prod = Get("board_name") is { Length: > 0 } bn ? bn : Get("product_name");
        return man == null && prod == null ? null : new BoardInfo(man ?? "", prod ?? "");
    }

    static List<string> ReadGpus()
    {
        var res = new List<string>();
        foreach (var d in SafeDirs(SysPci))
        {
            if (!(SafeText(Path.Combine(d, "class")) ?? "").StartsWith("0x03", StringComparison.OrdinalIgnoreCase)) continue;
            res.Add(GpuNames.Name(Hex4(SafeText(Path.Combine(d, "vendor"))), Hex4(SafeText(Path.Combine(d, "device")))));
        }
        return res;
    }

    static List<MonitorInfo> ReadMonitors()
    {
        var res = new List<MonitorInfo>();
        foreach (var card in SafeDirs("/sys/class/drm"))
        {
            var connector = Path.GetFileName(card);
            var m = Regex.Match(connector, @"^card\d+-(.+)$");
            if (!m.Success || SafeText(Path.Combine(card, "status")) != "connected") continue;
            var c = m.Groups[1].Value;
            var edid = SafeBytes(Path.Combine(card, "edid"));
            var info = edid == null ? null : Edid.Parse(edid);
            res.Add(new MonitorInfo(info?.Name.Length > 0 ? info.Name : connector, info?.Mfg ?? "", info?.Code ?? "",
                c.StartsWith("HDMI") ? "HDMI" : c.StartsWith("eDP") ? "DisplayPort (embedded)" : c.StartsWith("DP") ? "DisplayPort" :
                c.StartsWith("VGA") ? "VGA" : c.StartsWith("DVI") ? "DVI" : c.StartsWith("TV") ? "Composite" : "other"));
        }
        return res;
    }

    static List<BtInfo> ReadBluetooth()
    {
        var res = new List<BtInfo>();
        // sysfs names the adapters, not the paired devices: those live in BlueZ and can't be read without another process
        foreach (var h in SafeDirs("/sys/class/bluetooth"))
        {
            var dev = Path.Combine(h, "device");
            res.Add(new BtInfo(SafeText(Path.Combine(dev, "product")) ?? Path.GetFileName(h).ToUpperInvariant(), null));
        }
        return res;
    }

    // ---------------- sysfs helpers ----------------

    static string[] SafeDirs(string dir)
    {
        try { return Directory.GetDirectories(dir); } catch (Exception) { return []; }
    }

    static string? SafeText(string path)
    {
        try { return File.ReadAllText(path).Trim(); } catch (Exception) { return null; }
    }

    static byte[]? SafeBytes(string path)
    {
        try { return File.ReadAllBytes(path); } catch (Exception) { return null; }
    }

    /// <summary>"0x1ed2"/"e0"/"9" → "1ED2"/"00E0"/"0009".</summary>
    static string Hex4(string? s)
    {
        s = (s ?? "").Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v.ToString("X4", CultureInfo.InvariantCulture) : "0000";
    }

    static int ParseInt(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    static double ParseDouble(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
}
