using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using ModernShell.Core;
using ModernShell.UI;
using Xunit;

namespace ModernShell.Tests;

/// <summary>画面に出さずに、部品を作って大きさや状態を確かめる。</summary>
public class MetricWidthTests
{
    /// <summary>値を順に入れたときの、セルの幅（重複を除く）。</summary>
    private static List<double> Widths(Func<MetricCell> create, IEnumerable<(string value, string unit)> samples, string? font = null)
    {
        var widths = new List<double>();
        TestEnvironment.OnUiThread(() =>
        {
            foreach (var (value, unit) in samples)
            {
                // 画面に出していない部品は、一度測ると結果が使い回されるので、値ごとに作り直して測る
                var cell = create();
                if (font != null) System.Windows.Documents.TextElement.SetFontFamily(cell.Root, new FontFamily(font));
                cell.Set(new MetricSample { Pct = 50, Value = value, Unit = unit });
                cell.Root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widths.Add(Math.Round(cell.Root.DesiredSize.Width, 2));
            }
        });
        return widths.Distinct().ToList();
    }

    private static readonly (string, string)[] Percentages = new[] { "0", "5", "11", "55", "99", "100" }.Select(v => (v, "%")).ToArray();

    /// <summary>通信速度の表示で出る形（<see cref="NetSpeed.Format"/> の結果）。</summary>
    private static (string, string)[] Speeds() =>
        new[] { 0, 0.005, 0.5, 0.888, 0.9996, 1, 8.88, 9.94, 12.4, 88.8, 99.9, 99.96, 100, 555.5, 888, 999.4, 999.6, 1000, 2345, 8880, 9996, 25000, 88800 }
            .Select(m => NetSpeed.Format(m)).ToArray();

    /// <summary>標準のフォントと、数字の幅がそろっていないことがあるフォント。</summary>
    public static IEnumerable<object?[]> Fonts => new[] { null, "Segoe UI Variable Text", "Yu Gothic UI", "Meiryo", "Georgia", "Candara" }.Select(f => new object?[] { f });

    private static MetricSpec Cpu => new("CPU", null, Colors.SteelBlue, true);
    private static MetricSpec Down => new("受信", "", Colors.SteelBlue, false);

    /// <summary>幅の測り方が働いていること（桁数に合わせて幅が変わる形では、違う幅になる）。</summary>
    [Fact]
    public void Measurement_SeesWidthChanges() => Assert.True(Widths(() => new TextCell(Cpu, true, false, true), Percentages).Count > 1);

    [Theory]
    [MemberData(nameof(Fonts))]
    public void SystemTextOnly_KeepsWidth(string? font) => Assert.Single(Widths(() => new TextCell(Cpu, true, false, true, percent: true), Percentages, font));

    [Theory]
    [MemberData(nameof(Fonts))]
    public void SystemVerticalBar_KeepsWidth(string? font) => Assert.Single(Widths(() => new VBarCell(Cpu, true), Percentages, font));

    [Theory]
    [MemberData(nameof(Fonts))]
    public void NetSpeedVerticalBar_KeepsWidth(string? font) => Assert.Single(Widths(() => new VBarCell(Down, false), Speeds(), font));

    [Theory]
    [MemberData(nameof(Fonts))]
    public void NetSpeedTextOnly_KeepsWidth(string? font) => Assert.Single(Widths(() => new LabelValueCell(Down), Speeds(), font));

    [Theory]
    [MemberData(nameof(Fonts))]
    public void NetSpeedSharedUnit_KeepsWidth(string? font)
    {
        var widths = new List<double>();
        TestEnvironment.OnUiThread(() =>
        {
            foreach (var unit in new[] { "Kb/s", "Mb/s", "Gb/s" })
            {
                var box = MetricCell.ReserveSpeedUnit(UiKit.Label(unit, 10));
                if (font != null) System.Windows.Documents.TextElement.SetFontFamily(box, new FontFamily(font));
                box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widths.Add(Math.Round(box.DesiredSize.Width, 2));
            }
        });
        Assert.Single(widths.Distinct());
    }
}

public class AccessibilityTests
{
    [Fact]
    public void Tile_IsAButton_NamedByItsTextWithoutIconCharacters() => TestEnvironment.OnUiThread(() =>
    {
        var tile = new Tile { Child = UiKit.Row(UiKit.Glyph(""), UiKit.Label("設定")) };
        var peer = UIElementAutomationPeer.CreatePeerForElement(tile);
        Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType());
        Assert.Equal("設定", peer.GetName());
        Assert.IsAssignableFrom<IInvokeProvider>(peer.GetPattern(PatternInterface.Invoke));
    });

    [Fact]
    public void Tile_NamePrefersExplicitName_ThenLabelAndToolTip() => TestEnvironment.OnUiThread(() =>
    {
        var icon = new Tile { Child = UiKit.Glyph(""), ToolTip = "電源" };
        Assert.Equal("電源", UIElementAutomationPeer.CreatePeerForElement(icon).GetName());

        var widget = new Tile { AccessibleLabel = "時計", Child = new Border { Child = UiKit.Label("12:34") } };
        Assert.Equal("時計 12:34", UIElementAutomationPeer.CreatePeerForElement(widget).GetName());

        var named = new Tile { Child = UiKit.Glyph(""), ToolTip = "x" };
        AutomationProperties.SetName(named, "メモ帳");
        Assert.Equal("メモ帳", UIElementAutomationPeer.CreatePeerForElement(named).GetName());
    });

    [Fact]
    public void ToggleSwitch_ReportsItsState() => TestEnvironment.OnUiThread(() =>
    {
        var sw = new ToggleSwitch(true);
        AutomationProperties.SetName(sw, "アニメーション");
        var peer = UIElementAutomationPeer.CreatePeerForElement(sw);
        Assert.Equal("アニメーション", peer.GetName());
        var toggle = Assert.IsAssignableFrom<IToggleProvider>(peer.GetPattern(PatternInterface.Toggle));
        Assert.Equal(ToggleState.On, toggle.ToggleState);
        sw.Flip();
        Assert.Equal(ToggleState.Off, toggle.ToggleState);
    });
}

public class SystemPreferenceTests
{
    [Fact]
    public void AnimationsOffInWindows_MakesEveryDurationZero()
    {
        try
        {
            Anim.SystemEnabledOverride = false;
            Assert.Equal(0, Anim.Factor);
            Assert.Equal(TimeSpan.Zero, Anim.Ms(220));
            Assert.Equal(TimeSpan.Zero, Anim.Fixed(140));
            Anim.SystemEnabledOverride = true;
            Assert.True(Anim.Ms(220) > TimeSpan.Zero);
            Assert.Equal(TimeSpan.FromMilliseconds(140), Anim.Fixed(140));
        }
        finally { Anim.SystemEnabledOverride = null; }
    }

    [Fact]
    public void HighContrast_UsesSystemColors_AndSolidBackgrounds() => TestEnvironment.OnUiThread(() =>
    {
        var s = new Settings { TaskbarTint = BarTintMode.Custom, TaskbarCustomColor = "#FF0000" };
        try
        {
            Theme.HighContrastOverride = new Theme.SystemPalette(Colors.Black, Colors.Yellow, Colors.Cyan, Colors.Black);
            Theme.Apply(s);
            var t = Theme.Current;
            Assert.True(t.IsHighContrast);
            Assert.True(t.IsDark);
            Assert.Equal(Colors.Yellow, ((SolidColorBrush)t.Text).Color);
            Assert.Equal(Colors.Yellow, ((SolidColorBrush)t.TextSecondary).Color);
            Assert.Equal(Colors.Black, ((SolidColorBrush)t.SolidBackground).Color);
            Assert.Null(SurfacePaint.TaskbarTintColor(s));
            // 透過を指定しても、単色の背景になる
            var painted = SurfacePaint.Wrap(new Border(), SurfaceStyle.Blur, 20, new CornerRadius(0));
            Assert.Null(painted.Blur);
        }
        finally
        {
            Theme.HighContrastOverride = null;
            Theme.Apply(new Settings());
        }
    });
}
