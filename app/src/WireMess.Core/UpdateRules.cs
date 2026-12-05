namespace WireMess.Core;

/// <summary>
/// The pure update rules shared by the updater and its tests (docs/updates.md, docs/testing.md):
/// which release asset belongs to this machine, what the installed binary is called, and version ordering.
/// </summary>
public static class UpdateRules
{
    /// <summary>Release asset name per OS + runtime architecture; null when there is no build for it. See docs/updates.md.</summary>
    public static string? AssetFor(string os, string arch)
    {
        os = os.ToLowerInvariant();
        arch = arch.ToLowerInvariant();
        return os switch
        {
            "windows" => "Wire Mess.exe",
            "macos" when arch == "arm64" => "WireMess-macos-arm64.zip",
            "macos" when arch == "x64" => "WireMess-macos-x64.zip",
            "linux" when arch == "x64" => "WireMess-linux-x64.tar.gz",
            _ => null,
        };
    }

    /// <summary>The file the installed app runs as on each OS.</summary>
    public static string InstalledName(string os) => os.ToLowerInvariant() == "windows" ? "Wire Mess.exe" : "Wire Mess";

    /// <summary>True when the running binary's path is not a dotnet build output dir, so a matching file name means a real install (not dotnet run). Backslashes and slashes both count.</summary>
    public static bool NotBuildOutput(string? processPath)
    {
        if (string.IsNullOrEmpty(processPath)) return false;
        var p = processPath.Replace('\\', '/');
        return !p.Contains("/bin/Release/", StringComparison.OrdinalIgnoreCase) && !p.Contains("/bin/Debug/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the release tag is newer than the running version. Dev builds (0.0.0) are always behind; unparseable tags are never newer.</summary>
    public static bool IsNewer(string? tag, string current)
    {
        if (tag == null) return false;
        tag = tag.TrimStart('v', 'V');
        if (!System.Version.TryParse(tag, out var rel)) return false;
        if (!System.Version.TryParse(current, out var now) || (now.Major == 0 && now.Minor == 0 && now.Build == 0)) return true;
        return rel > now;
    }
}
