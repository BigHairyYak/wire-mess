using System.Text.Json;

namespace WireMess.Core;

/// <summary>Dynamic ports for one frame: device pills under their sockets, tray items and Bluetooth pills.</summary>
public sealed class Scene
{
    public Dictionary<string, Port> Dyn = [];

    public static Scene Build(World w)
    {
        var s = new Scene();
        foreach (var g in w.Devs.GroupBy(d => Desk.Ports[d.Sock!].Node))
        {
            var arr = g.OrderByDescending(d => Desk.Ports[d.Sock!].X).ThenByDescending(d => Desk.Ports[d.Sock!].Y).ToList();
            for (int k = 0; k < arr.Count; k++)
            {
                var x = arr[k];
                var p = Desk.Ports[x.Sock!];
                bool down = p.Dir == Desk.D;
                double y = down ? Desk.Nodes[p.Node!].Y + Desk.Nodes[p.Node!].H + 20 + 36 * k : Desk.Nodes[p.Node!].Y - 42 - 36 * k;
                var id = "dev:" + x.Id;
                s.Dyn[id] = new Port
                {
                    Id = id, Dev = x, X = p.X, Y = down ? y : y + 30, Dir = down ? Desk.U : Desk.D, Kind = x.Plug,
                    F = x.Plug == "plugJ" ? "J" : "A", R = ["dev"], PillBox = new Box(p.X - 10, y, 144, 30),
                };
            }
        }
        for (int i = 0; i < w.Tray.Count; i++)
        {
            var x = w.Tray[i];
            double bx = Desk.TrayX + i % 3 * 194, by = 852 + i / 3 * 44;
            var id = "tray:" + i;
            s.Dyn[id] = new Port
            {
                Id = id, Tray = x, Dev = x.HubFor == null ? x : null, X = bx + 10, Y = by + 15, Dir = Desk.L, Kind = x.Plug,
                F = x.Plug == "plugJ" ? "J" : "A", R = ["dev"], PillBox = new Box(bx, by, 184, 32),
            };
        }
        for (int i = 0; i < w.Bt.Count; i++)
        {
            var id = "bt:" + i;
            s.Dyn[id] = new Port { Id = id, Bt = w.Bt[i], X = Desk.BtX, Y = 822 + 44 * i + 15, Dir = Desk.L, Kind = "radio", PillBox = new Box(Desk.BtX, 822 + 44 * i, 180, 32) };
        }
        return s;
    }
}

/// <summary>Live state of the app: hardware data, the user's layout and what they produce.</summary>
public sealed class Model
{
    public Layout Lay = Desk.DefaultLayout();
    public HwState? Data;
    public bool Live;
    public DateTime? DataTime;
    public World W = new();
    public Scene S = new();

    /// <summary>Composes the desk from the selected profiles, then places everything.</summary>
    public void Rebuild()
    {
        Desk.Compose(Lay.hw ??= new HwSelection(), Data);
        W = World.Build(Data, Lay);
        S = Scene.Build(W);
    }

    public Port? GetP(string id) => Desk.Ports.TryGetValue(id, out var p) ? p : S.Dyn.GetValueOrDefault(id);

    /// <summary>Human name for a port or device id, e.g. "Dell U4919DW › 7-1".</summary>
    public string Pn(string id, World? w = null)
    {
        var p = GetP(id);
        if (p == null)
            return id.StartsWith("dev:") ? (w ?? W).DevById(id[4..])?.Name ?? "?" : "?";
        if (p.Tray != null) return p.Tray.Name;
        if (p.Dev != null) return p.Dev.Name;
        if (p.Bt != null) return p.Bt.Name;
        var node = Desk.Nodes[p.Node!];
        return (node.Group ?? node.Name.Split(" · ")[0]) + " › " + p.DisplayLabel;
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    public static Layout Clone(Layout l) => JsonSerializer.Deserialize<Layout>(JsonSerializer.Serialize(l, Json))!;

    /// <summary>
    /// Normalises a loaded layout. Layouts saved before profiles existed have no hw selection; they all come from the
    /// original desk, so they get that desk's case, computer and monitor order. The old `laptop` spelling of the
    /// computer slot is copied to `computer` and cleared so a re-save uses the new spelling.
    /// </summary>
    public static Layout Fill(Layout? l)
    {
        if (l == null || l.v != 3) return Desk.DefaultLayout();
        l.cables ??= [];
        l.devs ??= [];
        l.hubIdent ??= [];
        l.portMap ??= [];
        l.hubUp ??= [];
        l.hidden ??= [];
        l.icons ??= [];
        if (l.hw == null)
        {
            l.hw = new HwSelection
            {
                @case = "fractal-terra",
                computer = l.mac == "air" ? "macbook-air" : "macbook-pro",
                monitors = ["msi-mpg-491cqp", "dell-u4919dw"],
            };
            l.seeded = true;
        }
        l.hw.computer ??= l.hw.laptop;
        l.hw.laptop = null;
        l.mac = null;
        return l;
    }
}
