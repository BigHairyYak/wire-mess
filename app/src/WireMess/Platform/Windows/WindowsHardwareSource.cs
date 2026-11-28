using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using WireMess.Core;

namespace WireMess.Platform.Windows;

/// <summary>
/// Reads the USB tree (SetupAPI + hub IOCTLs), monitors (WMI), Bluetooth (SetupAPI) and network links.
/// Rescans after every Win32_DeviceChangeEvent (debounced) and every 15 s; raises Updated only when the state changed.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsHardwareSource : IHardwareSource
{
    public event Action<HwState>? Updated;
    ManagementEventWatcher? watcher;
    Timer? debounce, poll;
    string last = "";
    readonly object gate = new();

    public void Start()
    {
        debounce = new Timer(_ => Scan(), null, Timeout.Infinite, Timeout.Infinite);
        poll = new Timer(_ => Scan(), null, 0, 15000);
        try
        {
            watcher = new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_DeviceChangeEvent"));
            watcher.EventArrived += (_, _) => debounce.Change(900, Timeout.Infinite);
            watcher.Start();
        }
        catch (ManagementException) { /* polling still runs */ }
    }

    void Scan()
    {
        lock (gate)
        {
            HwState s;
            try { s = Read(); } catch { return; }
            var json = JsonSerializer.Serialize(s);
            if (json == last) return;
            last = json;
            Updated?.Invoke(s);
        }
    }

    public void Dispose()
    {
        try { watcher?.Stop(); } catch { }
        watcher?.Dispose();
        debounce?.Dispose();
        poll?.Dispose();
    }

    public static HwState Read()
    {
        var usb = ReadUsb(out var roots, out var rootPorts);
        var (board, gpus) = ReadSystem();
        return new() { Board = board, Gpus = gpus, Roots = roots, RootPorts = rootPorts, Usb = usb, Mon = ReadMonitors(), Bt = ReadBluetooth(), Net = ReadNet() };
    }

    // ---------------- USB ----------------

    static readonly Guid HubInterface = new("f18a0e88-c30c-11d0-8815-00a0c906bed8");
    static readonly DevPropKey BusReportedDesc = new(new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), 4);
    static readonly DevPropKey Parent = new(new Guid("4340a6c5-93fa-4706-972c-7b648008a5a7"), 8);
    static readonly DevPropKey IsConnected = new(new Guid("83da6326-97a6-4088-9453-a1923f573b29"), 15);
    static readonly Guid BluetoothClass = new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");

    sealed record PnpDev(string Id, string? Name, string? Cls, string? Drv, string? Bus, string? Parent);

    static List<UsbConn> ReadUsb(out List<RootHub> roots, out List<RootPort> rootPorts)
    {
        rootPorts = [];
        // all present USB devices: driver key -> device, and interface classes per VID:PID
        var devs = EnumDevices(IntPtr.Zero, "USB", Native.DIGCF_PRESENT | Native.DIGCF_ALLCLASSES);
        // root hubs -> their PCI controller (VEN:DEV), numbered in instance order among identical controllers, named after the controller
        var pciNames = EnumDevices(IntPtr.Zero, "PCI", Native.DIGCF_PRESENT | Native.DIGCF_ALLCLASSES)
            .Where(d => d.Cls == "USB").GroupBy(d => d.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().Name, StringComparer.OrdinalIgnoreCase);
        roots = devs.Where(d => d.Id.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase) && d.Parent != null)
            .Select(d => (d, m: System.Text.RegularExpressions.Regex.Match(d.Parent!, @"VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            .Where(x => x.m.Success)
            .GroupBy(x => (x.m.Groups[1].Value + ":" + x.m.Groups[2].Value).ToUpperInvariant())
            .SelectMany(g => g.OrderBy(x => x.d.Parent, StringComparer.OrdinalIgnoreCase).Select((x, i) => new RootHub(x.d.Id, g.Key, i + 1, pciNames.GetValueOrDefault(x.d.Parent!) ?? x.d.Name)))
            .ToList();
        var byDrv = new Dictionary<string, PnpDev>(StringComparer.OrdinalIgnoreCase);
        var ifc = new Dictionary<string, HashSet<string>>();
        foreach (var d in devs)
        {
            var m = System.Text.RegularExpressions.Regex.Match(d.Id, @"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(&MI_)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success && m.Groups[3].Success)
            {
                var k = (m.Groups[1].Value + ":" + m.Groups[2].Value).ToUpperInvariant();
                if (d.Cls != null) (ifc.TryGetValue(k, out var set) ? set : ifc[k] = []).Add(d.Cls);
            }
            else if (d.Drv != null) byDrv[d.Drv] = d;
        }

        var list = new List<UsbConn>();
        var g = HubInterface;
        var set2 = Native.SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
        try
        {
            for (int i = 0; ; i++)
            {
                var did = new Native.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVICE_INTERFACE_DATA>() };
                if (!Native.SetupDiEnumDeviceInterfaces(set2, IntPtr.Zero, ref g, i, ref did)) break;
                var dev = new Native.SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVINFO_DATA>() };
                Native.SetupDiGetDeviceInterfaceDetail(set2, ref did, IntPtr.Zero, 0, out int req, ref dev);
                var buf = Marshal.AllocHGlobal(req);
                string path;
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!Native.SetupDiGetDeviceInterfaceDetail(set2, ref did, buf, req, out _, ref dev)) continue;
                    path = Marshal.PtrToStringUni(buf + 4)!;
                }
                finally { Marshal.FreeHGlobal(buf); }
                var hubId = InstanceId(set2, ref dev);
                using var h = Native.CreateFile(path, 0x40000000, 2, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) continue;
                var ni = Io(h, 0x220408, null, 80);
                int ports = ni != null ? ni[6] : 0;
                if (hubId.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase))
                    for (int p = 1; p <= ports; p++)
                    {
                        // IOCTL_USB_GET_PORT_CONNECTOR_PROPERTIES: flags at 8 (bit0 user-connectable, bit3 Type-C), companion port at 14
                        var cp = new byte[64];
                        BitConverter.GetBytes(p).CopyTo(cp, 0); BitConverter.GetBytes(cp.Length).CopyTo(cp, 4);
                        var props = Io(h, 0x220458, cp, cp.Length);
                        var v2in = new byte[16];
                        BitConverter.GetBytes(p).CopyTo(v2in, 0); BitConverter.GetBytes(16).CopyTo(v2in, 4); BitConverter.GetBytes(7).CopyTo(v2in, 8);
                        var v2 = Io(h, 0x22045C, v2in, 16);
                        int protos = v2 != null ? BitConverter.ToInt32(v2, 8) : 0, fl = props != null ? BitConverter.ToInt32(props, 8) : 0;
                        int comp = props != null && BitConverter.ToUInt16(props, 12) == 0 ? BitConverter.ToUInt16(props, 14) : 0;
                        rootPorts.Add(new RootPort(hubId, p, (protos & 4) != 0, (fl & 8) != 0, comp, props == null || (fl & 1) != 0));
                    }
                for (int p = 1; p <= ports; p++)
                {
                    var pi = BitConverter.GetBytes(p);
                    var ci = Io(h, 0x220448, pi, 512);
                    if (ci == null || BitConverter.ToInt32(ci, 31) != 1) continue;
                    var vid = BitConverter.ToUInt16(ci, 12).ToString("X4");
                    var pid = BitConverter.ToUInt16(ci, 14).ToString("X4");
                    bool ss = false, ssp = false;
                    var v2in = new byte[16];
                    pi.CopyTo(v2in, 0); BitConverter.GetBytes(16).CopyTo(v2in, 4); BitConverter.GetBytes(7).CopyTo(v2in, 8);
                    var v2 = Io(h, 0x22045C, v2in, 16);
                    if (v2 != null) { int fl = BitConverter.ToInt32(v2, 12); ss = (fl & 1) != 0; ssp = (fl & 4) != 0; }
                    var dr = new byte[21];
                    pi.CopyTo(dr, 0); dr[4] = 0x80; dr[5] = 6; dr[7] = 2; dr[10] = 9;
                    var d = Io(h, 0x220410, dr, 21);
                    int mA = 0; bool self = false;
                    if (d != null) { mA = ss ? d[20] * 8 : d[20] * 2; self = (d[19] & 0x40) != 0; }
                    string? drv = null;
                    var dk = Io(h, 0x220420, pi, 1024);
                    if (dk != null) drv = Encoding.Unicode.GetString(dk, 8, 1016).Split('\0')[0];
                    byDrv.TryGetValue(drv ?? "", out var pd);
                    var vp = vid + ":" + pid;
                    var cls = new List<string>();
                    if (pd?.Cls != null) cls.Add(pd.Cls);
                    if (ifc.TryGetValue(vp, out var ic)) cls.AddRange(ic);
                    list.Add(new UsbConn
                    {
                        Hub = hubId, Port = p, Vid = vid, Pid = pid, Speed = ci[23], Ss = ss, Ssp = ssp, IsHub = ci[24] != 0,
                        MA = mA, Self = self, Id = pd?.Id, Name = pd?.Bus ?? pd?.Name, Cls = [.. cls.Distinct()],
                    });
                }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(set2); }
        return list;
    }

    static byte[]? Io(SafeFileHandle h, uint code, byte[]? inb, int n)
    {
        var o = new byte[n];
        if (inb != null) Array.Copy(inb, o, Math.Min(inb.Length, n));
        return Native.DeviceIoControl(h, code, o, n, o, n, out _, IntPtr.Zero) ? o : null;
    }

    static List<PnpDev> EnumDevices(IntPtr classGuid, string? enumerator, int flags)
    {
        var res = new List<PnpDev>();
        var set = classGuid == IntPtr.Zero
            ? Native.SetupDiGetClassDevsEnum(IntPtr.Zero, enumerator, IntPtr.Zero, flags)
            : Native.SetupDiGetClassDevsEnum(classGuid, enumerator, IntPtr.Zero, flags);
        try
        {
            for (int i = 0; ; i++)
            {
                var dev = new Native.SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVINFO_DATA>() };
                if (!Native.SetupDiEnumDeviceInfo(set, i, ref dev)) break;
                var id = InstanceId(set, ref dev);
                var name = RegString(set, ref dev, 12) ?? RegString(set, ref dev, 0);
                res.Add(new PnpDev(id, name, RegString(set, ref dev, 7), RegString(set, ref dev, 9), PropString(set, ref dev, BusReportedDesc), PropString(set, ref dev, Parent)));
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(set); }
        return res;
    }

    static string InstanceId(IntPtr set, ref Native.SP_DEVINFO_DATA dev)
    {
        var sb = new StringBuilder(512);
        Native.SetupDiGetDeviceInstanceId(set, ref dev, sb, sb.Capacity, out _);
        return sb.ToString();
    }

    static string? RegString(IntPtr set, ref Native.SP_DEVINFO_DATA dev, int prop)
    {
        var buf = new byte[1024];
        if (!Native.SetupDiGetDeviceRegistryProperty(set, ref dev, prop, out _, buf, buf.Length, out int req)) return null;
        var s = Encoding.Unicode.GetString(buf, 0, Math.Max(0, req)).TrimEnd('\0');
        return s.Length > 0 ? s : null;
    }

    static string? PropString(IntPtr set, ref Native.SP_DEVINFO_DATA dev, DevPropKey key)
    {
        var buf = new byte[1024];
        if (!Native.SetupDiGetDeviceProperty(set, ref dev, ref key, out uint type, buf, buf.Length, out int req, 0) || type != 0x12) return null;
        var s = Encoding.Unicode.GetString(buf, 0, Math.Max(0, req)).TrimEnd('\0');
        return s.Length > 0 ? s : null;
    }

    static bool? PropBool(IntPtr set, ref Native.SP_DEVINFO_DATA dev, DevPropKey key)
    {
        var buf = new byte[8];
        if (!Native.SetupDiGetDeviceProperty(set, ref dev, ref key, out uint type, buf, buf.Length, out _, 0) || type != 0x11) return null;
        return buf[0] != 0;
    }

    // ---------------- Bluetooth ----------------

    static List<BtInfo> ReadBluetooth()
    {
        var res = new List<BtInfo>();
        var g = BluetoothClass;
        var gp = Marshal.AllocHGlobal(16);
        try
        {
            Marshal.StructureToPtr(g, gp, false);
            var set = Native.SetupDiGetClassDevsEnum(gp, null, IntPtr.Zero, Native.DIGCF_PRESENT);
            try
            {
                for (int i = 0; ; i++)
                {
                    var dev = new Native.SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVINFO_DATA>() };
                    if (!Native.SetupDiEnumDeviceInfo(set, i, ref dev)) break;
                    var id = InstanceId(set, ref dev);
                    if (!id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase) && !id.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase)) continue;
                    var name = RegString(set, ref dev, 12) ?? RegString(set, ref dev, 0) ?? id;
                    res.Add(new BtInfo(name, PropBool(set, ref dev, IsConnected)));
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
        }
        finally { Marshal.FreeHGlobal(gp); }
        return res;
    }

    // ---------------- monitors and network ----------------

    static readonly Dictionary<uint, string> Conn = new() { [0] = "VGA", [4] = "DVI", [5] = "HDMI", [10] = "DisplayPort", [11] = "DisplayPort (embedded)", [15] = "Miracast", [16] = "Indirect wired" };

    static string Text(object? v) => v is ushort[] a ? new string(a.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()) : "";

    static (BoardInfo?, List<string>) ReadSystem()
    {
        BoardInfo? board = null;
        var gpus = new List<string>();
        try
        {
            using (var s = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
                foreach (ManagementObject o in s.Get()) board ??= new BoardInfo(((string?)o["Manufacturer"] ?? "").Trim(), ((string?)o["Product"] ?? "").Trim());
            using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                foreach (ManagementObject o in s.Get()) if (o["Name"] is string n) gpus.Add(n);
        }
        catch (ManagementException) { }
        return (board, gpus);
    }

    static List<MonitorInfo> ReadMonitors()
    {
        var res = new List<MonitorInfo>();
        try
        {
            var conn = new Dictionary<string, string>();
            using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams"))
                foreach (ManagementObject o in s.Get())
                    conn[(string)o["InstanceName"]] = Conn.GetValueOrDefault(Convert.ToUInt32(o["VideoOutputTechnology"]), "other");
            using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, UserFriendlyName, ManufacturerName, ProductCodeID FROM WmiMonitorID"))
                foreach (ManagementObject o in s.Get())
                    res.Add(new MonitorInfo(Text(o["UserFriendlyName"]), Text(o["ManufacturerName"]), Text(o["ProductCodeID"]), conn.GetValueOrDefault((string)o["InstanceName"], "other"),
                        // real monitors hang off a GPU (instance "5&…"); root-enumerated ones ("1&…") are software displays
                        System.Text.RegularExpressions.Regex.IsMatch((string)o["InstanceName"], @"^DISPLAY\\[^\\]+\\1&", System.Text.RegularExpressions.RegexOptions.IgnoreCase)));
        }
        catch (ManagementException) { }
        return res;
    }

    static List<NetInfo> ReadNet()
    {
        string Speed(long bps) => bps <= 0 ? "0 bps" : bps >= 1_000_000_000 ? $"{bps / 1e9:0.#} Gbps" : $"{bps / 1e6:0} Mbps";
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                && !System.Text.RegularExpressions.Regex.IsMatch(n.Description, "virtual|hyper-v|vpn|bluetooth|kernel debug|loopback|wan miniport|filter|scheduler|-\\d{4}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Select(n => new NetInfo(n.Name, n.Description, n.OperationalStatus == OperationalStatus.Up, Speed(n.OperationalStatus == OperationalStatus.Up ? n.Speed : 0)))
            .ToList();
    }

    // ---------------- P/Invoke ----------------

    [StructLayout(LayoutKind.Sequential)]
    struct DevPropKey(Guid fmtid, uint pid) { public Guid Fmtid = fmtid; public uint Pid = pid; }

    static class Native
    {
        public const int DIGCF_PRESENT = 0x2, DIGCF_ALLCLASSES = 0x4, DIGCF_DEVICEINTERFACE = 0x10;

        [StructLayout(LayoutKind.Sequential)] public struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int f; public IntPtr r; }
        [StructLayout(LayoutKind.Sequential)] public struct SP_DEVINFO_DATA { public int cbSize; public Guid g; public int inst; public IntPtr r; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW")] public static extern IntPtr SetupDiGetClassDevsEnum(IntPtr g, string? enumerator, IntPtr h, int f);
        [DllImport("setupapi.dll")] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA did);
        [DllImport("setupapi.dll")] public static extern bool SetupDiEnumDeviceInfo(IntPtr s, int i, ref SP_DEVINFO_DATA dev);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA did, IntPtr b, int n, out int r, ref SP_DEVINFO_DATA dev);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceInstanceId(IntPtr s, ref SP_DEVINFO_DATA dev, StringBuilder sb, int n, out int r);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceRegistryPropertyW")] public static extern bool SetupDiGetDeviceRegistryProperty(IntPtr s, ref SP_DEVINFO_DATA dev, int prop, out int type, byte[] buf, int size, out int req);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDevicePropertyW")] public static extern bool SetupDiGetDeviceProperty(IntPtr s, ref SP_DEVINFO_DATA dev, ref DevPropKey key, out uint type, byte[] buf, int size, out int req, int flags);
        [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
        [DllImport("kernel32.dll")] public static extern bool DeviceIoControl(SafeFileHandle h, uint c, byte[] i, int ni, byte[] o, int no, out int r, IntPtr ov);
    }
}
