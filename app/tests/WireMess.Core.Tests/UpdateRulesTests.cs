using Xunit;

namespace WireMess.Core.Tests;

public class UpdateRulesTests
{
    [Theory]
    [InlineData("windows", "x64", "Wire Mess.exe")]
    [InlineData("Windows", "X64", "Wire Mess.exe")]
    [InlineData("macos", "arm64", "WireMess-macos-arm64.zip")]
    [InlineData("macos", "x64", "WireMess-macos-x64.zip")]
    [InlineData("linux", "x64", "WireMess-linux-x64.tar.gz")]
    public void AssetFor_known_combos(string os, string arch, string expected)
        => Assert.Equal(expected, UpdateRules.AssetFor(os, arch));

    [Theory]
    [InlineData("macos", "arm")]
    [InlineData("linux", "arm64")]
    [InlineData("freebsd", "x64")]
    public void AssetFor_unknown_combos_are_null(string os, string arch)
        => Assert.Null(UpdateRules.AssetFor(os, arch));

    [Theory]
    [InlineData("windows", "Wire Mess.exe")]
    [InlineData("Windows", "Wire Mess.exe")]
    [InlineData("macos", "Wire Mess")]
    [InlineData("linux", "Wire Mess")]
    public void InstalledName_per_os(string os, string expected)
        => Assert.Equal(expected, UpdateRules.InstalledName(os));

    [Theory]
    // GitHub publishes uploaded assets with spaces replaced by dots: "Wire Mess.exe" ships as "Wire.Mess.exe".
    [InlineData("Wire.Mess.exe", "windows", "x64", true)]
    [InlineData("wire mess.exe", "windows", "x64", true)]
    [InlineData("WIRE.MESS.EXE", "windows", "x64", true)]
    [InlineData("WireMess-macos-arm64.zip", "macos", "arm64", true)]
    [InlineData("WireMess-linux-x64.tar.gz", "linux", "x64", true)]
    // other OSes' assets never match, and neither do near misses
    [InlineData("Wire.Mess.exe", "linux", "x64", false)]
    [InlineData("Wire Mess.exe", "macos", "arm64", false)]
    [InlineData("WireMess-win-x64.zip", "windows", "x64", false)]
    [InlineData("WireMess.exe", "windows", "x64", false)]
    public void AssetMatches_survives_github_dot_renaming(string assetName, string os, string arch, bool expected)
        => Assert.Equal(expected, UpdateRules.AssetMatches(assetName, UpdateRules.AssetFor(os, arch)));

    [Fact]
    public void AssetMatches_is_false_without_an_expected_asset()
        => Assert.False(UpdateRules.AssetMatches("Wire.Mess.exe", null));

    [Theory]
    [InlineData(@"C:\proj\app\src\WireMess\bin\Release\net10.0\Wire Mess.exe", false)]
    [InlineData(@"C:\proj\app\src\WireMess\bin\Debug\net10.0\Wire Mess.exe", false)]
    [InlineData("/home/u/wire-mess/app/src/WireMess/bin/Release/net10.0/Wire Mess", false)]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\Wire Mess\Wire Mess.exe", true)]
    [InlineData("/opt/Wire Mess/Wire Mess", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void NotBuildOutput(string? path, bool expected)
        => Assert.Equal(expected, UpdateRules.NotBuildOutput(path));

    [Theory]
    // dev builds (0.0.0) are always behind
    [InlineData("v0.0.1", "0.0.0", true)]
    [InlineData("0.0.0", "0.0.0", true)]
    // ordinary ordering
    [InlineData("v1.2.4", "1.2.3", true)]
    [InlineData("v1.2.3", "1.2.3", false)]
    [InlineData("v1.2.2", "1.2.3", false)]
    [InlineData("1.10", "1.9", true)]
    // unparseable tags are never newer
    [InlineData(null, "1.0.0", false)]
    [InlineData("", "1.0.0", false)]
    [InlineData("garbage", "1.0.0", false)]
    [InlineData("v0.2.0-beta.1", "0.1.0", false)]
    public void IsNewer(string? tag, string current, bool expected)
        => Assert.Equal(expected, UpdateRules.IsNewer(tag, current));
}

public class EdidTests
{
    static byte[] Block(string? name = null, ushort mfg = 0x10A3, ushort code = 0x1234) // 0x10A3 = PNP "DEC"
    {
        var d = new byte[128];
        d[0] = 0x00; for (int i = 1; i < 7; i++) d[i] = 0xFF; d[7] = 0x00;
        d[8] = (byte)(mfg >> 8); d[9] = (byte)mfg;
        d[10] = (byte)code; d[11] = (byte)(code >> 8);
        for (int i = 20; i < 128; i++) d[i] = (byte)(i % 7);
        // first descriptor block: a display-name (tag FC) at offset 54
        if (name != null)
        {
            d[54] = 0; d[55] = 0; d[56] = 0; d[57] = 0xFC; d[58] = 0;
            for (int i = 0; i < 13; i++) d[59 + i] = i < name.Length ? (byte)name[i] : (byte)' ';
        }
        return d;
    }

    [Fact]
    public void Parses_manufacturer_product_and_name()
    {
        var e = Edid.Parse(Block("Test Monitor\n  "));
        Assert.NotNull(e);
        Assert.Equal("DEC", e!.Mfg);
        Assert.Equal("4660", e.Code);
        Assert.Equal("Test Monitor", e.Name);
    }

    [Fact]
    public void Name_is_empty_without_FC_descriptor()
    {
        var e = Edid.Parse(Block());
        Assert.NotNull(e);
        Assert.Equal("", e!.Name);
    }

    [Fact]
    public void Rejects_missing_or_short_blocks()
    {
        Assert.Null(Edid.Parse(null));
        Assert.Null(Edid.Parse(Array.Empty<byte>()));
        Assert.Null(Edid.Parse(new byte[127]));
    }

    [Fact]
    public void Rejects_zeroed_block()
        => Assert.Null(Edid.Parse(new byte[128]));

    [Fact]
    public void Rejects_bad_header()
    {
        var d = Block();
        d[1] = 0x00;
        Assert.Null(Edid.Parse(d));
    }

    [Fact]
    public void Rejects_unknown_manufacturer()
        => Assert.Null(Edid.Parse(Block(mfg: 0x0000)));
}
