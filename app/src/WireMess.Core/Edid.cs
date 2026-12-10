namespace WireMess.Core;

/// <summary>What the readers need out of an EDID block: 3-letter PNP manufacturer, product code, display name.</summary>
public sealed record EdidInfo(string Mfg, string Code, string Name);

/// <summary>
/// Minimal EDID 1.x parser shared by the Linux and macOS readers (Windows gets these from WMI).
/// Only the header, manufacturer ID, product code and the display-name descriptor (tag FC) are read.
/// </summary>
public static class Edid
{
    /// <summary>Null when the block is missing, shorter than the base block, zeroed (a disconnected connector) or has no PNP manufacturer.</summary>
    public static EdidInfo? Parse(byte[]? data)
    {
        if (data == null || data.Length < 128) return null;
        if (data[0] != 0x00 || data[1] != 0xFF || data[2] != 0xFF || data[3] != 0xFF || data[4] != 0xFF || data[5] != 0xFF || data[6] != 0xFF || data[7] != 0x00) return null;
        int m = (data[8] << 8) | data[9];
        char C(int v) => v >= 1 && v <= 26 ? (char)('@' + v) : '?';
        var mfg = "" + C((m >> 10) & 0x1F) + C((m >> 5) & 0x1F) + C(m & 0x1F);
        if (mfg == "???") return null;
        string code = ((data[10] | (data[11] << 8)) + "").Trim();
        string name = "";
        for (int d = 54; d <= 108; d += 18)
            if (data[d] == 0 && data[d + 1] == 0 && data[d + 3] == 0xFC)
            {
                name = System.Text.Encoding.ASCII.GetString(data, d + 5, 13).Trim((char)0x0A, ' ');
                break;
            }
        return new EdidInfo(mfg, code, name);
    }
}
