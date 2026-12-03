using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WireMess.Core;

public sealed class ProfileSpec
{
    public double DataGbps { get; set; }
    public string? Video { get; set; }
    public double VideoGbps { get; set; }
    public double PowerOutW { get; set; }
    public double PowerInW { get; set; }
    public bool Dsc { get; set; }
    public PortSpec ToSpec() => new(DataGbps, Video, VideoGbps, PowerOutW, PowerInW, Dsc);
}

public sealed class ProfilePort
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Kind { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>up, down, left or right.</summary>
    public string Dir { get; set; } = "up";
    public List<string> Roles { get; set; } = [];
    public int Limit { get; set; }
    public string? Sp { get; set; }
    public string? Bus { get; set; }
    public string? Info { get; set; }
    public string? Full { get; set; }
    public int Rot { get; set; }
    public ProfileSpec? Spec { get; set; }
}

/// <summary>How a profile is recognised. All given fields must match (case-insensitive "contains").
/// <c>variants</c> adds extra strings for the field the kind matches on (board product, GPU name, monitor name):
/// the profile matches when the primary string or any variant matches. The longest matched string wins,
/// so a per-model profile beats a family template that also matched.</summary>
public sealed class ProfileMatch
{
    public string? Manufacturer { get; set; }
    public string? Product { get; set; }
    public string? GpuName { get; set; }
    public string? EdidMfg { get; set; }
    public string? EdidCode { get; set; }
    public string? Name { get; set; }
    public List<string>? Variants { get; set; }
}

public sealed class ControllerDef
{
    /// <summary>PCI VEN:DEV of the USB controller, optionally "#n" for the n-th identical controller (by instance order).</summary>
    public string Pci { get; set; } = "";
    public string Bus { get; set; } = "";
    public string? Note { get; set; }
}

public sealed class HubProfile
{
    public string Name { get; set; } = "";
    public List<string> Ups { get; set; } = [];
    public List<string> Downs { get; set; } = [];
    public bool Usb2 { get; set; }
    public string? DefaultUp { get; set; }
    /// <summary>What the monitor's setting that picks the USB host is called (shown in warnings).</summary>
    public string Selection { get; set; } = "KVM";
    /// <summary>Hub VID:PIDs that identify this monitor's hub.</summary>
    public List<string> Ids { get; set; } = [];
    public List<string> Transparent { get; set; } = [];
    public List<string> Ignore { get; set; } = [];
    /// <summary>Hub port path ("1", "4.1") to downstream socket id.</summary>
    public Dictionary<string, string> UsbMap { get; set; } = [];
    public Dictionary<string, int> Tiers { get; set; } = [];
    public Dictionary<string, List<string>> Adjacent { get; set; } = [];
    public string? AdjacentRule { get; set; }
}

public sealed class ProfileText
{
    public double X { get; set; }
    public double Y { get; set; }
    public string Text { get; set; } = "";
}

public sealed class DirGroupDef
{
    public List<string> Ports { get; set; } = [];
    public bool Up { get; set; }
}

/// <summary>One piece of hardware as a data file: a board, GPU, case, monitor or computer. See profiles/README.md.</summary>
public sealed class Profile
{
    public string Id { get; set; } = "";
    /// <summary>board, gpu, case, monitor, computer (old spelling: laptop) or device (anything else with ports: single-board computers, hubs, docks).</summary>
    public string Kind { get; set; } = "";
    /// <summary>Node id used for drawing and, for monitors, in USB position keys ("dell:3"). Keep stable.</summary>
    public string NodeId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Sub { get; set; } = "";
    public double[] Size { get; set; } = [0, 0];
    public List<double[]> Cuts { get; set; } = [];
    public List<ProfilePort> Ports { get; set; } = [];
    public ProfileMatch? Match { get; set; }
    // board
    public Dictionary<string, ControllerDef>? Controllers { get; set; }
    /// <summary>"controller:port[.port]" to socket.</summary>
    public Dictionary<string, MapEntry>? UsbMap { get; set; }
    public List<string>? Transparent { get; set; }
    public List<string>? Ignore { get; set; }
    public string? Bluetooth { get; set; }
    public List<ProfileText>? Texts { get; set; }
    // monitor
    public HubProfile? Hub { get; set; }
    public List<DirGroupDef>? DirGroups { get; set; }
    public NativeMode? Native { get; set; }

    /// <summary>The port list and layout haven't been checked against the manual (shown in the app).</summary>
    public bool Unverified { get; set; }

    [JsonIgnore] public string Source { get; set; } = "";
}

/// <summary>All available profiles: the ones built into the app plus any in the user's profiles folder (same id overrides).</summary>
public sealed class Catalog
{
    public Dictionary<string, Profile> Profiles { get; } = [];
    public Dictionary<string, KnownDev> Devices { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Errors { get; } = [];

    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public IEnumerable<Profile> OfKind(string kind) => Profiles.Values.Where(p => Desk.IsComputerKind(kind) ? Desk.IsComputerKind(p.Kind) : p.Kind == kind).OrderBy(p => p.Name);
    public Profile? Get(string? id) => id != null && Profiles.TryGetValue(id, out var p) ? p : null;

    public static Catalog Load(string? userDir)
    {
        var c = new Catalog();
        var asm = typeof(Catalog).Assembly;
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("profiles/") && n.EndsWith(".json")).Order())
        {
            using var s = asm.GetManifestResourceStream(name)!;
            using var r = new StreamReader(s);
            c.Add(name, r.ReadToEnd());
        }
        if (userDir != null && Directory.Exists(userDir))
            foreach (var f in Directory.EnumerateFiles(userDir, "*.json", SearchOption.AllDirectories).Order())
                c.Add(f, File.ReadAllText(f));
        return c;
    }

    public void Add(string source, string json)
    {
        try
        {
            if (Path.GetFileName(source).Equals("devices.json", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, KnownDev>>(json, Json) ?? []) Devices[k] = v;
                return;
            }
            var p = JsonSerializer.Deserialize<Profile>(json, Json) ?? throw new JsonException("empty");
            if (p.Id.Length == 0 || p.Kind.Length == 0 || p.NodeId.Length == 0) throw new JsonException("id, kind and nodeId are required");
            p.Source = source;
            Profiles[p.Id] = p;
        }
        catch (Exception e) { Errors.Add($"{source}: {e.Message}"); }
    }
}
