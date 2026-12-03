using System.Text.Json.Serialization;

namespace WireMess.Core;

/// <summary>A point or vector in diagram coordinates (the 1500 x 1000 canvas).</summary>
public readonly record struct Pt(double X, double Y);

public readonly record struct Box(double X, double Y, double W, double H)
{
    public bool Hits(Box o) => X < o.X + o.W && o.X < X + W && Y < o.Y + o.H && o.Y < Y + H;
    public bool Contains(double x, double y) => x >= X && x <= X + W && y >= Y && y <= Y + H;
}

// ---------- hardware state read from the OS ----------

/// <summary>One occupied USB hub port. Hub is the parent hub's device instance id.</summary>
public sealed record UsbConn
{
    public string Hub { get; init; } = "";
    public int Port { get; init; }
    public string Vid { get; init; } = "";
    public string Pid { get; init; } = "";
    /// <summary>0 low, 1 full, 2 high (USB 2 speeds); SuperSpeed is reported by Ss/Ssp.</summary>
    public int Speed { get; init; }
    public bool Ss { get; init; }
    public bool Ssp { get; init; }
    public bool IsHub { get; init; }
    /// <summary>Declared maximum draw (bMaxPower) in mA.</summary>
    public int MA { get; init; }
    public bool Self { get; init; }
    public string? Id { get; init; }
    public string? Name { get; init; }
    public string[] Cls { get; init; } = [];
    [JsonIgnore] public string Vp => Vid + ":" + Pid;
}

/// <summary>A monitor Windows reports. Virtual: a software display (root-enumerated, e.g. a virtual display driver).</summary>
public sealed record MonitorInfo(string Name, string Mfg, string Code, string Conn, bool Virtual = false);
public sealed record BtInfo(string Name, bool? Connected);
public sealed record NetInfo(string Name, string Desc, bool Up, string Speed);

/// <summary>Motherboard identity from SMBIOS.</summary>
public sealed record BoardInfo(string Manufacturer, string Product);

/// <summary>A USB root hub and the PCI controller it belongs to (Pci = VEN:DEV, Ordinal = order among identical controllers).</summary>
public sealed record RootHub(string Id, string Pci, int Ordinal, string? Name);

/// <summary>
/// One port of a root hub, whether or not anything is plugged in. Usb3: the port speaks USB 3 (SuperSpeed).
/// Companion: the other port on the same root hub that is the same physical socket (0 = none). UserConnectable and
/// TypeC come from firmware (ACPI _UPC) and are often wrong.
/// </summary>
public sealed record RootPort(string RootId, int Port, bool Usb3, bool TypeC, int Companion, bool UserConnectable);

public sealed class HwState
{
    public BoardInfo? Board { get; init; }
    public List<string> Gpus { get; init; } = [];
    public List<RootHub> Roots { get; init; } = [];
    public List<RootPort> RootPorts { get; init; } = [];
    public List<UsbConn> Usb { get; init; } = [];
    public List<MonitorInfo> Mon { get; init; } = [];
    public List<BtInfo> Bt { get; init; } = [];
    public List<NetInfo> Net { get; init; } = [];
}

/// <summary>Source of live hardware state for one OS.</summary>
public interface IHardwareSource : IDisposable
{
    /// <summary>Raised (on a background thread) with a new state whenever it changes.</summary>
    event Action<HwState>? Updated;
    void Start();
}

// ---------- the user's cable layout (persisted as layout.json, schema v3) ----------

public sealed class MapEntry
{
    public string s { get; set; } = "";
    public bool ok { get; set; }
}

public sealed class Cable
{
    public string a { get; set; } = "";
    public string b { get; set; } = "";
    public bool okA { get; set; }
    public bool okB { get; set; }
    public string? src { get; set; }
}

public sealed class ManualDev
{
    public string id { get; set; } = "";
    public string name { get; set; } = "";
    /// <summary>plug2, plug3 or plugJ.</summary>
    public string kind { get; set; } = "plug2";
    public double mA { get; set; }
    public double bw { get; set; }
    public string? sock { get; set; }
    public bool ok { get; set; }
    /// <summary>Pill icon id chosen by the user (null = work it out from the name).</summary>
    public string? icon { get; set; }
}

public sealed class Layout
{
    public int v { get; set; } = 3;
    /// <summary>Which hardware profiles are on the map. null only in layouts saved before profiles existed.</summary>
    public HwSelection? hw { get; set; }
    /// <summary>True once first-run video cable guesses have been added (so removing them doesn't bring them back).</summary>
    public bool seeded { get; set; }
    /// <summary>Legacy (before profiles): MacBook model, pro or air. Read once to migrate into hw.computer.</summary>
    public string? mac { get; set; }
    /// <summary>Logical USB position key to physical socket id.</summary>
    public Dictionary<string, MapEntry> portMap { get; set; } = [];
    /// <summary>Hub VID:PID to monitor id, for monitor hubs identified by dragging.</summary>
    public Dictionary<string, string> hubIdent { get; set; } = [];
    /// <summary>Monitor id to the upstream port its hub cable uses.</summary>
    public Dictionary<string, MapEntry> hubUp { get; set; } = [];
    public List<Cable> cables { get; set; } = [];
    public List<ManualDev> devs { get; set; } = [];
    /// <summary>Pill icon id per live device: lowercase VID:PID, or a monitor id for a monitor hub's tray item. Null entries mean work it out.</summary>
    public Dictionary<string, string> icons { get; set; } = [];
    /// <summary>Node ids the user has minimised on the map.</summary>
    public List<string> hidden { get; set; } = [];
}
