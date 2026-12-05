using System.Text;
using System.Text.Json;
using Avalonia;
using WireMess.Core;

namespace WireMess;

static class Program
{
    /// <summary>Set by --shot: save a PNG of the window to this path once live data has arrived, then exit.</summary>
    public static string? ShotPath;
    /// <summary>--shot window size (WxH) and starting tab index (0 Map, 1 Checks, 2 Power, 3 Cables, 4 Hardware, 5 BIOS).</summary>
    public static (double w, double h)? ShotSize;
    public static int? ShotTab;
    /// <summary>--shot … TAB locate: show the first check that has a map location, as clicking it would.</summary>
    public static bool ShotLocate;
    /// <summary>--generic: hide the built-in board, GPU and monitor profiles (user profiles still load); start from a blank layout and never save.</summary>
    public static bool GenericDemo;
    /// <summary>--noupdate: don't check GitHub for a newer release this run.</summary>
    public static bool NoUpdate;

    /// <summary>
    /// Wire Mess.exe                  start the app
    /// Wire Mess.exe --dump FILE      write one hardware reading as JSON to FILE and exit
    /// Wire Mess.exe --selftest FILE  run the change checks on live data + the saved layout, write a report to FILE and exit
    /// Wire Mess.exe --shot FILE [WxH] [TAB]   start (optionally at a window size and tab), save a PNG of the window after the first reading, and exit
    /// Wire Mess.exe --export-profile SLOT FILE   export the board, gpu or a monitor (node id) as a profile to FILE (+ FILE.txt notes)
    /// --generic can be added to any of these: no board/GPU/monitor profiles, blank layout, nothing saved.
    /// --noupdate can be added to starting the app: skip the GitHub release check (see docs/updates.md).
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        GenericDemo = args.Contains("--generic");
        NoUpdate = args.Contains("--noupdate");
        args = [.. args.Where(a => a != "--generic" && a != "--noupdate")];
        Updater.CleanOld();
        Desk.Catalog = Catalog.Load(LayoutStore.ProfilesDir);
        if (GenericDemo)
            foreach (var id in Desk.Catalog.Profiles.Values.Where(p => p.Kind is "board" or "gpu" or "monitor" && p.Source.StartsWith("profiles/")).Select(p => p.Id).ToList())
                Desk.Catalog.Profiles.Remove(id);
        if (args.Length == 2 && args[0] == "--dump")
        {
            File.WriteAllText(args[1], JsonSerializer.Serialize(Read(), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        if (args.Length == 3 && args[0] == "--export-profile")
        {
            // --export-profile SLOT FILE: SLOT is board, gpu or a monitor node id; writes FILE (JSON) and FILE.txt (notes)
            var md = new Model { Data = Read(), Lay = GenericDemo ? Desk.DefaultLayout() : LayoutStore.Load(), Live = true };
            md.Rebuild();
            var src = ProfileExport.Source(args[1]);
            if (src == null) { File.WriteAllText(args[2] + ".txt", $"nothing in slot {args[1]}; monitors: {string.Join(",", Desk.Monitors.Select(m => m.NodeId))}"); return 1; }
            var res = ProfileExport.Build(md, args[1], ProfileExport.SuggestId(src, md.Data), src.Name);
            File.WriteAllText(args[2], ProfileExport.ToJson(res.Profile));
            File.WriteAllLines(args[2] + ".txt", res.Notes);
            return 0;
        }
        if (args.Length == 2 && args[0] == "--selftest")
        {
            File.WriteAllText(args[1], SelfTest());
            return 0;
        }
        if (args.Length >= 2 && args[0] == "--shot")
        {
            ShotPath = args[1];
            if (args.Length >= 3 && args[2].Split('x') is [var w, var h]) ShotSize = (double.Parse(w), double.Parse(h));
            if (args.Length >= 4) ShotTab = int.Parse(args[3]);
            ShotLocate = args.Length >= 5 && args[4] == "locate";
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>The live hardware reader for this OS; null on an OS we don't ship.</summary>
    public static IHardwareSource? CreateSource() =>
        OperatingSystem.IsWindows() ? new Platform.Windows.WindowsHardwareSource() :
        OperatingSystem.IsMacOS() ? new Platform.Mac.MacHardwareSource() :
        OperatingSystem.IsLinux() ? new Platform.Linux.LinuxHardwareSource() : null;

    static HwState Read() =>
        OperatingSystem.IsWindows() ? Platform.Windows.WindowsHardwareSource.Read() :
        OperatingSystem.IsMacOS() ? Platform.Mac.MacHardwareSource.Read() :
        OperatingSystem.IsLinux() ? Platform.Linux.LinuxHardwareSource.Read() : new HwState();

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    /// <summary>Evaluates a fixed set of proposals and lists what each would report.</summary>
    static string SelfTest()
    {
        var md = new Model { Data = Read(), Lay = GenericDemo ? Desk.DefaultLayout() : LayoutStore.Load(), Live = true };
        md.Rebuild();
        var sb = new StringBuilder();
        sb.AppendLine($"profiles: board={Desk.Board?.Id} gpu={Desk.Gpu?.Id} case={Desk.Case?.Id} computer={Desk.Computer?.Id} monitors={string.Join(",", Desk.Monitors.Select(m => m.Id))}; catalog {Desk.Catalog.Profiles.Count}, errors {Desk.Catalog.Errors.Count}");
        foreach (var r in md.Data!.Roots) sb.AppendLine($"  root {r.Id} = PCI {r.Pci} #{r.Ordinal} -> {Desk.RootController.GetValueOrDefault(r.Id)}");
        sb.AppendLine($"devices placed: {md.W.Devs.Count}, tray: {md.W.Tray.Count}, links: {md.W.Links.Count}, monitor hubs seen: {string.Join(",", md.W.Hubs.Keys)}");
        foreach (var d in md.W.Devs) sb.AppendLine($"  {d.Name} [{d.Key}] -> {d.Sock}{(d.Ok ? "" : " (guess)")} {d.Draw} mA");
        foreach (var d in md.W.Tray) sb.AppendLine($"  tray: {d.Name} [{d.Key ?? string.Join(",", d.Keys)}]");
        sb.AppendLine("warnings:");
        foreach (var w in Checks.Warnings(md, md.W)) sb.AppendLine($"  {w.Lvl}: {w.Msg}");
        void Case(string title, Proposal p)
        {
            if (!Desk.Ports.ContainsKey(p.To) || (p.From != null && !Desk.Ports.ContainsKey(p.From))) { sb.AppendLine($"\n## {title}: skipped (ports not on this map)"); return; }
            var ev = Checks.Evaluate(md, p);
            sb.AppendLine($"\n## {title}: {ev.Title}  {ev.From} -> {ev.To}  [{ev.Name}] apply={(ev.Apply != null && ev.Blk.Count == 0)}");
            foreach (var (k, l) in new[] { ("BLOCK", ev.Blk), ("BAD", ev.Bad), ("WARN", ev.Warn), ("INFO", ev.Info), ("NOTE", ev.Note) })
                foreach (var s in l) sb.AppendLine($"  {k}: {s}");
        }
        Case("USB-B to USB-B", new Proposal("new", "dup2", From: "mub"));
        Case("USB-A to USB-A", new Proposal("new", "g1b", From: "fa"));
        Case("video out to video out", new Proposal("new", "gdp3", From: "dp"));
        Case("GPU DP to Dell HDMI", new Proposal("new", "dh1", From: "gdp3"));
        var first = md.W.Devs.FirstOrDefault(d => d.Live && !d.IsHub);
        if (first != null)
        {
            Case($"{first.Name} onto an upstream port", new Proposal("dev", "dup2", Dev: first));
            var free = Desk.Hubs.Values.SelectMany(h => h.Downs).FirstOrDefault(s => !md.W.Occ.ContainsKey(s)) ?? "g1b";
            Case($"{first.Name} to a free socket", new Proposal("dev", free, Dev: first));
        }
        // swap on a layout with only profile defaults: the displaced key must move to the old socket
        var fresh = new Model { Data = md.Data, Lay = Model.Clone(md.Lay), Live = true };
        fresh.Lay.portMap.Clear();
        fresh.Rebuild();
        var mover = fresh.W.Devs.FirstOrDefault(d => d.Live && d.Key != null && !d.Key.StartsWith("R|") && Desk.Hubs[d.Key.Split(':')[0]].Downs.Length > 1);
        if (mover != null)
        {
            var target = Desk.Hubs[mover.Key!.Split(':')[0]].Downs.First(s => s != mover.Sock);
            var ev = Checks.Evaluate(fresh, new Proposal("dev", target, Dev: mover));
            ev.Apply?.Invoke(fresh.Lay, true);
            var displaced = fresh.Lay.portMap.Where(kv => kv.Key != mover.Key && kv.Value.s == mover.Sock).Select(kv => kv.Key).FirstOrDefault();
            sb.AppendLine($"\n## swap from defaults: {mover.Name} [{mover.Key}] {mover.Sock} -> {target}; now {mover.Key} -> {fresh.Lay.portMap[mover.Key].s}; {displaced ?? "nothing"} -> {mover.Sock}; mappings to {target}: {fresh.Lay.portMap.Count(kv => kv.Value.s == target)}");
        }
        var freeDown = Desk.Hubs.Values.SelectMany(h => h.Downs).FirstOrDefault(s => !md.W.Occ.ContainsKey(s));
        if (freeDown != null) Case("Dell downstream to MSI USB-B", new Proposal("new", "mub", From: freeDown));
        return sb.ToString();
    }
}
