using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ModernShell.Core;
using Forms = System.Windows.Forms;

namespace ModernShell.UI;

/// <summary>バーのウィジェットの一覧（設定画面の選択と、バーへの追加に使う）。</summary>
public sealed record BarWidgetInfo(string Id, string Category, string Title, string Description, Func<BarWidget> Create);

public static class BarWidgetCatalog
{
    public static readonly IReadOnlyList<BarWidgetInfo> All = new[]
    {
        new BarWidgetInfo("search", "生産性", "検索", "クリックで検索を開きます（もう一度押すと閉じます）。「開くスタート メニュー」が ModernShell のときはスタート メニューの検索ボックス、Windows 標準のときは Windows の検索です", () => new SearchBarWidget()),
        new BarWidgetInfo("everything", "生産性", "Everything", "クリックで Everything のウィンドウを開きます（もう一度押すと閉じます）。Everything が入っている PC で使えます", () => new EverythingBarWidget()),
        new BarWidgetInfo("cpu", "システム", "CPU", "CPU の使用率を表示します。クリックでタスク マネージャー風の CPU 詳細", () => new CpuBarWidget()),
        new BarWidgetInfo("memory", "システム", "メモリ", "メモリの使用率を表示します。クリックでタスク マネージャー風のメモリ詳細", () => new MemoryBarWidget()),
        new BarWidgetInfo("disk", "システム", "ディスク", "ディスクのアクティブな時間を表示します。クリックでタスク マネージャー風のディスク詳細（複数ディスク切り替え対応）", () => new DiskBarWidget()),
        new BarWidgetInfo("gpu", "システム", "GPU", "GPU の使用率を表示します。クリックでタスク マネージャー風の GPU 詳細", () => new GpuBarWidget()),
        new BarWidgetInfo("network", "システム", "ネットワーク", "つないでいる Wi-Fi・有線の名前と電波の強さ。クリックで Wi-Fi のオン/オフ・近くのネットワークへの接続・切断", () => new NetworkBarWidget()),
        new BarWidgetInfo("netspeed", "システム", "通信速度", "ダウンロード・アップロードの今の速さを円グラフで表示します。クリックで直近 30 秒の推移", () => new NetSpeedBarWidget()),
        new BarWidgetInfo("volume", "メディア", "音量", "今の音量。ホイールで音量を変え、クリックで出力デバイスの切り替え・アプリごとの音量", () => new VolumeBarWidget()),
        new BarWidgetInfo("mic", "メディア", "マイク", "マイクのミュート状態を表示し、クリックでオン／オフを切り替えます", () => new MicBarWidget()),
        new BarWidgetInfo("tray", "システム", "トレイアイコン", "アプリが置くアイコン（「^」の一覧と、常に表示するアイコン）。オフにするとトレイアイコンは表示されません。ドラッグで常に表示/しまうを切り替え、「^」の右クリックで表示するアイコンを選べます", () => new TrayBarWidget()),
        new BarWidgetInfo("quicksettings", "システム", "クイック設定", "ネットワーク（Wi-Fi・有線・機内モード）・Bluetooth・音量をひとつにまとめた表示。クリックで Windows のクイック設定、ホイールで音量", () => new QuickSettingsBarWidget()),
        new BarWidgetInfo("ime", "システム", "IME（日本語入力）", "日本語入力の状態（あ / A など）を表示します。オンにすると、バー標準の IME 表示の代わりになります。クリックで入力モード（ひらがな・カタカナ・英数）", () => new ImeBarWidget()),
        new BarWidgetInfo("taskview", "システム", "タスク ビュー", "今の仮想デスクトップの位置を表示します（アイコンのみ・ドット・番号チップ）。クリックでタスク ビュー、カーソルを置くと仮想デスクトップの一覧。右クリックで表示の形を選べます", () => new TaskViewBarWidget()),
        new BarWidgetInfo("notification", "システム", "通知", "ベルのアイコンと通知の数。クリックでアプリの通知ポップアップ（通知の一覧・応答不可の切り替え・Windows の通知設定）か Windows の通知センターを開きます", () => new NotificationBarWidget()),
        new BarWidgetInfo("battery","システム", "バッテリー", "バッテリー残量と充電中の表示（バッテリーの無い PC では表示されません）", () => new BatteryBarWidget()),
        new BarWidgetInfo("nowplaying", "メディア", "再生中の曲", "再生中の曲名とアーティスト。クリックでジャケット・シークバー・操作ボタン、右クリックで前後の曲へ", () => new NowPlayingBarWidget()),
        new BarWidgetInfo("weather", "天気", "天気", "今の天気（温度・天気）。クリックで時間ごと・週間の予報を表示。設定の天気の地点と更新間隔を使います", () => new WeatherBarWidget()),
        new BarWidgetInfo("calendar", "生産性", "カレンダー", "今日の日付と次の予定。クリックで月のカレンダーと、選んだ日の予定（追加・削除できます）", () => new CalendarBarWidget()),
        new BarWidgetInfo("clock", "生産性", "時計", "時刻と日付をカードで表示します。オンにすると、バー標準の時計の代わりになります。クリックで通知センター", () => new ClockBarWidget()),
        new BarWidgetInfo("pomodoro", "生産性", "ポモドーロ", "25 分の集中と 5 分の休憩を繰り返すタイマー。クリックで開始/一時停止", () => new PomodoroBarWidget()),
    };

    /// <summary>並べ方を整えるパーツ（何個でも置ける。ID は "divider:xxxx" / "spacer:xxxx"）。</summary>
    public static readonly IReadOnlyList<BarWidgetInfo> Parts = new[]
    {
        new BarWidgetInfo("divider", "パーツ", "区切り線", "グループのあいだの細い線", () => new DividerBarPart()),
        new BarWidgetInfo("spacer", "パーツ", "スペース", "ウィジェットのあいだの空き", () => new SpacerBarPart()),
    };

    public static bool IsPart(string id) => id.StartsWith("divider:", StringComparison.Ordinal) || id.StartsWith("spacer:", StringComparison.Ordinal);

    /// <summary>新しいパーツの ID（kind は "divider" か "spacer"）。</summary>
    public static string NewPartId(string kind) => kind + ":" + Guid.NewGuid().ToString("N")[..6];

    public static BarWidgetInfo? Find(string id)
    {
        int i = id.IndexOf(':');
        var key = i < 0 ? id : id[..i];
        return All.Concat(Parts).FirstOrDefault(w => w.Id == key);
    }
}

/// <summary>タスクバーに並ぶウィジェットのカード 1 枚。</summary>
public abstract class BarWidget
{
    public abstract string Id { get; }
    /// <summary>区切り線・スペースなどのパーツか（余白を付けない）。</summary>
    protected virtual bool IsPart => false;
    protected Theme T => Theme.Current;
    protected bool Vertical { get; private set; }
    protected double TileH { get; private set; }
    /// <summary>カードの余白を、ウィジェット側で決めたいとき（<see cref="BuildContent"/> の中で入れる）。</summary>
    protected Thickness? PadOverride { get; set; }
    internal void SetPadding(Thickness t) => PadOverride = t;
    /// <summary>この場所のマウス操作を、ウィジェット自身（入力欄など）が扱うか。true なら、クリック・ドラッグの処理をしない。</summary>
    public virtual bool OwnsMouse(DependencyObject source) => false;

    /// <summary>カードを作る。縦のバーでは幅が狭いので、小さな表示にする。</summary>
    public FrameworkElement Build(bool vertical, double tileH)
    {
        Vertical = vertical;
        TileH = tileH;
        var inner = BuildContent();
        var card = new Border
        {
            Background = Brushes.Transparent, CornerRadius = T.Corner(6), Child = inner,
            Padding = IsPart ? new Thickness(0) : PadOverride ?? (vertical ? new Thickness(0, 4, 0, 4) : new Thickness(tileH < 30 ? 6 : 8, 0, tileH < 30 ? 6 : 8, 0)),
        };
        if (vertical) card.Width = tileH; else card.Height = tileH;
        Card = card;
        return card;
    }

    public FrameworkElement? Card { get; private set; }
    /// <summary>半透明の背景のカード（<see cref="Frame"/>）を使っているか。使っていれば、右クリックで背景をオン/オフできる。</summary>
    public bool HasFrame { get; private set; }

    /// <summary>薄い地と縁のある角丸のカード。背景をオフにしたウィジェットは、地も縁も透明にする（大きさは変えない）。</summary>
    internal Border Frame(UIElement child)
    {
        HasFrame = true;
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = T.Corner(6), Child = child };
        PaintFrame(frame, Settings.Current?.HasWidgetBackground(Id) != false);
        return frame;
    }

    internal static void PaintFrame(Border frame, bool background)
    {
        frame.Background = background ? Theme.Current.CardFill : Brushes.Transparent;
        frame.BorderBrush = background ? Theme.Current.ControlBorder : Brushes.Transparent;
    }

    /// <summary>バーに置いたときの外側のボタン（隠すときは、余白ごと隠す）。</summary>
    public FrameworkElement? Outer { get; set; }

    protected abstract FrameworkElement BuildContent();

    /// <summary>1 秒ごとに呼ばれる。</summary>
    public virtual void Tick(int count) { }

    /// <summary>クリックしたときの詳細（メニュー形式）。</summary>
    public virtual IEnumerable<MenuItemSpec> Details() => Enumerable.Empty<MenuItemSpec>();

    /// <summary>クリックで開く、凝った詳細（メニューでは足りないとき）。null ならメニュー形式の <see cref="Details"/> を使う。</summary>
    public virtual FrameworkElement? BuildDetailsView() => null;

    /// <summary>左クリック。既定は詳細を出す。true を返したら処理済み（詳細は出さない）。</summary>
    public virtual bool OnClick() => false;

    /// <summary>左クリックで Windows のパネル（通知センター・クイック設定）を開くか。開く間は、バーのウィジェットの枠を強調する。</summary>
    public virtual bool OpensSystemPanel => false;

    /// <summary>右クリックのメニューに足す項目。</summary>
    public virtual IEnumerable<MenuItemSpec> ExtraMenu() => Enumerable.Empty<MenuItemSpec>();

    protected void SetVisible(bool visible)
    {
        var el = Outer ?? Card;
        if (el != null) el.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- 部品 ----

    /// <summary>円グラフ（0–100）。</summary>
    internal sealed class Ring : Grid
    {
        private readonly Path _arc = new();
        private readonly TextBlock _label;
        private readonly double _size, _thickness;

        public Ring(double size, double thickness, Brush fg, Brush track, Brush textBrush, double fontSize)
        {
            _size = size; _thickness = thickness;
            Width = Height = size;
            Children.Add(new Ellipse { Stroke = track, StrokeThickness = thickness, Width = size - thickness, Height = size - thickness });
            _arc.Stroke = fg;
            _arc.StrokeThickness = thickness;
            _arc.StrokeStartLineCap = _arc.StrokeEndLineCap = PenLineCap.Round;
            Children.Add(_arc);
            _label = new TextBlock
            {
                FontSize = fontSize, Foreground = textBrush, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            Children.Add(_label);
        }

        public void SetColor(Brush fg) => _arc.Stroke = fg;

        public void Set(double percent, string text)
        {
            percent = Math.Clamp(percent, 0, 100);
            _label.Text = text;
            double r = (_size - _thickness) / 2, c = _size / 2;
            if (percent <= 0.1) { _arc.Data = Geometry.Empty; return; }
            double angle = Math.Min(359.9, percent / 100.0 * 360.0) * Math.PI / 180.0;
            var start = new Point(c, c - r);
            var end = new Point(c + r * Math.Sin(angle), c - r * Math.Cos(angle));
            var fig = new PathFigure { StartPoint = start, IsClosed = false };
            fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, angle > Math.PI, SweepDirection.Clockwise, true));
            _arc.Data = new PathGeometry(new[] { fig });
        }
    }

    protected Brush Track => new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));
}

// ---------------------------------------------------------------------------

/// <summary>
/// トレイアイコンのウィジェット。中身（「^」と常に表示のアイコン）は、アイコンの操作の処理を持つ TaskbarController が作る。
/// ここは、一覧（設定画面・追加/削除）に載せるための目印。
/// </summary>
public sealed class TrayBarWidget : BarWidget
{
    public override string Id => "tray";
    protected override FrameworkElement BuildContent() => new Border();
}

/// <summary>単体の CPU / メモリ / ディスク / GPU ウィジェットの共通基底。</summary>
public abstract class SingleMetricBarWidget : BarWidget
{
    protected readonly SystemStats Stats = new();
    protected static readonly Brush HighBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x75));
    private Ring? _ring;
    private MetricCell? _cell;
    protected double LastPct { get; private set; }

    protected abstract string MetricLabel { get; }
    protected abstract Color BaseColor { get; }
    protected abstract IReadOnlyList<double> History { get; }
    protected abstract SystemStyle GetStyle(Settings s);
    protected abstract void SetStyle(Settings s, SystemStyle v);
    protected abstract double Sample();

    protected override FrameworkElement BuildContent()
    {
        Sample();
        var style = Vertical ? SystemStyle.Ring : GetStyle(Settings.Current ?? new Settings());
        if (style != SystemStyle.Ring)
        {
            var spec = new MetricSpec(MetricLabel, null, BaseColor, true);
            _cell = style switch
            {
                SystemStyle.HBar => new HBarCell(spec),
                SystemStyle.VBar => new VBarCell(spec, true),
                SystemStyle.Underline => new UnderlineCell(spec),
                SystemStyle.Sparkline => new SparkCell(spec, SystemHistory.Capacity),
                SystemStyle.Segments => new SegmentCell(spec),
                SystemStyle.Tile => new TileCell(spec),
                _ => new TextCell(spec, true, false, true, percent: true),
            };
            var box = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            box.Children.Add(_cell.Root);
            Tick(0);
            PadOverride = new Thickness(0);
            return Frame(box);
        }

        double size = Vertical ? 22 : 26;
        var baseBrush = new SolidColorBrush(BaseColor);
        baseBrush.Freeze();
        _ring = new Ring(size, 3, baseBrush, Track, T.Text, 9);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(_ring);
        Tick(0);
        if (Vertical) return row;
        row.Margin = new Thickness(8, 0, 8, 0);
        PadOverride = new Thickness(0);
        return Frame(row);
    }

    public override void Tick(int count)
    {
        if (_ring == null && _cell == null) return;
        LastPct = Sample();
        if (_cell != null)
        {
            _cell.Set(new MetricSample { Pct = LastPct, Hist = History, Value = $"{LastPct:0}", Unit = "%" });
            return;
        }
        _ring!.Set(LastPct, $"{LastPct:0}");
        var baseBrush = new SolidColorBrush(BaseColor);
        baseBrush.Freeze();
        _ring.SetColor(LastPct >= MetricCell.WarnPct ? HighBrush : baseBrush);
    }

    public override IEnumerable<MenuItemSpec> ExtraMenu() => new[]
    {
        WidgetSettingsMenu.Choice("", L.T("表示の形"), GetStyle(Settings.Current ?? new Settings()), new[]
        {
            (SystemStyle.Ring, L.T("リング")), (SystemStyle.HBar, L.T("横バー")), (SystemStyle.VBar, L.T("縦バー")),
            (SystemStyle.Sparkline, L.T("スパークライン")), (SystemStyle.Tile, L.T("塗りつぶしタイル")), (SystemStyle.Text, L.T("テキストのみ")),
            (SystemStyle.Underline, L.T("下線バー")), (SystemStyle.Segments, L.T("セグメントバー")),
        }, SetStyle),
        MenuItemSpec.Separator,
    };
}

public sealed class CpuBarWidget : SingleMetricBarWidget
{
    public override string Id => "cpu";
    protected override string MetricLabel => "CPU";
    protected override Color BaseColor => (T.AccentBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0x8C, 0x9E, 0xFF);
    protected override IReadOnlyList<double> History => SystemHistory.Cpu;
    protected override SystemStyle GetStyle(Settings s) => s.CpuWidgetStyle;
    protected override void SetStyle(Settings s, SystemStyle v) => s.CpuWidgetStyle = v;
    protected override double Sample() { double v = Stats.CpuPercent(); SystemHistory.PushCpu(v); return v; }
    public override FrameworkElement? BuildDetailsView() => new CpuDetailsView();
}

public sealed class MemoryBarWidget : SingleMetricBarWidget
{
    public override string Id => "memory";
    protected override string MetricLabel => "MEM";
    protected override Color BaseColor => Color.FromRgb(0x2E, 0xB8, 0x72);
    protected override IReadOnlyList<double> History => SystemHistory.Mem;
    protected override SystemStyle GetStyle(Settings s) => s.MemoryWidgetStyle;
    protected override void SetStyle(Settings s, SystemStyle v) => s.MemoryWidgetStyle = v;
    protected override double Sample() { var (p, _, _) = Stats.Memory(); SystemHistory.PushMem(p); return p; }
    public override FrameworkElement? BuildDetailsView() => new MemoryDetailsView();
}

public sealed class DiskBarWidget : SingleMetricBarWidget
{
    private static int _sampling;
    public override string Id => "disk";
    protected override string MetricLabel => "DISK";
    protected override Color BaseColor => Color.FromRgb(0x6A, 0xB0, 0x4C);
    protected override SystemStyle GetStyle(Settings s) => s.DiskWidgetStyle;
    protected override void SetStyle(Settings s, SystemStyle v) => s.DiskWidgetStyle = v;
    private static PerfDevices.DiskStaticInfo? PrimaryDisk()
    {
        var list = PerfDevices.GetDisksCached();
        return list.FirstOrDefault(d => d.IsSystemDisk) ?? list.FirstOrDefault();
    }
    protected override IReadOnlyList<double> History
        => PrimaryDisk() is { } d ? PerfDevices.GetDiskHistory(d.Index).Active : Array.Empty<double>();
    protected override double Sample()
    {
        if (System.Threading.Interlocked.Exchange(ref _sampling, 1) == 0)
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try { PerfDevices.SampleDisks(); }
                finally { System.Threading.Interlocked.Exchange(ref _sampling, 0); }
            });
        }
        var d = PrimaryDisk();
        if (d == null) return 0;
        var live = PerfDevices.GetDiskHistory(d.Index).Last;
        if (Card != null) Card.ToolTip = $"{d.Label}  {live.ActivePct:0}%";
        return live.ActivePct;
    }
    public override FrameworkElement? BuildDetailsView() => new DiskDetailsView();
}

public sealed class GpuBarWidget : SingleMetricBarWidget
{
    private static int _sampling;
    public override string Id => "gpu";
    protected override string MetricLabel => "GPU";
    protected override Color BaseColor => Color.FromRgb(0x9B, 0x6B, 0xDF);
    protected override SystemStyle GetStyle(Settings s) => s.GpuWidgetStyle;
    protected override void SetStyle(Settings s, SystemStyle v) => s.GpuWidgetStyle = v;
    private static PerfDevices.GpuStaticInfo? PrimaryGpu()
    {
        var list = PerfDevices.GetGpusCached();
        return list.OrderByDescending(g => g.DedicatedGb).FirstOrDefault();
    }
    protected override IReadOnlyList<double> History
        => PrimaryGpu() is { } g ? PerfDevices.GetGpuHistory(g.Index).E3d : Array.Empty<double>();
    protected override double Sample()
    {
        if (System.Threading.Interlocked.Exchange(ref _sampling, 1) == 0)
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try { PerfDevices.SampleGpus(); }
                finally { System.Threading.Interlocked.Exchange(ref _sampling, 0); }
            });
        }
        var g = PrimaryGpu();
        if (g == null) return 0;
        var live = PerfDevices.GetGpuHistory(g.Index).Last;
        if (Card != null)
        {
            string temp = live.TempC is int tc ? $" ({tc} °C)" : "";
            Card.ToolTip = $"{g.Name}  {live.OverallPct:0}%{temp}";
        }
        return live.OverallPct;
    }
    public override FrameworkElement? BuildDetailsView() => new GpuDetailsView();
}

// ---------------------------------------------------------------------------

public sealed class BatteryBarWidget : BarWidget
{
    public override string Id => "battery";
    private Ring? _ring;
    private TextBlock? _bolt;
    private bool _hasBattery;

    protected override FrameworkElement BuildContent()
    {
        _ring = new Ring(Vertical ? 24 : 28, 3, new SolidColorBrush(Color.FromRgb(0x2E, 0xB8, 0x72)), Track, T.Text, 9);
        _bolt = UiKit.Glyph("", 10, T.Text);
        _bolt.Margin = new Thickness(4, 0, 0, 0);
        var row = new StackPanel { Orientation = Vertical ? Orientation.Vertical : Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(_ring);
        row.Children.Add(_bolt);
        Tick(0);
        return row;
    }

    public override void Tick(int count)
    {
        if (_ring == null) return;
        try
        {
            var ps = Forms.SystemInformation.PowerStatus;
            _hasBattery = !ps.BatteryChargeStatus.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery);
            SetVisible(_hasBattery);
            if (!_hasBattery) return;
            double pct = Math.Clamp(ps.BatteryLifePercent * 100, 0, 100);
            _ring.Set(pct, $"{pct:0}");
            if (_bolt != null) _bolt.Visibility = ps.PowerLineStatus == Forms.PowerLineStatus.Online ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { SetVisible(false); }
    }

    public override IEnumerable<MenuItemSpec> Details()
    {
        var ps = Forms.SystemInformation.PowerStatus;
        var items = new List<MenuItemSpec>
        {
            MenuItemSpec.Header(L.T("バッテリー")),
            new("", L.F("残量  {0:0}%", ps.BatteryLifePercent * 100), () => { }),
            new("", ps.PowerLineStatus == Forms.PowerLineStatus.Online ? L.T("電源に接続中") : L.T("バッテリーで動作中"), () => { }),
        };
        if (ps.BatteryLifeRemaining > 0)
        {
            var t = TimeSpan.FromSeconds(ps.BatteryLifeRemaining);
            items.Add(new("", L.F("残り  {0} 時間 {1} 分", (int)t.TotalHours, t.Minutes), () => { }));
        }
        items.Add(MenuItemSpec.Separator);
        items.Add(new("", L.T("電源とバッテリーの設定"), () => Launcher.Open("ms-settings:powersleep")));
        return items;
    }
}

// ---------------------------------------------------------------------------

// ---------------------------------------------------------------------------

/// <summary>ポモドーロ: 25 分の集中 → 5 分の休憩（4 回ごとに 15 分）。クリックで Fluent ポップアップを開く。</summary>
public sealed class PomodoroBarWidget : BarWidget
{
    public override string Id => "pomodoro";
    internal enum Phase { Focus, Break, LongBreak }
    private Phase _phase = Phase.Focus;
    private int _round = 1;
    private int _focusMins = 25, _breakMins = 5;
    private int _remaining = 25 * 60;
    private bool _running;
    private TextBlock? _label, _time;
    private Border? _frame;
    internal event Action? StateChanged;

    private int Seconds(Phase p) => p switch { Phase.Focus => _focusMins * 60, Phase.Break => _breakMins * 60, _ => Math.Max(10, _breakMins * 3) * 60 };

    protected override FrameworkElement BuildContent()
    {
        _label = UiKit.Label("", 10, T.TextSecondary);
        _time = UiKit.Label("", Vertical ? 11 : 14, T.Text, FontWeights.SemiBold);
        System.Windows.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);
        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if (!Vertical) col.Children.Add(_label);
        col.Children.Add(_time);
        _frame = new Border { CornerRadius = T.Corner(6), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Child = col, Padding = new Thickness(0, 0, 0, 0) };
        Refresh();
        return _frame;
    }

    private void Refresh()
    {
        if (_label != null && _time != null)
        {
            _time.Text = $"{_remaining / 60:00}:{_remaining % 60:00}";
            _label.Text = _phase switch { Phase.Focus => $"Focus {_round}/4", Phase.Break => L.T("休憩"), _ => L.T("長い休憩") };
            if (_frame != null) _frame.BorderBrush = _running ? new SolidColorBrush(_phase == Phase.Focus ? Color.FromRgb(0xE8, 0x3A, 0x30) : Color.FromRgb(0x2E, 0xB8, 0x72)) : Brushes.Transparent;
            if (Card != null) Card.ToolTip = L.T("ポモドーロ") + " · " + (_running ? L.T("実行中") : L.T("一時停止"));
        }
        StateChanged?.Invoke();
    }

    public override void Tick(int count)
    {
        if (!_running) return;
        if (--_remaining <= 0) NextPhase();
        Refresh();
    }

    internal void ToggleRun() { _running = !_running; Refresh(); }
    internal void Reset() { _phase = Phase.Focus; _round = 1; _remaining = Seconds(_phase); _running = false; Refresh(); }
    internal void Skip() { NextPhase(); Refresh(); }
    internal void SetDurations(int focusMins, int breakMins)
    {
        _focusMins = focusMins;
        _breakMins = breakMins;
        if (!_running) _remaining = Seconds(_phase);
        Refresh();
    }

    internal (Phase phase, int round, int remaining, int total, bool running, int focusMins, int breakMins) Snapshot() =>
        (_phase, _round, _remaining, Seconds(_phase), _running, _focusMins, _breakMins);

    private void NextPhase()
    {
        try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        if (_phase == Phase.Focus) { _phase = _round >= 4 ? Phase.LongBreak : Phase.Break; }
        else { if (_phase == Phase.LongBreak) _round = 1; else _round++; _phase = Phase.Focus; }
        _remaining = Seconds(_phase);
        _running = false; // 次は、自分で始めるまで待つ
    }

    public override FrameworkElement? BuildDetailsView() => new PomodoroDetailsView(this);

    public override IEnumerable<MenuItemSpec> ExtraMenu() => new[]
    {
        MenuItemSpec.Header(L.T("ポモドーロ")),
        new MenuItemSpec(_running ? "" : "", _running ? L.T("一時停止") : L.T("開始"), ToggleRun),
        new MenuItemSpec("", L.T("リセット"), Reset),
        new MenuItemSpec("", L.T("次へ進む"), Skip),
        MenuItemSpec.Separator,
    };
}

/// <summary>ポモドーロの Fluent ポップアップ（カウントダウン・開始/停止・集中/休憩時間設定）。</summary>
internal sealed class PomodoroDetailsView : Border
{
    private readonly PomodoroBarWidget _owner;
    private readonly Theme _t = Theme.Current;
    private readonly TextBlock _phaseText, _roundText, _clockText, _playLabel, _playGlyph;
    private readonly Tile _playBtn;
    private readonly ColumnDefinition _colFill, _colRest;
    private readonly Border _barFill;
    private readonly List<(int mins, Tile tile)> _focusBtns = new(), _breakBtns = new();

    public PomodoroDetailsView(PomodoroBarWidget owner)
    {
        _owner = owner;
        Width = 340;
        Padding = new Thickness(16, 14, 16, 14);
        System.Windows.Documents.TextElement.SetForeground(this, _t.Text);

        var body = new StackPanel();
        Child = body;

        _roundText = UiKit.Label("", 12, _t.TextSecondary);
        _roundText.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(PopupKit.Header(L.T("ポモドーロ"), _roundText, new Thickness(2, 0, 2, 10)));

        // メインタイマーカード
        _phaseText = UiKit.Label("", 12, _t.AccentBrush, FontWeights.SemiBold);
        _phaseText.HorizontalAlignment = HorizontalAlignment.Center;
        _clockText = UiKit.Label("25:00", 44, _t.Text, FontWeights.SemiBold);
        System.Windows.Documents.Typography.SetNumeralAlignment(_clockText, FontNumeralAlignment.Tabular);
        _clockText.HorizontalAlignment = HorizontalAlignment.Center;
        _clockText.Margin = new Thickness(0, 2, 0, 10);

        _colFill = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        _colRest = new ColumnDefinition { Width = new GridLength(0.001, GridUnitType.Star) };
        _barFill = new Border { Background = _t.AccentBrush, CornerRadius = new CornerRadius(2.5) };
        var barGrid = new Grid { Height = 5, ColumnDefinitions = { _colFill, _colRest } };
        barGrid.Children.Add(_barFill);
        var track = new Border { Height = 5, Background = _t.ControlBorder, CornerRadius = new CornerRadius(2.5), Child = barGrid };

        var timerStack = new StackPanel();
        timerStack.Children.Add(_phaseText);
        timerStack.Children.Add(_clockText);
        timerStack.Children.Add(track);
        body.Children.Add(PopupKit.Card(timerStack, new Thickness(16, 14, 16, 14), 10));

        // 操作ボタン（開始/一時停止 ・ リセット ・ スキップ）
        var ctrls = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        ctrls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ctrls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ctrls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _playGlyph = UiKit.Glyph("", 14, _t.OnAccent);
        _playLabel = UiKit.Label(L.T("開始"), 13, _t.OnAccent, FontWeights.SemiBold);
        _playLabel.Margin = new Thickness(8, 0, 0, 0);
        var playInner = UiKit.Row(_playGlyph, _playLabel);
        playInner.HorizontalAlignment = HorizontalAlignment.Center;
        _playBtn = new Tile
        {
            Height = 36, CornerRadius = _t.Corner(8),
            RestBackground = _t.AccentBrush, RestBorderBrush = _t.ControlBorder, IsAccent = true,
            Child = playInner,
        };
        _playBtn.Click += _ => _owner.ToggleRun();
        ctrls.Children.Add(_playBtn);

        Tile SmallBtn(string glyph, string tip, Action act, int col)
        {
            var b = new Tile
            {
                Width = 36, Height = 36, Margin = new Thickness(6, 0, 0, 0), CornerRadius = _t.Corner(8),
                RestBackground = _t.ControlFill, RestBorderBrush = _t.ControlBorder,
                Child = UiKit.Glyph(glyph, 14, _t.Text), ToolTip = tip,
            };
            b.Click += _ => act();
            Grid.SetColumn(b, col);
            return b;
        }
        ctrls.Children.Add(SmallBtn("", L.T("リセット"), _owner.Reset, 1));
        ctrls.Children.Add(SmallBtn("", L.T("次へ進む"), _owner.Skip, 2));
        body.Children.Add(ctrls);

        // 時間プリセット設定カード
        var settingsStack = new StackPanel();
        settingsStack.Children.Add(PresetRow(L.T("集中時間"), new[] { 15, 25, 50 }, _focusBtns, m => _owner.SetDurations(m, _owner.Snapshot().breakMins)));
        var breakRow = PresetRow(L.T("休憩時間"), new[] { 5, 10, 15 }, _breakBtns, m => _owner.SetDurations(_owner.Snapshot().focusMins, m));
        breakRow.Margin = new Thickness(0, 8, 0, 0);
        settingsStack.Children.Add(breakRow);
        var settingsCard = PopupKit.Card(settingsStack, new Thickness(12, 10, 12, 10), 10);
        settingsCard.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(settingsCard);

        Loaded += (_, _) => { _owner.StateChanged += Refresh; Refresh(); };
        Unloaded += (_, _) => _owner.StateChanged -= Refresh;
        Refresh();
    }

    private Grid PresetRow(string label, int[] choices, List<(int, Tile)> store, Action<int> onPick)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var lbl = UiKit.Label(label, 12, _t.TextSecondary);
        lbl.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(lbl);
        var pills = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (int m in choices)
        {
            int mins = m;
            var t = new Tile
            {
                Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(4, 0, 0, 0),
                CornerRadius = _t.Corner(6),
                Child = UiKit.Label(L.F("{0}分", mins), 12, _t.Text),
            };
            t.Click += _ => onPick(mins);
            pills.Children.Add(t);
            store.Add((mins, t));
        }
        Grid.SetColumn(pills, 1);
        g.Children.Add(pills);
        return g;
    }

    private void Refresh()
    {
        var (phase, round, rem, total, running, fMins, bMins) = _owner.Snapshot();
        _roundText.Text = $"Round {round}/4";
        _phaseText.Text = phase switch
        {
            PomodoroBarWidget.Phase.Focus => L.T("集中"),
            PomodoroBarWidget.Phase.Break => L.T("休憩"),
            _ => L.T("長い休憩"),
        };
        _clockText.Text = $"{rem / 60:00}:{rem % 60:00}";
        _playGlyph.Text = running ? "" : "";
        _playLabel.Text = running ? L.T("一時停止") : L.T("開始");

        double ratio = total > 0 ? Math.Clamp(rem / (double)total, 0, 1) : 0;
        _colFill.Width = new GridLength(Math.Max(0.001, ratio), GridUnitType.Star);
        _colRest.Width = new GridLength(Math.Max(0.001, 1 - ratio), GridUnitType.Star);

        foreach (var (m, t) in _focusBtns)
        {
            bool sel = m == fMins;
            t.RestBackground = sel ? _t.AccentBrush : _t.ControlFill;
            t.RestBorderBrush = _t.ControlBorder;
            t.IsAccent = sel;
            if (t.Child is TextBlock tb) tb.Foreground = sel ? _t.OnAccent : _t.Text;
        }
        foreach (var (m, t) in _breakBtns)
        {
            bool sel = m == bMins;
            t.RestBackground = sel ? _t.AccentBrush : _t.ControlFill;
            t.RestBorderBrush = _t.ControlBorder;
            t.IsAccent = sel;
            if (t.Child is TextBlock tb) tb.Foreground = sel ? _t.OnAccent : _t.Text;
        }
    }
}

// ---------------------------------------------------------------------------

/// <summary>今の天気（アイコン・温度・天気）。取得は天気のウィジェットと同じ（地点・更新間隔は設定のもの）。</summary>
public sealed class WeatherBarWidget : BarWidget
{
    public override string Id => "weather";
    private System.Windows.Controls.Image? _icon;
    private TextBlock? _temp, _desc;
    private string _city = "";
    private bool _busy;

    protected override FrameworkElement BuildContent()
    {
        _icon = WeatherSymbols.Create(2, true, Vertical ? 26 : 30);
        _temp = UiKit.Label("—", 13, T.Text, FontWeights.SemiBold);
        _desc = UiKit.Label("", 11, T.TextSecondary);
        _desc.MaxWidth = 160;
        _desc.TextTrimming = TextTrimming.CharacterEllipsis;
        _desc.Visibility = Visibility.Collapsed;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        text.Children.Add(_temp);
        text.Children.Add(_desc);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(_icon);
        if (!Vertical) row.Children.Add(text);
        Tick(0);
        if (Vertical) return row;
        // 音楽ウィジェットと同じ、薄い地と縁のある角丸のカード
        row.Margin = new Thickness(8, 0, 8, 0);
        PadOverride = new Thickness(0);
        return Frame(row);
    }

    private void Apply(Weather.Report w)
    {
        if (_icon != null) WeatherSymbols.Apply(_icon, w.Code, w.IsDay);
        if (_temp != null) _temp.Text = $"{w.Temperature:0}°";
        if (_desc != null) { _desc.Text = $"{w.Place}  {w.Description}"; _desc.Visibility = Visibility.Visible; }
        if (Card != null) Card.ToolTip = $"{w.Place}  {w.Description}  {w.Temperature:0}°（{L.F("最高 {0:0}° / 最低 {1:0}°", w.Max, w.Min)}）";
    }

    private void Fetch(bool force)
    {
        if (_busy) return;
        var city = Settings.Current?.WeatherCity ?? "";
        if (string.IsNullOrWhiteSpace(city)) return;
        _busy = true;
        System.Threading.Tasks.Task.Run(() => force ? Weather.RefreshAsync(city) : Weather.GetAsync(city)).ContinueWith(r =>
        {
            (Card?.Dispatcher ?? System.Windows.Application.Current.Dispatcher).BeginInvoke(() =>
            {
                _busy = false;
                if (r.Exception == null && r.Result is { } w) Apply(w);
            });
        }, System.Threading.Tasks.TaskScheduler.Default);
    }

    public override void Tick(int count)
    {
        var city = Settings.Current?.WeatherCity ?? "";
        if (city != _city) { _city = city; if (Weather.Cached(city) is { } c) Apply(c); }
        else if (count == 0 && Weather.Cached(city) is { } c0) Apply(c0);
        // 30 秒ごとに、新しさを確かめる（更新間隔を過ぎていれば取りに行く。それまでは通信しない）
        if (count % 30 == 0 && !Weather.IsFresh(city)) Fetch(false);
    }

    public override FrameworkElement? BuildDetailsView()
    {
        var city = Settings.Current?.WeatherCity ?? "";
        return string.IsNullOrWhiteSpace(city) ? null : new WeatherDetailsView(city, Weather.Cached(city));
    }

    public override IEnumerable<MenuItemSpec> ExtraMenu() => new[]
    {
        new MenuItemSpec("\uE72C", L.T("今すぐ更新"), () => Fetch(true)),
        MenuItemSpec.Separator,
    };
}

// ---------------------------------------------------------------------------

/// <summary>区切り線（細い縦線。縦のバーでは横線）。</summary>
public sealed class DividerBarPart : BarWidget
{
    public override string Id => "divider";
    protected override bool IsPart => true;
    protected override FrameworkElement BuildContent() => Vertical
        ? new Border { Height = 1, Width = TileH * 0.6, Background = T.Divider, Margin = new Thickness(0, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        : new Border { Width = 1, Height = TileH * 0.55, Background = T.Divider, Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
}

/// <summary>スペース（ただの空き）。</summary>
public sealed class SpacerBarPart : BarWidget
{
    public override string Id => "spacer";
    protected override bool IsPart => true;
    protected override FrameworkElement BuildContent() => Vertical
        ? new Border { Height = 20, Width = 1, Background = Brushes.Transparent }
        : new Border { Width = 20, Height = 1, Background = Brushes.Transparent };
}
