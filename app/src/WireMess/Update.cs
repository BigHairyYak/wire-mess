using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using WireMess.Core;

namespace WireMess;

/// <summary>
/// Self-update against the GitHub releases of BigHairyYak/wire-mess (see docs/updates.md).
/// Each OS ships its own asset (exe / mac zip with an .app bundle / linux tar.gz); we download the one
/// matching this machine, check it looks like that format, swap it for the running build and relaunch.
/// </summary>
public static class Updater
{
    public const string Repo = "BigHairyYak/wire-mess";

    static string OsName => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
    static string InstalledBinary => UpdateRules.InstalledName(OsName);

    /// <summary>The release asset this machine takes; null for architectures we don't ship.</summary>
    public static string? AssetName => UpdateRules.AssetFor(OsName, RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant());

    public static string ReleaseUrl(string tag) => "https://github.com/" + Repo + "/releases/tag/" + tag;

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

    /// <summary>True when this looks like an installed release build, not a dev or generic run: the installed file name, and not a dotnet build output dir (a dotnet-run apphost on mac/linux carries the same file name).</summary>
    public static bool Packaged =>
        string.Equals(Path.GetFileName(Environment.ProcessPath), InstalledBinary, StringComparison.OrdinalIgnoreCase)
        && UpdateRules.NotBuildOutput(Environment.ProcessPath);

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
            var asset = AssetName;
            if (asset == null) return null;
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
                    if (name == null || dl == null) continue;
                    // Windows keeps the old Contains match; other platforms match the asset table exactly.
                    bool hit = OperatingSystem.IsWindows() ? name.Contains(InstalledBinary, StringComparison.OrdinalIgnoreCase) : string.Equals(name, asset, StringComparison.OrdinalIgnoreCase);
                    if (hit) { url = dl; break; }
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
    public static bool IsNewer(Info info) => UpdateRules.IsNewer(info.Tag, Version);

    /// <summary>Download this platform's release asset to the data folder. Returns its path; percent goes 0..100.</summary>
    public static async Task<string> Download(Info info, IProgress<double>? progress)
    {
        Directory.CreateDirectory(DownloadDir);
        var asset = AssetName ?? throw new InvalidOperationException("No Wire Mess build exists for this platform.");
        var dest = Path.Combine(DownloadDir, asset);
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
        Verify(dest);
        return dest;
    }

    /// <summary>Sanity-check the download: a PE exe, a zip holding the .app's executable, or a gzip holding the binary.</summary>
    static void Verify(string dest)
    {
        var fi = new FileInfo(dest);
        if (fi.Length < 1_000_000) throw new InvalidDataException("The downloaded file is too small to be the app.");
        if (OperatingSystem.IsWindows())
        {
            using var v = File.OpenRead(dest);
            int a = v.ReadByte(), b = v.ReadByte();
            if (a != 'M' || b != 'Z') throw new InvalidDataException("The downloaded file isn't a Windows program.");
        }
        else if (OperatingSystem.IsMacOS())
        {
            using var v = File.OpenRead(dest);
            int a = v.ReadByte(), b = v.ReadByte();
            if (a != 'P' || b != 'K') throw new InvalidDataException("The downloaded file isn't a zip archive.");
            using var zip = ZipFile.OpenRead(dest);
            if (zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').TrimEnd('/').EndsWith("Wire Mess.app/Contents/MacOS/Wire Mess", StringComparison.OrdinalIgnoreCase)) == null)
                throw new InvalidDataException("The zip doesn't contain the Wire Mess app bundle.");
        }
        else
        {
            using var v = File.OpenRead(dest);
            int a = v.ReadByte(), b = v.ReadByte();
            if (a != 0x1f || b != 0x8b) throw new InvalidDataException("The downloaded file isn't a gzip archive.");
            using var gz = new GZipStream(File.OpenRead(dest), CompressionMode.Decompress);
            using var tar = new TarReader(gz);
            while (tar.GetNextEntry() is { } e)
                if (string.Equals(e.Name, InstalledBinary, StringComparison.OrdinalIgnoreCase)) return;
            throw new InvalidDataException("The archive doesn't contain the Wire Mess binary.");
        }
    }

    /// <summary>Rename the running build aside, move the new one in, start it, and exit. Best effort: puts the old one back if the swap fails.</summary>
    public static void InstallAndRestart(string downloaded)
    {
        if (OperatingSystem.IsMacOS()) InstallMac(downloaded);
        else if (OperatingSystem.IsLinux()) InstallLinux(downloaded);
        else InstallWindows(downloaded);
    }

    static void InstallWindows(string downloaded)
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

    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("macos")]
    static void InstallLinux(string downloaded)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Can't tell which file this program is.");
        var dir = Path.GetDirectoryName(exe)!;
        var old = Path.Combine(dir, "Wire Mess.old-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
        File.Move(exe, old, true);
        try
        {
            File.Move(downloaded, exe, true);
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            File.Delete(old);
        }
        catch (Exception)
        {
            try { File.Move(old, exe, true); } catch (Exception) { }
            throw;
        }
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
        Environment.Exit(0);
    }

    /// <summary>Swap the whole .app bundle: rename the running one to "Wire Mess.old-&lt;ts&gt;.app", copy the unzipped new one in next to it, start it, exit. The old bundle stays for the next launch's CleanOld.</summary>
    [SupportedOSPlatform("macos")]
    static void InstallMac(string downloaded)
    {
        var bin = Environment.ProcessPath ?? throw new InvalidOperationException("Can't tell which file this program is.");
        var bundle = MacBundleOf(bin) ?? throw new InvalidOperationException("The running app isn't inside a .app bundle.");
        var dir = Path.GetDirectoryName(bundle)!;
        var old = Path.Combine(dir, "Wire Mess.old-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".app");
        var fresh = Path.Combine(DownloadDir, "unpacked-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
        var dst = Path.Combine(dir, Path.GetFileName(bundle));
        File.Move(bundle, old);
        try
        {
            ZipFile.ExtractToDirectory(downloaded, fresh);
            var src = FindBundle(fresh) ?? throw new InvalidDataException("The zip doesn't contain a .app bundle.");
            CopyDir(src, dst);
            var inner = Path.Combine(dst, "Contents", "MacOS", "Wire Mess");
            if (File.Exists(inner))
                File.SetUnixFileMode(inner, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch (Exception)
        {
            try { if (!Directory.Exists(bundle)) File.Move(old, bundle); } catch (Exception) { }
            throw;
        }
        try { Directory.Delete(fresh, true); } catch (Exception) { }
        Process.Start(new ProcessStartInfo(Path.Combine(dst, "Contents", "MacOS", "Wire Mess")) { UseShellExecute = false });
        Environment.Exit(0);
    }

    /// <summary>The .app bundle a running binary sits in (…/Wire Mess.app/Contents/MacOS/…), or null.</summary>
    static string? MacBundleOf(string bin)
    {
        var MacOS = Path.GetDirectoryName(bin);
        var Contents = MacOS == null ? null : Path.GetDirectoryName(MacOS);
        var app = Contents == null ? null : Path.GetDirectoryName(Contents);
        return app != null && app.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? app : null;
    }

    /// <summary>First .app directory inside a freshly unzipped folder (at the top, or one level down).</summary>
    static string? FindBundle(string root)
    {
        var hit = Directory.GetDirectories(root, "*.app").FirstOrDefault();
        if (hit != null) return hit;
        foreach (var sub in Directory.GetDirectories(root))
            if ((hit = Directory.GetDirectories(sub, "*.app").FirstOrDefault()) != null) return hit;
        return null;
    }

    static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    /// <summary>Delete the previous builds this app renamed aside, if any ("Wire Mess.old-*.exe" on Windows, "Wire Mess.old-*[.app]" elsewhere).</summary>
    public static void CleanOld()
    {
        try
        {
            var dir = Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";
            var pattern = OperatingSystem.IsWindows() ? "Wire Mess.old-*.exe" : "Wire Mess.old-*";
            foreach (var f in Directory.GetFiles(dir, pattern))
                try { File.Delete(f); } catch (Exception) { }
            foreach (var d in Directory.GetDirectories(dir, "Wire Mess.old-*.app"))
                try { Directory.Delete(d, true); } catch (Exception) { }
        }
        catch (Exception) { }
    }
}
