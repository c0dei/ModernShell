using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using ModernShell.Core;

namespace ModernShell.UI;

/// <summary>CPU・メモリの直近の使用率（1 秒ごと、最大 60 件）。バーのウィジェットが記録し、ポップアップが推移グラフに使う。</summary>
public static class SystemHistory
{
    public const int Capacity = 60;
    public static readonly List<double> Cpu = new();
    public static readonly List<double> Mem = new();

    public static void Push(double cpu, double mem)
    {
        PushCpu(cpu); PushMem(mem);
    }

    public static void PushCpu(double v) => Add(Cpu, v);
    public static void PushMem(double v) => Add(Mem, v);

    private static void Add(List<double> l, double v)
    {
        l.Add(v);
        if (l.Count > Capacity) l.RemoveAt(0);
    }
}

/// <summary>CPU・メモリの詳細（使用率・推移グラフ・内訳）。バーのシステムウィジェットをクリックしたときのポップアップの中身。</summary>
public sealed class SystemDetailsView : Border
{
    /// <summary>使用率がこれ以上なら「高め」として色を変える（タスクバーの MetricCell と統一）。</summary>
    public const double HighLoad = MetricCell.WarnPct;

    private static readonly Color MemColor = Color.FromRgb(0x2E, 0xB8, 0x72);
    private static readonly Color HighColor = Color.FromRgb(0xFF, 0x8A, 0x75);

    private readonly Theme _t = Theme.Current;
    private readonly SystemStats _stats = new();
    private readonly DispatcherTimer _timer;
    private readonly MetricCard _cpu, _mem;
    private readonly TextBlock _warn;
    private readonly (string name, int mhz) _cpuInfo = SystemStats.CpuInfo();

    public SystemDetailsView()
    {
        Width = 360;
        Padding = new Thickness(14, 12, 14, 10);
        TextElement.SetForeground(this, _t.Text);

        var body = new StackPanel();
        Child = body;
        body.Children.Add(PopupKit.Header(L.T("システム"), margin: new Thickness(4, 2, 4, 8)));

        var accent = (_t.AccentBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0x8C, 0x9E, 0xFF);
        _cpu = new MetricCard(_t, "M9,7 h6 a2,2 0 0 1 2,2 v6 a2,2 0 0 1 -2,2 h-6 a2,2 0 0 1 -2,-2 v-6 a2,2 0 0 1 2,-2 z M10.5,10.5 h3 v3 h-3 z M10,3 v2.5 M14,3 v2.5 M10,18.5 v2.5 M14,18.5 v2.5 M3,10 h2.5 M3,14 h2.5 M18.5,10 h2.5 M18.5,14 h2.5",
            L.T("CPU"), accent);
        _mem = new MetricCard(_t, "M3,8 h18 v8 h-18 z M7,16 v3 M11,16 v3 M15,16 v3 M19,16 v3 M7,11 v2 M11,11 v2 M15,11 v2 M19,11 v2",
            L.T("メモリ"), MemColor);
        body.Children.Add(_cpu.Root);
        _mem.Root.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(_mem.Root);

        _warn = UiKit.Label(L.T("使用率が高めです。不要なアプリを閉じると軽くなります"), 12, new SolidColorBrush(HighColor));
        _warn.TextWrapping = TextWrapping.Wrap;
        _warn.TextTrimming = TextTrimming.None;
        _mem.Footer.Children.Add(_warn);

        body.Children.Add(PopupKit.FooterLink("", L.T("タスク マネージャーを開く"), SystemActions.OpenTaskManager));

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh(), Dispatcher);
        Loaded += (_, _) => { Refresh(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        Refresh();
    }

    private void Refresh()
    {
        double cpu = SystemHistory.Cpu.Count > 0 ? SystemHistory.Cpu[^1] : _stats.CpuPercent();
        var (memPct, used, total) = _stats.Memory();
        var (avail, commitUsed, commitTotal) = SystemStats.MemoryDetail();
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);

        var cpuColor = cpu >= HighLoad ? HighColor : (_t.AccentBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0x8C, 0x9E, 0xFF);
        _cpu.Set(cpu, cpuColor, _cpuInfo.name.Length > 0 ? _cpuInfo.name : L.T("プロセッサ使用率"), SystemHistory.Cpu,
            new[]
            {
                (L.T("コア"), L.F("{0} スレッド", Environment.ProcessorCount)),
                (L.T("クロック"), _cpuInfo.mhz > 0 ? $"{_cpuInfo.mhz / 1000.0:0.0} GHz" : "—"),
                (L.T("稼働時間"), up.TotalDays >= 1 ? L.F("{0}日 {1}時間", (int)up.TotalDays, up.Hours) : $"{(int)up.TotalHours}:{up.Minutes:00}"),
            });

        var memColor = memPct >= HighLoad ? HighColor : MemColor;
        _mem.Set(memPct, memColor, $"{used:0.0} / {total:0.0} GB", SystemHistory.Mem,
            new[]
            {
                (L.T("空き"), $"{avail:0.0} GB"),
                (L.T("コミット済み"), $"{commitUsed:0.0} / {commitTotal:0.0} GB"),
            });
        _warn.Foreground = new SolidColorBrush(HighColor);
        _warn.Visibility = memPct >= HighLoad ? Visibility.Visible : Visibility.Collapsed;
        _warn.Margin = new Thickness(0, 10, 0, 0);
    }

    /// <summary>1 つの指標のカード（アイコン・名前と補足・大きな % ・推移グラフ・内訳）。</summary>
    private sealed class MetricCard
    {
        public readonly Border Root;
        public readonly StackPanel Footer = new();
        private readonly Theme _t;
        private readonly Border _iconTile;
        private readonly Path _icon;
        private readonly TextBlock _sub, _value, _unit;
        private readonly Canvas _graph = new() { Height = 40, ClipToBounds = true, Margin = new Thickness(0, 12, 0, 0) };
        private readonly Path _line = new() { StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
        private readonly Path _fill = new();
        private readonly Border _track, _bar;
        private readonly UniformGrid _stats = new() { Margin = new Thickness(0, 12, 0, 0) };

        public MetricCard(Theme t, string iconData, string title, Color color)
        {
            _t = t;
            _icon = new Path { Data = Geometry.Parse(iconData), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 22, Height = 22, Stretch = Stretch.Uniform };
            _iconTile = new Border { Width = 44, Height = 44, CornerRadius = t.Corner(12), Background = t.ControlFill, BorderBrush = t.ControlBorder, BorderThickness = new Thickness(1), Child = _icon };
            _sub = UiKit.Label("", 12, t.TextSecondary);
            _value = UiKit.Label("0", 34, t.Text, FontWeights.SemiBold);
            Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);
            _unit = UiKit.Label("%", 16, t.TextSecondary);
            _unit.Margin = new Thickness(1, 8, 0, 0);

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(_iconTile);
            var names = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(UiKit.Label(title, 15, t.Text, FontWeights.SemiBold));
            names.Children.Add(_sub);
            Grid.SetColumn(names, 1);
            head.Children.Add(names);
            var big = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            big.Children.Add(_value);
            big.Children.Add(_unit);
            Grid.SetColumn(big, 2);
            head.Children.Add(big);

            _graph.Children.Add(_fill);
            _graph.Children.Add(_line);
            // 推移グラフの背景（薄い 4 本の目盛り線は付けず、地だけ）
            var graphBox = new Border { CornerRadius = t.Corner(6), Background = new SolidColorBrush(Color.FromArgb(0x10, 0x80, 0x80, 0x80)), Child = _graph, Margin = new Thickness(0, 12, 0, 0) };
            _graph.Margin = new Thickness(0);

            _bar = new Border { Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
            _track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), Margin = new Thickness(0, 12, 0, 0), Child = _bar };

            var body = new StackPanel();
            body.Children.Add(head);
            body.Children.Add(_track);
            body.Children.Add(graphBox);
            body.Children.Add(_stats);
            body.Children.Add(Footer);
            Root = PopupKit.Card(body, new Thickness(14), 10);
            _track.SizeChanged += (_, _) => SetBarWidth();
            Set(0, color, "", new List<double>(), Array.Empty<(string, string)>());
        }

        private double _pct;

        private void SetBarWidth() => _bar.Width = Math.Max(0, _track.ActualWidth * _pct / 100.0);

        public void Set(double pct, Color color, string sub, IReadOnlyList<double> history, (string label, string value)[] stats)
        {
            _pct = Math.Clamp(pct, 0, 100);
            var brush = new SolidColorBrush(color);
            _value.Text = $"{_pct:0}";
            _value.Foreground = _pct >= HighLoad ? brush : _t.Text;
            _sub.Text = sub;
            _icon.Stroke = brush;
            _bar.Background = brush;
            SetBarWidth();
            _line.Stroke = brush;
            _fill.Fill = new LinearGradientBrush(Color.FromArgb(0x22, color.R, color.G, color.B), Color.FromArgb(0x00, color.R, color.G, color.B), 90);
            DrawGraph(history);

            _stats.Columns = Math.Max(1, stats.Length);
            if (_stats.Children.Count != stats.Length)
            {
                _stats.Children.Clear();
                foreach (var _ in stats) _stats.Children.Add(new StackPanel());
            }
            for (int i = 0; i < stats.Length; i++)
            {
                var cell = (StackPanel)_stats.Children[i];
                cell.Children.Clear();
                cell.Children.Add(UiKit.Label(stats[i].label, 11, _t.TextSecondary));
                var v = UiKit.Label(stats[i].value, 13, _t.Text, FontWeights.SemiBold);
                v.Margin = new Thickness(0, 1, 0, 0);
                cell.Children.Add(v);
            }
        }

        /// <summary>直近の推移を折れ線＋塗りで描く（縦軸は 0–100%）。</summary>
        private void DrawGraph(IReadOnlyList<double> h)
        {
            double w = _graph.ActualWidth > 0 ? _graph.ActualWidth : 304, ht = _graph.Height;
            if (h.Count < 2) { _line.Data = null; _fill.Data = null; return; }
            double step = w / (SystemHistory.Capacity - 1);
            double x0 = w - (h.Count - 1) * step;                // 新しい値が右端。足りない分は左を空ける
            Point P(int i) => new(x0 + i * step, ht - 2 - (ht - 4) * Math.Clamp(h[i], 0, 100) / 100.0);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(P(0), false, false);
                for (int i = 1; i < h.Count; i++) c.LineTo(P(i), true, true);
            }
            g.Freeze();
            _line.Data = g;
            var f = new StreamGeometry();
            using (var c = f.Open())
            {
                c.BeginFigure(new Point(x0, ht), true, true);
                for (int i = 0; i < h.Count; i++) c.LineTo(P(i), true, false);
                c.LineTo(new Point(w, ht), true, false);
            }
            f.Freeze();
            _fill.Data = f;
        }
    }
}

/// <summary>CPU の詳細ポップアップ（タスク マネージャーの「パフォーマンス > CPU」準拠）。</summary>
public sealed class CpuDetailsView : Border
{
    private static readonly Color HighColor = Color.FromRgb(0xFF, 0x8A, 0x75);
    private readonly Theme _t = Theme.Current;
    private readonly SystemStats _stats = new();
    private readonly PerfDetails.CpuStaticInfo _info = PerfDetails.GetCpuStatic();
    private readonly DispatcherTimer _timer;
    private readonly TextBlock _pctText, _speedText, _procs, _threads, _handles, _uptime;
    private readonly Canvas _graph = new() { Height = 96, ClipToBounds = true };
    private readonly Path _line = new() { StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
    private readonly Path _fill = new();

    public CpuDetailsView()
    {
        Width = 390;
        Padding = new Thickness(16, 14, 16, 12);
        TextElement.SetForeground(this, _t.Text);

        var body = new StackPanel();
        Child = body;

        var cpuName = UiKit.Label(_info.BaseName, 11, _t.TextSecondary);
        cpuName.MaxWidth = 270;
        cpuName.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(PopupKit.Header("CPU", cpuName, new Thickness(2, 0, 2, 10)));

        // 推移グラフカード（タスクマネージャー風の格子＋60秒折れ線）
        var accent = (_t.AccentBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0x8C, 0x9E, 0xFF);
        var accentBrush = new SolidColorBrush(accent);
        accentBrush.Freeze();

        var gridHost = new Grid { Height = 96 };
        var gridPen = new SolidColorBrush(Color.FromArgb(0x20, 0x80, 0x80, 0x80));
        for (int r = 1; r < 4; r++)
            gridHost.Children.Add(new Border { Height = 1, Background = gridPen, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, r * 24, 0, 0) });
        for (int c = 1; c < 6; c++)
            gridHost.Children.Add(new Border { Width = 1, Background = gridPen, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(c * 55, 0, 0, 0) });
        gridHost.Children.Add(_graph);
        _graph.Children.Add(_fill);
        _graph.Children.Add(_line);
        _line.Stroke = accentBrush;
        _fill.Fill = new LinearGradientBrush(Color.FromArgb(0x26, accent.R, accent.G, accent.B), Color.FromArgb(0x00, accent.R, accent.G, accent.B), 90);

        var graphHead = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        graphHead.Children.Add(UiKit.Label(L.T("使用率"), 11, _t.TextSecondary));
        var maxLbl = UiKit.Label("100%", 11, _t.TextSecondary);
        maxLbl.HorizontalAlignment = HorizontalAlignment.Right;
        graphHead.Children.Add(maxLbl);

        var graphFoot = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        graphFoot.Children.Add(UiKit.Label(L.T("60 秒"), 10, _t.TextSecondary));
        var zeroLbl = UiKit.Label("0", 10, _t.TextSecondary);
        zeroLbl.HorizontalAlignment = HorizontalAlignment.Right;
        graphFoot.Children.Add(zeroLbl);

        var graphStack = new StackPanel();
        graphStack.Children.Add(graphHead);
        graphStack.Children.Add(gridHost);
        graphStack.Children.Add(graphFoot);
        body.Children.Add(PopupKit.Card(graphStack, new Thickness(12, 10, 12, 8), 10));

        // 主要指標（使用率・速度）
        var topMetrics = new UniformGrid { Columns = 2, Margin = new Thickness(2, 12, 2, 0) };
        _pctText = MakeBigMetric(topMetrics, L.T("使用率"), "0%");
        _speedText = MakeBigMetric(topMetrics, L.T("速度"), "—");
        body.Children.Add(topMetrics);

        // 下段の 2 列詳細（プロセス/スレッド/ハンドル/稼働時間 ＋ 基本速度/ソケット/コア/論理/キャッシュ）
        var details = new Grid { Margin = new Thickness(2, 10, 2, 0) };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });

        var left = new StackPanel();
        _procs = KvRow(left, L.T("プロセス数"), "—");
        _threads = KvRow(left, L.T("スレッド数"), "—");
        _handles = KvRow(left, L.T("ハンドル数"), "—");
        _uptime = KvRow(left, L.T("稼働時間"), "—");
        details.Children.Add(left);

        var right = new StackPanel();
        KvRow(right, L.T("基本速度"), _info.BaseGhz > 0 ? $"{_info.BaseGhz:0.00} GHz" : "—");
        KvRow(right, L.T("ソケット"), _info.Sockets.ToString());
        KvRow(right, L.T("コア"), _info.PhysicalCores.ToString());
        KvRow(right, L.T("論理プロセッサ"), _info.LogicalProcessors.ToString());
        if (_info.L1Kb > 0) KvRow(right, L.T("L1 キャッシュ"), $"{_info.L1Kb:0} KB");
        if (_info.L2Mb > 0) KvRow(right, L.T("L2 キャッシュ"), $"{_info.L2Mb:0.0} MB");
        if (_info.L3Mb > 0) KvRow(right, L.T("L3 キャッシュ"), $"{_info.L3Mb:0.0} MB");
        Grid.SetColumn(right, 2);
        details.Children.Add(right);
        body.Children.Add(details);

        body.Children.Add(PopupKit.FooterLink("", L.T("タスク マネージャーを開く"), SystemActions.OpenTaskManager));

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh(), Dispatcher);
        Loaded += (_, _) => { Refresh(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        Refresh();
    }

    private TextBlock MakeBigMetric(UniformGrid parent, string label, string initial)
    {
        var s = new StackPanel();
        s.Children.Add(UiKit.Label(label, 11, _t.TextSecondary));
        var v = UiKit.Label(initial, 22, _t.Text, FontWeights.SemiBold);
        Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
        v.Margin = new Thickness(0, 1, 0, 0);
        s.Children.Add(v);
        parent.Children.Add(s);
        return v;
    }

    private TextBlock KvRow(StackPanel parent, string label, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(UiKit.Label(label, 12, _t.TextSecondary));
        var v = UiKit.Label(value, 12, _t.Text, FontWeights.SemiBold);
        Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        parent.Children.Add(g);
        return v;
    }

    private void Refresh()
    {
        double cpu = SystemHistory.Cpu.Count > 0 ? SystemHistory.Cpu[^1] : _stats.CpuPercent();
        var live = PerfDetails.GetCpuLive(_info.BaseGhz);
        _pctText.Text = $"{cpu:0}%";
        _pctText.Foreground = cpu >= MetricCell.WarnPct ? new SolidColorBrush(HighColor) : _t.Text;
        _speedText.Text = live.Ghz > 0 ? $"{live.Ghz:0.00} GHz" : "—";
        _procs.Text = live.Processes > 0 ? live.Processes.ToString("N0") : "—";
        _threads.Text = live.Threads > 0 ? live.Threads.ToString("N0") : "—";
        _handles.Text = live.Handles > 0 ? live.Handles.ToString("N0") : "—";
        var u = live.Uptime;
        _uptime.Text = u.TotalDays >= 1 ? $"{(int)u.TotalDays}:{u.Hours:00}:{u.Minutes:00}:{u.Seconds:00}" : $"{(int)u.TotalHours}:{u.Minutes:00}:{u.Seconds:00}";
        DrawGraph(SystemHistory.Cpu);
    }

    private void DrawGraph(IReadOnlyList<double> h)
    {
        double w = _graph.ActualWidth > 0 ? _graph.ActualWidth : 330, ht = _graph.Height;
        if (h.Count < 2) { _line.Data = null; _fill.Data = null; return; }
        double step = w / (SystemHistory.Capacity - 1);
        double x0 = w - (h.Count - 1) * step;
        Point P(int i) => new(x0 + i * step, ht - 2 - (ht - 4) * Math.Clamp(h[i], 0, 100) / 100.0);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(P(0), false, false);
            for (int i = 1; i < h.Count; i++) c.LineTo(P(i), true, true);
        }
        g.Freeze();
        _line.Data = g;
        var f = new StreamGeometry();
        using (var c = f.Open())
        {
            c.BeginFigure(new Point(x0, ht), true, true);
            for (int i = 0; i < h.Count; i++) c.LineTo(P(i), true, false);
            c.LineTo(new Point(w, ht), true, false);
        }
        f.Freeze();
        _fill.Data = f;
    }
}

/// <summary>メモリの詳細ポップアップ（タスク マネージャーの「パフォーマンス > メモリ」準拠）。</summary>
public sealed class MemoryDetailsView : Border
{
    private static readonly Color MemColor = Color.FromRgb(0x2E, 0xB8, 0x72);
    private static readonly Color HighColor = Color.FromRgb(0xFF, 0x8A, 0x75);
    private readonly Theme _t = Theme.Current;
    private readonly PerfDetails.MemoryStaticInfo _info = PerfDetails.GetMemoryStatic();
    private readonly DispatcherTimer _timer;
    private readonly TextBlock _inUse, _avail, _commit, _cached, _paged, _nonPaged, _topRight;
    private readonly ColumnDefinition _colUsed, _colCached, _colFree;
    private readonly Canvas _graph = new() { Height = 86, ClipToBounds = true };
    private readonly Path _line = new() { StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
    private readonly Path _fill = new();

    public MemoryDetailsView()
    {
        Width = 390;
        Padding = new Thickness(16, 14, 16, 12);
        TextElement.SetForeground(this, _t.Text);

        var body = new StackPanel();
        Child = body;

        string sub = _info.InstalledGb > 0
            ? ($"{_info.InstalledGb:0.0} GB" + (_info.TypeName.Length > 0 ? " " + _info.TypeName : ""))
            : "";
        _topRight = UiKit.Label(sub, 12, _t.TextSecondary, FontWeights.SemiBold);
        _topRight.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(PopupKit.Header(L.T("メモリ"), _topRight, new Thickness(2, 0, 2, 10)));

        var memBrush = new SolidColorBrush(MemColor);
        memBrush.Freeze();

        var gridHost = new Grid { Height = 86 };
        var gridPen = new SolidColorBrush(Color.FromArgb(0x20, 0x80, 0x80, 0x80));
        for (int r = 1; r < 4; r++)
            gridHost.Children.Add(new Border { Height = 1, Background = gridPen, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, r * 21.5, 0, 0) });
        for (int c = 1; c < 6; c++)
            gridHost.Children.Add(new Border { Width = 1, Background = gridPen, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(c * 55, 0, 0, 0) });
        gridHost.Children.Add(_graph);
        _graph.Children.Add(_fill);
        _graph.Children.Add(_line);
        _line.Stroke = memBrush;
        _fill.Fill = new LinearGradientBrush(Color.FromArgb(0x26, MemColor.R, MemColor.G, MemColor.B), Color.FromArgb(0x00, MemColor.R, MemColor.G, MemColor.B), 90);

        var graphHead = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        graphHead.Children.Add(UiKit.Label(L.T("メモリ使用量"), 11, _t.TextSecondary));
        var maxLbl = UiKit.Label("100%", 11, _t.TextSecondary); maxLbl.HorizontalAlignment = HorizontalAlignment.Right;
        graphHead.Children.Add(maxLbl);

        var graphFoot = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        graphFoot.Children.Add(UiKit.Label(L.T("60 秒"), 10, _t.TextSecondary));
        var zeroLbl = UiKit.Label("0", 10, _t.TextSecondary); zeroLbl.HorizontalAlignment = HorizontalAlignment.Right;
        graphFoot.Children.Add(zeroLbl);

        var graphStack = new StackPanel();
        graphStack.Children.Add(graphHead);
        graphStack.Children.Add(gridHost);
        graphStack.Children.Add(graphFoot);
        body.Children.Add(PopupKit.Card(graphStack, new Thickness(12, 10, 12, 8), 10));

        // メモリ構成バー（使用中・キャッシュ済み・空き）
        var compTitle = UiKit.Label(L.T("メモリ構成"), 11, _t.TextSecondary);
        compTitle.Margin = new Thickness(2, 10, 0, 4);
        body.Children.Add(compTitle);
        _colUsed = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        _colCached = new ColumnDefinition { Width = new GridLength(0.2, GridUnitType.Star) };
        _colFree = new ColumnDefinition { Width = new GridLength(0.5, GridUnitType.Star) };
        var compBar = new Grid { Height = 12, ColumnDefinitions = { _colUsed, _colCached, _colFree } };
        compBar.Children.Add(new Border { Background = memBrush });
        var cachedSeg = new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, MemColor.R, MemColor.G, MemColor.B)) };
        Grid.SetColumn(cachedSeg, 1); compBar.Children.Add(cachedSeg);
        var freeSeg = new Border { Background = new SolidColorBrush(Color.FromArgb(0x28, 0x80, 0x80, 0x80)) };
        Grid.SetColumn(freeSeg, 2); compBar.Children.Add(freeSeg);
        var compWrap = new Border { CornerRadius = new CornerRadius(4), ClipToBounds = true, BorderBrush = _t.ControlBorder, BorderThickness = new Thickness(1), Child = compBar, Margin = new Thickness(2, 0, 2, 0) };
        body.Children.Add(compWrap);

        // 主要指標（使用中 / 利用可能）
        var topMetrics = new UniformGrid { Columns = 2, Margin = new Thickness(2, 12, 2, 0) };
        _inUse = MakeBigMetric(topMetrics, L.T("使用中"), "0.0 GB");
        _avail = MakeBigMetric(topMetrics, L.T("利用可能"), "0.0 GB");
        body.Children.Add(topMetrics);

        // 下段の 2 列詳細（コミット/キャッシュ/プール ＋ 速度/スロット/フォームファクター/予約）
        var details = new Grid { Margin = new Thickness(2, 10, 2, 0) };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });

        var left = new StackPanel();
        _commit = KvRow(left, L.T("コミット済み"), "—");
        _cached = KvRow(left, L.T("キャッシュ済み"), "—");
        _paged = KvRow(left, L.T("ページ プール"), "—");
        _nonPaged = KvRow(left, L.T("非ページ プール"), "—");
        details.Children.Add(left);

        var right = new StackPanel();
        if (_info.SpeedMt > 0) KvRow(right, L.T("速度"), $"{_info.SpeedMt} MT/s");
        if (_info.TotalSlots > 0) KvRow(right, L.T("スロットの使用"), $"{_info.UsedSlots}/{_info.TotalSlots}");
        if (_info.FormFactor.Length > 0) KvRow(right, L.T("フォーム ファクター"), _info.FormFactor);
        if (_info.HardwareReservedMb > 0) KvRow(right, L.T("ハードウェア予約済み"), $"{_info.HardwareReservedMb:0} MB");
        Grid.SetColumn(right, 2);
        details.Children.Add(right);
        body.Children.Add(details);

        body.Children.Add(PopupKit.FooterLink("", L.T("タスク マネージャーを開く"), SystemActions.OpenTaskManager));

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh(), Dispatcher);
        Loaded += (_, _) => { Refresh(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        Refresh();
    }

    private TextBlock MakeBigMetric(UniformGrid parent, string label, string initial)
    {
        var s = new StackPanel();
        s.Children.Add(UiKit.Label(label, 11, _t.TextSecondary));
        var v = UiKit.Label(initial, 22, _t.Text, FontWeights.SemiBold);
        Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
        v.Margin = new Thickness(0, 1, 0, 0);
        s.Children.Add(v);
        parent.Children.Add(s);
        return v;
    }

    private TextBlock KvRow(StackPanel parent, string label, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(UiKit.Label(label, 12, _t.TextSecondary));
        var v = UiKit.Label(value, 12, _t.Text, FontWeights.SemiBold);
        Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        parent.Children.Add(g);
        return v;
    }

    private void Refresh()
    {
        var live = PerfDetails.GetMemoryLive();
        double pct = live.TotalUsableGb > 0 ? live.InUseGb / live.TotalUsableGb * 100.0 : 0;
        _inUse.Text = $"{live.InUseGb:0.0} GB ({pct:0}%)";
        _inUse.Foreground = pct >= MetricCell.WarnPct ? new SolidColorBrush(HighColor) : _t.Text;
        _avail.Text = $"{live.AvailableGb:0.0} GB";
        _commit.Text = $"{live.CommitUsedGb:0.0} / {live.CommitLimitGb:0.0} GB";
        _cached.Text = $"{live.CachedGb:0.0} GB";
        _paged.Text = $"{live.PagedPoolMb:0} MB";
        _nonPaged.Text = $"{live.NonPagedPoolMb:0} MB";

        double usedW = Math.Max(0.01, live.InUseGb);
        double cacheW = Math.Max(0, Math.Min(live.AvailableGb, live.CachedGb));
        double freeW = Math.Max(0.01, live.AvailableGb - cacheW);
        _colUsed.Width = new GridLength(usedW, GridUnitType.Star);
        _colCached.Width = new GridLength(cacheW, GridUnitType.Star);
        _colFree.Width = new GridLength(freeW, GridUnitType.Star);

        DrawGraph(SystemHistory.Mem);
    }

    private void DrawGraph(IReadOnlyList<double> h)
    {
        double w = _graph.ActualWidth > 0 ? _graph.ActualWidth : 330, ht = _graph.Height;
        if (h.Count < 2) { _line.Data = null; _fill.Data = null; return; }
        double step = w / (SystemHistory.Capacity - 1);
        double x0 = w - (h.Count - 1) * step;
        Point P(int i) => new(x0 + i * step, ht - 2 - (ht - 4) * Math.Clamp(h[i], 0, 100) / 100.0);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(P(0), false, false);
            for (int i = 1; i < h.Count; i++) c.LineTo(P(i), true, true);
        }
        g.Freeze();
        _line.Data = g;
        var f = new StreamGeometry();
        using (var c = f.Open())
        {
            c.BeginFigure(new Point(x0, ht), true, true);
            for (int i = 0; i < h.Count; i++) c.LineTo(P(i), true, false);
            c.LineTo(new Point(w, ht), true, false);
        }
        f.Freeze();
        _fill.Data = f;
    }
}
