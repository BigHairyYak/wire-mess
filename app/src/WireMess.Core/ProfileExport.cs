using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WireMess.Core;

/// <summary>A profile ready to save, and a plain-language list of what went into it.</summary>
public sealed record ExportResult(Profile Profile, List<string> Notes, int Learned);

/// <summary>
/// Turns a profile on the map (real or generic) plus what the user has taught it into a profile file.
/// Board: confirmed socket mappings become usbMap entries (by controller, so they hold on any machine with the board).
/// Monitor: identified hubs, the confirmed upstream port and confirmed socket mappings go into the hub section.
/// </summary>
public static class ProfileExport
{
    /// <summary>Exportable slots: board, gpu, or a monitor node id.</summary>
    public static Profile? Source(string slot) => slot switch
    {
        "board" => Desk.Board,
        "gpu" => Desk.Gpu,
        _ => Desk.Monitors.FirstOrDefault(m => m.NodeId == slot),
    };

    public static string Slug(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]+", "-"), "^-|-$", "");

    /// <summary>The id the profile should get: the real profile's own id (so the export replaces it), or one made from the hardware's name.</summary>
    public static string SuggestId(Profile p, HwState? data)
    {
        if (!Generic.Is(p)) return p.Id;
        var id = p.Kind == "board" && data?.Board is { } b ? Slug($"{FirstWord(b.Manufacturer)} {b.Product}") : Slug(p.Name);
        // don't silently take over a hand-made profile's id from the generic view
        return Desk.Catalog.Profiles.ContainsKey(id) ? id + "-ports" : id;
    }

    /// <summary>True when saving under this id replaces a profile that is built into the app.</summary>
    public static bool ReplacesBuiltIn(string id) => Desk.Catalog.Profiles.TryGetValue(id, out var p) && p.Source.StartsWith("profiles/");

    static string FirstWord(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? s;

    public static ExportResult Build(Model md, string slot, string id, string name)
    {
        var src = Source(slot) ?? throw new InvalidOperationException("Nothing in that slot to export.");
        var p = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(src), Catalog.Json)!;
        var notes = new List<string>();
        int learned = 0;
        p.Id = id;
        p.Name = name;
        if (Generic.Is(src)) p.Sub = p.Kind == "board" ? "USB controller ports (exported from the generic view)" : "exported from the generic view";
        var data = md.Data;

        switch (p.Kind)
        {
            case "board":
                if (data?.Board is { } b)
                {
                    p.Match = new ProfileMatch { Manufacturer = FirstWord(b.Manufacturer), Product = b.Product };
                    notes.Add($"Recognised by its board name: {FirstWord(b.Manufacturer)} · {b.Product}.");
                }
                p.UsbMap ??= [];
                foreach (var (key, e) in md.Lay.portMap)
                {
                    if (!e.ok || !key.StartsWith("R|")) continue;
                    var parts = key.Split('|');
                    if (!Desk.RootController.TryGetValue(parts[1], out var ctl) || !Desk.Ports.TryGetValue(e.s, out var sock)) continue;
                    if (Desk.KindOf(sock.Node) is not ("board" or "case")) continue;
                    if (Desk.KindOf(sock.Node) == "case")
                        notes.Add($"{sock.DisplayLabel} is on the case ({Desk.Case?.Name}); the mapping only applies when that case profile is also used.");
                    var pk = $"{ctl}:{parts[2]}";
                    if (p.UsbMap.GetValueOrDefault(pk)?.s != e.s) learned++;
                    p.UsbMap[pk] = new MapEntry { s = e.s, ok = true };
                    // the other half of the same physical socket, if Windows reports one
                    if (sock.Kind != "chip" && !parts[2].Contains('.') && int.TryParse(parts[2], out var port) && data != null
                        && data.RootPorts.FirstOrDefault(r => r.RootId == parts[1] && r.Port == port) is { Companion: > 0 } rp)
                        p.UsbMap.TryAdd($"{ctl}:{rp.Companion}", new MapEntry { s = e.s, ok = true });
                }
                notes.Add($"{p.Controllers?.Count ?? 0} USB controllers named by PCI id; {p.UsbMap.Count} controller ports mapped to sockets ({learned} taught by you).");
                break;

            case "gpu":
                if (data?.Gpus.FirstOrDefault(g => src.Match?.GpuName is string m ? g.Contains(m, StringComparison.OrdinalIgnoreCase) : g == src.Name) is string gn)
                {
                    p.Match = new ProfileMatch { GpuName = src.Match?.GpuName ?? gn };
                    notes.Add($"Recognised by adapter name containing \"{p.Match.GpuName}\".");
                }
                if (Generic.Is(src)) notes.Add("Outputs are one per monitor Windows saw; edit the ports to match the real bracket.");
                break;

            case "monitor":
                if (data?.Mon.FirstOrDefault(m => Desk.MonitorMatches(src, m)) is { } mon)
                {
                    p.Match = new ProfileMatch { EdidMfg = mon.Mfg, EdidCode = mon.Code, Name = src.Match?.Name };
                    notes.Add($"Recognised by its EDID: {mon.Mfg} {mon.Code} ({mon.Name}).");
                }
                if (p.Hub == null)
                {
                    notes.Add("No USB hub described. To add one, give the profile upstream and downstream ports and a hub section (see profiles/README.md).");
                    break;
                }
                var node = p.NodeId;
                foreach (var (vp, m) in md.Lay.hubIdent)
                    if (m == node && !p.Hub.Ids.Contains(vp)) { p.Hub.Ids.Add(vp); learned++; notes.Add($"Hub {vp} identified by you as this monitor's hub."); }
                if (md.Lay.hubUp.TryGetValue(node, out var up) && up.ok && p.Hub.DefaultUp != up.s)
                {
                    p.Hub.DefaultUp = up.s; learned++;
                    notes.Add($"Default upstream port set to {Desk.Ports.GetValueOrDefault(up.s)?.DisplayLabel ?? up.s}, as you confirmed.");
                }
                foreach (var (key, e) in md.Lay.portMap)
                {
                    if (!e.ok || !key.StartsWith(node + ":") || !p.Hub.Downs.Contains(e.s)) continue;
                    var path = key[(node.Length + 1)..];
                    if (p.Hub.UsbMap.GetValueOrDefault(path) != e.s) learned++;
                    p.Hub.UsbMap[path] = e.s;
                }
                notes.Add($"{p.Hub.UsbMap.Count} hub ports mapped to sockets.");
                break;
        }
        notes.Add(learned == 0 ? "Nothing you've taught changes this profile yet: it's the same as what's on the map." : $"{learned} thing{(learned == 1 ? "" : "s")} you taught {(learned == 1 ? "is" : "are")} included.");
        return new(p, notes, learned);
    }

    static readonly JsonSerializerOptions Write = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static readonly string[] Order = ["id", "kind", "nodeId", "name", "sub", "size", "cuts", "match", "native", "controllers", "usbMap", "transparent", "ignore", "bluetooth", "texts", "hub", "dirGroups", "ports"];
    static readonly HashSet<string> OnePerLine = ["cuts", "ports", "dirGroups", "texts"];

    /// <summary>The profile as JSON in the same style as the built-in files: top-level keys one per line, ports one per line.</summary>
    public static string ToJson(Profile p)
    {
        var obj = (JsonObject)JsonSerializer.SerializeToNode(p, Write)!;
        Prune(obj);
        var keys = Order.Where(obj.ContainsKey).Concat(obj.Select(kv => kv.Key).Where(k => !Order.Contains(k))).ToList();
        var sb = new StringBuilder("{\n");
        for (int i = 0; i < keys.Count; i++)
        {
            var v = obj[keys[i]]!;
            var comma = i < keys.Count - 1 ? "," : "";
            if (OnePerLine.Contains(keys[i]) && v is JsonArray arr && arr.Count > 0)
            {
                sb.Append($"  \"{keys[i]}\": [\n");
                for (int j = 0; j < arr.Count; j++) sb.Append("    ").Append(arr[j]!.ToJsonString(Write)).Append(j < arr.Count - 1 ? ",\n" : "\n");
                sb.Append($"  ]{comma}\n");
            }
            else sb.Append($"  \"{keys[i]}\": {v.ToJsonString(Write)}{comma}\n");
        }
        return sb.Append("}\n").ToString();
    }

    /// <summary>Removes empty arrays and objects so the file only says what matters.</summary>
    static void Prune(JsonNode node)
    {
        if (node is JsonObject o)
        {
            foreach (var k in o.Select(kv => kv.Key).ToList())
            {
                var c = o[k];
                if (c != null) Prune(c);
                if (c is JsonArray { Count: 0 } || c is JsonObject { Count: 0 }) o.Remove(k);
            }
        }
        else if (node is JsonArray a)
            foreach (var c in a) if (c != null) Prune(c);
    }

    /// <summary>Where an exported profile is saved: the user's profiles folder, in a subfolder per kind.</summary>
    public static string PathFor(string profilesDir, Profile p) => Path.Combine(profilesDir, p.Kind + "s", p.Id + ".json");
}
