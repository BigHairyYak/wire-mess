namespace WireMess.Core;

/// <summary>What a port can do at most. Effective video rates are after line coding (what the picture can actually use).</summary>
public sealed record PortSpec(double DataGbps = 0, string? Video = null, double VideoGbps = 0, double PowerOutW = 0, double PowerInW = 0, bool Dsc = false);

/// <summary>A monitor's native mode, used to check whether a video link can carry it.</summary>
public sealed record NativeMode(int W, int H, int Hz, int Bpp, bool Dsc)
{
    /// <summary>Uncompressed bandwidth with ~6% reduced-blanking overhead.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public double Gbps => W * H * (double)Hz * Bpp * 1.06 / 1e9;
    public override string ToString() => $"{W}×{H} @ {Hz} Hz, {Bpp / 3}-bit";
}

/// <summary>One thing a cable can carry. Gbps / W are filled where a number applies, for later chain analysis.</summary>
public sealed record Cap(string What, bool Yes, string Detail, double? Gbps = null, double? W = null);

public sealed record CableCaps(List<Cap> Caps)
{
    public Cap? Get(string what) => Caps.FirstOrDefault(c => c.What == what);
    public string Short(string what) => Get(what) is { Yes: true } c ? c.Gbps is double g ? Rate(g) : c.W is double w ? $"{w:0.#} W" : "yes" : "—";
    public static string Rate(double gbps) => gbps >= 1 ? $"{gbps:0.#} Gbps" : $"{gbps * 1000:0.#} Mbps";
}

/// <summary>Works out what each link carries: data, video, audio, power and networking.</summary>
public static class Capabilities
{
    public static readonly string[] Kinds = ["Data", "Video", "Audio", "Power", "Network"];

    /// <summary>A port's spec from its profile, or a default from its kind (USB rate by type, power = limit × 5 V).</summary>
    public static PortSpec SpecOf(Port p)
    {
        if (Desk.Specs.TryGetValue(p.Id, out var s)) return s;
        double w = p.Limit * 5 / 1000.0;
        return p.Kind switch
        {
            "usbA2" or "usbB2" => new(0.48, PowerOutW: w),
            "usbA3" or "usbB3" => new(5, PowerOutW: w),
            "usbA3r" => new(10, PowerOutW: w),
            "usbC" or "tb" => new(10, PowerOutW: w),
            _ => new(),
        };
    }

    static Cap No(string what, string why) => new(what, false, why);

    public static CableCaps Of(Model md, Link l)
    {
        if (l.T == "bt")
            return new([new("Data", true, "Bluetooth, about 2 Mbps", 0.002), new("Audio", true, "Bluetooth audio, if the device has it"),
                No("Video", "no"), No("Power", "no: the device runs on its own battery"), No("Network", "no")]);
        if (l.Dev != null) return OfDevice(md, l);

        var a = md.GetP(l.A)!; var b = md.GetP(l.B)!;
        var sa = SpecOf(a); var sb = SpecOf(b);
        var list = new List<Cap>();

        if (a.Has("pin") || b.Has("pin"))
        {
            var pin = a.Has("pin") ? a : b; var host = pin == a ? b : a;
            var w = SpecOf(host).PowerOutW;
            return new([No("Data", "no: power only"), No("Video", "no"), No("Audio", "no"),
                new("Power", true, $"Up to {w:0.#} W from {md.Pn(host.Id)} into {md.Pn(pin.Id)} (needs {SpecOf(pin).PowerInW:0.#} W)", W: w), No("Network", "no")]);
        }
        if (a.F == "J" || b.F == "J")
            return new([new("Audio", true, "Analog stereo"), No("Data", "no"), No("Video", "no"), No("Power", "no"), No("Network", "no")]);

        bool cVideo = a.F == "C" && b.F == "C" && ((a.Has("vout") && b.Has("vin")) || (b.Has("vout") && a.Has("vin")));
        bool video = cVideo || a.F is "DP" or "HDMI" || b.F is "DP" or "HDMI";
        bool usb = !video || cVideo;

        if (usb)
        {
            var g = Math.Min(sa.DataGbps, sb.DataGbps);
            var why = cVideo && g < 1 ? " (the monitor keeps all four high-speed lanes for the picture, so USB runs at 2.0)" : "";
            list.Add(new("Data", true, $"USB, up to {CableCaps.Rate(g)}{why}", g));
        }
        else list.Add(No("Data", "no: only monitor control signals (DDC/AUX)"));

        if (video)
        {
            var src = a.Has("vout") ? a : b; var dst = src == a ? b : a;
            var ss = SpecOf(src); var ds = SpecOf(dst);
            // a rate of 0 means unknown (a port without a profile spec): the link is limited by the other end
            bool sKnown = ss.VideoGbps > 0, dKnown = ds.VideoGbps > 0;
            var g = sKnown && dKnown ? Math.Min(ss.VideoGbps, ds.VideoGbps) : sKnown ? ss.VideoGbps : ds.VideoGbps;
            var limiter = !sKnown || (dKnown && ds.VideoGbps < ss.VideoGbps) ? $"{md.Pn(dst.Id)} ({ds.Video})" : $"{md.Pn(src.Id)} ({ss.Video})";
            var detail = g == 0 ? "Video; the rate is unknown because neither end has a profile."
                : $"Up to {g:0.#} Gbps, limited by {limiter}." + (sKnown && dKnown ? "" : " The other end has no profile, so it may be lower.");
            var mon = dst.Node is string n && Desk.Native.TryGetValue(n, out var nm) ? nm : null;
            if (mon != null && g > 0)
            {
                var need = mon.Gbps;
                detail += need <= g
                    ? $" Native {mon} needs about {need:0.#} Gbps: fits uncompressed."
                    : ds.Dsc
                        ? $" Native {mon} needs about {need:0.#} Gbps, more than the link: runs with DSC compression (visually lossless; both ends support it)."
                        : $" Native {mon} needs about {need:0.#} Gbps, more than the link, and this input has no DSC: expect a lower refresh rate or colour depth.";
            }
            list.Add(new("Video", true, detail, g));
            list.Add(new("Audio", true, a.F == "HDMI" || b.F == "HDMI" ? "Digital audio over HDMI" : "Digital audio over DisplayPort"));
        }
        else
        {
            list.Add(No("Video", "no: USB data only"));
            list.Add(new("Audio", true, "As USB audio devices on the far side"));
        }

        if (cVideo)
        {
            var mon = a.Has("vin") ? a : b;
            var w = SpecOf(mon).PowerOutW;
            var comp = Desk.ComputerName((mon == a ? b : a).Node) ?? "computer";
            list.Add(new("Power", true, $"Up to {w:0} W from the {Desk.Hubs[Desk.MonitorOf(mon.Id)!].Name} to the {comp} (charging; flows against the data arrows)", W: w));
        }
        else if (usb)
        {
            var host = a.Has("host") ? a : b;
            var w = SpecOf(host).PowerOutW;
            var dev = host == a ? b : a;
            var self = dev.Has("up") ? " The monitor's hub is self-powered, so it takes next to nothing." : "";
            list.Add(new("Power", true, $"Up to {w:0.#} W (5 V) from {md.Pn(host.Id)}.{self}", W: w));
        }
        else list.Add(No("Power", "no"));

        list.Add(usb ? new("Network", true, "Through USB network adapters on the far side") : No("Network", a.F == "HDMI" || b.F == "HDMI" ? "no: HDMI Ethernet Channel isn't supported by these devices" : "no"));
        return new(Order(list));
    }

    static CableCaps OfDevice(Model md, Link l)
    {
        var d = l.Dev!;
        if (d.Plug == "plugJ")
            return new([new("Audio", true, "Analog stereo"), No("Data", "no"), No("Video", "no"), No("Power", "no"), No("Network", "no")]);
        var cls = string.Join(' ', d.Kids.Count > 0 ? d.Kids.Select(k => k.Name) : [d.Name]) + " " + string.Join(' ', md.Data?.Usb.Where(u => u.Id == d.Id).SelectMany(u => u.Cls) ?? []);
        double g = d.Speed switch { "10 Gbps" => 10, "5 Gbps" => 5, "480 Mbps" => .48, "12 Mbps" => .012, "1.5 Mbps" => .0015, _ => d.Ss ? 5 : .48 };
        bool audio = Rx(cls, "media|audio|mic|yeti|headset|dac"), video = Rx(cls, "camera|image|cam|capture"), net = Rx(cls, "net|ethernet|wi-?fi|wlan|lan");
        return new(Order(
        [
            new("Data", true, $"USB at {d.Speed}" + (d.Bw > 0 ? $"; this device uses about {(d.Bw < 1 ? "<1" : Math.Round(d.Bw).ToString())} Mbps" : ""), g),
            video ? new("Video", true, "Camera video, sent as USB data") : No("Video", "no"),
            audio ? new("Audio", true, "USB audio") : No("Audio", "no"),
            new("Power", true, $"{d.Draw} mA declared ({d.Draw * 5 / 1000.0:0.##} W) drawn from the socket", W: d.Draw * 5 / 1000.0),
            net ? new("Network", true, "Network adapter") : No("Network", "no"),
        ]));
    }

    static List<Cap> Order(List<Cap> l) => [.. Kinds.Select(k => l.FirstOrDefault(c => c.What == k) ?? No(k, "no"))];
    static bool Rx(string s, string p) => System.Text.RegularExpressions.Regex.IsMatch(s, p, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}
