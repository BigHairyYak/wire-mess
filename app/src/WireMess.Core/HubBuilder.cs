namespace WireMess.Core;

/// <summary>
/// Builds a device profile for a USB hub the user describes (how many of each port, the upstream connector, whether it
/// has its own power), so a hub without a catalog profile can still go on the map. The result is saved as a user profile.
/// </summary>
public static class HubBuilder
{
    /// <summary>Upstream connector choices: profile port kind and the description shown in the inspector.</summary>
    public static readonly (string Key, string Label, string Kind, string Sp)[] Upstreams =
    [
        ("cableA", "Built-in cable with a USB-A plug", "usbC", "Built-in cable to the computer (USB-A plug)"),
        ("cableC", "Built-in cable with a USB-C plug", "usbC", "Built-in cable to the computer (USB-C plug)"),
        ("usbC", "USB-C socket", "usbC", "USB-C upstream socket, to the computer"),
        ("usbB3", "USB-B socket", "usbB3", "USB 3 Type-B upstream socket, to the computer"),
    ];

    public static Profile Build(string name, int usbC, int usbA3, int usbA2, string upstream, bool powered, IEnumerable<string> takenIds)
    {
        name = string.IsNullOrWhiteSpace(name) ? "USB hub" : name.Trim();
        var baseId = "hub-" + (ProfileExport.Slug(name) is { Length: > 0 } s ? s : "custom");
        var taken = takenIds.ToHashSet();
        var id = baseId;
        for (int n = 2; taken.Contains(id); n++) id = $"{baseId}-{n}";

        var up = Upstreams.FirstOrDefault(u => u.Key == upstream);
        if (up.Key == null) up = Upstreams[0];
        bool cable = up.Key.StartsWith("cable");
        bool usb3 = usbC + usbA3 > 0;

        var ports = new List<ProfilePort>();
        double x = 44;
        string Pid() => $"{id}-{ports.Count + 1}";
        if (powered) { ports.Add(new ProfilePort { Id = Pid(), Label = "Power in", Kind = "ac", X = x, Y = 104, Sp = "Power adapter" }); x += 62; }
        var upId = Pid();
        ports.Add(new ProfilePort { Id = upId, Label = cable ? "Cable" : "USB up", Kind = up.Kind, X = x, Y = 104, Roles = ["up"], Sp = up.Sp });
        x += 66;
        var downs = new List<string>();
        void Down(string kind, int count, int limit, string sp)
        {
            for (int i = 0; i < count; i++)
            {
                var pid = Pid();
                downs.Add(pid);
                ports.Add(new ProfilePort { Id = pid, Label = (downs.Count).ToString(), Kind = kind, X = x, Y = 104, Roles = ["host"], Limit = limit, Sp = sp });
                x += kind == "usbC" ? 50 : 56;
            }
        }
        Down("usbC", usbC, powered ? 1500 : 900, "USB-C downstream (USB 3)");
        Down("usbA3", usbA3, 900, "USB 3 downstream");
        Down("usbA2", usbA2, 500, "USB 2 downstream");
        double w = Math.Max(220, x - 10);

        return new Profile
        {
            Id = id, Kind = "device", NodeId = id, Name = name,
            Sub = $"USB {(usb3 ? "3" : "2")} hub, {(powered ? "own power supply" : "powered by the computer")}",
            Size = [w, 150], Cuts = [[14, 66, w - 28, 70]],
            Hub = new HubProfile
            {
                Name = name, Ups = [upId], Downs = downs, Usb2 = !usb3, Selection = "—", DefaultUp = upId,
                UsbMap = downs.Select((d, i) => (k: (i + 1).ToString(), d)).ToDictionary(t => t.k, t => t.d),
            },
            DirGroups = [new DirGroupDef { Ports = [upId], Up = true }, new DirGroupDef { Ports = downs, Up = false }],
            Ports = ports,
        };
    }
}
