using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ManagedShell.WindowsTasks;
using ModernShell.Core;
using ModernShell.Native;
using Forms = System.Windows.Forms;

namespace ModernShell.UI;

/// <summary>
/// 複数モニター: メイン以外のモニターにも（簡易の）タスクバーを出す。
/// 起動中のアプリのボタンはメインと同じようにすべて並べ、右端に時計を置く。
/// 設定「複数のモニターにタスクバーを表示」がオンで、モニターが 2 つ以上のときだけ動く。
/// </summary>
public sealed partial class TaskbarController
{
    private sealed class SecondaryBar
    {
        public required string Screen;
        public required AppBarReservation Reservation;
        public AppBarReservation? TopReservation;
        public required BarSurface Surface;
        public BarSurface? TopSurface;
        public required StackPanel Apps;
        public required TextBlock Time, Date;
        public MagnifyEngine? Magnify;
    }

    private readonly List<SecondaryBar> _secondaries = new();

    /// <summary>複数モニター表示が有効か（設定がオンで、モニターが 2 つ以上）。</summary>
    private bool MultiMonitorActive => _settings.MultiMonitorTaskbar && Forms.Screen.AllScreens.Length > 1;

    private static string ScreenNameOf(ApplicationWindow w)
    {
        try { return Forms.Screen.FromHandle(w.Handle).DeviceName; }
        catch { return ""; }
    }

    private static string PrimaryScreenName => Forms.Screen.PrimaryScreen?.DeviceName ?? "";

    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmonitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Win32.POINT pt, uint flags);

    private static Win32.RECT BoundsOf(string screen)
    {
        var s = Forms.Screen.AllScreens.FirstOrDefault(x => x.DeviceName == screen) ?? Forms.Screen.PrimaryScreen!;
        return new Win32.RECT { Left = s.Bounds.Left, Top = s.Bounds.Top, Right = s.Bounds.Right, Bottom = s.Bounds.Bottom };
    }

    private static double ScaleOf(string screen)
    {
        try
        {
            var b = BoundsOf(screen);
            var mon = MonitorFromPoint(new Win32.POINT { X = (b.Left + b.Right) / 2, Y = (b.Top + b.Bottom) / 2 }, 2);
            if (GetDpiForMonitor(mon, 0, out var dx, out _) == 0 && dx > 0) return dx / 96.0;
        }
        catch { }
        return 1.0;
    }

    /// <summary>メイン以外のモニターのバーを作る（作り直しのたびに呼ぶ）。</summary>
    private void BuildSecondaries()
    {
        DisposeSecondaries();
        if (!MultiMonitorActive) return;
        var t = Theme.Current;
        double h = _settings.TaskbarHeight;
        foreach (var screen in Forms.Screen.AllScreens.Where(s => !s.Primary))
        {
            string name = screen.DeviceName;
            var apps = new StackPanel { Orientation = Flow, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            bool compactClock = DockMode && StatusTileH < 28;
            var time = UiKit.Label("", DockMode ? (compactClock ? 11 : 12) : 13, t.Text, DockMode ? FontWeights.SemiBold : FontWeights.Normal);
            var date = UiKit.Label("", DockMode ? (compactClock ? 10.5 : 11) : 11, t.TextSecondary);
            var clock = new StackPanel
            {
                Orientation = DockMode ? Orientation.Horizontal : Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0),
            };
            time.HorizontalAlignment = date.HorizontalAlignment = HorizontalAlignment.Center;
            time.TextAlignment = date.TextAlignment = TextAlignment.Center;
            if (DockMode)
            {
                date.Margin = new Thickness(0, 0, compactClock ? 4 : 6, 0);
                date.VerticalAlignment = time.VerticalAlignment = VerticalAlignment.Center;
                clock.Children.Add(date);
                clock.Children.Add(time);
            }
            else
            {
                clock.Children.Add(time);
                if (!Vertical) clock.Children.Add(date);
            }
            if (!Vertical && TimeHidden) time.Visibility = Visibility.Collapsed;

            BarSurface surface;
            BarSurface? topSurface = null;
            AppBarReservation reservation;
            AppBarReservation? topReservation = null;
            SecondaryBar bar;

            if (DockMode)
            {
                double statusH = Math.Clamp(_settings.StatusBarHeight, 24, 44);
                var topGrid = new Grid();
                topGrid.Children.Add(new Border { Height = 1, Background = t.Stroke, VerticalAlignment = VerticalAlignment.Bottom });
                if (StartAtLeftEdge)
                    Place(topGrid, SecondaryStartButton(t, StatusTileH), 0, Alignment.Start);
                Place(topGrid, clock, 0, Alignment.End);
                topSurface = new BarSurface(BarSurface.Anchor.Fill, statusH, _settings, false) { Foreground = t.Text };
                topSurface.SetBody(topGrid);
                topReservation = new AppBarReservation
                {
                    MonitorProvider = () => BoundsOf(name),
                    ScaleProvider = () => ScaleOf(name),
                    AutoHide = _settings.AutoHideTaskbar,
                };

                surface = new BarSurface(BarSurface.Anchor.Center, h, _settings, false) { Foreground = t.Text };
                FrameworkElement dockBody = StartAtLeftEdge ? apps : Stack(SecondaryStartButton(t), Divider(), apps);
                surface.SetBody(Island(dockBody));
                reservation = new AppBarReservation
                {
                    MonitorProvider = () => BoundsOf(name),
                    ScaleProvider = () => ScaleOf(name),
                    AutoHide = _settings.AutoHideTaskbar || _settings.AutoHideDock || _settings.OverlayDock,
                };
                bar = new SecondaryBar { Screen = name, Reservation = reservation, TopReservation = topReservation, Surface = surface, TopSurface = topSurface, Apps = apps, Time = time, Date = date };
                _secondaries.Add(bar);
                topSurface.Show();
                surface.Show();
                surface.ContentSizeChanged += () => ArrangeSecondary(bar);
                topReservation.PositionChanged += () => ArrangeSecondary(bar);
                topReservation.FullscreenChanged += _ => ArrangeSecondary(bar);
                reservation.PositionChanged += () => ArrangeSecondary(bar);
                reservation.FullscreenChanged += _ => ArrangeSecondary(bar);
                topReservation.Reserve(TaskbarEdge.Top, statusH);
                reservation.Reserve(TaskbarEdge.Bottom, h + Margins.across * 2);
            }
            else
            {
                var grid = new Grid();
                bool center = _settings.TaskbarAlignment == TaskbarAlignment.Center;
                foreach (var len in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, center ? new GridLength(1, GridUnitType.Star) : GridLength.Auto })
                {
                    if (Vertical) grid.RowDefinitions.Add(new RowDefinition { Height = len });
                    else grid.ColumnDefinitions.Add(new ColumnDefinition { Width = len });
                }
                Place(grid, apps, center ? 1 : 0, center ? Alignment.Center : Alignment.Start);
                Place(grid, clock, 2, Alignment.End);

                surface = new BarSurface(BarSurface.Anchor.Fill, h, _settings, Vertical) { Foreground = t.Text };
                surface.SetBody(grid);
                reservation = new AppBarReservation
                {
                    MonitorProvider = () => BoundsOf(name),
                    ScaleProvider = () => ScaleOf(name),
                };
                bar = new SecondaryBar { Screen = name, Reservation = reservation, Surface = surface, Apps = apps, Time = time, Date = date };
                _secondaries.Add(bar);
                surface.Show();
                reservation.PositionChanged += () => ArrangeSecondary(bar);
                reservation.FullscreenChanged += _ => ArrangeSecondary(bar);
                reservation.Reserve(Edge, h);
            }
            Log.Info($"secondary bar: {name} {BoundsOf(name).Left},{BoundsOf(name).Top} scale={ScaleOf(name)}");
        }

        RebuildSecondaryApps();
        UpdateSecondaryClocks(DateTime.Now);
    }

    private void DisposeSecondaries()
    {
        foreach (var s in _secondaries)
        {
            try { s.Magnify?.Dispose(); } catch { }
            try { s.Surface.Close(); } catch { }
            try { s.TopSurface?.Close(); } catch { }
            try { s.Reservation.Dispose(); } catch { }
            try { s.TopReservation?.Dispose(); } catch { }
        }
        _secondaries.Clear();
    }

    private void ArrangeSecondary(SecondaryBar bar)
    {
        if (_disposed) return;
        bool fs = bar.Reservation.IsFullscreenAppActive || (bar.TopReservation?.IsFullscreenAppActive ?? false);
        if (bar.TopSurface is { IsLoaded: true } topS && bar.TopReservation != null)
        {
            var tr = bar.TopReservation.Rect;
            if (tr.Width > 0 && tr.Height > 0) topS.MoveTo(tr.Left, tr.Top, tr.Width, tr.Height, bottomMost: fs);
        }
        if (!bar.Surface.IsLoaded) return;
        var r = bar.Reservation.Rect;
        if (r.Width <= 0 || r.Height <= 0) return;
        if (bar.Surface.Placement == BarSurface.Anchor.Center)
        {
            int insetPx = (int)Math.Round(bar.Surface.Inset * bar.Surface.Scale);
            int acrossPx = (int)Math.Round(Margins.across * bar.Surface.Scale);
            int vw = Math.Max(1, bar.Surface.PixelSize.w - insetPx * 2);
            int vh = Math.Max(1, bar.Surface.PixelSize.h - insetPx * 2);
            int x = r.Left + (r.Width - vw) / 2;
            int y = r.Bottom - acrossPx - vh;
            bar.Surface.MoveTo(x - insetPx, y - insetPx, bottomMost: fs);
        }
        else bar.Surface.MoveTo(r.Left, r.Top, r.Width, r.Height, bottomMost: fs);
    }

    /// <summary>メイン以外のモニターのバーのボタンを作り直す（RebuildApps のあとに呼ぶ）。</summary>
    private void RebuildSecondaryApps()
    {
        foreach (var bar in _secondaries)
        {
            bar.Apps.Children.Clear();
            bar.Magnify?.Dispose();
            _currentMag = bar.Magnify = NewMagnify(bar.Apps);
            // メインと同じ並び: ピン留め（ピン留めの順）→ そうでないもの（_order の順）
            var groups = BuildGroups(TaskWindows(), withPins: true);
            foreach (var g in groups.Where(x => x.Pinned == null && !_order.Contains(x.Key))) _order.Add(g.Key);
            // 起動していないピン留めはサブには出さない
            var pinnedRunning = groups.Where(g => g.Pinned != null && g.Windows.Count > 0).ToList();
            var unpinnedRunning = groups.Where(g => g.Pinned == null).OrderBy(g => _order.IndexOf(g.Key)).ToList();
            foreach (var g in pinnedRunning)
            {
                var tile = AppButton(g);
                foreach (var w in g.Windows) _buttonFor.TryAdd(w.Handle, tile);
                bar.Apps.Children.Add(tile);
            }
            if (DockMode && pinnedRunning.Count > 0 && unpinnedRunning.Count > 0)
                bar.Apps.Children.Add(new Border
                {
                    Width = 1, Height = TileH * 0.55, Background = Theme.Current.Divider,
                    Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center,
                });
            foreach (var g in unpinnedRunning)
            {
                var tile = AppButton(g);
                foreach (var w in g.Windows) _buttonFor.TryAdd(w.Handle, tile);
                bar.Apps.Children.Add(tile);
            }
            bar.Apps.Visibility = bar.Apps.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        _currentMag = null;
    }

    private void UpdateSecondaryClocks(DateTime now)
    {
        foreach (var bar in _secondaries)
        {
            bar.Time.Text = ClockStacked ? now.Hour + "\n" + now.ToString("mm") : Vertical ? now.ToString("H:mm") : FormatTime(now);
            bar.Date.Text = Vertical ? now.ToString("M/d", L.Culture) : FormatDate(now);
        }
    }

    private Tile SecondaryStartButton(Theme t, double? tileHOverride = null)
    {
        double th = tileHOverride ?? TileSize.Height;
        double tw = Math.Max(th, IconSz + 16);
        double logoSz = tileHOverride is double oh ? Math.Round(Math.Clamp(oh * 0.58, 12, 20)) : Math.Round(IconSz * 0.75);
        var start = new Tile { Width = tw, Height = th, Margin = Gap, Child = UiKit.StartLogo(logoSz, t.AccentBrush), ToolTip = L.T("スタート") };
        start.Click += x => { TakeForeground(x); StartClicked?.Invoke(); };
        return start;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        // モニターの増減・並べ替えのあと、少し待って（切り替えの途中は位置が定まらない）作り直す
        if (_disposed || !_settings.MultiMonitorTaskbar) return;
        Kick(_displayDebounce);
    });
}
