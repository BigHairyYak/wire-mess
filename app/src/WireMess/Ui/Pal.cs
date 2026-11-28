using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace WireMess.Ui;

/// <summary>Colours and fonts. One dark palette; cable colours match the legend.</summary>
public static class Pal
{
    static ImmutableSolidColorBrush B(string hex) => new(Color.Parse(hex));

    public static readonly IBrush Bg = B("#111417"), Ink = B("#e6e9ec"), Mute = B("#9aa3ad"), Rule = B("#262b31"), Panel = B("#181c20"),
        Body = B("#24282d"), Body2 = B("#2e333a"), Cut = B("#16191d"), Metal = B("#c9ced6"), OnBody = B("#eef0f2"), OnBody2 = B("#a3acb6"),
        Dark = B("#15171a"), Black = B("#0b0c0e"), Edge = B("#5a6069"), PillEdge = B("#4a515b"),
        Usb3 = B("#2f6fe0"), Usb2 = B("#9aa3ad"), Video = B("#e07f00"), UsbC = B("#7c5cff"), Audio = B("#2fa84f"), Bt = B("#10a3a3"),
        Ok = B("#2fa84f"), Warn = B("#e0a000"), Bad = B("#e5484d"), Up = B("#f0b429"), Down = B("#4cc38a"), Guess = B("#ffd166"),
        Red = B("#e5484d"), JackG = B("#5bbf6a"), JackP = B("#e889b0"), JackK = B("#4a4f57"), Gold = B("#d4a94a"), GoldDark = B("#6b5420"),
        Chip = B("#3a4048"), ChipEdge = B("#596170");

    public static IBrush Cable(string kind) => kind switch
    {
        "usb3" => Usb3, "video" => Video, "usbc" => UsbC, "audio" => Audio, "bt" => Bt, _ => Usb2,
    };

    public static IBrush Level(Core.Level l) => l switch
    {
        Core.Level.Bad => Bad, Core.Level.Warn => Warn, Core.Level.Ok => Ok, _ => Mute,
    };

    public static readonly FontFamily Font = new("fonts:Inter#Inter");
    public static readonly Typeface Regular = new(Font), Semi = new(Font, FontStyle.Normal, FontWeight.SemiBold);
}
