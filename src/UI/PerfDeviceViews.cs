using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using ModernShell.Core;

namespace ModernShell.UI;

/// <summary>タスク マネージャー風の 60 秒格子グラフ（実線＋塗り＋任意の破線）。</summary>
internal sealed class PerfGraph
{
    public readonly Border Card;
    private readonly TextBlock _topRight;
    private readonly Canvas _canvas;
    private readonly Path _fill = new();
    private readonly Path _line = new() { StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
    private readonly Path _secLine = new() { StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round, StrokeDashArray = new DoubleCollection { 2.5, 2.5 } };
    private readonly int _capacity;
    private IReadOnlyList<double> _lastPrimary = Array.Empty<double>();
    private IReadOnlyList<double>? _lastSec;
    private double _lastMax = 100;

    public PerfGraph(Theme t, string topLeft, string topRight, Color color, double height = 84, int capacity = 60, bool showBottomLabels = true)
    {
        _capacity = capacity;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        _line.Stroke = brush;
        _secLine.Stroke = brush;
        _fill.Fill = new LinearGradientBrush(Color.FromArgb(0x2E, color.R, color.G, color.B), Color.FromArgb(0x04, color.R, color.G, color.B), 90);

        _canvas = new Canvas { Height = height, ClipToBounds = true };
        var gridHost = new Grid { Height = height };
        var gridPen = new SolidColorBrush(Color.FromArgb(0x20, 0x80, 0x80, 0x80));
        gridPen.Freeze();
        for (int r = 1; r < 4; r++)
            gridHost.Children.Add(new Border { Height = 1, Background = gridPen, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, r * (height / 4.0), 0, 0) });
        for (int c = 1; c < 6; c++)
            gridHost.Children.Add(new Border { Width = 1, Background = gridPen, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(c * 54, 0, 0, 0) });

        _canvas.Children.Add(_fill);
        _canvas.Children.Add(_secLine);
        _canvas.Children.Add(_line);
        _canvas.SizeChanged += (_, _) => Redraw();
        gridHost.Children.Add(_canvas);

        var head = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        head.Children.Add(UiKit.Label(topLeft, 11, t.TextSecondary));
        _topRight = UiKit.Label(topRight, 11, t.TextSecondary);
        _topRight.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(_topRight);

        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(gridHost);
        if (showBottomLabels)
        {
            var foot = new Grid { Margin = new Thickness(0, 3, 0, 0) };
            foot.Children.Add(UiKit.Label(L.T("60 秒"), 10, t.TextSecondary));
            var zero = UiKit.Label("0", 10, t.TextSecondary);
            zero.HorizontalAlignment = HorizontalAlignment.Right;
            foot.Children.Add(zero);
            stack.Children.Add(foot);
        }
        Card = PopupKit.Card(stack, new Thickness(10, 8, 10, 6), 8);
    }

    public void Set(IReadOnlyList<double> primary, double maxVal, IReadOnlyList<double>? secondary = null, string? topRightText = null)
    {
        if (topRightText != null) _topRight.Text = topRightText;
        _lastPrimary = primary;
        _lastSec = secondary;
        _lastMax = Math.Max(1e-6, maxVal);
        Redraw();
    }

    private void Redraw()
    {
        double w = _canvas.ActualWidth > 0 ? _canvas.ActualWidth : 320;
        double ht = _canvas.Height;
        DrawSeries(_lastPrimary, w, ht, _line, _fill);
        if (_lastSec != null) DrawSeries(_lastSec, w, ht, _secLine, null);
        else _secLine.Data = null;
    }

    private void DrawSeries(IReadOnlyList<double> h, double w, double ht, Path line, Path? fill)
    {
        if (h.Count < 2) { line.Data = null; if (fill != null) fill.Data = null; return; }
        double step = w / (_capacity - 1);
        double x0 = w - (h.Count - 1) * step;
        Point P(int i) => new(x0 + i * step, ht - 2 - (ht - 4) * Math.Clamp(h[i] / _lastMax, 0, 1));

        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(P(0), false, false);
            for (int i = 1; i < h.Count; i++) c.LineTo(P(i), true, true);
        }
        g.Freeze();
        line.Data = g;

        if (fill != null)
        {
            var f = new StreamGeometry();
            using (var c = f.Open())
            {
                c.BeginFigure(new Point(x0, ht), true, true);
                for (int i = 0; i < h.Count; i++) c.LineTo(P(i), true, false);
                c.LineTo(new Point(w, ht), true, false);
            }
            f.Freeze();
            fill.Data = f;
        }
    }
}

internal static class PerfViewKit
{
    public static TextBlock MakeBigMetric(Theme t, Panel parent, string label, string initial, Color? barColor = null, bool dashed = false, double fontSize = 20)
    {
        var s = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        if (barColor is { } c)
        {
            var bar = new Border { Width = 3, Height = 12, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            if (dashed)
                bar.Background = new DrawingBrush(new GeometryDrawing(new SolidColorBrush(c), null, new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 3, 4)), new RectangleGeometry(new Rect(0, 7, 3, 4)) } }));
            else
                bar.Background = new SolidColorBrush(c);
            head.Children.Add(bar);
        }
        head.Children.Add(UiKit.Label(label, 11, t.TextSecondary));
        s.Children.Add(head);
        var v = UiKit.Label(initial, fontSize, t.Text, FontWeights.SemiBold);
        Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
        v.Margin = new Thickness(0, 1, 0, 0);
        s.Children.Add(v);
        parent.Children.Add(s);
        return v;
    }

    public static TextBlock KvRow(Theme t, StackPanel parent, string label, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(UiKit.Label(label, 11.5, t.TextSecondary));
        var v = UiKit.Label(value, 11.5, t.Text, FontWeights.SemiBold);
        Typography.SetNumeralAlignment(v, FontNumeralAlignment.Tabular);
        v.MaxWidth = 145;
        v.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(v, 1);
        g.Children.Add(v);
        parent.Children.Add(g);
        return v;
    }

    public static string FormatBytesPerSec(double bytesSec)
    {
        if (bytesSec >= 1073741824) return L.F("{0:0.0} GB/秒", bytesSec / 1073741824.0);
        if (bytesSec >= 1048576) return L.F("{0:0.0} MB/秒", bytesSec / 1048576.0);
        if (bytesSec >= 1024) return L.F("{0:0.0} KB/秒", bytesSec / 1024.0);
        return L.F("{0:0} B/秒", bytesSec);
    }

    public static FrameworkElement BuildSelectorPills<T>(Theme t, IReadOnlyList<T> items, Func<T, string> label, Func<T, bool> isSelected, Action<T> onSelect)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var item in items)
        {
            bool sel = isSelected(item);
            var pill = new Tile
            {
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 4),
                CornerRadius = t.Corner(6),
                RestBackground = sel ? t.ControlFill : t.Surface,
                RestBorderBrush = sel ? t.AccentBrush : t.Stroke,
                BorderThickness = new Thickness(sel ? 1.5 : 1),
                Child = UiKit.Label(label(item), 11.5, sel ? t.Text : t.TextSecondary, sel ? FontWeights.SemiBold : FontWeights.Normal),
            };
            var captured = item;
            pill.Click += _ => onSelect(captured);
            wrap.Children.Add(pill);
        }
        return wrap;
    }
}

/// <summary>ディスクの詳細ポップアップ（タスク マネージャーの「パフォーマンス > ディスク」準拠＋複数ディスク切り替え）。</summary>
public sealed class DiskDetailsView : Border
{
    private static readonly Color DiskColor = Color.FromRgb(0x6A, 0xB0, 0x4C);
    private readonly Theme _t = Theme.Current;
    private IReadOnlyList<PerfDevices.DiskStaticInfo> _disks = PerfDevices.GetDisksCached();
    private int _selectedIndex;
    private readonly StackPanel _body = new();
    private readonly DispatcherTimer _timer;
    private bool _sampling;

    private TextBlock? _headerTitle, _headerModel;
    private PerfGraph? _activeGraph, _xferGraph;
    private TextBlock? _activeVal, _respVal, _readVal, _writeVal, _fmtVal, _sysVal, _pageVal, _kindVal;
    private FrameworkElement? _selectorHost;

    public DiskDetailsView()
    {
        Width = 400;
        Padding = new Thickness(16, 14, 16, 12);
        TextElement.SetForeground(this, _t.Text);
        Child = _body;

        var sys = _disks.FirstOrDefault(d => d.IsSystemDisk) ?? _disks.FirstOrDefault();
        _selectedIndex = sys?.Index ?? 0;

        BuildLayout();

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => TickRefresh(), Dispatcher);
        Loaded += (_, _) => { TickRefresh(); _timer.Start(); };
        Unloaded += (_, _) => { _timer.Stop(); Task.Run(PerfDevices.ReleaseDiskCounters); }; // 閉じたら、パフォーマンス カウンターも手放す
    }

    private void BuildLayout()
    {
        _body.Children.Clear();
        var disk = _disks.FirstOrDefault(d => d.Index == _selectedIndex) ?? _disks.FirstOrDefault();

        _headerModel = UiKit.Label(disk?.Model ?? "", 11, _t.TextSecondary);
        _headerModel.MaxWidth = 220;
        _headerModel.VerticalAlignment = VerticalAlignment.Center;
        _headerTitle = UiKit.Label(disk?.Label ?? L.T("ディスク"), 16, _t.Text, FontWeights.SemiBold);
        var head = new Grid { Margin = new Thickness(2, 0, 2, 8) };
        head.Children.Add(_headerTitle);
        _headerModel.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(_headerModel);
        _body.Children.Add(head);

        if (_disks.Count > 1)
        {
            _selectorHost = PerfViewKit.BuildSelectorPills(_t, _disks, d => d.Label, d => d.Index == _selectedIndex, d =>
            {
                _selectedIndex = d.Index;
                BuildLayout();
                UpdateValues();
            });
            _body.Children.Add(_selectorHost);
        }

        _activeGraph = new PerfGraph(_t, L.T("アクティブな時間"), "100%", DiskColor, height: 82);
        _body.Children.Add(_activeGraph.Card);

        _xferGraph = new PerfGraph(_t, L.T("ディスクの転送速度"), "1 MB/秒", DiskColor, height: 48);
        _xferGraph.Card.Margin = new Thickness(0, 8, 0, 0);
        _body.Children.Add(_xferGraph.Card);

        var details = new Grid { Margin = new Thickness(2, 10, 2, 0) };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftGrid = new UniformGrid { Columns = 2 };
        _activeVal = PerfViewKit.MakeBigMetric(_t, leftGrid, L.T("アクティブな時間"), "0%");
        _respVal = PerfViewKit.MakeBigMetric(_t, leftGrid, L.T("平均応答時間"), "0.0 ms");
        _readVal = PerfViewKit.MakeBigMetric(_t, leftGrid, L.T("読み取り速度"), "0 KB/秒", DiskColor, dashed: false);
        _writeVal = PerfViewKit.MakeBigMetric(_t, leftGrid, L.T("書き込み速度"), "0 KB/秒", DiskColor, dashed: true);
        details.Children.Add(leftGrid);

        var right = new StackPanel();
        _fmtVal = PerfViewKit.KvRow(_t, right, L.T("フォーマット済み"), disk != null ? $"{disk.FormattedGb:0} GB" : "—");
        _sysVal = PerfViewKit.KvRow(_t, right, L.T("システム ディスク"), disk?.IsSystemDisk == true ? L.T("はい") : L.T("いいえ"));
        _pageVal = PerfViewKit.KvRow(_t, right, L.T("ページ ファイル"), disk?.HasPageFile == true ? L.T("はい") : L.T("いいえ"));
        _kindVal = PerfViewKit.KvRow(_t, right, L.T("種類"), disk?.Kind ?? "—");
        Grid.SetColumn(right, 2);
        details.Children.Add(right);
        _body.Children.Add(details);

        _body.Children.Add(PopupKit.FooterLink("", L.T("タスク マネージャーを開く"), SystemActions.OpenTaskManager));
        UpdateValues();
    }

    private void TickRefresh()
    {
        if (_sampling) return;
        _sampling = true;
        Task.Run(PerfDevices.SampleDisks).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            _sampling = false;
            if (_disks.Count == 0 && PerfDevices.GetDisksCached().Count > 0)
            {
                _disks = PerfDevices.GetDisksCached();
                var sys = _disks.FirstOrDefault(d => d.IsSystemDisk) ?? _disks.FirstOrDefault();
                _selectedIndex = sys?.Index ?? 0;
                BuildLayout();
                return;
            }
            UpdateValues();
        }), TaskScheduler.Default);
    }

    private void UpdateValues()
    {
        var disk = _disks.FirstOrDefault(d => d.Index == _selectedIndex) ?? _disks.FirstOrDefault();
        if (disk == null) return;
        var h = PerfDevices.GetDiskHistory(disk.Index);
        var live = h.Last;
        _activeVal!.Text = $"{live.ActivePct:0}%";
        _respVal!.Text = L.F("{0:0.0} ミリ秒", live.AvgResponseMs);
        _readVal!.Text = PerfViewKit.FormatBytesPerSec(live.ReadBytesSec);
        _writeVal!.Text = PerfViewKit.FormatBytesPerSec(live.WriteBytesSec);

        _activeGraph!.Set(h.Active, 100);
        double maxMb = Math.Max(1.0, Math.Max(h.ReadMb.DefaultIfEmpty(0).Max(), h.WriteMb.DefaultIfEmpty(0).Max()));
        double scaleMb = maxMb <= 1 ? 1 : maxMb <= 10 ? 10 : maxMb <= 100 ? 100 : Math.Ceiling(maxMb / 100) * 100;
        _xferGraph!.Set(h.ReadMb, scaleMb, h.WriteMb, $"{scaleMb:0} MB/秒");
    }
}

/// <summary>GPU の詳細ポップアップ（タスク マネージャーの「パフォーマンス > GPU」準拠）。</summary>
public sealed class GpuDetailsView : Border
{
    private static readonly Color GpuColor = Color.FromRgb(0x9B, 0x6B, 0xDF);
    private readonly Theme _t = Theme.Current;
    private IReadOnlyList<PerfDevices.GpuStaticInfo> _gpus = PerfDevices.GetGpusCached();
    private int _selectedIndex;
    private readonly StackPanel _body = new();
    private readonly DispatcherTimer _timer;
    private bool _sampling;

    private PerfGraph? _g3d, _gCopy, _gEnc, _gDec, _gDed, _gShr;
    private TextBlock? _pctVal, _dedVal, _gpuMemVal, _shrVal, _tempVal;

    public GpuDetailsView()
    {
        Width = 430;
        Padding = new Thickness(16, 14, 16, 12);
        TextElement.SetForeground(this, _t.Text);
        Child = _body;

        var primary = _gpus.OrderByDescending(g => g.DedicatedGb).FirstOrDefault();
        _selectedIndex = primary?.Index ?? 0;

        BuildLayout();

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => TickRefresh(), Dispatcher);
        Loaded += (_, _) => { TickRefresh(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void BuildLayout()
    {
        _body.Children.Clear();
        var gpu = _gpus.FirstOrDefault(g => g.Index == _selectedIndex) ?? _gpus.FirstOrDefault();

        var gpuName = UiKit.Label(gpu?.Name ?? "", 11, _t.TextSecondary);
        gpuName.MaxWidth = 270;
        gpuName.VerticalAlignment = VerticalAlignment.Center;
        _body.Children.Add(PopupKit.Header(_gpus.Count > 1 ? $"GPU {_selectedIndex}" : "GPU", gpuName, new Thickness(2, 0, 2, 8)));

        if (_gpus.Count > 1)
        {
            _body.Children.Add(PerfViewKit.BuildSelectorPills(_t, _gpus, g => $"GPU {g.Index}", g => g.Index == _selectedIndex, g =>
            {
                _selectedIndex = g.Index;
                BuildLayout();
                UpdateValues();
            }));
        }

        var engGrid = new UniformGrid { Columns = 2 };
        _g3d = new PerfGraph(_t, "3D", "0%", GpuColor, height: 52, showBottomLabels: false);
        _g3d.Card.Margin = new Thickness(0, 0, 4, 6);
        _gCopy = new PerfGraph(_t, "Copy", "0%", GpuColor, height: 52, showBottomLabels: false);
        _gCopy.Card.Margin = new Thickness(4, 0, 0, 6);
        _gEnc = new PerfGraph(_t, "Video Encode", "0%", GpuColor, height: 52, showBottomLabels: false);
        _gEnc.Card.Margin = new Thickness(0, 0, 4, 6);
        _gDec = new PerfGraph(_t, "Video Decode", "0%", GpuColor, height: 52, showBottomLabels: false);
        _gDec.Card.Margin = new Thickness(4, 0, 0, 6);
        engGrid.Children.Add(_g3d.Card);
        engGrid.Children.Add(_gCopy.Card);
        engGrid.Children.Add(_gEnc.Card);
        engGrid.Children.Add(_gDec.Card);
        _body.Children.Add(engGrid);

        string dedMax = gpu != null ? $"{gpu.DedicatedGb:0.0} GB" : "—";
        string shrMax = gpu != null ? $"{gpu.SharedGb:0.0} GB" : "—";
        _gDed = new PerfGraph(_t, L.T("専用 GPU メモリ"), dedMax, GpuColor, height: 36, showBottomLabels: false);
        _gDed.Card.Margin = new Thickness(0, 0, 0, 6);
        _gShr = new PerfGraph(_t, L.T("共有 GPU メモリ"), shrMax, GpuColor, height: 36, showBottomLabels: false);
        _body.Children.Add(_gDed.Card);
        _body.Children.Add(_gShr.Card);

        var details = new Grid { Margin = new Thickness(2, 10, 2, 0) };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftGrid = new UniformGrid { Columns = 2 };
        _pctVal = PerfViewKit.MakeBigMetric(_t, leftGrid, L.T("使用率"), "0%", fontSize: 16);
        _dedVal = PerfViewKit.MakeBigMetric(_t, leftGrid, L.T("専用 GPU メモリ"), "—", fontSize: 16);
        _gpuMemVal = PerfViewKit.MakeBigMetric(_t, leftGrid, L.T("GPU メモリ"), "—", fontSize: 16);
        _shrVal = PerfViewKit.MakeBigMetric(_t, leftGrid, L.T("共有 GPU メモリ"), "—", fontSize: 16);
        _tempVal = PerfViewKit.MakeBigMetric(_t, leftGrid, L.T("温度"), "—", fontSize: 16);
        details.Children.Add(leftGrid);

        var right = new StackPanel();
        if (!string.IsNullOrEmpty(gpu?.DriverVersion)) PerfViewKit.KvRow(_t, right, L.T("ドライバー バージョン"), gpu.DriverVersion);
        if (!string.IsNullOrEmpty(gpu?.DriverDate)) PerfViewKit.KvRow(_t, right, L.T("ドライバーの日付"), gpu.DriverDate);
        if (!string.IsNullOrEmpty(gpu?.DirectXVersion)) PerfViewKit.KvRow(_t, right, L.T("DirectX バージョン"), gpu.DirectXVersion);
        Grid.SetColumn(right, 2);
        details.Children.Add(right);
        _body.Children.Add(details);

        _body.Children.Add(PopupKit.FooterLink("", L.T("タスク マネージャーを開く"), SystemActions.OpenTaskManager));
        UpdateValues();
    }

    private void TickRefresh()
    {
        if (_sampling) return;
        _sampling = true;
        Task.Run(PerfDevices.SampleGpus).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            _sampling = false;
            if (_gpus.Count == 0 && PerfDevices.GetGpusCached().Count > 0)
            {
                _gpus = PerfDevices.GetGpusCached();
                var primary = _gpus.OrderByDescending(g => g.DedicatedGb).FirstOrDefault();
                _selectedIndex = primary?.Index ?? 0;
                BuildLayout();
                return;
            }
            UpdateValues();
        }), TaskScheduler.Default);
    }

    private void UpdateValues()
    {
        var gpu = _gpus.FirstOrDefault(g => g.Index == _selectedIndex) ?? _gpus.FirstOrDefault();
        if (gpu == null) return;
        var h = PerfDevices.GetGpuHistory(gpu.Index);
        var live = h.Last;

        _pctVal!.Text = $"{live.OverallPct:0}%";
        _dedVal!.Text = $"{live.DedicatedUsedGb:0.0}/{gpu.DedicatedGb:0.0} GB";
        _shrVal!.Text = $"{live.SharedUsedGb:0.0}/{gpu.SharedGb:0.0} GB";
        _gpuMemVal!.Text = $"{live.DedicatedUsedGb + live.SharedUsedGb:0.0}/{gpu.DedicatedGb + gpu.SharedGb:0.0} GB";
        _tempVal!.Text = live.TempC is int tc ? $"{tc} °C" : "—";

        _g3d!.Set(h.E3d, 100, topRightText: $"{live.Pct3D:0}%");
        _gCopy!.Set(h.Copy, 100, topRightText: $"{live.PctCopy:0}%");
        _gEnc!.Set(h.Encode, 100, topRightText: $"{live.PctEncode:0}%");
        _gDec!.Set(h.Decode, 100, topRightText: $"{live.PctDecode:0}%");
        _gDed!.Set(h.DedGb, Math.Max(0.1, gpu.DedicatedGb));
        _gShr!.Set(h.ShrGb, Math.Max(0.1, gpu.SharedGb));
    }
}
