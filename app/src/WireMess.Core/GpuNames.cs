using System.Reflection;
using System.Text.Json;

namespace WireMess.Core;

/// <summary>
/// VEN:DEV → marketing name for readers that only see PCI ids (Linux sysfs). Seed lookup, not exhaustive:
/// an unknown card falls back to the raw "VEN:DEV" string, which matches no profile and routes to the generic GPU view.
/// </summary>
public static class GpuNames
{
    static Dictionary<string, string>? map;

    static Dictionary<string, string> Load()
    {
        if (map != null) return map;
        var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var s = typeof(GpuNames).Assembly.GetManifestResourceStream("gpu-names.json");
            if (s != null)
                foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? [])
                    res[k] = v;
        }
        catch (Exception) { /* a bad lookup file must never break a hardware read */ }
        return map = res;
    }

    /// <summary>Marketing name for a PCI vendor:device pair, or the pair itself when unknown.</summary>
    public static string Name(string ven, string dev) => Load().GetValueOrDefault(ven + ":" + dev, ven + ":" + dev);
}
