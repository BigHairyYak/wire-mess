using System.Text.Json;
using WireMess.Core;

namespace WireMess;

/// <summary>Reads and writes the user's layout: %APPDATA%\Wire Mess\layout.json (same file and schema as the web version).</summary>
public static class LayoutStore
{
    /// <summary>The app's data folder. WIREMESS_DATA overrides it (for testing with a separate layout and profiles).</summary>
    public static readonly string Dir = Environment.GetEnvironmentVariable("WIREMESS_DATA") is { Length: > 0 } d ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Wire Mess");
    public static readonly string File_ = Path.Combine(Dir, "layout.json");
    /// <summary>User profiles, loaded on top of the built-in ones.</summary>
    public static readonly string ProfilesDir = Path.Combine(Dir, "profiles");

    public static Layout Load()
    {
        try
        {
            if (File.Exists(File_)) return Model.Fill(JsonSerializer.Deserialize<Layout>(File.ReadAllText(File_)));
        }
        catch (Exception) { /* unreadable file: start from defaults, the next save replaces it */ }
        return Desk.DefaultLayout();
    }

    public static void Save(Layout l)
    {
        Directory.CreateDirectory(Dir);
        var tmp = File_ + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(l));
        File.Move(tmp, File_, true);
    }
}
