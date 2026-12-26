using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using ModernShell.Core;
using ModernShell.Native;
using Forms = System.Windows.Forms;

namespace ModernShell.UI;

/// <summary>タスクバー右側: トレイアイコン（常に表示 / 「^」の一覧 / ドラッグでの出し入れ）、クイック設定、時計。</summary>
public sealed partial class TaskbarController
{
    // ------------------------------------------------------------------
    // 右側（トレイアイコン / クイック設定 / 時計）

    /// <summary>トレイアイコンのウィジェットの中身: 「^」ボタンと、常に表示するアイコン。アイコンの扱い（ドラッグ・ピン留め・アプリへの転送）は今までどおり。</summary>
    private FrameworkElement TrayWidgetElement()
    {
        var p = new StackPanel
        {
            Orientation = Flow, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Background = Brushes.Transparent,
        };

        // 「^」ボタン: 開く向き（画面の内側）を指す山形
        // 下のバーと同じ「上向きの山形」を回して使う（左右専用のグリフに頼らない）
        double chevronAngle = (DockMode ? TaskbarEdge.Top : Edge) switch { TaskbarEdge.Top => 180, TaskbarEdge.Left => 90, TaskbarEdge.Right => 270, _ => 0 };
        var chevronGlyph = UiKit.Glyph("\uE70E", 12);
        chevronGlyph.RenderTransformOrigin = new Point(0.5, 0.5);
        _chevronRotate = new RotateTransform(chevronAngle);
        _chevronBase = chevronAngle;
        chevronGlyph.RenderTransform = _chevronRotate;
        double th = StatusTileH;
        _overflowButton = new Tile
        {
            Width = Vertical ? th - 4 : 28, Height = Vertical ? 28 : th - 4,
            Child = chevronGlyph, ToolTip = L.T("隠れているインジケーターを表示"),
        };
        _overflowButton.Click += ShowOverflow;
        _overflowButton.RightClick += ShowOverflowMenu;
        MakeOverflowDropTarget(_overflowButton, passUnpinnedToBar: true); // 「^」の上に落としてもしまえる
        p.Children.Add(_overflowButton);

        _trayIcons = new StackPanel { Orientation = Flow, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        p.Children.Add(_trayIcons);
        MakeTrayDropTarget(p);

        // ほかのウィジェットと同じ二重の作り: 内側のカード（薄い背景と縁）と、外側のタイル（ホバーで濃く・ポップアップ中は枠線）
        var t = Theme.Current;
        var card = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = t.Corner(6), Child = p,
            Padding = Vertical ? new Thickness(0, 2, 0, 2) : new Thickness(2, 0, 2, 0),
        };
        if (Vertical) card.Width = StatusTileH; else card.Height = StatusTileH;
        BarWidget.PaintFrame(card, _settings.HasWidgetBackground("tray"));
        var tile = new Tile { Child = card, Margin = Gap, Padding = new Thickness(0), Tag = "tray", HoverHighlight = false };
        // アイコンの上の右クリックはアプリへ送るので、ここに来るのは余白の右クリック
        tile.RightClick += x => Highlight(x, ShowIconMenuPopup(x, BarWidgetMenu("tray", hasBackground: true).ToList()));
        _trayWidgetTile = tile;
        return _trayWidgetTile;
    }

    private Tile? _trayWidgetTile;

    /// <summary>タスクバー右側: トレイのウィジェット（バーのウィジェットの位置）、クイック設定、時計。</summary>
    private StackPanel TrayGroup(Theme t)
    {
        var p = new StackPanel { Orientation = Flow, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if (_barHosts.TryGetValue("Tray", out var barWidgets)) p.Children.Add(barWidgets);

        _trayTailEl = barWidgets; // ここより右へ落とすと「バーの右端」

        MeasureClock();
        bool compactClock = DockMode && StatusTileH < 28;
        _time = UiKit.Label("", compactClock ? 11 : 12, weight: FontWeights.SemiBold);
        _date = UiKit.Label("", compactClock ? 10.5 : 11);
        _date.Opacity = 0.78;
        System.Windows.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);
        System.Windows.Documents.Typography.SetNumeralAlignment(_date, FontNumeralAlignment.Tabular);
        var clockAlign = Vertical ? HorizontalAlignment.Center : _settings.ClockAlign switch { ClockAlign.Left => HorizontalAlignment.Left, ClockAlign.Center => HorizontalAlignment.Center, _ => HorizontalAlignment.Right };
        _time.HorizontalAlignment = _date.HorizontalAlignment = clockAlign;
        _time.TextAlignment = _date.TextAlignment = clockAlign switch { HorizontalAlignment.Left => TextAlignment.Left, HorizontalAlignment.Center => TextAlignment.Center, _ => TextAlignment.Right };
        // 縦のバーでは文字が省略記号（…）にならないよう、省略せず、中央に揃える
        if (Vertical)
        {
            _time.TextTrimming = _date.TextTrimming = TextTrimming.None;
            _time.TextAlignment = _date.TextAlignment = TextAlignment.Center;
        }
        var clockStack = new StackPanel
        {
            Orientation = DockMode ? Orientation.Horizontal : Orientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        if (DockMode)
        {
            _date.Margin = new Thickness(0, 0, compactClock ? 4 : 6, 0);
            _date.VerticalAlignment = _time.VerticalAlignment = VerticalAlignment.Center;
            clockStack.Children.Add(_date);
            clockStack.Children.Add(_time);
        }
        else
        {
            clockStack.Children.Add(_time);
            clockStack.Children.Add(_date);
        }
        if (!Vertical && TimeHidden) _time.Visibility = Visibility.Collapsed;
        if (ClockStacked || (Vertical && !_dateFits) || (!Vertical && _settings.ClockDateFormat == ClockDateFormat.Hidden)) _date.Visibility = Visibility.Collapsed; // 低い・細いバーでは日付を省略（ツールチップで確認）
        var clock = new Tile
        {
            Padding = Vertical ? new Thickness(0, 6, 0, 6) : new Thickness(compactClock ? 6 : 10, 0, compactClock ? 6 : 10, 0), Margin = Vertical ? new Thickness(0, 2, 0, 2) : new Thickness(2, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Child = clockStack, ToolTip = L.T("通知とカレンダー (Win+N)"),
        };
        if (Vertical) clock.Width = StatusTileH; else clock.Height = StatusTileH;
        clock.Click += x => { TakeForeground(x); SystemActions.NotificationCenter(); };
        if (!_settings.BarWidgets.Contains("clock")) p.Children.Add(clock); // 時計のウィジェットがオンなら、そちらを使う
        if (_barHosts.TryGetValue("End", out var endWidgets)) p.Children.Add(endWidgets); // バーの右端（時計よりも右）
        return p;
    }

    private Tile ShowDesktopSliver()
    {
        // バーの端に置く細い「デスクトップの表示」ボタン（縦のバーでは横長）
        var desk = new Tile
        {
            Width = Vertical ? StatusTileH : 10, Height = Vertical ? 10 : StatusTileH, CornerRadius = new CornerRadius(0),
            Margin = Vertical ? new Thickness(0, 4, 0, 0) : new Thickness(4, 0, 0, 0), ToolTip = L.T("デスクトップの表示"),
        };
        desk.Click += _ => SystemActions.ShowDesktop();
        return desk;
    }

    private static bool Visible(ManagedShell.WindowsTray.NotifyIcon i) =>
        !i.IsHidden && !ShellHost.HiddenSystemIcons.Contains(i.GUID.ToString());

    private IEnumerable<ManagedShell.WindowsTray.NotifyIcon> Icons(ICollectionView? view) =>
        view?.Cast<ManagedShell.WindowsTray.NotifyIcon>().Where(Visible) ?? Enumerable.Empty<ManagedShell.WindowsTray.NotifyIcon>();

    private void RebuildTray()
    {
        StallDetector.Phase = "taskbar: tray";
        if (_trayIcons == null || _overflowButton == null) return;
        _trayIcons.Children.Clear();
        var pinned = Icons(_shell.Tray?.PinnedIcons).OrderBy(i => i.PinOrder).ToList();
        var reorder = new LiveReorder(_trayIcons, Flow, (from, to) => MoveTrayIcon(pinned, from, to))
        {
            // 上へ引き出すと「^」の一覧が開き、そこへ落とせばしまえる（Windows と同じ）
            DragOut = el => { if (el.Tag is ManagedShell.WindowsTray.NotifyIcon ni) StartTrayDrag(ni, el); },
            // 横に動かして「^」の上に来たときも、しまう操作へ切り替える
            LeaveWhen = e => _overflowButton is { IsVisible: true } b && IsOver(b, e),
        };
        foreach (var icon in pinned)
        {
            StallDetector.Phase = $"taskbar: tray icon {icon.Title}";
            Watch(icon);
            _trayIcons.Children.Add(TrayIconTile(icon, editable: false, reorder));
        }
        StallDetector.Phase = "taskbar: tray overflow";
        _overflowButton.Visibility = Icons(_shell.Tray?.UnpinnedIcons).Any() || _trayEditMode ? Visibility.Visible : Visibility.Collapsed;
        if (_trayWidgetTile != null) _trayWidgetTile.Visibility = pinned.Count > 0 || _overflowButton.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed; // 何もないときは、空のカードを出さない
        if (Vertical) Log.Info($"tray: pinned={pinned.Count} unpinned={Icons(_shell.Tray?.UnpinnedIcons).Count()} overflowButton={_overflowButton.Visibility}");
        if (_overflowPopup?.IsOpen == true) FillOverflow();
        PruneWatched();
    }

    /// <summary>トレイアイコン 1 個。マウス操作はそのままアプリへ転送する（右クリックメニューもアプリ自身が出す）。</summary>
    private Tile TrayIconTile(ManagedShell.WindowsTray.NotifyIcon icon, bool editable, LiveReorder? reorder = null, bool dragToBar = false)
    {
        var img = UiKit.Icon(icon.Icon, 16);
        var grid = new Grid();
        grid.Children.Add(img);
        if (editable && _trayEditMode)
        {
            grid.Children.Add(new Border
            {
                Width = 8, Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Background = icon.IsPinned ? Theme.Current.AccentBrush : Theme.Current.TextSecondary, Margin = new Thickness(0, -4, -6, 0),
            });
        }
        double iconLong = 32, iconShort = Math.Min(36, TileH - 4);
        var tile = new Tile
        {
            Width = Vertical ? iconShort : iconLong, Height = Vertical ? iconLong : iconShort,
            Margin = Vertical ? new Thickness(0, 1, 0, 1) : new Thickness(1, 0, 1, 0), Child = grid, ToolTip = icon.Title, Tag = icon,
        };

        if (editable && _trayEditMode)
        {
            tile.Click += _ =>
            {
                if (icon.IsPinned) icon.Unpin(); else icon.Pin();
                _shell.SavePinnedTray(_settings);
                RebuildTray();
            };
            if (icon.IsPinned) reorder?.Add(tile); // 常に表示するアイコン同士はドラッグで並べ替え
            return tile;
        }

        int dbl = Forms.SystemInformation.DoubleClickTime;
        tile.MouseEnter += (_, _) => { SetPlacement(icon, tile); icon.IconMouseEnter(MouseHelper.GetCursorPositionParam()); };
        tile.MouseLeave += (_, _) => icon.IconMouseLeave(MouseHelper.GetCursorPositionParam());
        tile.MouseMove += (_, _) => icon.IconMouseMove(MouseHelper.GetCursorPositionParam());
        // 並べ替え可能なアイコンは、左ボタンの押下をすぐにはアプリへ送らず、離したときに「ドラッグでなかった」場合だけ
        // 押下 → 解放の順に送る（ドラッグ中にアプリのメニューが開かないように）
        reorder?.Add(tile);
        bool deferLeft = reorder != null || dragToBar;
        Point? downAt = null;
        bool draggedOut = false;
        tile.PreviewMouseDown += (_, e) =>
        {
            SetPlacement(icon, tile);
            if (deferLeft && e.ChangedButton == MouseButton.Left)
            {
                downAt = e.GetPosition(tile);
                draggedOut = false;
                if (dragToBar) e.Handled = true;
                return;
            }
            TakeForeground(tile); // 前面のアプリが何であっても、フライアウトやメニューを開けるように
            icon.IconMouseDown(e.ChangedButton, MouseHelper.GetCursorPositionParam(), dbl);
            e.Handled = true;
        };
        if (dragToBar)
        {
            // 「^」の中のアイコンをタスクバーへドラッグ → 常に表示（Windows と同じ）
            tile.PreviewMouseMove += (_, e) =>
            {
                if (downAt is not { } p0 || e.LeftButton != MouseButtonState.Pressed) return;
                var d = e.GetPosition(tile) - p0;
                if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
                downAt = null;
                draggedOut = true;
                StartTrayDrag(icon, tile);
            };
        }
        tile.PreviewMouseUp += (_, e) =>
        {
            if (deferLeft && e.ChangedButton == MouseButton.Left)
            {
                downAt = null;
                if (draggedOut || reorder?.IsDragging == true) return; // ドラッグだった
                if (reorder?.ConsumeDragged() == true) return;
                SetPlacement(icon, tile);
                TakeForeground(tile);
                icon.IconMouseDown(MouseButton.Left, MouseHelper.GetCursorPositionParam(), dbl);
            }
            SetPlacement(icon, tile);
            icon.IconMouseUp(e.ChangedButton, MouseHelper.GetCursorPositionParam(), dbl);
            // 「^」の一覧はアイコンをクリックしても閉じない（Windows と同じ。ダブルクリックや、右クリックメニューを
            // 出したままどのアイコンかを見られるように）。外をクリック・Esc・「^」で閉じる
            e.Handled = true;
        };
        return tile;
    }

    // ---- トレイアイコンのドラッグで「常に表示」⇔「^ の中にしまう」 ----

    /// <summary>トレイアイコンのドラッグを始める。「^」の一覧を開いておき、そこへ落とせばしまう、タスクバーへ落とせば常に表示。</summary>
    private void StartTrayDrag(ManagedShell.WindowsTray.NotifyIcon icon, FrameworkElement source)
    {
        if (_overflowButton == null) return;
        _overflowButton.Visibility = Visibility.Visible;
        if (_overflowPopup?.IsOpen != true) ShowOverflow(_overflowButton);
        if (_overflowPopup != null) _overflowPopup.StaysOpen = true; // ドラッグ中に閉じないように
        _overflowButton.IsHitTestVisible = true; // 「^」自体にも落とせるように（開閉トグルのための無効化を解除）
        // 常に表示するアイコンが 1 つもないと、バー側の落とし先が「^」しかなく狙いにくい。先頭に空きの枠を開けておく
        if (!icon.IsPinned && _trayIcons != null && !_trayIcons.Children.OfType<FrameworkElement>().Any(x => x.Tag is ManagedShell.WindowsTray.NotifyIcon))
            ShowTrayDropLine(0);
        try { DragDrop.DoDragDrop(source, new DataObject("ModernShell.TrayIcon", icon), DragDropEffects.Move); }
        catch (Exception ex) { Log.Error("tray drag", ex); }
        if (_overflowPopup?.IsOpen == true) _overflowPopup.StaysOpen = _trayEditMode;
        ClearTrayDropLine();
    }

    private static bool IsOver(FrameworkElement el, MouseEventArgs e)
    {
        var p = e.GetPosition(el);
        return p.X >= 0 && p.Y >= 0 && p.X < el.ActualWidth && p.Y < el.ActualHeight;
    }

    private static ManagedShell.WindowsTray.NotifyIcon? DraggedIcon(DragEventArgs e) =>
        e.Data.GetData("ModernShell.TrayIcon") as ManagedShell.WindowsTray.NotifyIcon;

    /// <summary>タスクバー側（トレイ部分）をドロップ先にする。落とした位置に「常に表示」で入れる。</summary>
    private void MakeTrayDropTarget(Panel trayGroup)
    {
        trayGroup.AllowDrop = true;
        if (trayGroup.Background == null) trayGroup.Background = Brushes.Transparent;
        trayGroup.DragOver += (_, e) =>
        {
            if (DraggedIcon(e) is not { } icon || _trayIcons == null) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
            e.Effects = DragDropEffects.Move;
            ShowTrayDropLine(TrayInsertIndex(e));
            e.Handled = true;
        };
        // 子要素の間を移るときにも DragLeave が来るので、本当にトレイ部分の外に出たときだけ隙間を閉じる
        trayGroup.DragLeave += (_, e) =>
        {
            var p = e.GetPosition(trayGroup);
            if (p.X >= 0 && p.Y >= 0 && p.X < trayGroup.ActualWidth && p.Y < trayGroup.ActualHeight) return;
            ClearTrayDropLine();
        };
        trayGroup.Drop += (_, e) =>
        {
            ClearTrayDropLine();
            if (DraggedIcon(e) is not { } icon || _trayIcons == null) return;
            var pinned = _trayIcons.Children.OfType<FrameworkElement>().Select(t => t.Tag).OfType<ManagedShell.WindowsTray.NotifyIcon>().ToList();
            int index = TrayInsertIndex(e);
            int position = index < pinned.Count ? pinned[index].PinOrder : (_shell.Tray?.PinnedNotifyIcons.Length ?? 0);
            icon.Pin(position); // しまってあったアイコンは常に表示に、常に表示のアイコンはその位置へ移動
            _shell.SavePinnedTray(_settings);
            RebuildTray();
            if (_overflowPopup?.IsOpen == true) FillOverflow();
            e.Handled = true;
        };
    }

    /// <summary>カーソル位置が、常に表示しているアイコンの何番目の前にあたるか（隙間は数えない）。</summary>
    private int TrayInsertIndex(DragEventArgs e)
    {
        if (_trayIcons == null) return 0;
        int i = 0;
        foreach (var el in _trayIcons.Children.OfType<FrameworkElement>().Where(x => x.Tag is ManagedShell.WindowsTray.NotifyIcon))
        {
            var pos = e.GetPosition(el);
            if (Vertical ? pos.Y < el.ActualHeight / 2 : pos.X < el.ActualWidth / 2) return i;
            i++;
        }
        return i;
    }

    // ドロップ位置に開く隙間。位置が変わったら古い隙間は縮めて消し、新しい隙間を広げる（隣のアイコンがぬるっとよける）
    private Border? _dropGap;
    private int _dropGapIndex = -1;

    private void ShowTrayDropLine(int index)
    {
        if (_trayIcons == null || index == _dropGapIndex) return;
        _dropGapIndex = index;
        CollapseGap(_dropGap);
        double pitch = 32 + 2;
        var gap = new Border
        {
            CornerRadius = new CornerRadius(4), Margin = Vertical ? new Thickness(0, 1, 0, 1) : new Thickness(1, 0, 1, 0),
            BorderBrush = Theme.Current.AccentBrush, BorderThickness = new Thickness(1), Background = Theme.Current.Hover, IsHitTestVisible = false,
        };
        // 並べる向きの大きさを 0 から広げる（もう一方は固定）
        if (Vertical) { gap.Width = Math.Min(36, TileH) - 8; gap.Height = 0; }
        else { gap.Width = 0; gap.Height = Math.Min(36, TileH) - 8; }
        // 隙間を除いたアイコンの index 番目の直前に入れる
        int child = 0, seen = 0;
        for (; child < _trayIcons.Children.Count; child++)
        {
            if (_trayIcons.Children[child] is FrameworkElement { Tag: ManagedShell.WindowsTray.NotifyIcon })
            {
                if (seen == index) break;
                seen++;
            }
        }
        _trayIcons.Children.Insert(child, gap);
        gap.BeginAnimation(Vertical ? FrameworkElement.HeightProperty : FrameworkElement.WidthProperty,
            new DoubleAnimation(0, pitch - 2, ModernShell.Core.Anim.Fixed(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        _dropGap = gap;
    }

    private void CollapseGap(Border? gap)
    {
        if (gap == null || _trayIcons == null) return;
        var a = new DoubleAnimation(Vertical ? gap.ActualHeight : gap.ActualWidth, 0, ModernShell.Core.Anim.Fixed(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        a.Completed += (_, _) => _trayIcons?.Children.Remove(gap);
        gap.BeginAnimation(Vertical ? FrameworkElement.HeightProperty : FrameworkElement.WidthProperty, a);
    }

    private void ClearTrayDropLine()
    {
        CollapseGap(_dropGap);
        _dropGap = null;
        _dropGapIndex = -1;
    }

    private static void SetBg(FrameworkElement el, Brush b)
    {
        if (el is Panel p) p.Background = b;
        else if (el is Border bd) bd.Background = b;
    }

    /// <summary>「^」の一覧をドロップ先にする。落としたアイコンは「^」の中にしまう。</summary>
    private void MakeOverflowDropTarget(FrameworkElement area, bool passUnpinnedToBar = false)
    {
        area.AllowDrop = true;
        var normal = Brushes.Transparent;
        area.DragOver += (_, e) =>
        {
            // 「^」ボタン: 一覧から出すアイコンは、バー側（トレイ部分）のドロップ処理に任せる（常に表示が 0 個でも落とせるように）
            if (passUnpinnedToBar && DraggedIcon(e) is { IsPinned: false }) return;
            bool ok = DraggedIcon(e) is { IsPinned: true };
            e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
            SetBg(area, ok ? Theme.Current.Hover : normal);
            e.Handled = true;
        };
        area.DragLeave += (_, _) => SetBg(area, normal);
        area.Drop += (_, e) =>
        {
            SetBg(area, normal);
            if (DraggedIcon(e) is not { IsPinned: true } icon) return;
            icon.Unpin();
            _shell.SavePinnedTray(_settings);
            RebuildTray();
            FillOverflow();
            e.Handled = true;
        };
    }

    /// <summary>「^」の中のアイコンを、保存してある並び順で返す（載っていないものは元の順のまま末尾）。</summary>
    private List<ManagedShell.WindowsTray.NotifyIcon> OrderedUnpinned()
    {
        var order = _settings.OverflowTrayOrder;
        int Rank(ManagedShell.WindowsTray.NotifyIcon i) { int k = order.IndexOf(i.Identifier); return k < 0 ? int.MaxValue : k; }
        return Icons(_shell.Tray?.UnpinnedIcons).OrderBy(Rank).ToList(); // OrderBy は安定ソート
    }

    /// <summary>
    /// 「^」の一覧のアイコンをドラッグして並べ替える。一覧全体を落とし先にして、アイコンの隙間に落としても受け付ける。
    /// カーソルにいちばん近いアイコンの、カーソル側（左半分なら前、右半分なら後）に入る。
    /// </summary>
    private void MakeOverflowReorderPanel(Panel panel)
    {
        panel.AllowDrop = true;
        panel.Background ??= Brushes.Transparent;
        // 入る位置を示す縦線（基準のアイコンの左右どちらかの隙間）。同じ位置のときは何もしない（ちらつき防止）
        Tile? marked = null; bool markedAfter = false; Border? line = null;
        void Mark(Tile? t, bool after = false)
        {
            if (ReferenceEquals(marked, t) && markedAfter == after) return;
            if (line != null && marked?.Child is Panel old) old.Children.Remove(line);
            line = null; marked = t; markedAfter = after;
            if (t?.Child is not Panel p) return;
            line = new Border
            {
                Width = 2, CornerRadius = new CornerRadius(1), Background = Theme.Current.AccentBrush, IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(after ? 0 : -4, 2, after ? -2 : 0, 2),
                HorizontalAlignment = after ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            };
            p.Children.Add(line);
        }
        // カーソルにいちばん近いタイル（隙間も含む外枠で測る）と、その前後どちら側か
        (Tile tile, bool after)? Nearest(DragEventArgs e)
        {
            var pt = e.GetPosition(panel);
            Tile? best = null; double bestD = double.MaxValue; bool after = false;
            foreach (var t in panel.Children.OfType<Tile>())
            {
                var r = t.TransformToAncestor(panel).TransformBounds(new Rect(-t.Margin.Left, -t.Margin.Top, t.ActualWidth + t.Margin.Left + t.Margin.Right, t.ActualHeight + t.Margin.Top + t.Margin.Bottom));
                double dx = Math.Max(Math.Max(r.Left - pt.X, 0), pt.X - r.Right), dy = Math.Max(Math.Max(r.Top - pt.Y, 0), pt.Y - r.Bottom);
                double d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = t; after = pt.X > (r.Left + r.Right) / 2; }
            }
            return best == null ? null : (best, after);
        }
        panel.DragOver += (_, e) =>
        {
            if (DraggedIcon(e) is not { IsPinned: false } || Nearest(e) is not { } n) { Mark(null); return; } // 親（しまう用）の処理へ
            e.Effects = DragDropEffects.Move;
            // 「Aの右」と「Bの左」は同じ隙間なので、いつも「次のアイコンの左」（最後だけ「最後のアイコンの右」）で描く
            var tiles = panel.Children.OfType<Tile>().ToList();
            int at = tiles.IndexOf(n.tile) + (n.after ? 1 : 0);
            if (at < tiles.Count) Mark(tiles[at], false); else Mark(tiles[^1], true);
            e.Handled = true;
        };
        // 子要素の間を移るときにも DragLeave が来るので、本当に一覧の外に出たときだけ消す
        panel.DragLeave += (_, e) =>
        {
            var p = e.GetPosition(panel);
            if (p.X >= 0 && p.Y >= 0 && p.X < panel.ActualWidth && p.Y < panel.ActualHeight) return;
            Mark(null);
        };
        panel.Drop += (_, e) =>
        {
            Mark(null);
            if (DraggedIcon(e) is not { IsPinned: false } d || Nearest(e) is not { } n || n.tile.Tag is not ManagedShell.WindowsTray.NotifyIcon target || target == d) return;
            var list = OrderedUnpinned();
            if (list.IndexOf(d) < 0 || list.IndexOf(target) < 0) return;
            list.Remove(d);
            list.Insert(list.IndexOf(target) + (n.after ? 1 : 0), d);
            var ids = list.Select(i => i.Identifier).ToList();
            ids.AddRange(_settings.OverflowTrayOrder.Where(x => !ids.Contains(x))); // 今は出ていないアイコンの順も残す
            _settings.OverflowTrayOrder = ids;
            _settings.SaveQuiet();
            FillOverflow();
            e.Handled = true;
        };
    }

    /// <summary>常に表示するトレイアイコンの並べ替えを確定する。</summary>
    private void MoveTrayIcon(List<ManagedShell.WindowsTray.NotifyIcon> visible, int from, int to)
    {
        var dragged = visible[from];
        var target = visible[to];
        dragged.Pin(target.PinOrder + (to > from ? 1 : 0));
        _shell.SavePinnedTray(_settings);
        RebuildTray();
    }

    /// <summary>アプリがメニューやポップアップを正しい位置に出せるよう、アイコンの画面上の矩形を渡す。</summary>
    private static void SetPlacement(ManagedShell.WindowsTray.NotifyIcon icon, FrameworkElement el)
    {
        try
        {
            var tl = el.PointToScreen(new Point(0, 0));
            var br = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
            icon.Placement = new NativeMethods.Rect((int)tl.X, (int)tl.Y, (int)br.X, (int)br.Y);
        }
        catch { }
    }

    private void UpdateTrayHostData()
    {
        if (_shell.Tray == null || _trayHost == null || !_trayHost.IsLoaded) return;
        try
        {
            var tl = _trayHost.PointToScreen(new Point(0, 0));
            var br = _trayHost.PointToScreen(new Point(_trayHost.ActualWidth, _trayHost.ActualHeight));
            _shell.Tray.SetTrayHostSizeData(new TrayHostSizeData
            {
                edge = Edge switch
                {
                    TaskbarEdge.Top => NativeMethods.ABEdge.ABE_TOP,
                    TaskbarEdge.Left => NativeMethods.ABEdge.ABE_LEFT,
                    TaskbarEdge.Right => NativeMethods.ABEdge.ABE_RIGHT,
                    _ => NativeMethods.ABEdge.ABE_BOTTOM,
                },
                rc = new NativeMethods.Rect((int)tl.X, (int)tl.Y, (int)br.X, (int)br.Y),
            });
        }
        catch { }
    }

    // 「^」で開く隠れたアイコン一覧
    private RotateTransform? _chevronRotate;
    private double _chevronBase;

    /// <summary>「^」を、一覧が開くときは下向き（反対向き）へ、閉じるときは元の向きへ回す（Windows と同じ）。</summary>
    private void RotateChevron(bool open)
    {
        if (_chevronRotate == null) return;
        double to = _chevronBase + (open ? 180 : 0);
        if (!_settings.AnimateTrayOverflow) { _chevronRotate.BeginAnimation(RotateTransform.AngleProperty, null); _chevronRotate.Angle = to; return; }
        var a = new DoubleAnimation(to, Anim.Ms(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        _chevronRotate.BeginAnimation(RotateTransform.AngleProperty, a);
    }

    private StackPanel? _overflowPanel;
    private TextBlock? _overflowHint;

    private Action? _updateOverflowHint;

    /// <summary>「^」の右クリックメニュー。表示するアイコンの編集を始める／終える。</summary>
    private void ShowOverflowMenu(Tile anchor)
    {
        Flyout.Show(anchor, new List<MenuItemSpec>
        {
            _trayEditMode
                ? new MenuItemSpec("", L.T("完了"), () => SetTrayEdit(anchor, false))
                : new MenuItemSpec("", L.T("表示するアイコンを選ぶ"), () => SetTrayEdit(anchor, true)),
            MenuItemSpec.Separator,
        }.Concat(BarWidgetMenu("tray", hasBackground: true)), FlyoutPlacementFor(anchor));
    }

    private void SetTrayEdit(Tile anchor, bool on)
    {
        _trayEditMode = on;
        anchor.IsHitTestVisible = true;
        if (on && _overflowPopup?.IsOpen != true) { ShowOverflow(anchor); RebuildTray(); return; }
        _updateOverflowHint?.Invoke(); FillOverflow(); RebuildTray();
    }

    private void ShowOverflow(Tile anchor)
    {
        if (_overflowPopup?.IsOpen == true) { _overflowPopup.IsOpen = false; return; } // 編集中（固定表示）に「^」で閉じる
        var t = Theme.Current;
        _overflowPanel = new StackPanel { Margin = new Thickness(6, 6, 6, 0) };
        // アイコンはぼやけないよう大きさを変えず、文字だけを「メニューの文字サイズ」に合わせる
        _overflowHint = UiKit.Label("", 11 * UiKit.PopupScale, t.TextSecondary);
        _overflowHint.TextWrapping = TextWrapping.Wrap;
        _overflowHint.MaxWidth = 6 * 38;
        _overflowHint.Margin = new Thickness(8, 0, 8, 4);

        _updateOverflowHint = () =>
        {
            _overflowHint!.Text = _trayEditMode ? L.T("クリックで表示/非表示を切り替え、「常に表示」の中はドラッグで並べ替えできます") : "";
            _overflowHint.Visibility = _trayEditMode ? Visibility.Visible : Visibility.Collapsed;
        };
        _updateOverflowHint();

        var stack = new StackPanel { Background = Brushes.Transparent };
        MakeOverflowDropTarget(stack);
        stack.Children.Add(_overflowPanel);
        stack.Children.Add(_overflowHint);

        var edge = EdgeFor(anchor);
        _overflowPopup = FluentSurface.Create(stack, anchor, FlyoutPlacementFor(anchor));
        // アイコンのアプリがメニューやウィンドウを出してもすぐには閉じない。閉じるのは、ModernShell 以外の場所のクリック
        // （全体のマウス監視）、タスクバーの他の場所のクリック、Esc、「^」
        _overflowPopup.StaysOpen = true;
        // Windows と同じく「^」ボタンを基準に左右中央へ出す（画面端では自動で内側にずれる）
        FluentSurface.PlaceAligned(_overflowPopup, anchor, edge, _settings.TrayOverflowAlign);
        FluentSurface.UseTaskbarLook(_overflowPopup); // ほかのウィジェットのポップアップと同じ地・枠
        anchor.IsActive = true; // 開いている間は、クリックしたボタン自身の枠を強調する
        _overflowPopup.Closed += (_, _) => { anchor.IsActive = false; RotateChevron(false); if (_trayEditMode) { _trayEditMode = false; RebuildTray(); } };
        FillOverflow();
        if (_settings.AnimateTrayOverflow) FluentSurface.SlideIn(_overflowPopup, edge);
        _overflowPopup.IsOpen = true;
        RotateChevron(true);
        Flyout.ToggleGuard(_overflowPopup, anchor);
    }

    private void FillOverflow()
    {
        if (_overflowPanel == null) return;
        _overflowPanel.Children.Clear();
        var t = Theme.Current;
        // ポップアップ内はバーより間隔を広げる（アイコンがくっついて見えないように）
        const double gap = 3;
        double tileW = Vertical ? Math.Min(36, TileH - 4) : 32;
        Tile Spread(Tile tile) { tile.Margin = new Thickness(gap); return tile; }

        WrapPanel Section(string? title)
        {
            if (title != null)
            {
                var h = UiKit.Label(title, 11 * UiKit.PopupScale, t.TextSecondary, FontWeights.SemiBold);
                h.Margin = new Thickness(4, _overflowPanel!.Children.Count == 0 ? 0 : 8, 0, 4);
                _overflowPanel!.Children.Add(h);
            }
            var w = new WrapPanel { MaxWidth = 6 * (tileW + 2 * gap) }; // Windows と同じく数個ごとに折り返す
            _overflowPanel!.Children.Add(w);
            return w;
        }

        if (_trayEditMode)
        {
            Section(L.T("常に表示（ドラッグで並べ替え）"));
            _overflowPanel.Children.RemoveAt(_overflowPanel.Children.Count - 1); // 折り返しパネルの代わりに 1 行のパネルを使う
            var pinnedRow = new StackPanel { Orientation = Orientation.Horizontal };
            _overflowPanel.Children.Add(pinnedRow);
            var pinnedIcons = Icons(_shell.Tray?.PinnedIcons).OrderBy(i => i.PinOrder).ToList();
            var reorder = new LiveReorder(pinnedRow, Orientation.Horizontal, (from, to) => { MoveTrayIcon(pinnedIcons, from, to); FillOverflow(); });
            foreach (var icon in pinnedIcons)
            {
                Watch(icon);
                pinnedRow.Children.Add(Spread(TrayIconTile(icon, editable: true, reorder)));
            }
            if (pinnedRow.Children.Count == 0) pinnedRow.Children.Add(UiKit.Label(L.T("なし"), 12 * UiKit.PopupScale, t.TextSecondary));
            var others = Section(L.T("「^」の中に表示"));
            foreach (var icon in OrderedUnpinned())
            {
                Watch(icon);
                others.Children.Add(Spread(TrayIconTile(icon, editable: true)));
            }
            if (others.Children.Count == 0) others.Children.Add(UiKit.Label(L.T("なし"), 12 * UiKit.PopupScale, t.TextSecondary));
            return;
        }

        var all = Section(null);
        foreach (var icon in OrderedUnpinned())
        {
            Watch(icon);
            all.Children.Add(Spread(TrayIconTile(icon, editable: true, dragToBar: true)));
        }
        MakeOverflowReorderPanel(all);
        if (all.Children.Count == 0)
            all.Children.Add(new TextBlock { Text = L.T("アイコンはありません"), FontSize = 12 * UiKit.PopupScale, Margin = new Thickness(8), Foreground = t.TextSecondary });
    }

    private static FrameworkElement Spaced(FrameworkElement e) { e.Margin = new Thickness(8, 0, 0, 0); return e; }

    /// <summary>
    /// 縦のバーが細くて「22:31」が横に収まらないとき（時計のボタンの幅はバーの幅 − 6）、時刻を「時」「分」の 2 段で表示する。
    /// 使っているフォントで実際に文字の幅を測って決める（フォントによって数字の幅が違うため）。時計を作るときに 1 回だけ測る。
    /// </summary>
    private bool _clockStacked, _dateFits = true;
    private bool ClockStacked => _clockStacked;
    /// <summary>日付だけ表示する設定（時刻を隠す）。日付も隠すときは、空にならないよう時刻を出す。横のバーのみ。</summary>
    private bool TimeHidden => _settings.ClockTimeFormat == ClockTimeFormat.Hidden && _settings.ClockDateFormat != ClockDateFormat.Hidden;

    private void MeasureClock()
    {
        _clockStacked = false;
        _dateFits = true;
        if (!Vertical) return;
        try
        {
            var typeface = new Typeface(Theme.Current.UiFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            double Width(string s) => new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 12, Brushes.Black, 1.0)
                .WidthIncludingTrailingWhitespace;
            double room = TileH - 2 - 2; // ボタンの枠（左右 1 px ずつ）と少しの余裕を引いた幅
            _clockStacked = Width("00:00") > room;
            _dateFits = Width("00/00") <= room;
        }
        catch { _clockStacked = TileH < 36; _dateFits = TileH >= 38; }
    }

    private void UpdateClock()
    {
        if (!(_settings.GameModeOnFullscreen && _reservation.IsFullscreenAppActive))
            UpdateBarWidgets();
        if (_secondaries.Count > 0) UpdateSecondaryClocks(DateTime.Now);
        if (_time == null || _date == null) return;
        var now = DateTime.Now;
        // 縦のバーは幅が狭いので、秒は出さず、日付も短くする。さらに細いバーでは時刻を「時」「分」の 2 段にする
        _time.Text = ClockStacked ? now.Hour + "\n" + now.ToString("mm") // 1 文字だけの書式（"H"）は標準の書式と見なされて例外になるので使わない
            : Vertical ? now.ToString(_settings.ShowSeconds && !Vertical ? "H:mm:ss" : "H:mm") : FormatTime(now);
        _date.Text = Vertical ? now.ToString("M/d", L.Culture) : FormatDate(now);
    }

    /// <summary>設定の書式で時刻を文字にする。「システム」は Windows の地域設定（短い時刻。秒を表示するときは長い時刻）。</summary>
    private string FormatTime(DateTime now)
    {
        bool sec = _settings.ShowSeconds;
        var sys = System.Globalization.CultureInfo.CurrentCulture;
        return _settings.ClockTimeFormat switch
        {
            ClockTimeFormat.H24 => now.ToString(sec ? "H:mm:ss" : "H:mm", L.Culture),
            ClockTimeFormat.H24Pad => now.ToString(sec ? "HH:mm:ss" : "HH:mm", L.Culture),
            ClockTimeFormat.H12 => now.ToString(sec ? "h:mm:ss tt" : "h:mm tt", L.Culture),
            ClockTimeFormat.Hidden when TimeHidden => "",
            _ => now.ToString(sec ? "T" : "t", sys), // 標準の書式（t = 短い時刻 / T = 長い時刻）。地域設定の形になる
        };
    }

    /// <summary>設定の書式で日付を文字にする。「システム」は Windows の地域設定（短い日付）。</summary>
    private string FormatDate(DateTime now) => _settings.ClockDateFormat switch
    {
        ClockDateFormat.YearMonthDay => now.ToString("yyyy/MM/dd", L.Culture),
        ClockDateFormat.MonthDay => now.ToString("M/d", L.Culture),
        ClockDateFormat.WithWeekday => L.IsEnglish ? now.ToString("ddd, MMM d", L.Culture) : now.ToString("M月d日 (ddd)", L.Culture),
        ClockDateFormat.Hidden => "",
        _ => now.ToString("d", System.Globalization.CultureInfo.CurrentCulture),
    };

    /// <summary>ネットワーク接続とバッテリー残量をアイコンに反映。</summary>
    /// <summary>ネットワークにつながっているか（最後に調べた結果）。</summary>
    private volatile bool _online = true;
    private int _checkingNetwork;

    /// <summary>
    /// ネットワークの状態を別スレッドで調べ直す。全ネットワーク アダプターを列挙するので、スリープ復帰直後や VPN 接続中などは
    /// 数秒かかることがあり、タスクバーのスレッドで呼ぶと固まる（砂時計になってクリックできない）。
    /// </summary>
    private void RefreshNetworkAsync()
    {
        if (System.Threading.Interlocked.Exchange(ref _checkingNetwork, 1) == 1) return;
        System.Threading.Tasks.Task.Run(() =>
        {
            bool online;
            try { online = NetworkInterface.GetIsNetworkAvailable(); } catch { online = true; }
            _checkingNetwork = 0;
            if (online == _online) return;
            _online = online;
            _dispatcher.BeginInvoke(UpdateStatus);
        });
    }

    private void UpdateStatus()
    {
        StallDetector.Phase = "taskbar: status";
        RefreshNetworkAsync();
    }
}
