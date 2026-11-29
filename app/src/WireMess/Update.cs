using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using WireMess.Core;

namespace WireMess;

/// <summary>
/// Self-update against the GitHub releases of BigHairyYak/wire-mess (see docs/updates.md).
/// The release asset is the single-file exe; we download it to the data folder, check it looks
/// like a Windows exe, then swap it over this one and relaunch.
/// </summary>
public static class Updater
{
    public const string Repo = "BigHairyYak/wire-mess";
    const string ExeName = "Wire Mess.exe";

    public sealed record Info(string Tag, string Url, string Notes, string? Published);

    /// <summary>What we remember between runs: when we last looked, what the user waved off, whether checking is off.</summary>
    public sealed class State
    {
        public DateTime? LastCheck { get; set; }
        public string? Dismissed { get; set; }
        public bool Disabled { get; set; }
    }

    static readonly string StatePath = Path.Combine(LayoutStore.Dir, "update.json");
    static readonly string DownloadDir = Path.Combine(LayoutStore.Dir, "update");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static string Version
    {
        get
        {
            var v = (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];
            return v;
        }
    }

    /// <summary>True when this looks like an installed release build (renamed exe in dist), not a dev or generic run.</summary>
    public static bool Packaged => string.Equals(Path.GetFileName(Environment.ProcessPath), ExeName, StringComparison.OrdinalIgnoreCase);

    public static State Load()
    {
        try { return File.Exists(StatePath) ? JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath), Json) ?? new State() : new State(); }
        catch (Exception) { return new State(); }
    }

    static void Save(State s)
    {
        try { Directory.CreateDirectory(LayoutStore.Dir); File.WriteAllText(StatePath, JsonSerializer.Serialize(s, Json)); }
        catch (Exception) { /* update bookkeeping is never worth a dialog */ }
    }

    /// <summary>Whether to check by itself: only a real installed build, not the demo, --noupdate, or the user's own "off".</summary>
    public static bool CanAuto() => Packaged && !Program.GenericDemo && !Program.NoUpdate && !Load().Disabled;

    /// <summary>True when the last check is older than this.</summary>
    public static bool DueForAuto(TimeSpan every)
    {
        var last = Load().LastCheck;
        return last == null || DateTime.UtcNow - last >= every;
    }

    /// <summary>Ask GitHub for the latest release. Null when it can't be read (offline, no network, unexpected shape).</summary>
    public static async Task<Info?> Check()
    {
        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
            msg.Headers.UserAgent.ParseAdd("wire-mess");
            msg.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await Http.SendAsync(msg);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            string? notes = root.TryGetProperty("body", out var b) ? b.GetString() : null;
            string? published = root.TryGetProperty("published_at", out var p) ? p.GetString() : null;
            string? url = null;
            if (root.TryGetProperty("assets", out var assets))
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var dl = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (name != null && dl != null && name.Contains(ExeName, StringComparison.OrdinalIgnoreCase)) { url = dl; break; }
                }
            if (tag.Length == 0 || url == null) return null;
            var s = Load();
            s.LastCheck = DateTime.UtcNow;
            Save(s);
            return new Info(tag, url, notes ?? "", published);
        }
        catch (Exception) { return null; }
    }

    public static bool Dismissed(string tag) => Load().Dismissed == tag;

    public static void Skip(string tag)
    {
        var s = Load();
        s.Dismissed = tag;
        Save(s);
    }

    public static void SetAuto(bool on)
    {
        var s = Load();
        s.Disabled = !on;
        Save(s);
    }

    /// <summary>True when the release tag is newer than this build. Dev builds (0.0.0) are always behind.</summary>
    public static bool IsNewer(Info info)
    {
        var tag = info.Tag.TrimStart('v', 'V');
        if (!System.Version.TryParse(tag, out var rel)) return false;
        if (!System.Version.TryParse(Version, out var now) || (now.Major == 0 && now.Minor == 0 && now.Build == 0)) return true;
        return rel > now;
    }

    /// <summary>Download the release exe to the data folder. Returns its path; percent goes 0..100.</summary>
    public static async Task<string> Download(Info info, IProgress<double>? progress)
    {
        Directory.CreateDirectory(DownloadDir);
        var dest = Path.Combine(DownloadDir, ExeName);
        try { File.Delete(dest); } catch (Exception) { }
        using var msg = new HttpRequestMessage(HttpMethod.Get, info.Url);
        msg.Headers.UserAgent.ParseAdd("wire-mess");
        using var http = await Http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead);
        http.EnsureSuccessStatusCode();
        long? total = http.Content.Headers.ContentLength;
        await using var src = await http.Content.ReadAsStreamAsync();
        await using var outp = File.Create(dest);
        var buf = new byte[1 << 16];
        long done = 0;
        int n;
        while ((n = await src.ReadAsync(buf)) > 0)
        {
            await outp.WriteAsync(buf.AsMemory(0, n));
            done += n;
            if (total > 0) progress?.Report(done * 100.0 / total.Value);
        }
        var fi = new FileInfo(dest);
        if (fi.Length < 1_000_000) throw new InvalidDataException("The downloaded file is too small to be the app.");
        await using (var v = File.OpenRead(dest))
        {
            int a = v.ReadByte(), b = v.ReadByte();
            if (a != 'M' || b != 'Z') throw new InvalidDataException("The downloaded file isn't a Windows program.");
        }
        return dest;
    }

    /// <summary>Rename this exe out of the way, move the new one in, start it, and exit. Best effort: puts the old one back if the move fails.</summary>
    public static void InstallAndRestart(string downloaded)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Can't tell which file this program is.");
        var dir = Path.GetDirectoryName(exe)!;
        var old = Path.Combine(dir, "Wire Mess.old-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".exe");
        File.Move(exe, old, true);
        try
        {
            File.Move(downloaded, exe, true);
            File.Delete(old);
        }
        catch (Exception)
        {
            try { File.Move(old, exe, true); } catch (Exception) { }
            throw;
        }
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        Environment.Exit(0);
    }

    /// <summary>Delete "Wire Mess.old-*.exe" leftovers next to this exe, if any.</summary>
    public static void CleanOld()
    {
        try
        {
            var dir = Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";
            foreach (var f in Directory.GetFiles(dir, "Wire Mess.old-*.exe"))
                try { File.Delete(f); } catch (Exception) { }
        }
        catch (Exception) { }
    }
}
