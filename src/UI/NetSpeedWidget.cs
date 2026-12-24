using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ModernShell.Core;

namespace ModernShell.UI;

/// <summary>通信速度の色（受信はアクセント色、送信は緑）。</summary>
internal static class NetSpeedColors
{
    public static readonly Color Up = Color.FromRgb(0x4F, 0xD1, 0xA5);
    public static Color Down => (Theme.Current.AccentBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0x8C, 0x9E, 0xFF);
    public const string DownGlyph = "";
    public const string UpGlyph = "";
}

/// <summary>バーの通信速度のカード: 受信・送信それぞれの円（直近の最大に対する割合）と、いまの速さ。クリックで直近 30 秒の推移。</summary>
public sealed class NetSpeedBarWidget : BarWidget
{
    public override string Id => "netspeed";
    private Ring? _downRing, _upRing;

    private MetricCell? _downCell, _upCell;
    private TextBlock? _sharedUnit;

    /// <summary>リング以外の見た目。受信・送信のセルを並べる（ダウンロードだけのスパークラインもある）。</summary>
    private FrameworkElement BuildStyled(NetSpeedStyle style)
    {
        var downSpec = new MetricSpec(L.T("受信"), NetSpeedColors.DownGlyph, NetSpeedColors.Down, false);
        var upSpec = new MetricSpec(L.T("送信"), NetSpeedColors.UpGlyph, NetSpeedColors.Up, false);
        // 文字ラベルの形（テキスト・タイル）は、矢印を使わない
        if (style is NetSpeedStyle.Text or NetSpeedStyle.Tile) { downSpec = downSpec with { Glyph = null }; upSpec = upSpec with { Glyph = null }; }
        MetricCell Make(MetricSpec sp) => style switch
        {
            NetSpeedStyle.HBar => new HBarCell(sp),
            NetSpeedStyle.Sparkline => new SparkCell(sp, NetSpeed.Capacity),
            NetSpeedStyle.VBar => new VBarCell(sp, false),
            NetSpeedStyle.Tile => new TileCell(sp),
            NetSpeedStyle.Text => new LabelValueCell(sp),
            NetSpeedStyle.Compact => new TextCell(sp, false, false, false),
            _ => new TextCell(sp, true, true, false), // TwoLine
        };
        _downCell = Make(downSpec);
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
        panel.Orientation = _downCell.Stacked ? Orientation.Vertical : Orientation.Horizontal;
        panel.Children.Add(_downCell.Root);
        if (style != NetSpeedStyle.Sparkline) // スパークラインは受信だけ
        {
            _upCell = Make(upSpec);
            _upCell.Root.Margin = _downCell.Stacked ? new Thickness(0) : new Thickness(style == NetSpeedStyle.Tile ? 6 : style == NetSpeedStyle.Text ? 8 : 12, 0, 0, 0);
            panel.Children.Add(_upCell.Root);
        }
        if (style is NetSpeedStyle.Compact or NetSpeedStyle.Text)
        {
            _sharedUnit = UiKit.Label("Mb/s", 10, T.TextSecondary);
            _sharedUnit.TextTrimming = TextTrimming.None;
            var unitBox = MetricCell.ReserveSpeedUnit(_sharedUnit);
            unitBox.Margin = new Thickness(8, 0, 0, 0);
            unitBox.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(unitBox);
        }
        panel.Loaded += (_, _) => { NetSpeed.Updated += Apply; Apply(); };
        panel.Unloaded += (_, _) => NetSpeed.Updated -= Apply;
        PadOverride = new Thickness(0);
        return Frame(panel);
    }

    protected override FrameworkElement BuildContent()
    {
        var style = Vertical ? NetSpeedStyle.Ring : (Settings.Current ?? new Settings()).NetSpeedWidgetStyle;
        if (style != NetSpeedStyle.Ring) return BuildStyled(style);
        // 受信・送信それぞれの円。円の中に数値（単位は、ホバーのツールチップ）
        var down = new SolidColorBrush(NetSpeedColors.Down);
        var up = new SolidColorBrush(NetSpeedColors.Up);
        double size = Vertical ? 26 : 32;
        double font = Vertical ? 8 : 9;
        _downRing = new Ring(size, 3, down, Track, T.Text, font);
        _upRing = new Ring(size, 3, up, Track, T.Text, font);

        var row = new StackPanel { Orientation = Vertical ? Orientation.Vertical : Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _upRing.Margin = Vertical ? new Thickness(0, 4, 0, 0) : new Thickness(8, 0, 0, 0);
        row.Children.Add(_downRing);
        row.Children.Add(_upRing);

        // OS の通信量は 1 秒ごとの Tick で測る。結果が出るたびに表示を更新する
        row.Loaded += (_, _) => { NetSpeed.Updated += Apply; Apply(); };
        row.Unloaded += (_, _) => NetSpeed.Updated -= Apply;
        if (Vertical) return row;
        row.Margin = new Thickness(10, 0, 10, 0);
        PadOverride = new Thickness(0);
        return Frame(row);
    }

    public override void Tick(int count)
    {
        if (Card != null) NetSpeed.Sample(Card.Dispatcher);
    }

    private void Apply()
    {
        double d = NetSpeed.CurrentDown, u = NetSpeed.CurrentUp;
        // 円・バー・塗りは、直近の最大（下限 10 Mbps）に対する割合。受信と送信は同じ物差しで比べられるようにする
        double scale = Math.Max(10, Math.Max(NetSpeed.Down.DefaultIfEmpty(0).Max(), NetSpeed.Up.DefaultIfEmpty(0).Max()));
        if (_downCell != null)
        {
            var (dv0, du0) = NetSpeed.Format(d);
            var (uv0, uu0) = NetSpeed.Format(u);
            string common = _sharedUnit != null ? NetSpeed.Format(Math.Max(d, u)).unit : "";
            if (_sharedUnit != null) { dv0 = NetSpeed.FormatIn(d, common); uv0 = NetSpeed.FormatIn(u, common); _sharedUnit.Text = common; }
            _downCell.Set(new MetricSample { Pct = d / scale * 100, Hist = NetSpeed.Down, HistMax = Math.Max(1, NetSpeed.Down.DefaultIfEmpty(0).Max()), Value = dv0, Unit = du0 });
            _upCell?.Set(new MetricSample { Pct = u / scale * 100, Hist = NetSpeed.Up, HistMax = Math.Max(1, NetSpeed.Up.DefaultIfEmpty(0).Max()), Value = uv0, Unit = uu0 });
            if (Card != null) Card.ToolTip = $"↓ {dv0} {_sharedUnit?.Text ?? du0}   ↑ {uv0} {_sharedUnit?.Text ?? uu0}";
            return;
        }
        if (_downRing == null || _upRing == null) return;
        // 円の中は数字だけ。2 つの単位は大きいほうに揃える（単位は、ツールチップに出す）
        string unit = NetSpeed.Format(Math.Max(d, u)).unit;
        string dv = NetSpeed.FormatIn(d, unit), uv = NetSpeed.FormatIn(u, unit);
        _downRing.Set(d / scale * 100, dv);
        _upRing.Set(u / scale * 100, uv);
        if (Card != null) Card.ToolTip = $"↓ {dv} {unit}   ↑ {uv} {unit}";
    }

    public override FrameworkElement? BuildDetailsView() => new NetSpeedDetailsView();

    public override IEnumerable<MenuItemSpec> ExtraMenu() => new[]
    {
        WidgetSettingsMenu.Choice("", L.T("表示の形"), (Settings.Current ?? new Settings()).NetSpeedWidgetStyle, new[]
        {
            (NetSpeedStyle.Ring, L.T("リング")), (NetSpeedStyle.HBar, L.T("横バー")), (NetSpeedStyle.VBar, L.T("縦バー")),
            (NetSpeedStyle.Sparkline, L.T("スパークライン（ダウンロード）")), (NetSpeedStyle.Tile, L.T("塗りつぶしタイル")), (NetSpeedStyle.Text, L.T("テキストのみ（受信・送信ラベル）")),
            (NetSpeedStyle.TwoLine, L.T("矢印と数値（2段）")), (NetSpeedStyle.Compact, L.T("1行コンパクト")),
        }, (c, v) => c.NetSpeedWidgetStyle = v),
        MenuItemSpec.Separator,
        new MenuItemSpec("", L.T("ネットワークとインターネットの設定"), () => Launcher.Open("ms-settings:network")),
    };
}

// ---------------------------------------------------------------------------

/// <summary>通信速度のポップアップ（タスク マネージャーの「パフォーマンス > イーサネット/Wi-Fi」準拠）。</summary>
internal sealed class NetSpeedDetailsView : Border
{
    private static readonly Color NetColor = Color.FromRgb(0xD1, 0x5A, 0x92);
    private readonly Theme _t = Theme.Current;
    private readonly TextBlock _title, _desc, _sendVal, _recvVal, _adapterVal, _typeVal, _ipv4Val, _ipv6Val;
    private readonly PerfGraph _graph;
    private bool _busy;
    private int _n;

    public NetSpeedDetailsView()
    {
        Width = 390;
        Padding = new Thickness(16, 14, 16, 12);
        System.Windows.Documents.TextElement.SetForeground(this, _t.Text);

        var body = new StackPanel();
        Child = body;

        _title = UiKit.Label(L.T("イーサネット"), 16, _t.Text, FontWeights.SemiBold);
        _desc = UiKit.Label("", 11, _t.TextSecondary);
        _desc.MaxWidth = 240;
        _desc.HorizontalAlignment = HorizontalAlignment.Right;
        _desc.VerticalAlignment = VerticalAlignment.Center;
        var head = new Grid { Margin = new Thickness(2, 0, 2, 10) };
        head.Children.Add(_title);
        head.Children.Add(_desc);
        body.Children.Add(head);

        _graph = new PerfGraph(_t, L.T("スループット"), "5 Mbps", NetColor, height: 100, capacity: NetSpeed.Capacity);
        body.Children.Add(_graph.Card);

        var details = new Grid { Margin = new Thickness(2, 12, 2, 0) };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.85, GridUnitType.Star) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });

        var left = new StackPanel();
        _sendVal = PerfViewKit.MakeBigMetric(_t, left, L.T("送信"), "0 Kbps", NetColor, dashed: true);
        _recvVal = PerfViewKit.MakeBigMetric(_t, left, L.T("受信"), "0 Kbps", NetColor, dashed: false);
        _recvVal.Margin = new Thickness(0, 1, 0, 0);
        details.Children.Add(left);

        var right = new StackPanel();
        _adapterVal = PerfViewKit.KvRow(_t, right, L.T("アダプター名"), "—");
        _typeVal = PerfViewKit.KvRow(_t, right, L.T("接続の種類"), "—");
        _ipv4Val = PerfViewKit.KvRow(_t, right, L.T("IPv4 アドレス"), "—");
        _ipv6Val = PerfViewKit.KvRow(_t, right, L.T("IPv6 アドレス"), "—");
        Grid.SetColumn(right, 2);
        details.Children.Add(right);
        body.Children.Add(details);

        body.Children.Add(PopupKit.FooterLink("", L.T("ネットワークの詳細を開く"), () => Launcher.Open("ms-settings:network-status"), new Thickness(0, 8, 0, 0)));

        Loaded += (_, _) => { NetSpeed.Updated += Refresh; Refresh(); _ = RefreshLinkAsync(); };
        Unloaded += (_, _) => NetSpeed.Updated -= Refresh;
        Refresh();
    }

    private void Refresh()
    {
        double down = NetSpeed.CurrentDown, up = NetSpeed.CurrentUp;
        var (dv, du) = NetSpeed.Format(down);
        var (uv, uu) = NetSpeed.Format(up);
        _recvVal.Text = $"{dv} {du.Replace("/s", "ps")}";
        _sendVal.Text = $"{uv} {uu.Replace("/s", "ps")}";

        double peak = Math.Max(0.5, Math.Max(NetSpeed.Down.DefaultIfEmpty(0).Max(), NetSpeed.Up.DefaultIfEmpty(0).Max()));
        double scale = peak <= 1 ? 1 : peak <= 5 ? 5 : peak <= 10 ? 10 : peak <= 50 ? 50 : peak <= 100 ? 100 : Math.Ceiling(peak / 100) * 100;
        _graph.Set(NetSpeed.Down, scale, NetSpeed.Up, $"{scale:0} Mbps");

        if (++_n % 5 == 0) _ = RefreshLinkAsync();
    }

    private async System.Threading.Tasks.Task RefreshLinkAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var info = await System.Threading.Tasks.Task.Run(PerfDevices.GetActiveNetworkAdapter);
            _title.Text = info.ConnectionType;
            _desc.Text = info.Description;
            _adapterVal.Text = info.AdapterName;
            _typeVal.Text = info.ConnectionType;
            _ipv4Val.Text = info.IPv4;
            _ipv6Val.Text = info.IPv6;
        }
        catch (Exception ex) { Log.Error("netspeed details", ex); }
        finally { _busy = false; }
    }
}
