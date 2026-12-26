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

/// <summary>タスクバーのアプリボタン: ピン留めと実行中ウィンドウのまとめ、右クリックメニュー（ジャンプリスト）、アイコン。</summary>
public sealed partial class TaskbarController
{
    // ------------------------------------------------------------------
    // アプリボタン

    private sealed class Group
    {
        public required string Key;
        public AppEntry? Pinned;
        public List<ApplicationWindow> Windows = new();
    }

    private IEnumerable<ApplicationWindow> TaskWindows() =>
        _shell.Tasks?.GroupedWindows?.Cast<ApplicationWindow>().Where(IsLive) ?? Enumerable.Empty<ApplicationWindow>();

    /// <summary>
    /// 今もタスクバーに出すべきウィンドウか。ManagedShell の「タスクバーに表示するか」は一度求めた値を覚えているので、
    /// 閉じずに隠れるだけのアプリ（トレイに入るもの）や、閉じたことの通知を取りこぼしたウィンドウが残ってしまう。
    /// そこで、ウィンドウがまだあるか・見えているかを毎回確かめる（最小化は「見えている」扱い）。
    /// </summary>
    private static bool IsLive(ApplicationWindow w) =>
        w.ShowInTaskbar && IsWindow(w.Handle) && Win32.IsWindowVisible(w.Handle) && !Win32.IsCloaked(w.Handle);

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);

    private DispatcherTimer? _sweep;
    private string _sweepSignature = "";

    /// <summary>
    /// 2 秒ごとに、ウィンドウの状態（見えているか・タスクバーに出すか）を確かめ直す。ウィンドウが消えたり隠れたりしても
    /// 通知が来ないことがあるので、それで残ったボタンを片付ける。変化があったときだけボタンを作り直す。
    /// </summary>
    private void StartSweep()
    {
        _sweep?.Stop();
        _sweep = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => Sweep(), _dispatcher);
        _sweep.Start();
    }

    private void Sweep()
    {
        if (_disposed || _shell.Tasks?.GroupedWindows == null) return;
        try
        {
            var all = _shell.Tasks.GroupedWindows.Cast<ApplicationWindow>().ToList();
            foreach (var w in all)
                if (IsWindow(w.Handle)) w.SetShowInTaskbar(); // 隠れた・出てきたを反映（変わったときは ShowInTaskbar の変更通知が来る）
            var sig = string.Join(",", all.Where(IsLive).Select(w => w.Handle.ToString("X")));
            if (sig != _sweepSignature)
            {
                bool first = _sweepSignature == "";
                _sweepSignature = sig;
                // 画面に出ているボタンと違うときだけ作り直す
                if (!first && !_buttonFor.Keys.OrderBy(k => k.ToInt64()).SequenceEqual(all.Where(IsLive).Select(w => w.Handle).OrderBy(k => k.ToInt64())))
                    Kick(_appsDebounce);
            }
        }
        catch (Exception ex) { Log.Error("sweep", ex); }
    }

    // ManagedShell は値がないとき null ではなく空文字を返すので、空文字は「なし」として扱う
    // （そうしないと AUMID を持たないアプリが全部 1 つのボタンにまとめられてしまう）
    // ウィンドウに AUMID が付いていなければ、パッケージ版アプリ（Terminal、ストア版 Claude など）はプロセスから取る
    private static string? Aumid(ApplicationWindow w) => string.IsNullOrEmpty(w.AppUserModelID) ? ProcessAumid.Get(w.Handle) : w.AppUserModelID;
    private static string? ExePath(ApplicationWindow w) => string.IsNullOrEmpty(w.WinFileName) ? null : w.WinFileName;
    private static string GroupKey(ApplicationWindow w) => Aumid(w) ?? ExePath(w) ?? w.Handle.ToString();

    /// <summary>ウィンドウを、ピン留め・アプリごとのグループにまとめる（ピン留めは withPins のときだけ）。</summary>
    private List<Group> BuildGroups(IEnumerable<ApplicationWindow> windows, bool withPins)
    {
        var groups = new List<Group>();
        if (withPins)
            foreach (var app in PinnedApps())
                if (groups.All(x => x.Key != "pin:" + app.Id)) groups.Add(new Group { Key = "pin:" + app.Id, Pinned = app });

        foreach (var w in windows)
        {
            Watch(w);
            var g = withPins ? groups.FirstOrDefault(x => x.Pinned != null && KnownApps.Matches(x.Pinned, Aumid(w), ExePath(w))) : null;
            if (g == null || !_settings.GroupTaskbarButtons && g.Windows.Count > 0)
            {
                string key = _settings.GroupTaskbarButtons ? GroupKey(w) : w.Handle.ToString();
                g = groups.FirstOrDefault(x => x.Key == key);
                if (g == null) { g = new Group { Key = key }; groups.Add(g); }
            }
            g.Windows.Add(w);
            if (withPins && g.Pinned == null) LogUnmatched(w);
        }
        return groups;
    }

    private readonly Dictionary<string, double> _prevIndLen = new();
    private Dictionary<string, double>? _nextIndLen;

    private void RebuildApps(bool force = false)
    {
        StallDetector.Phase = "taskbar: apps";
        if (_apps == null) return;
        // メニューを開いている間に作り直すと、メニューの基準のボタンが消えて画面左上に飛んでしまうので後回しにする
        if (!force && FluentSurface.AnyOpen) { Kick(_appsDebounce); return; }
        // 複数モニター表示のときも、起動中のアプリはすべてのモニターのバーに出す
        var groups = BuildGroups(TaskWindows(), withPins: true);

        foreach (var g in groups.Where(x => x.Pinned == null && !_order.Contains(x.Key))) _order.Add(g.Key);
        _order.RemoveAll(k => groups.All(g => g.Key != k));
        EnsureFolderSlots();
        var slots = PinSlots(groups);
        var live = TaskWindows().ToList();
        var running = groups.Where(g => g.Pinned == null).OrderBy(g => _order.IndexOf(g.Key)).ToList();

        _nextIndLen = new Dictionary<string, double>();
        _apps.Children.Clear();
        _buttonFor.Clear();
        _folderTiles.Clear();
        _numberSlots.Clear();
        var pinnedIds = new List<string>();
        LiveReorder? reorder = null;
        if (!PinsFromWindows)
            reorder = new LiveReorder(_apps, Flow, (from, to) => CommitPinnedOrder(pinnedIds, from, to));
        _magnify?.Dispose();
        _currentMag = _magnify = NewMagnify(_apps);
        // ピン留め（と、フォルダー）→ 起動中のそれ以外
        foreach (var (g, folder) in slots)
        {
            Tile tile;
            string slotId;
            if (folder != null)
            {
                var members = FolderMembers(folder, live);
                tile = FolderButton(folder, members);
                _folderTiles[folder.Id] = tile;
                foreach (var w in members.SelectMany(m => m.Group.Windows)) _buttonFor.TryAdd(w.Handle, tile); // 単独のボタンがあればそちらが優先
                slotId = FolderPrefix + folder.Id;
            }
            else
            {
                tile = AppButton(g!);
                foreach (var w in g!.Windows) _buttonFor[w.Handle] = tile;
                slotId = g.Pinned!.Id;
            }
            _apps.Children.Add(tile);
            _numberSlots.Add((tile, folder != null ? null : g, folder));
            // ピン留めボタン（フォルダーも）はドラッグで並べ替え（つかむとカーソルに付いてきて、他のボタンがよける）
            if (reorder != null)
            {
                pinnedIds.Add(slotId);
                reorder.Add(tile);
            }
        }
        if (DockMode && slots.Count > 0 && running.Count > 0)
        {
            _apps.Children.Add(new Border
            {
                Width = 1, Height = TileH * 0.55, Background = Theme.Current.Divider,
                Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center,
            });
        }
        foreach (var g in running)
        {
            var tile = AppButton(g);
            foreach (var w in g.Windows) _buttonFor[w.Handle] = tile;
            _apps.Children.Add(tile);
            _numberSlots.Add((tile, g, null));
        }
        _apps.Visibility = _apps.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _currentMag = null;
        _prevIndLen.Clear();
        if (_nextIndLen != null) foreach (var kv in _nextIndLen) _prevIndLen[kv.Key] = kv.Value;
        _nextIndLen = null;
        RebuildSecondaryApps();
        PruneWatched();
        LogGroups(slots.Where(s => s.Group != null).Select(s => s.Group!).Concat(running));
        OpenPendingFolder();
    }

    /// <summary>
    /// ピン留め（とフォルダー）の並び。Windows と共有のときは Windows のピン留め → ModernShell で追加した分、ModernShell で管理のときはその一覧の順。
    /// フォルダーに入っているアプリは単独では出さない。
    /// </summary>
    private List<(Group? Group, PinnedFolder? Folder)> PinSlots(List<Group> groups)
    {
        var slots = new List<(Group?, PinnedFolder?)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddApp(AppEntry app)
        {
            if (!seen.Add(app.Id)) return;
            var g = groups.FirstOrDefault(x => x.Key == "pin:" + app.Id);
            if (g != null) slots.Add((g, null));
        }
        if (PinsFromWindows) foreach (var a in _windowsPins.Apps) AddApp(a);
        foreach (var id in EditablePins)
        {
            if (id.StartsWith(FolderPrefix, StringComparison.Ordinal))
            {
                if (FindFolder(id) is { } f && seen.Add(id)) slots.Add((null, f));
            }
            else if (ResolvePinned(id) is { } app) AddApp(app);
        }
        return slots;
    }

    private string _lastGroupDump = "";

    /// <summary>複数ウィンドウのボタンの調査用: グループごとのウィンドウと、同じアプリなのにタスクバーに載っていないウィンドウを、変化があったときだけログに残す。</summary>
    private void LogGroups(IEnumerable<Group> groups)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            var tracked = new HashSet<IntPtr>();
            var pids = new HashSet<uint>();
            bool strayWindow = false;
            foreach (var g in groups.Where(x => x.Windows.Count > 0))
            {
                sb.Append($"\n  group {g.Key}: {g.Windows.Count}");
                foreach (var w in g.Windows)
                {
                    tracked.Add(w.Handle);
                    Win32.GetWindowThreadProcessId(w.Handle, out var pid);
                    pids.Add(pid);
                    sb.Append($"\n    {w.Handle:X} pid={pid} \"{Truncate(w.Title ?? "", 30)}\"");
                }
            }
            Win32.EnumWindows((h, _) =>
            {
                if (tracked.Contains(h) || !Win32.IsWindowVisible(h)) return true;
                Win32.GetWindowThreadProcessId(h, out var pid);
                if (!pids.Contains(pid)) return true;
                if (Win32.IsCloaked(h)) return true;
                var title = new System.Text.StringBuilder(80); Win32.GetWindowText(h, title, 80);
                if (title.Length == 0) return true;
                strayWindow = true;
                var cls = new System.Text.StringBuilder(80); Win32.GetClassName(h, cls, 80);
                long ex = (long)Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE);
                sb.Append($"\n  untracked {h:X} pid={pid} class={cls} ex={ex:X} cloaked={Win32.IsCloaked(h)} owner={Win32.GetWindow(h, 4):X} \"{Truncate(title.ToString(), 30)}\"");
                return true;
            }, IntPtr.Zero);
            var dump = sb.ToString();
            if (dump != _lastGroupDump && strayWindow) Log.Info("taskbar groups:" + dump);
            _lastGroupDump = dump;
        }
        catch (Exception ex) { Log.Error("log groups", ex); }
    }

    private Tile AppButton(Group g)
    {
        var t = Theme.Current;
        bool running = g.Windows.Count > 0;
        bool active = g.Windows.Any(w => w.State == ApplicationWindow.WindowState.Active);
        bool flashing = g.Windows.Any(w => w.State == ApplicationWindow.WindowState.Flashing);
        var icon = UiKit.Icon(CustomIcon(g) ?? ButtonIcon(g), IconSz);

        var content = new Grid();
        FrameworkElement main = icon;
        if (_settings.ShowTaskbarLabels && running && !Vertical) // 縦のバーは幅が狭いのでウィンドウ名は出さない
        {
            var title = UiKit.Label(g.Windows[0].Title ?? "", 12);
            title.MaxWidth = 140;
            title.Margin = new Thickness(8, 0, 0, 0);
            main = UiKit.Row(icon, title);
            main.Margin = new Thickness(10, 0, 10, 0);
        }
        main.HorizontalAlignment = HorizontalAlignment.Center;
        main.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(main);
        if (running && _settings.ShowTaskbarBadges) AddBadges(content, g, t);

        if (running) content.Children.Add(RunIndicator(t, g.Key, g.Windows.Count, active, flashing));

        Brush? restBg = active ? t.Hover : flashing && !t.IsHighContrast ? new SolidColorBrush(Color.FromArgb(0x20, 0xF7, 0xA4, 0x00)) : null;
        Brush? restBorder = active ? t.ControlBorder : flashing && !t.IsHighContrast ? new SolidColorBrush(Color.FromArgb(0x66, 0xF7, 0xA4, 0x00)) : null;
        var tile = new Tile
        {
            Margin = Gap, Child = content,
            RestBackground = restBg,
            RestBorderBrush = restBorder,
            // 実行中はプレビューにウィンドウ名が出るので、ツールチップは出さない（Windows と同じ）
            ToolTip = running ? (_settings.ShowThumbnailPreview ? null : string.Join("\n", g.Windows.Select(w => w.Title))) : g.Pinned?.Name,
        };
        // 読み上げ用の名前: アプリ名と、複数あるときはウィンドウの数
        System.Windows.Automation.AutomationProperties.SetName(tile, g.Windows.Count > 1 ? L.F("{0}（ウィンドウ {1} 個）", AppName(g), g.Windows.Count) : AppName(g));
        // 横のバーでは幅は内容に合わせて広がる（ウィンドウ名があるとき）。縦のバーは固定の大きさ
        if (Vertical) { tile.Width = TileSize.Width; tile.Height = TileSize.Height; }
        else { tile.MinWidth = TileSize.Width; tile.Height = TileSize.Height; }
        if (_settings.MagnifyOnHover && !Anim.LightMode) AddMagnify(tile, icon);

        // カーソルを置くとウィンドウのプレビュー（実行中のときだけ）。クリック・右クリック・ドラッグで閉じる
        if (running)
        {
            tile.MouseEnter += (_, _) => _preview.Hover(tile, () => g.Windows, Edge, () => AppName(g));
            tile.MouseLeave += (_, _) => _preview.Leave();
        }
        tile.PreviewMouseDown += (_, _) => _preview.Cancel();

        tile.Click += x =>
        {
            if (g.Windows.Count == 0) { TakeForeground(x); g.Pinned?.Launch(); }
            else if (g.Windows.Count == 1) ToggleWindow(g.Windows[0], x);
            else if (_settings.ShowThumbnailPreview) _preview.ShowNow(tile, g.Windows, Edge, () => AppName(g));
            else WindowList(x, g);
        };
        tile.MiddleClick += x => { TakeForeground(x); (g.Pinned ?? FindApp(g.Windows.FirstOrDefault()))?.Launch(); };
        tile.RightClick += x => ShowIconMenu(x, GroupMenu(g));
        return tile;
    }

    /// <summary>プレビューの見出しに出すアプリ名（分からなければ、最初のウィンドウ名）。</summary>
    private string AppName(Group g) => (g.Pinned ?? FindApp(g.Windows.FirstOrDefault()))?.Name ?? g.Windows.FirstOrDefault()?.Title ?? "";

    /// <summary>
    /// 実行中の印（ボタンの端の線）。ウィンドウが複数あるときは、その数（最大 3）だけ並べる。1 つめは前面（または点滅）なら長い線、ほかは短い点。
    /// バーのある画面の端の側に付ける（横のバーなら下/上の辺、縦のバーなら左/右の辺）。
    /// </summary>
    private StackPanel RunIndicator(Theme t, string groupKey, int windowCount, bool active, bool flashing)
    {
        var indicator = flashing ? new SolidColorBrush(Color.FromRgb(0xF7, 0xA4, 0x00)) : active ? t.AccentBrush : t.TextSecondary;
        int count = _settings.ShowWindowCountDots ? Math.Clamp(windowCount, 1, 3) : 1;
        bool lit = active || flashing;
        double primaryLen = lit ? (count > 1 ? 12 : 16) : (count > 1 ? 4 : 6);
        _nextIndLen?.TryAdd(groupKey, primaryLen);
        double? prevLen = _prevIndLen.TryGetValue(groupKey, out var pv) ? pv : 0;
        var marks = new StackPanel { Orientation = Vertical ? Orientation.Vertical : Orientation.Horizontal };
        for (int i = 0; i < count; i++)
        {
            double len = i > 0 ? 4 : primaryLen;
            var dot = new Border
            {
                Width = Vertical ? 3 : len, Height = Vertical ? len : 3, CornerRadius = new CornerRadius(1.5), Background = indicator,
                Margin = i == 0 ? new Thickness(0) : Vertical ? new Thickness(0, 3, 0, 0) : new Thickness(3, 0, 0, 0),
            };
            if (i == 0 && prevLen is { } from && Math.Abs(from - len) > 0.5 && Anim.SystemEnabled && !Anim.LightMode)
            {
                var prop = Vertical ? FrameworkElement.HeightProperty : FrameworkElement.WidthProperty;
                dot.SetValue(prop, from);
                dot.BeginAnimation(prop, new DoubleAnimation(from, len, Anim.Ms(200))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
            }
            marks.Children.Add(dot);
        }
        if (Vertical)
        {
            marks.HorizontalAlignment = Edge == TaskbarEdge.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            marks.VerticalAlignment = VerticalAlignment.Center;
            marks.Margin = new Thickness(2, 0, 2, 0);
        }
        else
        {
            marks.VerticalAlignment = IsTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            marks.HorizontalAlignment = HorizontalAlignment.Center;
            marks.Margin = new Thickness(0, 2, 0, 2);
        }
        return marks;
    }

    /// <summary>
    /// アプリが付ける印: 進捗（ダウンロード・コピーなどの細い進捗バー）と、オーバーレイ アイコン（通知の数・状態の小さな印）。
    /// タスクバー（Windows 標準）と同じく、アプリが ITaskbarList3 で設定したものを表示する。
    /// </summary>
    private void AddBadges(Grid content, Group g, Theme t)
    {
        var withProgress = g.Windows.FirstOrDefault(w => w.ProgressState != NativeMethods.TBPFLAG.TBPF_NOPROGRESS);
        if (withProgress != null)
        {
            var state = withProgress.ProgressState;
            var color = state switch
            {
                NativeMethods.TBPFLAG.TBPF_ERROR => Color.FromRgb(0xE8, 0x11, 0x23),
                NativeMethods.TBPFLAG.TBPF_PAUSED => Color.FromRgb(0xF7, 0xC1, 0x00),
                _ => Color.FromRgb(0x06, 0xB0, 0x25),
            };
            double frac = state == NativeMethods.TBPFLAG.TBPF_INDETERMINATE ? 1 : Math.Clamp(withProgress.ProgressValue / 100.0, 0, 1);
            var bar = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 8) };
            bar.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), CornerRadius = new CornerRadius(1.5) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, frac), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - frac), GridUnitType.Star) });
            var fill = new Border { Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(1.5), Opacity = state == NativeMethods.TBPFLAG.TBPF_INDETERMINATE ? 0.5 : 1 };
            bar.Children.Add(fill);
            content.Children.Add(bar);
        }

        var overlay = g.Windows.Select(w => w.OverlayIcon).FirstOrDefault(i => i != null);
        if (overlay != null)
        {
            var img = UiKit.Icon(overlay, 14);
            img.HorizontalAlignment = HorizontalAlignment.Right;
            img.VerticalAlignment = VerticalAlignment.Bottom;
            img.Margin = new Thickness(0, 0, 4, 6);
            content.Children.Add(img);
        }
    }

    private readonly HashSet<string> _loggedUnmatched = new();

    /// <summary>ピン留めと結び付かなかったウィンドウを 1 度だけログに残す（照合の改善用）。</summary>
    private void LogUnmatched(ApplicationWindow w)
    {
        var key = GroupKey(w);
        if (!_loggedUnmatched.Add(key) || !PinnedApps().Any()) return;
        Log.Info($"unmatched window: exe={ExePath(w)} aumid={Aumid(w)} title={w.Title}");
        if (_loggedUnmatched.Count == 1)
            foreach (var p in PinnedApps())
                Log.Info($"  pinned: name={p.Name} id={p.Id} aumid={p.Aumid} exe={p.ExePath} args={p.LaunchArgs}");
    }

    /// <summary>ピン留めアプリ（Windows と共有なら Windows のタスクバーと同じ内容・並び順）。</summary>
    private IEnumerable<AppEntry> PinnedApps() => PinsFromWindows
        ? _windowsPins.Apps.Concat(_settings.PinnedTaskbarExtra.Select(ResolvePinned).Where(a => a != null).Cast<AppEntry>())
        : _settings.PinnedTaskbar.Select(ResolvePinned).Where(a => a != null).Cast<AppEntry>();

    /// <summary>ModernShell 側で変更できるピン留めの一覧（Windows と共有中は「追加分」）。</summary>
    private List<string> EditablePins => PinsFromWindows ? _settings.PinnedTaskbarExtra : _settings.PinnedTaskbar;
    private bool IsWindowsPin(AppEntry app) => PinsFromWindows && _windowsPins.Apps.Any(a => a.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase));

    /// <summary>ピン留め ID → アプリ。Windows から取り込んだショートカット (.lnk のパス) にも対応。</summary>
    private AppEntry? ResolvePinned(string id)
    {
        if (_catalog.Find(id) is { } app) return app;
        if (System.IO.Path.IsPathRooted(id) && System.IO.File.Exists(id))
            return id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? ExeEntry(id, null)
                : new AppEntry { Id = id, Name = System.IO.Path.GetFileNameWithoutExtension(id), ExePath = WindowsPins.ShortcutTarget(id) };
        return null;
    }

    /// <summary>実行ファイルからアプリ項目を作る（表示名はファイルの説明、なければファイル名）。</summary>
    private static AppEntry ExeEntry(string exe, System.Windows.Media.ImageSource? _)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(exe);
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
            if (!string.IsNullOrWhiteSpace(info.FileDescription)) name = info.FileDescription.Trim();
            else if (!string.IsNullOrWhiteSpace(info.ProductName)) name = info.ProductName.Trim();
        }
        catch { }
        return new AppEntry { Id = exe, Name = name, ExePath = exe };
    }

    /// <summary>
    /// ピン留めボタンの並べ替えを確定する（ModernShell で管理しているときのみ。Windows のピン留めは書き換えられない）。
    /// 見えているピン留めの並びを変え、解決できなかった ID の位置はそのまま保つ。
    /// </summary>
    private void CommitPinnedOrder(List<string> visibleIds, int from, int to)
    {
        var moved = visibleIds[from];
        visibleIds.RemoveAt(from);
        visibleIds.Insert(to, moved);
        var list = _settings.PinnedTaskbar;
        int v = 0;
        for (int i = 0; i < list.Count; i++)
            if (visibleIds.Contains(list[i], StringComparer.OrdinalIgnoreCase)) list[i] = visibleIds[v++];
        _settings.Save();
    }

    /// <summary>前面（アクティブ）なら最小化、それ以外は前面化（最小化中なら復元）。</summary>
    private static void ToggleWindow(ApplicationWindow w, DependencyObject from)
    {
        if (w.State == ApplicationWindow.WindowState.Active && !w.IsMinimized) w.Minimize();
        else { TakeForeground(from); w.BringToFront(); }
    }

    /// <summary>
    /// クリックを受けたタスクバー（またはポップアップ）を一瞬前面にする。
    /// タスクバーはクリックしてもアクティブにならない作りなので、そのままだと Windows から「前面のアプリ」と見なされず、
    /// 他のアプリ（管理者として動くタスク マネージャーや、開いている音量・通知のフライアウトなど）が前面にあるとき、
    /// アプリを前面に出したりトレイのフライアウトを開いたりする権利（前面ウィンドウの切り替え）を渡せない。
    /// 直前にクリックを受けたのは自分なので、Windows はこの切り替えを許可する。
    /// 「前面のアプリをクリックで最小化」の判定には影響しない（判定のあと、前面に出すときだけ呼ぶ）。
    /// </summary>
    internal static void TakeForeground(DependencyObject from)
    {
        if (PresentationSource.FromDependencyObject(from) is not System.Windows.Interop.HwndSource src) return;
        var h = src.Handle;
        if (Win32.GetForegroundWindow() == h) return;
        if (!Win32.SetForegroundWindow(h)) Log.Info("take foreground failed");
    }

    private AppEntry? FindApp(ApplicationWindow? w)
    {
        if (w == null) return null;
        var exe = ExePath(w);
        return (Aumid(w) is { } id ? _catalog.Find(id) : null)
               ?? (exe != null ? _catalog.FindByExe(exe) : null)
               ?? (exe != null ? _catalog.FindByExeName(System.IO.Path.GetFileName(exe)) : null)
               // アプリ一覧に無いアプリでも、実行ファイルから項目を作ってピン留めできるようにする
               ?? (exe != null && !exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ? ExeEntry(exe, w.Icon) : null);
    }

    private MagnifyEngine? _magnify, _currentMag;

    /// <summary>拡大の上限（設定の拡大率。ただし、ボタンの幅・バーの太さに収まる範囲）。</summary>
    private double MagnifyMax()
    {
        double want = Math.Clamp(_settings.MagnifyScale, 100, 250) / 100.0;
        double fitBar = (_settings.TaskbarHeight - 4) / IconSz;
        double fitTile = (Vertical ? TileSize.Height : TileSize.Width) / IconSz;
        return Math.Max(1.0, Math.Min(want, Math.Min(fitBar, fitTile)));
    }

    /// <summary>アプリのボタンの並び用の拡大エンジンを作る（ボタンを作り直すたびに作り直す）。</summary>
    private MagnifyEngine? NewMagnify(System.Windows.Controls.Panel panel) =>
        _settings.MagnifyOnHover && !Anim.LightMode
            ? new MagnifyEngine(panel, Vertical, MagnifyMax(), _settings.MagnifyNeighbors, (Vertical ? TileSize.Height : TileSize.Width) + 4)
            : null;

    /// <summary>ホバー拡大（Mac のドック風）に、このボタンのアイコンを登録する。</summary>
    private void AddMagnify(Tile tile, FrameworkElement icon)
    {
        // 画面の端の側を支点にして、中央側へ向かって大きくなる
        var origin = Edge switch
        {
            TaskbarEdge.Top => new Point(0.5, 0.2),
            TaskbarEdge.Left => new Point(0.2, 0.5),
            TaskbarEdge.Right => new Point(0.8, 0.5),
            _ => new Point(0.5, 0.8),
        };
        _currentMag?.Register(tile, icon, origin);
    }

    /// <summary>アイコンのメニュー（右クリック・ウィンドウ名のリスト）。設定の基準（左・中央・右）でアイコンに合わせて出す。</summary>
    private void ShowIconMenu(UIElement target, IEnumerable<MenuItemSpec> items, MenuAlign? align = null) => ShowIconMenuPopup(target, items, align);

    private System.Windows.Controls.Primitives.Popup ShowIconMenuPopup(UIElement target, IEnumerable<MenuItemSpec> items, MenuAlign? align = null)
    {
        var popup = Flyout.Show(target, items, FlyoutPlacementFor(target));
        if (target is FrameworkElement anchor) FluentSurface.PlaceAligned(popup, anchor, EdgeFor(anchor), align ?? _settings.IconMenuAlign);
        return popup;
    }

    /// <summary>プレビューを使わないときの、ウィンドウ名のリスト。プレビューと同じく、アイコンの中央に出す。</summary>
    private void WindowList(UIElement target, Group g)
    {
        ShowIconMenu(target, g.Windows.Select(w =>
            new MenuItemSpec("", Truncate(w.Title ?? "", 48), () => { TakeForeground(target); w.BringToFront(); })), _settings.WindowListAlign);
    }

    /// <param name="inFolder">フォルダーの中から開いたとき、そのフォルダー（「フォルダーから出す」を足す。ピン留めとは無関係）。</param>
    private IEnumerable<MenuItemSpec> GroupMenu(Group g, PinnedFolder? inFolder = null)
    {
        var app = g.Pinned ?? FindApp(g.Windows.FirstOrDefault());
        var items = new List<MenuItemSpec>();

        // ジャンプリスト（Windows のタスクバーの右クリックと同じ「最近使ったもの」「タスク」など）
        var w0 = g.Windows.FirstOrDefault();
        var aumid = (w0 != null ? Aumid(w0) : null) ?? app?.Aumid ?? (app != null && !app.IsFile && !app.Id.Contains('\\') ? app.Id : null);
        var exe = (w0 != null ? ExePath(w0) : null) ?? app?.ExePath;
        // パッケージ版アプリ（Terminal など）のタスクは "ms-appx:///…" でパッケージ内の画像を指すので、インストール先を求めておく
        var packageRoot = PackageInfo.RootFromExe(exe) ?? (aumid != null && aumid.Contains('!') ? PackageInfo.InstallPath(aumid) : null);
        try
        {
            foreach (var cat in JumpList.Read(aumid, exe))
            {
                items.Add(MenuItemSpec.Header(cat.Title));
                foreach (var it in cat.Items)
                {
                    if (it.IsSeparator) { items.Add(MenuItemSpec.Separator); continue; }
                    var path = it.Path;
                    bool isTask = path.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)
                                  || path.Contains(@"\ModernShell\jumplist\", StringComparison.OrdinalIgnoreCase);
                    items.Add(new MenuItemSpec("", Truncate(it.Title, 48), () => OpenPath(path))
                    {
                        // アイコン: ショートカットに書かれたアイコン → シェルのアイコン取得 → アプリのアイコン の順に試す
                        // （シェルのアイコン取得は解決できないと null ではなく汎用アイコンを返すので後回し）
                        Icon = JumpIcon(it.IconFile, it.IconIndex, packageRoot)
                               ?? (it.IconFile == null && it.Target != null && !it.Target.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase)
                                   ? ModernShell.Core.IconHelper.Get(path, 32) : null)
                               ?? (it.Target == null ? ModernShell.Core.IconHelper.Get(path, 32) : null)
                               ?? w0?.Icon ?? app?.Icon(32),
                        SubMenu = () => JumpItemMenu(path, isTask),
                    });
                }
                items.Add(MenuItemSpec.Separator);
            }
        }
        catch (Exception ex) { Log.Error("jumplist menu", ex); }

        if (app != null)
        {
            items.Add(new MenuItemSpec("", app.Name, () => app.Launch()) { Icon = CustomIcon(g) ?? ButtonIcon(g) ?? w0?.Icon, SubMenu = () => AppItemMenu(app) });
            if (inFolder != null)
                items.Add(new MenuItemSpec("", L.T("フォルダーから出す"), () => EjectFromFolder(inFolder, app.Id)));
            if (IsWindowsPin(app))
            {
                // Windows のピン留めはアプリから変更できない（Windows が API を提供していない）
                items.Add(new MenuItemSpec("\uE946", L.T("Windows のタスクバーのピン留め（Windows 側で変更）"), () => OpenSettingsRequested?.Invoke()));
            }
            else
            {
                var pins = EditablePins;
                bool pinned = pins.Contains(app.Id, StringComparer.OrdinalIgnoreCase);
                items.Add(pinned
                    ? new MenuItemSpec("\uE77A", L.T("タスクバーからピン留めを外す"), () => { pins.RemoveAll(x => x.Equals(app.Id, StringComparison.OrdinalIgnoreCase)); _settings.Save(); })
                    : new MenuItemSpec("\uE718", L.T("タスクバーにピン留めする"), () => { pins.Add(app.Id); _settings.Save(); }));
            }
            // フォルダーに入れる（フォルダーがあるとき）
            if (_settings.TaskbarFolders.Any(f => !f.Items.Contains(app.Id, StringComparer.OrdinalIgnoreCase)))
                items.Add(new MenuItemSpec("", L.T("フォルダーに入れる"), () => { })
                {
                    Children = () => _settings.TaskbarFolders.Where(f => !f.Items.Contains(app.Id, StringComparer.OrdinalIgnoreCase)).Select(f => new MenuItemSpec("", f.Name, () => MoveToFolder(f, app.Id))).ToList(),
                });
        }
        // アイコンの差し替え（ピン留め・実行中どちらのボタンにも効く）
        var iconKey = IconKey(g);
        items.Add(MenuItemSpec.Separator);
        items.Add(new MenuItemSpec("\uE790", L.T("アイコンを変更..."), () => ChooseIcon(iconKey)));
        if (_settings.CustomIcons.ContainsKey(iconKey))
            items.Add(new MenuItemSpec("\uE7A7", L.T("アイコンを元に戻す"), () => { _settings.CustomIcons.Remove(iconKey); _settings.Save(); }));
        if (g.Windows.Count > 0)
        {
            // ウィンドウの配置（画面の半分・最大化・次のモニターへ）。複数あるときは、前面のウィンドウ（なければ先頭）に
            var target = g.Windows.FirstOrDefault(w => w.State == ApplicationWindow.WindowState.Active) ?? g.Windows[0];
            items.Add(MenuItemSpec.Separator);
            items.Add(new MenuItemSpec("\uE8A0", L.T("ウィンドウを配置"), () => { })
            {
                Children = () => new[]
                {
                    new MenuItemSpec("", L.T("左半分"), () => WindowSnap.Apply(target.Handle, SnapKind.Left)),
                    new MenuItemSpec("", L.T("右半分"), () => WindowSnap.Apply(target.Handle, SnapKind.Right)),
                    new MenuItemSpec("", L.T("上半分"), () => WindowSnap.Apply(target.Handle, SnapKind.Top)),
                    new MenuItemSpec("", L.T("下半分"), () => WindowSnap.Apply(target.Handle, SnapKind.Bottom)),
                    MenuItemSpec.Separator,
                    new MenuItemSpec("", L.T("最大化"), () => WindowSnap.Apply(target.Handle, SnapKind.Maximize)),
                    new MenuItemSpec("", L.T("元のサイズに戻す"), () => WindowSnap.Apply(target.Handle, SnapKind.Restore)),
                    new MenuItemSpec("", L.T("次のモニターへ移動"), () => WindowSnap.Apply(target.Handle, SnapKind.NextMonitor)),
                },
            });
            items.Add(MenuItemSpec.Separator);
            items.Add(new MenuItemSpec("", g.Windows.Count > 1 ? L.T("すべてのウィンドウを閉じる") : L.T("ウィンドウを閉じる"),
                () => { foreach (var w in g.Windows) w.Close(); }, Danger: true));
        }
        return items;
    }

    /// <summary>
    /// ボタンのアイコン。Windows のタスクバーと同じく、まとめて表示するボタンは「アプリのアイコン」を使う
    /// （ウィンドウのアイコンは中身で変わることがある: エクスプローラーは開いている場所のアイコンになる）。
    /// まとめない設定のときは、ウィンドウごとのアイコンを優先する。
    /// </summary>
    private ImageSource? ButtonIcon(Group g)
    {
        var w0 = g.Windows.FirstOrDefault();
        var windowIcon = w0?.Icon;
        return _settings.GroupTaskbarButtons ? AppIcon(g) ?? windowIcon : windowIcon ?? AppIcon(g);
    }

    /// <summary>
    /// アプリのアイコン。Windows のタスクバーと同じく ショートカットのアイコン → 実行ファイルのアイコン を優先し、
    /// どちらも無いとき（ストアアプリ等）だけアプリ一覧のアイコンを使う。表示サイズに合う絵を直接取り出す。
    /// </summary>
    private ImageSource? AppIcon(Group g)
    {
        StallDetector.Phase = $"taskbar: icon {g.Pinned?.Name ?? g.Key}";
        // 表示倍率: タスクバーがまだ無いとき（作り直しの途中など）は Windows 全体の倍率を使う（1.0 と決め打ちすると小さい絵になる）
        double scale = _surfaces.FirstOrDefault()?.Scale ?? (Win32.GetDpiForSystem() is var d and > 0 ? d / 96.0 : 1.0);
        int px = (int)Math.Round(IconSz * scale);
        var w0 = g.Windows.FirstOrDefault();
        var app = g.Pinned ?? (w0 != null ? FindApp(w0) : null);
        if (app?.ShortcutPath is { } lnk && System.IO.File.Exists(lnk) && ModernShell.Core.IconHelper.ForShortcut(lnk, px) is { } fromLnk) return fromLnk;
        var exe = app?.ExePath ?? (w0 != null ? ExePath(w0) : null);
        if (exe != null && !exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)
            && ModernShell.Core.IconHelper.Exact(exe, 0, px) is { } fromExe) return fromExe;
        // パッケージ版アプリは、パッケージの中の「台紙なし」の画像（純正タスクバーと同じ）を使う
        var aumid = app?.Aumid ?? (app != null && app.Id.Contains('!') && !app.Id.Contains('\\') ? app.Id : null) ?? (w0 != null ? Aumid(w0) : null);
        if (aumid != null && aumid.Contains('!')) return PackagedIconAsync(aumid, px);
        return app != null ? ShellIconAsync(app) : null;
    }

    /// <summary>パッケージ版アプリのアイコン（専用スレッドで読み込み、できたらボタンを作り直す）。</summary>
    private ImageSource? PackagedIconAsync(string aumid, int px)
    {
        bool light = !Theme.Current.IsDark;
        if (ModernShell.Core.IconHelper.TryGetCachedKey("logo|" + aumid + "|" + px + "|" + light, out var cached)) return cached;
        var key = "logo|" + aumid;
        if (!_iconsLoading.Add(key)) return null;
        ModernShell.Core.IconThread.Run(() => ModernShell.Core.IconHelper.PackagedAppIcon(aumid, px, light)).ContinueWith(_ =>
            _dispatcher.BeginInvoke(() =>
            {
                _iconsLoading.Remove(key);
                if (!_disposed) Kick(_appsSoftDebounce);
            }), System.Threading.Tasks.TaskScheduler.Default);
        return null;
    }

    private readonly HashSet<string> _iconsLoading = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// アプリ一覧（シェル）からのアイコン。「設定」などの Windows のアプリは exe もショートカットも無く、シェルに頼むしかないが、
    /// 起動直後は 1 つに数秒〜10 秒かかることがあり、その間タスクバー全体が固まってしまう。
    /// そこで別スレッドで読み込み、できたらボタンを作り直す（それまではアイコン無し、実行中ならウィンドウのアイコン）。
    /// </summary>
    private ImageSource? ShellIconAsync(AppEntry app)
    {
        if (ModernShell.Core.IconHelper.TryGetCached(app.ShellPath, 64, out var cached)) return cached;
        if (!_iconsLoading.Add(app.ShellPath)) return null;
        var path = app.ShellPath;
        ModernShell.Core.IconThread.Get(path, 64).ContinueWith(_ =>
            _dispatcher.BeginInvoke(() =>
            {
                _iconsLoading.Remove(path);
                if (!_disposed) Kick(_appsSoftDebounce); // アイコンが届いただけなので、ホバー中は後回し
            }), System.Threading.Tasks.TaskScheduler.Default);
        return null;
    }

    // ---- アイコンの差し替え ----

    /// <summary>差し替えの記録に使うキー（ピン留めならアプリ ID、実行中だけならグループのキー = AUMID か exe）。</summary>
    private static string IconKey(Group g) => g.Pinned?.Id ?? g.Key;

    private ImageSource? CustomIcon(Group g)
    {
        if (!_settings.CustomIcons.TryGetValue(IconKey(g), out var spec)) return null;
        var parts = spec.Split('|');
        return ModernShell.Core.IconHelper.FromSpec(parts[0], parts.Length > 1 && int.TryParse(parts[1], out var i) ? i : 0);
    }

    /// <summary>ファイルを選んでアイコンを差し替える（.ico / .png などの画像、または .exe / .dll の最初のアイコン）。</summary>
    private void ChooseIcon(string key)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("アイコンを選ぶ"),
            Filter = L.T("アイコン・画像・プログラム (*.ico;*.png;*.jpg;*.exe;*.dll)|*.ico;*.png;*.jpg;*.jpeg;*.exe;*.dll|すべてのファイル (*.*)|*.*"),
            CheckFileExists = true,
        };
        if (dlg.ShowDialog() != true) return;
        _settings.CustomIcons[key] = dlg.FileName + "|0";
        _settings.Save();
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "…";

    /// <summary>メニュー内のアプリ名を右クリックしたとき（Windows と同じ: 開く / 管理者として実行 / スタート・タスクバーのピン留め）。</summary>
    private IEnumerable<MenuItemSpec> AppItemMenu(AppEntry app)
    {
        // Windows 標準の右クリックメニューをそのまま使う（取れなかったときだけ自前の項目）
        // Windows のタスクバーと同じく、ショートカットがあればその .lnk のメニューを使う（「プロパティ」も出る）
        var target = app.ShortcutPath != null && System.IO.File.Exists(app.ShortcutPath) ? app.ShortcutPath : app.ShellPath;
        var shell = ShellContextMenu.TaskbarStyle(target, OwnerHandle);
        if (shell.Count == 0) return ManualAppMenu(app);
        // Windows 側のメニューに無い（または外部アプリから動かせない）タスクバーのピン留めは ModernShell の項目で補う
        if (!IsWindowsPin(app) && !shell.Any(m => m.Text.Contains(L.T("タスク")) && m.Text.Contains(L.T("ピン留め"))))
        {
            var pins = EditablePins;
            bool onBar = pins.Contains(app.Id, StringComparer.OrdinalIgnoreCase);
            int at = shell.FindIndex(m => m.IsSeparator);
            var pinItem = onBar
                ? new MenuItemSpec("\uE77A", L.T("タスクバーからピン留めを外す"), () => { pins.RemoveAll(x => x.Equals(app.Id, StringComparison.OrdinalIgnoreCase)); _settings.Save(); })
                : new MenuItemSpec("\uE718", L.T("タスクバーにピン留めする"), () => { pins.Add(app.Id); _settings.Save(); });
            shell.Insert(at < 0 ? shell.Count : at, pinItem);
        }
        return shell;
    }

    private IntPtr OwnerHandle => _surfaces.FirstOrDefault()?.Handle ?? IntPtr.Zero;

    private IEnumerable<MenuItemSpec> ManualAppMenu(AppEntry app)
    {
        yield return new MenuItemSpec("\uE8A7", L.T("開く"), () => app.Launch());
        if (app.ExePath != null) yield return new MenuItemSpec("\uE7EF", L.T("管理者として実行"), () => app.Launch(asAdmin: true));
        bool onStart = _settings.PinnedStart.Contains(app.Id, StringComparer.OrdinalIgnoreCase);
        yield return onStart
            ? new MenuItemSpec("\uE77A", L.T("スタートからピン留めを外す"), () => { _settings.PinnedStart.RemoveAll(x => x.Equals(app.Id, StringComparison.OrdinalIgnoreCase)); _settings.Save(); })
            : new MenuItemSpec("\uE718", L.T("スタートにピン留めする"), () => { _settings.PinnedStart.Add(app.Id); _settings.Save(); });
        if (!IsWindowsPin(app))
        {
            var pins = EditablePins;
            bool onBar = pins.Contains(app.Id, StringComparer.OrdinalIgnoreCase);
            yield return onBar
                ? new MenuItemSpec("\uE77A", L.T("タスクバーからピン留めを外す"), () => { pins.RemoveAll(x => x.Equals(app.Id, StringComparison.OrdinalIgnoreCase)); _settings.Save(); })
                : new MenuItemSpec("\uE718", L.T("タスクバーにピン留めする"), () => { pins.Add(app.Id); _settings.Save(); });
        }
        if (app.ExePath != null) yield return new MenuItemSpec("\uE838", L.T("ファイルの場所を開く"), app.OpenFileLocation);
    }

    /// <summary>ジャンプリストの項目を右クリックしたとき。</summary>
    private IEnumerable<MenuItemSpec> JumpItemMenu(string path, bool isTask)
    {
        // 最近使ったファイルは Windows 標準の右クリックメニュー（エクスプローラーと同じ）
        if (!isTask && System.IO.File.Exists(path))
        {
            var shell = ShellContextMenu.For(path, OwnerHandle);
            if (shell.Count > 0) { foreach (var m in shell) yield return m; yield break; }
        }
        yield return new MenuItemSpec("\uE8A7", L.T("開く"), () => OpenPath(path));
        if (!isTask && System.IO.File.Exists(path))
        {
            yield return new MenuItemSpec("\uE838", L.T("ファイルの場所を開く"), () => OpenPath("explorer.exe", $"/select,\"{path}\""));
            yield return new MenuItemSpec("\uE8C8", L.T("パスをコピー"), () => { try { Clipboard.SetText(path); } catch { } });
        }
    }

    /// <summary>ジャンプリスト項目のアイコン指定（DLL/EXE の番号、画像ファイル、ms-appx:/// のパッケージ内画像）を画像にする。</summary>
    private static ImageSource? JumpIcon(string? file, int index, string? packageRoot) =>
        ModernShell.Core.IconHelper.FromSpec(file, index, packageRoot);

    private static void OpenPath(string file, string args)
    {
        try { Launcher.Open(file, args); }
        catch (Exception ex) { Log.Error("open", ex); }
    }

    private static void OpenPath(string path)
    {
        try { Launcher.Open(path); }
        catch (Exception ex) { Log.Error("open jump item", ex); }
    }
}
