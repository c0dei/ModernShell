using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ModernShell.Core;
using ModernShell.Native;

namespace ModernShell.UI;

/// <summary>バーのウィジェット: タスクバーの右側（トレイの手前）に、小さなカードを並べる。</summary>
public sealed partial class TaskbarController
{
    private readonly List<BarWidget> _barWidgets = new();
    private int _barTick;

    private readonly Dictionary<string, FrameworkElement> _barHosts = new();
    private readonly Dictionary<string, LiveReorder> _widgetReorders = new();
    /// <summary>トレイの右の端にあるクイック設定のボタン（これより右へ落とすと「バーの右端」）。</summary>
    private FrameworkElement? _trayTailEl;

    private string ZoneOf(string id) => _settings.BarWidgetZones.TryGetValue(id, out var z) && z is "Left" or "Edge" or "Apps" or "End" or "DockLeft" or "DockRight" ? z : "Tray";

    /// <summary>設定の並び順で、位置（Left / Apps / Tray）ごとのウィジェットの入れ物を作る。</summary>
    private void BuildBarWidgetHosts()
    {
        _barWidgets.Clear();
        _barHosts.Clear();
        _trayIcons = null; _overflowButton = null; // トレイのウィジェットがオフなら、作られない（前のレイアウトの要素を触らないように）
        // 同じ位置（ゾーン）のウィジェットは、アプリのボタンと同じようにドラッグで並べ替えられる
        var reorders = _widgetReorders;
        reorders.Clear();
        var zoneIds = new Dictionary<string, List<string>>();
        foreach (var id in _settings.BarWidgets.ToList())
        {
            var info = BarWidgetCatalog.Find(id);
            if (info == null) continue;
            try
            {
                BarWidget? w = null;
                FrameworkElement tile;
                Func<System.Windows.Input.MouseButtonEventArgs, bool>? canStart = null;
                if (id == "tray")
                {
                    // トレイは、アイコン自身がクリックやドラッグを扱うので、カードで包まない。
                    // 「^」と余白からは、ウィジェットごと動かせる（アイコンの上は、アイコンの並べ替え）
                    tile = TrayWidgetElement();
                    canStart = e => e.OriginalSource is not DependencyObject d || _trayIcons == null || !IsInside(d, _trayIcons);
                }
                else
                {
                    string z = ZoneOf(id);
                    double wTileH = DockMode && (z is "DockLeft" or "DockRight" || (z == "Left" && !StartAtLeftEdge)) ? TileH : StatusTileH;
                    w = info.Create();
                    var card = w.Build(Vertical, wTileH);
                    var t = new Tile { Child = card, Margin = Gap, Padding = new Thickness(0), Tag = id, AccessibleLabel = L.T(info.Title) };
                    // 入力欄のあるウィジェットは、欄の上ではドラッグを始めない
                    canStart = e => e.OriginalSource is not DependencyObject d || !w.OwnsMouse(d);
                    tile = t;
                    w.Outer = t;
                    // ポップアップ（詳細・メニュー）を開いている間は、そのウィジェットの枠を強調する
                    t.Click += x =>
                    {
                        if (w.OnClick()) { if (w.OpensSystemPanel) HighlightSystemPanel(t); return; }
                        if (w.BuildDetailsView() is { } view) { Highlight(t, ShowBarPopup(x, view)); return; }
                        var details = w.Details().ToList();
                        if (details.Count > 0) Highlight(t, ShowIconMenuPopup(x, details));
                    };
                    if (w is TaskViewBarWidget) HookDesktops(t); // カーソルを置くと仮想デスクトップの一覧
                    t.RightClick += x =>
                    {
                        var menu = w.ExtraMenu().ToList();
                        if (menu.Count > 0 && !menu[^1].IsSeparator) menu.Add(MenuItemSpec.Separator);
                        menu.AddRange(BarWidgetMenu(id, w.HasFrame));
                        Highlight(t, ShowIconMenuPopup(x, menu));
                    };
                }
                string zone = ZoneOf(id);
                if (!_barHosts.TryGetValue(zone, out var host))
                    _barHosts[zone] = host = new System.Windows.Controls.StackPanel { Orientation = Flow, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                var panel = (System.Windows.Controls.StackPanel)host;
                panel.Children.Add(tile);
                if (!reorders.TryGetValue(zone, out var reorder))
                {
                    var ids = zoneIds[zone] = new List<string>();
                    reorders[zone] = reorder = new LiveReorder(panel, Flow, (from, to) => CommitWidgetOrder(ids, from, to))
                    {
                        DropOutside = (item, p) => DropWidgetElsewhere(item, panel.PointToScreen(p)),
                        DragMoved = (item, p) => PreviewWidgetDrop(item, panel.PointToScreen(p)),
                        DragEnded = ClearWidgetGaps,
                    };
                }
                zoneIds[zone].Add(id);
                reorder.Add(tile, canStart);
                if (w != null) _barWidgets.Add(w);
            }
            catch (Exception ex) { Log.Error("bar widget " + id, ex); }
        }
    }

    /// <summary>ドラッグで決まった同じ位置内の並びを、全体の並び順（設定）へ反映する。</summary>
    private void CommitWidgetOrder(List<string> zoneIds, int from, int to)
    {
        var moved = zoneIds[from];
        zoneIds.RemoveAt(from);
        zoneIds.Insert(to, moved);
        var list = _settings.BarWidgets;
        int v = 0;
        for (int i = 0; i < list.Count; i++)
            if (zoneIds.Contains(list[i])) list[i] = zoneIds[v++];
        _settings.Save();
    }

    private static Rect ScreenRect(FrameworkElement el)
    {
        if (!el.IsLoaded || el.ActualWidth <= 0 || el.ActualHeight <= 0) return Rect.Empty;
        var tl = el.PointToScreen(new Point(0, 0));
        var br = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
        return new Rect(tl, br);
    }

    /// <summary>
    /// 別の位置（バーの左端 / スタートボタンの隣 / アプリの右隣 / トレイの手前）にドロップされたウィジェットを、そこへ移す。
    /// ドロップ先は、カーソル（画面座標）が重なっている領域で決める。ウィジェットのない位置でも、バー上の目印（スタートボタン・アプリ・トレイ）から決まる。
    /// </summary>
    private bool DropWidgetElsewhere(FrameworkElement item, Point screen)
    {
        ClearWidgetGaps();
        if (item.Tag is not string id || !ResolveWidgetTarget(id, screen, out var target, out var index, out var others)) return false;

        var list = _settings.BarWidgets;
        int oldPos = list.IndexOf(id);
        string oldZone = ZoneOf(id);
        list.Remove(id);
        int insertAt = others.Count == 0 ? list.Count
            : index < others.Count ? list.IndexOf(others[index])
            : list.IndexOf(others[^1]) + 1;
        list.Insert(insertAt, id);
        if (target == "Tray") _settings.BarWidgetZones.Remove(id); else _settings.BarWidgetZones[id] = target;
        if (insertAt == oldPos && target == oldZone) return false; // 変わらなかった
        _settings.Save();
        return true;
    }

    /// <summary>ドラッグ中、ほかの位置のウィジェットの上に来たら、そこのウィジェットが場所を空ける（入れ替えと同じアニメーション）。</summary>
    private void PreviewWidgetDrop(FrameworkElement item, Point screen)
    {
        if (item.Tag is not string id || !ResolveWidgetTarget(id, screen, out var target, out var index, out _))
        {
            ClearWidgetGaps();
            return;
        }
        if (DockMode) ShowZoneOverlay(target);
        if (target == ZoneOf(id))
        {
            foreach (var r in _widgetReorders.Values) r.ClearGap();
            return;
        }
        double size = Vertical ? item.ActualHeight + item.Margin.Top + item.Margin.Bottom : item.ActualWidth + item.Margin.Left + item.Margin.Right;
        foreach (var (z, r) in _widgetReorders)
        {
            if (z == target) r.ShowGap(index, size, shiftBefore: z is "Tray" or "End"); // トレイ側は右寄せ: 前を左へずらして、右のトレイにはみ出さないようにする
            else r.ClearGap();
        }
    }

    private void ClearWidgetGaps()
    {
        foreach (var r in _widgetReorders.Values) r.ClearGap();
        HideZoneOverlay();
    }

    private Grid? _zoneOverlay;
    private readonly Dictionary<string, (Border box, TextBlock label)> _zoneBoxes = new();
    private string? _activeOverlayZone;

    private void ClearZoneOverlay()
    {
        _zoneOverlay = null;
        _zoneBoxes.Clear();
        _activeOverlayZone = null;
    }

    private void BuildZoneOverlay(Grid statusGrid, Theme t)
    {
        ClearZoneOverlay();
        var overlay = new Grid
        {
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Opacity = 0,
            Margin = new Thickness(4, 2, 4, 3),
        };
        Grid.SetColumnSpan(overlay, 2);
        Panel.SetZIndex(overlay, 20);
        foreach (var (stars, zone, labelText) in new[] { (33.0, "Edge", L.T("左")), (34.0, "Apps", L.T("中央")), (33.0, "Tray", L.T("右")) })
        {
            int col = overlay.ColumnDefinitions.Count;
            overlay.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(stars, GridUnitType.Star) });
            var lbl = UiKit.Label(labelText, 11, t.Text, FontWeights.SemiBold);
            lbl.HorizontalAlignment = HorizontalAlignment.Center;
            lbl.VerticalAlignment = VerticalAlignment.Center;
            var box = new Border
            {
                Margin = new Thickness(3, 0, 3, 0),
                CornerRadius = t.Corner(6),
                BorderThickness = new Thickness(1.5),
                BorderBrush = t.Stroke,
                Background = new SolidColorBrush(Color.FromArgb(0x28, 0x80, 0x80, 0x80)),
                Opacity = 0.55,
                Child = lbl,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 1),
            };
            Grid.SetColumn(box, col);
            overlay.Children.Add(box);
            _zoneBoxes[zone] = (box, lbl);
        }
        statusGrid.Children.Add(overlay);
        _zoneOverlay = overlay;
    }

    private void ShowZoneOverlay(string target)
    {
        if (_zoneOverlay == null) return;
        if (_zoneOverlay.Visibility != Visibility.Visible)
        {
            _zoneOverlay.Visibility = Visibility.Visible;
            _zoneOverlay.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, ModernShell.Core.Anim.Fixed(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        string mapped = target == "End" ? "Tray" : target;
        if (_activeOverlayZone == mapped) return;
        _activeOverlayZone = mapped;
        var t = Theme.Current;
        var ac = t.Accent;
        var activeBg = new SolidColorBrush(Color.FromArgb(0x45, ac.R, ac.G, ac.B));
        var idleBg = new SolidColorBrush(Color.FromArgb(0x22, 0x80, 0x80, 0x80));
        foreach (var (zone, (box, lbl)) in _zoneBoxes)
        {
            bool active = zone == mapped;
            box.Background = active ? activeBg : idleBg;
            box.BorderBrush = active ? t.AccentBrush : t.Stroke;
            lbl.Foreground = active ? t.Text : t.TextSecondary;
            box.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(active ? 1.0 : 0.5, ModernShell.Core.Anim.Fixed(100)));
            var st = (ScaleTransform)box.RenderTransform;
            var scaleAnim = new DoubleAnimation(active ? 1.0 : 0.97, ModernShell.Core.Anim.Fixed(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        }
    }

    private void HideZoneOverlay()
    {
        if (_zoneOverlay == null || _zoneOverlay.Visibility != Visibility.Visible) return;
        _activeOverlayZone = null;
        var anim = new DoubleAnimation(0, ModernShell.Core.Anim.Fixed(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        anim.Completed += (_, _) => { if (_activeOverlayZone == null && _zoneOverlay != null) _zoneOverlay.Visibility = Visibility.Collapsed; };
        _zoneOverlay.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    /// <summary>カーソル（画面座標）から、移動先の位置・その中での順番・先にいるウィジェットを求める。</summary>
    private bool ResolveWidgetTarget(string id, Point screen, out string target, out int index, out List<string> others)
    {
        target = ""; index = 0; others = new List<string>();
        string? found = null;
        foreach (var z in new[] { "Edge", "Left", "Apps", "End", "Tray", "DockLeft", "DockRight" })
            if (_barHosts.TryGetValue(z, out var h) && ScreenRect(h) is { IsEmpty: false } r && r.Contains(screen)) { found = z; break; }
        if (found == null && DockMode)
        {
            var dockSurface = _surfaces.FirstOrDefault(s => s.Placement == BarSurface.Anchor.Center);
            if (dockSurface != null && ScreenRect(dockSurface) is { IsEmpty: false } dockRect && dockRect.Contains(screen))
            {
                var apps = _apps != null ? ScreenRect(_apps) : Rect.Empty;
                double midX = !apps.IsEmpty ? apps.Left + apps.Width / 2 : dockRect.Left + dockRect.Width / 2;
                found = screen.X < midX ? "DockLeft" : "DockRight";
            }
            else if (_bandGrid != null && ScreenRect(_bandGrid) is { IsEmpty: false } statusRect)
            {
                var tray = _trayHost != null ? ScreenRect(_trayHost) : Rect.Empty;
                if (!tray.IsEmpty && tray.Contains(screen))
                {
                    var tail = _trayTailEl != null ? ScreenRect(_trayTailEl) : Rect.Empty;
                    found = !tail.IsEmpty && screen.X >= tail.Left ? "End" : "Tray";
                }
                else
                {
                    double rel = (screen.X - statusRect.Left) / Math.Max(1, statusRect.Width);
                    found = rel < 0.33 ? "Edge" : rel < 0.67 ? "Apps" : "Tray";
                }
            }
        }
        else if (found == null)
        {
            var start = _startGroupEl != null ? ScreenRect(_startGroupEl) : Rect.Empty;
            var apps = _apps != null ? ScreenRect(_apps) : Rect.Empty;
            var tray = _trayHost != null ? ScreenRect(_trayHost) : Rect.Empty;
            double a(Point p) => Vertical ? p.Y : p.X;
            if (!start.IsEmpty && start.Contains(screen)) found = "Left";
            else if (!apps.IsEmpty && apps.Contains(screen)) found = "Apps";
            else if (!tray.IsEmpty && tray.Contains(screen))
            {
                // クイック設定（と時計）より先へ落とすと「右端」、それより手前なら「トレイの手前」
                var tail = _trayTailEl != null ? ScreenRect(_trayTailEl) : Rect.Empty;
                found = !tail.IsEmpty && a(screen) >= (Vertical ? tail.Top : tail.Left) ? "End" : "Tray";
            }
            else if (!start.IsEmpty && a(screen) < (Vertical ? start.Top : start.Left)) found = "Edge";
            else
            {
                // どこにも重ならない: 進行方向でいちばん近い領域
                double best = double.MaxValue;
                foreach (var (z, rc) in new[] { ("Left", start), ("Apps", apps), ("Tray", tray) })
                {
                    if (rc.IsEmpty) continue;
                    double c = Vertical ? rc.Top + rc.Height / 2 : rc.Left + rc.Width / 2;
                    if (Math.Abs(a(screen) - c) < best) { best = Math.Abs(a(screen) - c); found = z; }
                }
            }
        }
        if (found == null) return false;
        target = found;

        // 移した先での並び順: カーソルより手前にある（中心が手前の）ウィジェットの後ろへ
        var list = _settings.BarWidgets;
        string zone = found;
        others = list.Where(x => x != id && ZoneOf(x) == zone).ToList();
        if (_barHosts.TryGetValue(zone, out var host) && host is System.Windows.Controls.Panel pnl)
        {
            foreach (var el in pnl.Children.OfType<FrameworkElement>())
            {
                if (el.Tag is not string tid || tid == id || ScreenRect(el) is not { IsEmpty: false } er) continue;
                // 場所を空けるアニメーション中のずれは引いて、元の位置の中心で比べる（そうしないと、空けた分だけ判定が動いて行ったり来たりする）
                var tt = el.RenderTransform as System.Windows.Media.TranslateTransform;
                double shifted = tt == null ? 0 : Vertical ? tt.Y : tt.X;
                double mid = (Vertical ? er.Top + er.Height / 2 : er.Left + er.Width / 2) - shifted;
                if ((Vertical ? screen.Y : screen.X) > mid) index = Math.Max(index, others.IndexOf(tid) + 1);
            }
        }
        return true;
    }

    /// <summary>ウィジェットのクリックで開く詳細のポップアップ（メニューでは足りない内容用）。</summary>
    private sealed class PanelWatch { public System.Windows.Threading.DispatcherTimer Timer = null!; public bool Seen; }
    private readonly Dictionary<Tile, PanelWatch> _panelWatch = new();

    /// <summary>
    /// Windows のパネル（通知センター・クイック設定）を開いている間、ウィジェットの枠を強調する。
    /// 開いたかどうかは、前面のウィンドウが Windows のシェル（ShellHost / ShellExperienceHost）かで見る。閉じると前面は元のアプリに戻る。
    /// パネルが開いている間のクリックは「閉じる操作」なので、枠はすぐ外し、開き直したときだけ付け直す。
    /// </summary>
    private void HighlightSystemPanel(Tile tile)
    {
        // Windows のパネルは同時に 1 つしか開かない。別のウィジェットの枠は外す（通知センターとクイック設定を切り替えたとき、両方に枠が残らないように）
        foreach (var other in _panelWatch.Keys.Where(k => k != tile).ToList())
        {
            _panelWatch[other].Timer.Stop();
            _panelWatch.Remove(other);
            other.IsActive = false;
        }
        bool wasOpen = false;
        if (_panelWatch.Remove(tile, out var old)) { old.Timer.Stop(); wasOpen = old.Seen; }
        tile.IsActive = !wasOpen;
        long start = Environment.TickCount64;
        long grace = wasOpen ? 1000 : 2000; // 開くまでの猶予
        var w = new PanelWatch();
        w.Timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        w.Timer.Tick += (_, _) =>
        {
            bool open = IsShellPanelForeground();
            if (open) { w.Seen = true; tile.IsActive = true; return; }
            // 開いたあとに閉じた、または猶予のうちに開かなかった（キーが届かなかったなど）
            if (w.Seen || Environment.TickCount64 - start > grace)
            {
                w.Timer.Stop();
                _panelWatch.Remove(tile);
                tile.IsActive = false;
            }
        };
        _panelWatch[tile] = w;
        w.Timer.Start();
    }

    private static bool IsShellPanelForeground()
    {
        try
        {
            var h = Win32.GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            Win32.GetWindowThreadProcessId(h, out uint pid);
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName is "ShellHost" or "ShellExperienceHost";
        }
        catch { return false; }
    }

    private static void Highlight(Tile tile, System.Windows.Controls.Primitives.Popup popup)
    {
        tile.IsActive = true;
        popup.Closed += (_, _) => tile.IsActive = false;
    }

    private System.Windows.Controls.Primitives.Popup ShowBarPopup(FrameworkElement anchor, FrameworkElement content)
    {
        UiKit.ScalePopup(content);
        var popup = FluentSurface.Create(content, anchor, System.Windows.Controls.Primitives.PlacementMode.Custom);
        popup.StaysOpen = false;
        FluentSurface.UseTaskbarLook(popup);
        var edge = EdgeFor(anchor);
        FluentSurface.PlaceAligned(popup, anchor, edge, _settings.IconMenuAlign);
        if (_settings.AnimateMenus) FluentSurface.SlideIn(popup, edge);
        popup.IsOpen = true;
        Flyout.ToggleGuard(popup, anchor);
        return popup;
    }

    /// <summary>タスクバーの空き領域の右クリック → ウィジェットの追加／削除（チェック付きの一覧）。</summary>
    private IEnumerable<MenuItemSpec> WidgetToggleMenu()
    {
        foreach (var info in BarWidgetCatalog.All)
        {
            if (info.Id == "everything" && !Everything.IsInstalled && !_settings.BarWidgets.Contains("everything")) continue; // Everything が入っていなければ出さない
            string id = info.Id;
            bool on = _settings.BarWidgets.Contains(id);
            yield return new MenuItemSpec(on ? "" : "", L.T(info.Title), () =>
            {
                if (on) { _settings.BarWidgets.Remove(id); _settings.BarWidgetZones.Remove(id); }
                else _settings.BarWidgets.Add(id);
                _settings.Save();
            });
        }
    }

    /// <summary>ウィジェットの右クリック: 背景・前後の区切り線と余白・バーから外す。パーツ（区切り線・余白）は外すだけ。</summary>
    private IEnumerable<MenuItemSpec> BarWidgetMenu(string id, bool hasBackground)
    {
        var list = _settings.BarWidgets;
        var items = new List<MenuItemSpec>();
        if (!BarWidgetCatalog.IsPart(id))
        {
            if (hasBackground)
                items.Add(WidgetSettingsMenu.Toggle(L.T("背景を表示"), _settings.HasWidgetBackground(id), (c, v) => c.SetWidgetBackground(id, v)));
            items.Add(new MenuItemSpec("\uE8B0", L.T("表示位置"), () => { }) { Children = () => ZoneMenu(id) });
            items.Add(new MenuItemSpec("\uE784", L.T("区切り線と余白"), () => { }) { Children = () => PartMenu(id) });
            items.Add(MenuItemSpec.Separator);
        }
        items.Add(new("\uE74D", L.T("バーから外す"), () => { list.Remove(id); _settings.BarWidgetZones.Remove(id); _settings.Save(); }));
        return items;
    }

    private IEnumerable<MenuItemSpec> ZoneMenu(string id)
    {
        string cur = ZoneOf(id);
        var choices = DockMode
            ? new[]
            {
                ("Edge", L.T("上部バー（左）")),
                ("Apps", L.T("上部バー（中央）")),
                ("Tray", L.T("上部バー（右）")),
                ("End", L.T("上部バー（右端）")),
                ("DockLeft", L.T("下部ドック（左）")),
                ("DockRight", L.T("下部ドック（右）")),
            }
            : new[]
            {
                ("Edge", L.T("左端")),
                ("Left", L.T("スタートの隣")),
                ("Apps", L.T("アプリの隣")),
                ("Tray", L.T("右（トレイ側）")),
                ("End", L.T("右端（時計の右）")),
            };
        foreach (var (zone, label) in choices)
        {
            string z = zone;
            yield return new MenuItemSpec(cur == z ? "\uE73E" : "", label, () =>
            {
                if (z == "Tray") _settings.BarWidgetZones.Remove(id);
                else _settings.BarWidgetZones[id] = z;
                _settings.Save();
            });
        }
    }

    /// <summary>ウィジェットの前後に区切り線・余白を入れる項目。入っているものにはチェックが付き、もう一度選ぶと外す。</summary>
    private IEnumerable<MenuItemSpec> PartMenu(string id) => new[]
    {
        PartToggle(id, "divider", after: false, L.T("前に区切り線")),
        PartToggle(id, "divider", after: true, L.T("後ろに区切り線")),
        MenuItemSpec.Separator,
        PartToggle(id, "spacer", after: false, L.T("前に余白")),
        PartToggle(id, "spacer", after: true, L.T("後ろに余白")),
    };

    private MenuItemSpec PartToggle(string id, string kind, bool after, string title)
    {
        string zone = ZoneOf(id);
        var inZone = _settings.BarWidgets.Where(x => ZoneOf(x) == zone).ToList();
        // 同じ位置で、このウィジェットの前（後ろ）に続いているパーツの中から探す
        string? found = null;
        int step = after ? 1 : -1;
        for (int i = inZone.IndexOf(id) + step; i >= 0 && i < inZone.Count && BarWidgetCatalog.IsPart(inZone[i]); i += step)
            if (inZone[i].StartsWith(kind + ":", StringComparison.Ordinal)) { found = inZone[i]; break; }
        return new MenuItemSpec(found != null ? "\uE73E" : "", title, () =>
        {
            var list = _settings.BarWidgets;
            if (found != null) { list.Remove(found); _settings.BarWidgetZones.Remove(found); }
            else
            {
                int at = list.IndexOf(id);
                if (at < 0) return;
                var part = BarWidgetCatalog.NewPartId(kind);
                list.Insert(after ? at + 1 : at, part);
                if (zone != "Tray") _settings.BarWidgetZones[part] = zone;
            }
            _settings.Save();
        });
    }

    private void UpdateBarWidgets()
    {
        if (_barWidgets.Count == 0) return;
        _barTick++;
        foreach (var w in _barWidgets)
        {
            try { w.Tick(_barTick); }
            catch (Exception ex) { Log.Error("bar widget tick " + w.Id, ex); }
        }
    }
}
