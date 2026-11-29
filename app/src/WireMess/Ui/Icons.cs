using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Media;
using WireMess.Core;

namespace WireMess.Ui;

/// <summary>
/// The small device-type icons on the pills. One stroke-only SVG each in assets/icons, embedded as icons/&lt;id&gt;.svg
/// with a 24 x 24 viewBox. Only the &lt;path&gt; data is read and stroked — enough for line icons (see docs/icons.md).
/// </summary>
public static class Icons
{
    public static readonly (string Id, string Label)[] Known =
    [
        (DeviceTypes.Hub, "USB hub"), (DeviceTypes.Mouse, "Mouse"), (DeviceTypes.Keyboard, "Keyboard"),
        (DeviceTypes.Gamepad, "Gamepad"), (DeviceTypes.Receiver, "Wireless receiver"), (DeviceTypes.Mic, "Microphone"),
        (DeviceTypes.Audio, "Audio"), (DeviceTypes.Camera, "Camera"), (DeviceTypes.Storage, "Storage"),
        (DeviceTypes.Network, "Network"), (DeviceTypes.Printer, "Printer"), (DeviceTypes.Phone, "Phone or charger"),
        (DeviceTypes.Bt, "Bluetooth"), (DeviceTypes.Question, "Unknown"),
    ];

    public static string Label(string id) => Known.FirstOrDefault(k => k.Id == id).Label ?? "Unknown";

    static Dictionary<string, List<Geometry>>? geoms;

    static void Load()
    {
        if (geoms != null) return;
        var d = new Dictionary<string, List<Geometry>>();
        var asm = typeof(Icons).Assembly;
        foreach (var res in asm.GetManifestResourceNames())
        {
            if (!res.StartsWith("icons/", StringComparison.Ordinal) || !res.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
            using var s = asm.GetManifestResourceStream(res);
            if (s == null) continue;
            using var reader = new StreamReader(s);
            var list = new List<Geometry>();
            foreach (Match m in Regex.Matches(reader.ReadToEnd(), @"<path[^>]*\bd=""([^""]+)"""))
                try { list.Add(Geometry.Parse(m.Groups[1].Value)); } catch (Exception) { /* a path the parser dislikes: skip it */ }
            if (list.Count > 0) d[res["icons/".Length..^4].ToLowerInvariant()] = list;
        }
        geoms = d;
    }

    public static void Draw(DrawingContext c, string id, double cx, double cy, double size, IBrush brush)
    {
        Load();
        if (!geoms!.TryGetValue(id.ToLowerInvariant(), out var list) && !geoms.TryGetValue(DeviceTypes.Question, out list)) return;
        double scale = size / 24;
        using var _ = c.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(cx - size / 2, cy - size / 2));
        var pen = new Pen(brush, 2.2, null, PenLineCap.Round, PenLineJoin.Round);
        foreach (var g in list) c.DrawGeometry(null, pen, g);
    }
}
