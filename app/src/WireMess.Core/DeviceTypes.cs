using System.Text.RegularExpressions;

namespace WireMess.Core;

/// <summary>
/// Decides which pill icon a device gets. The ids match the files in assets/icons (see docs/icons.md);
/// names and labels for the picker live in WireMess.Ui.Icons.
/// </summary>
public static class DeviceTypes
{
    public const string Hub = "hub", Mouse = "mouse", Keyboard = "keyboard", Gamepad = "gamepad", Receiver = "receiver",
        Mic = "mic", Audio = "audio", Camera = "camera", Storage = "storage", Network = "network", Printer = "printer",
        Phone = "phone", Bt = "bt", Question = "question";

    /// <summary>Picks an icon id from a device name and its Windows device classes. Hubs and wireless receivers win outright.</summary>
    public static string Classify(string name, string[]? cls, bool hub, bool wireless)
    {
        if (hub) return Hub;
        if (wireless) return Receiver;
        var c = cls ?? [];
        var s = name + " " + string.Join(' ', c);
        if (Rx(s, @"\bmic\b|microphone|yeti")) return Mic;
        if (Rx(s, @"audio|headset|headphone|speaker|\bdac\b|line.?out|alc4")) return Audio;
        if (Rx(s, @"camera|webcam|\bcam\b|capture|stream deck") || c.Any(x => x.Equals("Image", StringComparison.OrdinalIgnoreCase))) return Camera;
        if (Rx(s, @"printer") || c.Any(x => x.Contains("Print", StringComparison.OrdinalIgnoreCase))) return Printer;
        if (Rx(s, @"keyboard|hotkey|keypad")) return Keyboard;
        if (Rx(s, @"\bmouse|trackball|trackpoint")) return Mouse;
        if (Rx(s, @"gamepad|joystick|\bxbox\b")) return Gamepad;
        if (Rx(s, @"disk|flash|thumbdrive|\bssd\b|\bhdd\b|storage|card.?reader|mass.?storage|\bcrw\b|nvme")) return Storage;
        if (Rx(s, @"ethernet|\bnetwork\b|wi.?fi|\bwlan\b|\blan\b") || c.Any(x => x.Equals("Net", StringComparison.OrdinalIgnoreCase))) return Network;
        if (Rx(s, @"bluetooth")) return Bt;
        if (Rx(s, @"\bphone\b|iphone|android|charger|power.?bank")) return Phone;
        if (c.Any(x => x.Equals("WPD", StringComparison.OrdinalIgnoreCase))) return Phone;
        return Question;
    }

    static bool Rx(string s, string pattern) => Regex.IsMatch(s, pattern, RegexOptions.IgnoreCase);
}
