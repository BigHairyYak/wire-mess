using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using WireMess.Core;

namespace WireMess.Platform.Mac;

/// <summary>
/// Reads from the IORegistry: USB tree (IOUSBHostDevice and its IOUSBHostInterface children), USB controllers with the
/// PCI function behind them, PCI graphics, monitors (AppleDisplay EDID) and Bluetooth adapters; network links via .NET.
/// IOKit exposes no Type-C or companion-port data, so those flags come back false/0, and the Apple GPU may stay off the
/// list when it reports no PCI class code. Polls every second; raises Updated only when the state changed.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacHardwareSource : IHardwareSource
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

    public static HwState Read()
    {
        var ctrlPorts = new Dictionary<string, int>(StringComparer.Ordinal);
        var roots = ReadRoots(ctrlPorts);
        var rootPorts = new List<RootPort>();
        var usb = ReadUsb(ctrlPorts.Keys.ToHashSet(StringComparer.Ordinal), rootPorts);
        // empty root ports, when the controller says how many it has
        foreach (var (ctrl, n) in ctrlPorts)
            for (int p = 1; p <= n; p++)
                if (!rootPorts.Any(rp => rp.RootId == ctrl && rp.Port == p))
                    rootPorts.Add(new RootPort(ctrl, p, false, false, 0, true));
        return new() { Board = ReadBoard(), Gpus = ReadGpus(), Roots = roots, RootPorts = rootPorts, Usb = usb, Mon = ReadMonitors(), Bt = ReadBluetooth(), Net = UnixNet.ReadNet() };
    }

    // ---------------- USB ----------------

    static List<RootHub> ReadRoots(Dictionary<string, int> ctrlPorts)
    {
        var list = new List<(string Id, string Pci)>();
        foreach (var e in Match("IOUSBHostController"))
        {
            var id = "ctrl-" + EntryId(e);
            long? ven = null, dev = null;
            if (Native.IORegistryEntryGetParentEntry(e, "IOService", out var par) == 0 && par != IntPtr.Zero)
            {
                ven = Num(Prop(par, "vendor-id"));
                dev = Num(Prop(par, "device-id"));
                Native.IOObjectRelease(par);
            }
            list.Add((id, (ven ?? 0).ToString("X4") + ":" + (dev ?? 0).ToString("X4")));
            if (Prop(e, "kUSBNumberOfPorts") is long n and > 0 and < 64) ctrlPorts[id] = (int)n;
            Native.IOObjectRelease(e);
        }
        return list.GroupBy(x => x.Pci).SelectMany(g => g.OrderBy(x => x.Id, StringComparer.Ordinal).Select((x, i) => new RootHub(x.Id, g.Key, i + 1, "USB controller " + g.Key))).ToList();
    }

    static List<UsbConn> ReadUsb(IReadOnlySet<string> ctrlIds, List<RootPort> rootPorts)
    {
        var res = new List<UsbConn>();
        foreach (var e in Match("IOUSBHostDevice"))
        {
            var self = "usbdev-" + EntryId(e);
            // IOUSBHostController descends from IOUSBHostDevice and shows up here too: it's the root, not a connection
            if (ctrlIds.Contains(self)) { Native.IOObjectRelease(e); continue; }
            var hub = "";
            IntPtr par = IntPtr.Zero;
            if (Native.IORegistryEntryGetParentEntry(e, "IOService", out par) == 0 && par != IntPtr.Zero)
            {
                var pid = "usbdev-" + EntryId(par);
                var cid = "ctrl-" + EntryId(par);
                hub = ctrlIds.Contains(cid) ? cid : pid;
                if (hub == cid)
                {
                    var sp = SpeedOf(e);
                    rootPorts.Add(new RootPort(cid, (int)(Num(Prop(e, "port")) ?? 0), sp.ss || sp.ssp, false, 0, true));
                }
            }
            if (hub.Length == 0) { if (par != IntPtr.Zero) Native.IOObjectRelease(par); Native.IOObjectRelease(e); continue; }
            var speed = SpeedOf(e);
            var cls = InterfaceClasses(e);
            res.Add(new UsbConn
            {
                Hub = hub,
                Port = (int)(Num(Prop(e, "port")) ?? 0),
                Vid = (Num(Prop(e, "idVendor")) ?? 0).ToString("X4"),
                Pid = (Num(Prop(e, "idProduct")) ?? 0).ToString("X4"),
                Speed = speed.speed, Ss = speed.ss, Ssp = speed.ssp,
                IsHub = cls.Contains("Hub") || Prop(e, "kUSBHubInformation") != null || Prop(e, "kUSBHostDevicePort") != null,
                MA = (int)(Num(Prop(e, "kUSBMaxPower")) ?? MaOf(Prop(e, "kUSBMaxPower"))),
                Self = Prop(e, "kUSBHubIsBusPowered") is bool bp ? !bp : false,
                Id = self,
                Name = Prop(e, "USB Product Name") as string,
                Cls = cls,
            });
            if (par != IntPtr.Zero) Native.IOObjectRelease(par);
            Native.IOObjectRelease(e);
        }
        return res;
    }

    static (int speed, bool ss, bool ssp) SpeedOf(IntPtr e)
    {
        var s = Prop(e, "kUSBDeviceSpeed") as string ?? "";
        bool plus = s.Contains("Plus", StringComparison.OrdinalIgnoreCase), super = s.Contains("Super", StringComparison.OrdinalIgnoreCase);
        return (super ? 2 : s == "High" ? 2 : s == "Full" ? 1 : 0, super, super && plus);
    }

    static int MaOf(object? v) => v is string s && int.TryParse(System.Text.RegularExpressions.Regex.Match(s, @"\d+").Value, out var m) ? m : 0;

    static readonly Dictionary<string, string> BaseCls = new()
    {
        ["0001"] = "Audio", ["0002"] = "CDC Control", ["0003"] = "HID", ["0005"] = "Physical", ["0006"] = "Still Image",
        ["0007"] = "Printer", ["0008"] = "Mass Storage", ["0009"] = "Hub", ["000A"] = "CDC Data", ["000B"] = "Chip/Smart Card",
        ["000D"] = "Video", ["000E"] = "Audio Device", ["0010"] = "CDC Audio", ["0011"] = "Content Security",
        ["00DC"] = "Diagnostic", ["00E0"] = "Vendor-specific", ["00E1"] = "CCID (smart card)", ["00FE"] = "Application-specific", ["00FF"] = "Vendor-specific",
    };

    static string[] InterfaceClasses(IntPtr device)
    {
        var set = new List<string>();
        if (Native.IORegistryEntryCreateIterator(device, "IOService", 0, out var it) != 0) return [];
        while (true)
        {
            var c = Native.IOIteratorNext(it);
            if (c == IntPtr.Zero) break;
            var cls = new byte[128];
            if (Native.IOObjectGetClass(c, cls) == 0 && System.Text.Encoding.ASCII.GetString(cls).Split('\0')[0] == "IOUSBHostInterface")
            {
                var b = ClassCode(Prop(c, "bInterfaceClass"));
                var sub = ClassCode(Prop(c, "bInterfaceSubClass"));
                var proto = ClassCode(Prop(c, "bInterfaceProtocol"));
                if (b == "00E0" && sub == "0001" && proto == "0001") set.Add("Bluetooth");
                else if (b != "0000" && BaseCls.TryGetValue(b, out var n)) set.Add(n);
            }
            Native.IOObjectRelease(c);
        }
        Native.IOObjectRelease(it);
        return [.. set.Distinct()];

        static string ClassCode(object? v) => v is byte[] d && d.Length > 0 ? d[^1].ToString("X2").PadLeft(4, '0') : Num(v, 0)?.ToString("X4") ?? "0000";
    }

    // ---------------- board, graphics, monitors, Bluetooth ----------------

    static BoardInfo? ReadBoard()
    {
        var root = Native.IORegistryEntryFromPath(0, "IODeviceTree:/");
        if (root == IntPtr.Zero) return null;
        try
        {
            var man = Prop(root, "system-manufacturer") as string;
            var prod = Prop(root, "system-product-name") as string ?? Prop(root, "product-name") as string;
            return man == null && prod == null ? null : new BoardInfo(man ?? "", prod ?? "");
        }
        finally { Native.IOObjectRelease(root); }
    }

    static List<string> ReadGpus()
    {
        var res = new List<string>();
        foreach (var e in Match("IOPCIDevice"))
        {
            var cc = Prop(e, "class-code") as byte[];
            if (cc == null || cc.Length < 1 || cc[0] != 0x03) { Native.IOObjectRelease(e); continue; }
            res.Add(GpuNames.Name((Num(Prop(e, "vendor-id")) ?? 0).ToString("X4"), (Num(Prop(e, "device-id")) ?? 0).ToString("X4")));
            Native.IOObjectRelease(e);
        }
        return res;
    }

    static List<MonitorInfo> ReadMonitors()
    {
        var res = new List<MonitorInfo>();
        foreach (var e in Match("AppleDisplay"))
        {
            var edid = Prop(e, "IODisplayEDID") as byte[];
            var info = Edid.Parse(edid);
            var conn = Prop(e, "connector-type") as string;
            res.Add(new MonitorInfo(
                info?.Name.Length > 0 ? info.Name : Prop(e, "Product-Name") as string ?? "Display",
                info?.Mfg ?? "", info?.Code ?? "",
                conn switch
                {
                    "HDMI" => "HDMI",
                    "DP" or "DisplayPort" => "DisplayPort",
                    "eDP" => "DisplayPort (embedded)",
                    null when Num(Prop(e, "CGDirectDisplayID")) is long id && (id & 0xE000_0000) == 0x8000_0000 => "DisplayPort (embedded)",
                    _ => "other",
                }));
            Native.IOObjectRelease(e);
        }
        return res;
    }

    static List<BtInfo> ReadBluetooth()
    {
        var res = new List<BtInfo>();
        // the adapters only: which devices are paired lives with the Bluetooth daemon, not in the IORegistry
        foreach (var e in Match("IOBluetoothHostController"))
        {
            var buf = new byte[128];
            var def = Native.IORegistryEntryGetName(e, buf) == 0 ? System.Text.Encoding.ASCII.GetString(buf).Split('\0')[0] : "Bluetooth";
            res.Add(new BtInfo(Prop(e, "name") as string ?? def, null));
            Native.IOObjectRelease(e);
        }
        return res;
    }

    // ---------------- IORegistry helpers ----------------

    static List<IntPtr> Match(string cls)
    {
        var res = new List<IntPtr>();
        var m = Native.IOServiceMatching(cls);
        if (m == IntPtr.Zero) return res;
        if (Native.IOServiceGetMatchingServices(0, m, out var it) != 0) { Native.CFRelease(m); return res; }
        while (true)
        {
            var e = Native.IOIteratorNext(it);
            if (e == IntPtr.Zero) break;
            res.Add(e);
        }
        Native.IOObjectRelease(it);
        return res;
    }

    static ulong EntryId(IntPtr e)
    {
        Native.IORegistryEntryGetRegistryEntryID(e, out var id);
        return id;
    }

    /// <summary>One named property of a registry entry as string/long/byte[]/bool, or null. Caller owns nothing.</summary>
    static object? Prop(IntPtr entry, string name)
    {
        if (entry == IntPtr.Zero) return null;
        var k = Native.CFStringCreateWithCString(IntPtr.Zero, name, Utf8);
        var v = Native.IORegistryEntryCreateCFProperty(entry, k, IntPtr.Zero, 0);
        Native.CFRelease(k);
        if (v == IntPtr.Zero) return null;
        try
        {
            var t = Native.CFGetTypeID(v);
            if (t == Native.CFStringGetTypeID()) return CFStr(v);
            if (t == Native.CFNumberGetTypeID()) { Native.CFNumberGetValue(v, 4, out long l); return l; }
            if (t == Native.CFDataGetTypeID())
            {
                var n = (int)Native.CFDataGetLength(v);
                var b = new byte[n];
                if (n > 0) Marshal.Copy(Native.CFDataGetBytePtr(v), b, 0, n);
                return b;
            }
            if (t == Native.CFBooleanGetTypeID()) return Native.CFBooleanGetValue(v);
            return null;
        }
        finally { Native.CFRelease(v); }
    }

    const uint Utf8 = 0x08000100; // kCFStringEncodingUTF8

    static string CFStr(IntPtr s)
    {
        var max = Native.CFStringGetMaximumSizeForEncoding(Native.CFStringGetLength(s), Utf8) + 1;
        var buf = Marshal.AllocHGlobal((nint)max);
        try { return Native.CFStringGetCString(s, buf, max, Utf8) ? Marshal.PtrToStringUTF8(buf) ?? "" : ""; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Number properties come as CFNumber, and PCI ids as little-endian CFData; read either.</summary>
    static long? Num(object? v, long? fallback = null) => v switch
    {
        long l => l,
        byte[] d when d.Length >= 2 => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(d),
        byte[] d when d.Length == 1 => d[0],
        _ => fallback,
    };

    // ---------------- P/Invoke ----------------

    static class Native
    {
        const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        const string IO = "/System/Library/Frameworks/IOKit.framework/IOKit";

        [DllImport(CF)] public static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string c, uint enc);
        [DllImport(CF)] public static extern void CFRelease(IntPtr o);
        [DllImport(CF)] public static extern nuint CFGetTypeID(IntPtr o);
        [DllImport(CF)] public static extern nuint CFStringGetTypeID();
        [DllImport(CF)] public static extern nuint CFNumberGetTypeID();
        [DllImport(CF)] public static extern nuint CFDataGetTypeID();
        [DllImport(CF)] public static extern nuint CFBooleanGetTypeID();
        [DllImport(CF)] public static extern nint CFStringGetLength(IntPtr s);
        [DllImport(CF)] public static extern nint CFStringGetMaximumSizeForEncoding(nint len, uint enc);
        [DllImport(CF)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool CFStringGetCString(IntPtr s, IntPtr buf, nint size, uint enc);
        [DllImport(CF)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool CFNumberGetValue(IntPtr n, int type, out long value);
        [DllImport(CF)] public static extern IntPtr CFDataGetBytePtr(IntPtr d);
        [DllImport(CF)] public static extern nint CFDataGetLength(IntPtr d);
        [DllImport(CF)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool CFBooleanGetValue(IntPtr b);

        [DllImport(IO)] public static extern IntPtr IOServiceMatching(string name);
        [DllImport(IO)] public static extern int IOServiceGetMatchingServices(int master, IntPtr matching, out IntPtr it);
        [DllImport(IO)] public static extern IntPtr IOIteratorNext(IntPtr it);
        [DllImport(IO)] public static extern int IOObjectRelease(IntPtr o);
        [DllImport(IO)] public static extern int IOObjectGetClass(IntPtr o, byte[] name);
        [DllImport(IO)] public static extern int IORegistryEntryGetRegistryEntryID(IntPtr e, out ulong id);
        [DllImport(IO)] public static extern int IORegistryEntryGetName(IntPtr e, byte[] name);
        [DllImport(IO)] public static extern IntPtr IORegistryEntryFromPath(int master, string path);
        [DllImport(IO)] public static extern int IORegistryEntryGetParentEntry(IntPtr e, [MarshalAs(UnmanagedType.LPStr)] string plane, out IntPtr parent);
        [DllImport(IO)] public static extern int IORegistryEntryCreateIterator(IntPtr e, [MarshalAs(UnmanagedType.LPStr)] string plane, uint options, out IntPtr it);
        [DllImport(IO)] public static extern IntPtr IORegistryEntryCreateCFProperty(IntPtr e, IntPtr key, IntPtr alloc, uint options);
    }
}
