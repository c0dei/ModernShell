using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModernShell.Core;
using ModernShell.UI;
using Xunit;

namespace ModernShell.Tests;

public class LogTests
{
    private readonly string _dir = TestEnvironment.FreshDirectory();
    private string Text => File.Exists(Path.Combine(_dir, "modernshell.log")) ? File.ReadAllText(Path.Combine(_dir, "modernshell.log")) : "";

    [Fact]
    public void ErrorsAndWarnings_AreAlwaysWritten_DetailsOnlyWithDebugLog()
    {
        var s = Settings.Load();
        s.DebugLog = false;
        Log.Info("detail-off");
        Log.Warn("warn-off");
        Log.Error("error-off", new InvalidOperationException("boom"));
        s.DebugLog = true;
        Log.Info("detail-on");

        Assert.DoesNotContain("detail-off", Text);
        Assert.Contains("warn-off", Text);
        Assert.Contains("error-off", Text);
        Assert.Contains("detail-on", Text);
    }

    [Fact]
    public void RepeatedError_IsWrittenOnce()
    {
        for (int i = 0; i < 50; i++) Log.Error("repeat-" + _dir, new InvalidOperationException("again"));
        Assert.Single(Text.Split('\n'), l => l.Contains("repeat-"));
    }
}

public class UpdateCheckTests
{
    [Theory]
    [InlineData("v1.4.0", 1, 4, 0)]
    [InlineData("1.0.1", 1, 0, 1)]
    [InlineData("V2.1", 2, 1, 0)]
    [InlineData("1.3.0-ci.12", 1, 3, 0)]
    public void ParsesTags(string tag, int major, int minor, int build) =>
        Assert.Equal(new Version(major, minor, build), UpdateCheck.ParseVersion(tag));

    [Theory]
    [InlineData("latest")]
    [InlineData("")]
    [InlineData("v")]
    public void IgnoresOtherTags(string tag) => Assert.Null(UpdateCheck.ParseVersion(tag));

    [Fact]
    public void ReadsLatestRelease_AndBuildsItsOwnUrl()
    {
        var r = UpdateCheck.ParseLatest("{\"tag_name\":\"v9.0.0\",\"html_url\":\"file:///c:/evil.exe\"}");
        Assert.NotNull(r);
        Assert.Equal("https://github.com/c0dei/ModernShell/releases/tag/v9.0.0", r!.Url);
        Assert.True(r.Version > UpdateCheck.CurrentVersion);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"tag_name\":5}")]
    [InlineData("[]")]
    public void BadResponse_IsIgnored(string json) => Assert.Null(UpdateCheck.ParseLatest(json));
}

public class WinNumberTests
{
    [Theory]
    [InlineData(0x31u, 0)]
    [InlineData(0x39u, 8)]
    [InlineData(0x30u, 9)]
    public void DigitKeys_MapToButtons(uint vk, int index) => Assert.Equal(index, WinNumber.IndexOf(vk));

    [Theory]
    [InlineData(0x41u)] // A
    [InlineData(0x61u)] // テンキーの 1
    public void OtherKeys_AreIgnored(uint vk) => Assert.Null(WinNumber.IndexOf(vk));

    [Fact]
    public void Modifiers_SelectTheAction()
    {
        Assert.Equal(WinNumberAction.Activate, WinNumber.Classify(false, false, false));
        Assert.Equal(WinNumberAction.NewInstance, WinNumber.Classify(false, true, false));
        Assert.Equal(WinNumberAction.AdminInstance, WinNumber.Classify(true, true, false));
        Assert.Equal(WinNumberAction.LastActive, WinNumber.Classify(true, false, false));
        Assert.Equal(WinNumberAction.JumpList, WinNumber.Classify(false, false, true));
        Assert.Null(WinNumber.Classify(true, false, true));
    }
}

public class NetSpeedFormatTests
{
    [Theory]
    [InlineData(0, "0", "Kb/s")]
    [InlineData(0.5, "500", "Kb/s")]
    [InlineData(0.9996, "1.0", "Mb/s")]   // "1000 Kb/s" にしない
    [InlineData(12.4, "12.4", "Mb/s")]
    [InlineData(99.96, "100", "Mb/s")]    // "100.0" にしない
    [InlineData(999.4, "999", "Mb/s")]
    [InlineData(999.6, "1.00", "Gb/s")]   // "1000 Mb/s" にしない
    [InlineData(9996, "10.0", "Gb/s")]    // "10.00" にしない
    public void NeverGrowsAnExtraDigit(double mbps, string value, string unit)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            Assert.Equal((value, unit), NetSpeed.Format(mbps));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }
}

public class SearchRankTests
{
    private static List<string> Rank(string query, params string[] names) =>
        StartMenuWindow.Rank(names.Select(n => new AppEntry { Id = n, Name = n }), query).Select(a => a.Name).ToList();

    [Fact]
    public void PrefixBeforeWordStartBeforeSubstringBeforeInitials() =>
        Assert.Equal(new[] { "Code", "Visual Code", "Unicode", "Cool Open Desktop Editor" },
            Rank("code", "Unicode", "Cool Open Desktop Editor", "Visual Code", "Code", "Paint"));

    [Theory]
    [InlineData("ja-JP")]
    [InlineData("en-US")] // 英語版の Windows でも、同じように見つかる
    public void IgnoresKanaTypeAndWidth(string culture)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
            Assert.Equal(new[] { "メモ帳" }, Rank("めも", "メモ帳", "電卓"));
            Assert.Equal(new[] { "Excel" }, Rank("ｅｘ", "Excel", "Word"));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void EmptyQuery_FindsNothing() => Assert.Empty(Rank("  ", "Excel"));
}

public class ToastPayloadTests
{
    [Fact]
    public void ReadsLaunchArguments()
    {
        var t = ToastPayload.Parse("<toast launch=\"ms-settings:network\" activationType=\"protocol\"><visual/></toast>");
        Assert.NotNull(t);
        Assert.Equal("ms-settings:network", t!.Launch);
        Assert.True(t.IsProtocol);
    }

    [Fact]
    public void ActivationTypeDefaultsToForeground() => Assert.Equal("foreground", ToastPayload.Parse("<toast launch=\"a=1\"/>")!.ActivationType);

    [Fact]
    public void WithoutLaunch_IsNull() => Assert.Null(ToastPayload.Parse("<toast/>"));
}
