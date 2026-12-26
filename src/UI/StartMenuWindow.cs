using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using ModernShell.Core;
using ModernShell.Native;

namespace ModernShell.UI;

/// <summary>
/// 独自スタートメニュー。常駐させて Hide/Show を繰り返すことで瞬時に開く。
/// </summary>
public sealed class StartMenuWindow : Window
{
    private enum Page { Pinned, AllApps, Search }

    private const double MainWidth = 640, WidgetWidth = 330, MenuHeight = 720;
    private double MenuWidth => WidgetPanel.AnyEnabled(_settings) ? MainWidth + WidgetWidth : MainWidth;
    private WidgetPanel? _widgets;
    private Grid _main = null!;
    private FrameworkElement? _folderOverlay;

    private readonly Settings _settings;
    private readonly AppCatalog _catalog;

    private Grid _root = null!;
    private TextBox _search = null!;
    private TextBlock _placeholder = null!;
    private ContentControl _content = null!;
    private Page _page = Page.Pinned;
    private List<Tile> _results = new();
    private int _selected;
    private Popup? _openFlyout;
    private DateTime _hiddenAt = DateTime.MinValue;

    /// <summary>タスクバー側の配置情報（物理ピクセルの矩形と中央寄せかどうか）。App から供給。</summary>
    public Func<(Win32.RECT bar, TaskbarEdge edge, bool center)?>? AnchorProvider { get; set; }
    public event Action? OpenSettingsRequested;
    public event Action? ExitRequested;

    public StartMenuWindow(Settings settings, AppCatalog catalog)
    {
        _settings = settings;
        _catalog = catalog;

        Title = "ModernShell Start";
        // 背景・角丸・枠線は自分で描く（透過ウィンドウ）。Windows の背景効果は GPU が無いと描かれないため使わない
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        Width = MenuWidth + SurfacePaint.ShadowPad * 2;
        Height = MenuHeight + SurfacePaint.ShadowPad * 2;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = Theme.Current.UiFont;
        UseLayoutRounding = true;

        Closed += (_, _) => _closed = true;
        Deactivated += (_, _) => HideMenu();
        PreviewKeyDown += OnPreviewKeyDown;
        Action onTheme = () => Dispatcher.BeginInvoke(Rebuild);
        // ウィジェットの表示切替などを反映（開いている最中は閉じたときに反映される）
        Action onSettings = () => Dispatcher.BeginInvoke(() => { if (!IsVisible) Rebuild(); });
        Action onCatalog = () => Dispatcher.BeginInvoke(() =>
        {
            _pageDirty = true; // アプリの一覧が変わった: 使い回している一覧を、次に開くときに作り直す
            if (IsVisible && _page != Page.Search) ShowPage(_page);
        });
        Theme.Changed += onTheme;
        _settings.Changed += onSettings;
        _catalog.Changed += onCatalog;
        // 描画方式の切り替えで作り直したとき、古いウィンドウが購読経由で残らないようにする
        Closed += (_, _) => { Theme.Changed -= onTheme; _settings.Changed -= onSettings; _catalog.Changed -= onCatalog; _widgets?.Close(); };

        // 不可視のままハンドルを作っておく（TaskbarCreated 等のブロードキャストを受け取るため）
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        SurfacePaint.PassShadowClicks(HwndSource.FromHwnd(hwnd)!); // 影の部分のクリックは下へ通す
        long ex = (long)Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE);
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, (IntPtr)(ex | Win32.WS_EX_TOOLWINDOW));
        // ぼかしの画像を、ウィンドウの位置（開く位置・スライド中）に合わせて切り出す
        LocationChanged += (_, _) => PlaceBlur();
        MicaLike.Changed += PlaceBlur;
        Closed += (_, _) => MicaLike.Changed -= PlaceBlur;
        Rebuild();
    }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;


    // ------------------------------------------------------------------
    // 表示制御

    public void Toggle()
    {
        if (IsVisible) { HideMenu(); return; }
        // スタートボタンのクリックで Deactivated→Hide された直後の再表示を防ぐ
        if ((DateTime.Now - _hiddenAt).TotalMilliseconds < 250) return;
        ShowMenu();
    }

    /// <summary>検索のウィジェット用: 閉じていれば、検索ボックスにフォーカスを当てて開く。開いていれば閉じる。</summary>
    public void ToggleSearch()
    {
        if (IsVisible) { HideMenu(); return; }
        if ((DateTime.Now - _hiddenAt).TotalMilliseconds < 250) return;
        ShowMenu(""); // ShowMenu は、開くたびに検索ボックスへフォーカスを当てる
    }

    public void ShowMenu(string? initialSearch = null)
    {
        var clock = Stopwatch.StartNew();
        bool first = !_shownOnce;
        _shownOnce = true;
        _search.Text = initialSearch ?? "";
        if (_search.Text.Length == 0)
        {
            // 前回と同じ一覧で、アプリの一覧やピン留めが変わっていなければ、作り直さずに使い回す（開くたびの 60 ms 前後を省く）。
            // 変わったとき（アプリの追加・ピン留めの変更・設定の変更）は、それぞれの通知で印が付く（設定・テーマの変更は丸ごと作り直す）
            var target = _settings.ShowAllAppsFirst ? Page.AllApps : Page.Pinned;
            if (!_pageDirty && _page == target && _content.Content != null) ScrollToTop(_content.Content as DependencyObject);
            else ShowPage(target);
        }
        long pageMs = clock.ElapsedMilliseconds;
        // ウィジェット: 初めてのときだけ、表示する前に作る。2 回目以降は前回の内容のまま出して、表示（とスライド）が終わってから
        // 最新の内容に作り直す（表示前に作り直すと、その分だけ開くのが遅れる）
        if (_widgets != null)
        {
            if (_widgets.IsBuilt) { _widgets.Resume(); _widgetsRefreshPending = true; }
            else _widgets.Open();
        }
        long widgetsMs = clock.ElapsedMilliseconds - pageMs;
        bool animate = _settings.AnimateStartMenu && Anim.SystemEnabled;
        var anchor = AnchorProvider?.Invoke();
        var edge = anchor?.edge ?? TaskbarEdge.Bottom;
        // 表示する前に位置と中身の配置を済ませておく。表示してから動かしたり配置し直したりすると、
        // 一瞬ずれた位置に出てから跳ねて見える
        var (x, y, scale) = PositionMenu(anchor);
        // タスクバーのある端の側から、画面の内側へ向かってスライドして現れる（下のバーなら下から、左のバーなら左から）
        // Windows のスタートメニューに近い、はっきり見える長さ（64 DIP）で滑らせる
        int dist = animate ? (int)Math.Round(SlideDistance * scale) : 0;
        int sx = edge switch { TaskbarEdge.Left => -dist, TaskbarEdge.Right => dist, _ => 0 };
        int sy = edge switch { TaskbarEdge.Top => -dist, TaskbarEdge.Bottom => dist, _ => 0 };
        if (dist != 0)
        {
            // ここからスライドが終わるまで、ぼかしの下地は開き終わった位置に合わせたまま固定する
            StopSlide();
            _slideTarget = (x, y);
            _blurPlacedForSlide = false;
            Win32.SetWindowPos(Handle, IntPtr.Zero, x + sx, y + sy, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
            PlaceBlur();
        }
        _root.BeginAnimation(OpacityProperty, null);
        _root.RenderTransform = null;
        // スライドだけで見せる（中身のフェードは毎コマ全体を描き直すことになり、大きなスタートメニューではカクつく）
        _root.Opacity = 1;
        // WPF は Show のときに自分の Left/Top を当て直すので、同じ値にしておく
        Left = (x + sx) / scale;
        Top = (y + sy) / scale;
        UpdateLayout();
        long layoutMs = clock.ElapsedMilliseconds;
        // 隠したウィンドウを表示し直すと、新しい内容が描かれるまでの一瞬、前回閉じたときの画面が出てちらつく。
        // 見えない状態（DWM のクローク）で表示して、新しい内容を描き終えてから見せる
        Cloak(true);
        Show();
        Win32.SetWindowPos(Handle, IntPtr.Zero, x + sx, y + sy, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        Foregrounder.Force(Handle);
        Activate();
        _search.Focus();
        _search.CaretIndex = _search.Text.Length;
        // スライドしている間、タスクバーをメニューより手前に出す（メニューがタスクバーの下から出てくるように見える）
        if (animate) RaiseTaskbar?.Invoke();
        AfterFrames(2, () =>
        {
            if (!IsVisible) return;
            Cloak(false);
            Log.Info($"timing: start menu {(first ? "first " : "")}open: page {pageMs} ms, widgets {widgetsMs} ms, layout {layoutMs - pageMs - widgetsMs} ms, shown after {clock.ElapsedMilliseconds} ms");
            if (animate) SlideIn(x, y, sx, sy);
            else RefreshWidgets();
        });
    }

    private void Cloak(bool on)
    {
        int v = on ? 1 : 0;
        Win32.DwmSetWindowAttribute(Handle, 13 /*DWMWA_CLOAK*/, ref v, sizeof(int));
    }

    /// <summary>WPF が n 回描画したあとに実行する（念のため 150ms で打ち切る）。</summary>
    private void AfterFrames(int n, Action action)
    {
        bool done = false;
        int count = 0;
        EventHandler? h = null;
        void Run()
        {
            if (done) return;
            done = true;
            CompositionTarget.Rendering -= h;
            action();
        }
        h = (_, _) => { if (++count > n) Run(); };
        CompositionTarget.Rendering += h;
        new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(150), System.Windows.Threading.DispatcherPriority.Normal,
            (s, _) => { ((System.Windows.Threading.DispatcherTimer)s!).Stop(); Run(); }, Dispatcher).Start();
    }

    private bool _shownOnce;
    private const double SlideDistance = 64, SlideMs = 300;

    /// <summary>タスクバーのウィンドウを手前に出す（App が設定する）。スライド中にメニューがタスクバーの下に入るように。</summary>
    public Action? RaiseTaskbar { get; set; }

    private bool _widgetsRefreshPending;

    /// <summary>表示とスライドが終わってから、ウィジェットを最新の内容に作り直す（天気・最近使ったファイルなど）。</summary>
    private void RefreshWidgets()
    {
        if (!_widgetsRefreshPending) return;
        _widgetsRefreshPending = false;
        if (IsVisible) _widgets?.Open();
    }

    private static void ScrollToTop(DependencyObject? root)
    {
        if (root == null) return;
        if (root is ScrollViewer sv) { sv.ScrollToTop(); return; }
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++) ScrollToTop(VisualTreeHelper.GetChild(root, i));
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    /// <summary>スライドの世代。新しいスライドや中断のたびに増やし、古いスライドの未処理の更新を無効にする。</summary>
    private int _slideGen;

    /// <summary>
    /// ウィンドウごと（背景も一緒に）端から滑り込ませる。プレビューやトレイの展開と同じ動き。
    /// 位置を動かすタイミングを、画面の更新（DWM の合成）に合わせる: 専用のスレッドが DwmFlush で次の合成を待ち、
    /// そのたびに経過時間から位置を計算して動かす。WPF の描画のタイミング（CompositionTarget.Rendering）で動かすと、
    /// GPU が無くソフトウェアで描画している PC では、描画のタイミングと画面の更新がずれて、動きがガタつく。
    /// 最初の 1 フレームは時間を数えない（表示直後の重い 1 フレームで飛ばないように）。
    /// 合成が遅い PC（最初の数フレームの平均が 45 ms 超 = 約 22 fps 未満）では、ぎこちない動きを見せるより、途中で終えて最終位置へ移す。
    /// </summary>
    private void SlideIn(int x, int y, int fromX, int fromY)
    {
        int gen = ++_slideGen;
        _slideTarget = (x, y);
        var dispatcher = Dispatcher;
        var hwnd = Handle;
        double ms = SlideMs * Anim.Factor;
        new System.Threading.Thread(() =>
        {
            var clock = new Stopwatch();
            double last = 0, maxInterval = 0;
            int frames = 0;
            bool synced = true, cutShort = false;
            while (System.Threading.Volatile.Read(ref _slideGen) == gen)
            {
                if (DwmFlush() != 0) { synced = false; System.Threading.Thread.Sleep(8); } // DWM が使えない環境では、一定の間隔で動かす
                if (!clock.IsRunning) { clock.Start(); continue; }
                double now = clock.Elapsed.TotalMilliseconds;
                frames++;
                maxInterval = Math.Max(maxInterval, now - last);
                last = now;
                double p = Math.Min(1, now / ms);
                cutShort = frames >= 4 && now / frames > 45 && p < 0.9;
                if (p >= 1 || cutShort)
                {
                    dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, new Action(() =>
                    {
                        if (gen != _slideGen) return;
                        StopSlide();
                        RefreshWidgets(); // スライドが終わってから、ウィジェットを最新に
                    }));
                    break;
                }
                double eased = 1 - Math.Pow(1 - p, 2.5); // 動き始めがはっきり見え、最後はゆっくり止まる
                int dx = (int)Math.Round(fromX * (1 - eased)), dy = (int)Math.Round(fromY * (1 - eased));
                dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, new Action(() =>
                {
                    if (gen != _slideGen || _closed) return;
                    Win32.SetWindowPos(Handle, IntPtr.Zero, x + dx, y + dy, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
                }));
            }
            Log.Info($"timing: start menu slide {frames} frames in {last:0} ms (avg {(frames > 0 ? last / frames : 0):0.0} ms, max {maxInterval:0} ms, {(synced ? "dwm-synced" : "timer")}{(cutShort ? ", cut short: slow compositing" : "")})");
        }) { IsBackground = true, Priority = System.Threading.ThreadPriority.AboveNormal, Name = "StartMenuSlide" }.Start();
    }

    private (int x, int y)? _slideTarget;

    private void StopSlide()
    {
        _slideGen++; // 動いているスライドを止め、まだ処理されていない更新も無効にする
        if (_slideTarget is { } t)
            Win32.SetWindowPos(Handle, IntPtr.Zero, t.x, t.y, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        _slideTarget = null;
    }

    public void HideMenu()
    {
        if (!IsVisible) return;
        if (_openFlyout?.IsOpen == true) return; // 右クリックメニュー表示中は閉じない
        _hiddenAt = DateTime.Now;
        _widgetsRefreshPending = false;
        StopSlide();
        _root.BeginAnimation(OpacityProperty, null);
        Cloak(false);
        _widgets?.Close();
        CloseFolder();
        Hide();
    }

    /// <summary>スタートボタンの位置に合わせて置く（物理 px）。表示前でも呼べる。</summary>
    private (int x, int y, double scale) PositionMenu((Win32.RECT bar, TaskbarEdge edge, bool center)? anchor)
    {
        var src = PresentationSource.FromVisual(this);
        double scale = src?.CompositionTarget?.TransformToDevice.M11 ?? Win32.GetDpiForWindow(Handle) / 96.0;
        if (scale <= 0) scale = 1;
        int w = (int)Math.Round(MenuWidth * scale), h = (int)Math.Round(MenuHeight * scale);
        int pad = (int)Math.Round(SurfacePaint.ShadowPad * scale); // 影の余白（ウィンドウはその分大きく、見た目の位置は変えない）
        int gap = (int)(12 * scale);

        var work = SystemParameters.WorkArea; // DIP
        int x, y;
        if (anchor is { } a)
        {
            if (a.edge is TaskbarEdge.Left or TaskbarEdge.Right)
            {
                // 縦のバー: バーの隣に開く。中央寄せならバーの縦の中央、そうでなければバーの上端に合わせる
                x = a.edge == TaskbarEdge.Left ? a.bar.Right + gap : a.bar.Left - w - gap;
                y = a.center ? a.bar.Top + (a.bar.Height - h) / 2 : a.bar.Top + gap;
                var mon = AppBarReservation.PrimaryMonitor();
                y = Math.Clamp(y, mon.Top + gap, Math.Max(mon.Top + gap, mon.Bottom - h - gap)); // 画面からはみ出さない
            }
            else
            {
                x = a.center ? a.bar.Left + (a.bar.Width - w) / 2 : a.bar.Left + gap;
                y = a.edge == TaskbarEdge.Top ? a.bar.Bottom + gap : a.bar.Top - h - gap;
            }
        }
        else
        {
            x = (int)((work.Left + (work.Width - MenuWidth) / 2) * scale);
            y = (int)(work.Bottom * scale) - h - gap;
        }
        x -= pad;
        y -= pad;
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, x, y, w + pad * 2, h + pad * 2, Win32.SWP_NOACTIVATE);
        PlaceBlur();
        return (x, y, scale);
    }

    // ------------------------------------------------------------------
    // UI 構築

    private bool _closed;

    private void Rebuild()
    {
        if (_closed) return; // 描画方式の切り替えで作り直したあとの古いウィンドウには何もしない
        var t = Theme.Current;
        Foreground = t.Text;
        FontFamily = t.UiFont;

        Width = MenuWidth + SurfacePaint.ShadowPad * 2;
        // 外枠: [メイン列 | ウィジェット列] の下にフッター
        _root = new Grid();
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MainWidth) });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var main = new Grid();
        _main = main;
        _folderOverlay = null;
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.Children.Add(main);

        _widgets?.Close();
        _widgets = null;
        if (WidgetPanel.AnyEnabled(_settings))
        {
            _widgets = new WidgetPanel(_settings) { Margin = new Thickness(4, 28, 24, 12) };
            _widgets.LaunchedSomething += HideMenu;
            Grid.SetColumn(_widgets, 1);
            _root.Children.Add(_widgets);
        }

        // 検索欄
        _search = new TextBox
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = t.Text,
            CaretBrush = t.Text,
            FontSize = Fs(14),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(36, 0, 12, 0),
        };
        _placeholder = UiKit.Label(L.T("アプリ、設定、ドキュメントを検索"), Fs(14), t.TextSecondary);
        _placeholder.Margin = new Thickness(38, 0, 0, 0);
        _placeholder.IsHitTestVisible = false;
        var searchIcon = UiKit.Glyph("", 14, t.TextSecondary);
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.Margin = new Thickness(14, 0, 0, 0);
        _search.TextChanged += (_, _) => OnSearchChanged();

        var searchGrid = new Grid();
        searchGrid.Children.Add(searchIcon);
        searchGrid.Children.Add(_placeholder);
        searchGrid.Children.Add(_search);
        var searchBox = new Border
        {
            Height = 38,
            Margin = new Thickness(28, 28, 28, 12),
            CornerRadius = t.Corner(19),
            Background = t.ControlFill,
            BorderBrush = t.ControlBorder,
            BorderThickness = new Thickness(1),
            Child = searchGrid,
        };
        _search.GotKeyboardFocus += (_, _) => { searchBox.BorderBrush = t.AccentBrush; searchIcon.Foreground = t.AccentBrush; };
        _search.LostKeyboardFocus += (_, _) => { searchBox.BorderBrush = t.ControlBorder; searchIcon.Foreground = t.TextSecondary; };
        main.Children.Add(searchBox);

        _content = new ContentControl { Margin = new Thickness(20, 4, 20, 0), Focusable = false };
        Grid.SetRow(_content, 1);
        main.Children.Add(_content);

        var footer = BuildFooter(t);
        Grid.SetRow(footer, 1);
        Grid.SetColumnSpan(footer, 2);
        _root.Children.Add(footer);

        // 背景（透過なし / 透過 / ぼかし）・角丸・枠線を自分で描く
        _painted = SurfacePaint.Wrap(_root, _settings.StartMenuBackground, _settings.StartMenuOpacity, new CornerRadius(Math.Max(0, _settings.CornerRadius)), shadow: true);
        Content = _painted.Root;
        PlaceBlur();
        ShowPage(_page == Page.Search ? Page.Pinned : _page);
    }

    private SurfacePaint.Painted? _painted;

    /// <summary>スタートメニュー（とウィジェット）の文字の大きさ。設定の「スタート メニューの文字サイズ」（%）を掛ける。</summary>
    internal static double Fs(double size) => Math.Round(size * Math.Clamp(Settings.Current?.StartMenuTextScale ?? 100, 50, 200) / 100.0, 1);

    /// <summary>
    /// ぼかしの下地を今の位置に合わせる。スライド中は、開き終わった位置に合わせたまま動かさない
    /// （位置が変わるたびに切り出し直すと、毎コマ全体を描き直すことになってカクつく）。
    /// </summary>
    private void PlaceBlur()
    {
        if (_closed) return;
        if (_slideTarget is { } target)
        {
            if (_blurPlacedForSlide) return;
            _blurPlacedForSlide = true;
            int dy = Win32.GetWindowRect(Handle, out var r) ? target.y - r.Top : 0;
            _painted?.Place(Handle, dy);
            return;
        }
        _painted?.Place(Handle);
    }

    private bool _blurPlacedForSlide;

    private FrameworkElement BuildFooter(Theme t)
    {
        var g = new Grid { Background = t.FooterBand };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new Border { Height = 1, Background = t.Stroke, VerticalAlignment = VerticalAlignment.Top });
        Grid.SetColumnSpan(g.Children[0], 3);

        var name = SystemActions.UserDisplayName();
        var avatar = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = t.AccentBrush,
            Child = UiKit.Label(name.Length > 0 ? name.Substring(0, 1).ToUpper() : "?", Fs(14), t.OnAccent, FontWeights.SemiBold),
        };
        ((TextBlock)avatar.Child).HorizontalAlignment = HorizontalAlignment.Center;
        var user = new Tile
        {
            Margin = new Thickness(40, 0, 0, 0), Padding = new Thickness(10, 6, 14, 6),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Child = UiKit.Row(avatar, Spaced(UiKit.Label(name, Fs(13)), 12)),
        };
        user.Click += _ => { HideMenu(); SystemActions.OpenUserAccount(); };
        user.RightClick += tile => OpenFlyout(tile, new[]
        {
            new MenuItemSpec("", L.T("ロック"), () => { HideMenu(); SystemActions.Lock(); }),
            new MenuItemSpec("", L.T("サインアウト"), () => { HideMenu(); SystemActions.SignOut(); }),
        });
        g.Children.Add(user);

        var gear = IconTile("", L.T("ModernShell の設定"));
        gear.Click += _ => { HideMenu(); OpenSettingsRequested?.Invoke(); };
        Grid.SetColumn(gear, 1);
        g.Children.Add(gear);

        var power = IconTile("", L.T("電源"));
        power.Margin = new Thickness(4, 0, 40, 0);
        power.Click += tile => OpenFlyout(tile, new[]
        {
            new MenuItemSpec("", L.T("ロック"), () => { HideMenu(); SystemActions.Lock(); }),
            new MenuItemSpec("", L.T("スリープ"), () => { HideMenu(); SystemActions.Sleep(); }),
            new MenuItemSpec("", L.T("サインアウト"), () => { HideMenu(); SystemActions.SignOut(); }),
            MenuItemSpec.Separator,
            new MenuItemSpec("", L.T("再起動"), () => { HideMenu(); SystemActions.Restart(); }),
            new MenuItemSpec("", L.T("シャットダウン"), () => { HideMenu(); SystemActions.Shutdown(); }),
            MenuItemSpec.Separator,
            new MenuItemSpec("\uE8BB", L.T("ModernShell を終了（純正に戻す）"), () => { HideMenu(); ExitRequested?.Invoke(); }),
        }, PlacementMode.Top);
        Grid.SetColumn(power, 2);
        g.Children.Add(power);
        return g;
    }

    private static Tile IconTile(string glyph, string tooltip) => new()
    {
        Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center,
        Child = UiKit.Glyph(glyph, 16), ToolTip = tooltip,
    };

    private static FrameworkElement Spaced(FrameworkElement e, double left) { e.Margin = new Thickness(left, 0, 0, 0); return e; }

    private void OpenFlyout(UIElement target, IEnumerable<MenuItemSpec> items, PlacementMode mode = PlacementMode.MousePoint)
    {
        _openFlyout = Flyout.Show(target, items, mode);
        _openFlyout.Closed += (_, _) => { if (IsVisible) Activate(); };
    }

    // ------------------------------------------------------------------
    // ページ

    /// <summary>表示中の一覧（ピン留め / すべてのアプリ）が古くなった（アプリの一覧が変わった）。</summary>
    private bool _pageDirty = true;

    private void ShowPage(Page page)
    {
        CloseFolder();
        _page = page;
        _pageDirty = false;
        _content.Content = page switch
        {
            Page.AllApps => BuildAllApps(),
            Page.Search => BuildSearch(_search.Text),
            _ => BuildPinned(),
        };
    }

    private FrameworkElement Header(string title, string buttonText, string glyph, bool glyphFirst, Action onClick)
    {
        var t = Theme.Current;
        var g = new Grid { Margin = new Thickness(20, 8, 8, 8) };
        g.Children.Add(UiKit.Label(title, Fs(14), t.Text, FontWeights.SemiBold));
        var label = UiKit.Label(buttonText, Fs(12));
        var icon = UiKit.Glyph(glyph, 10);
        var row = glyphFirst ? UiKit.Row(icon, Spaced(label, 8)) : UiKit.Row(label, Spaced(icon, 8));
        var btn = new Tile
        {
            HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(10, 4, 10, 4),
            RestBackground = t.ControlFill, RestBorderBrush = t.ControlBorder, Child = row,
        };
        btn.Click += _ => onClick();
        g.Children.Add(btn);
        return g;
    }

    private static ScrollViewer Scroll(UIElement content)
    {
        var sv = new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, // 旧来のスクロールバーは見た目が浮くため非表示（ホイールは有効）
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            PanningMode = PanningMode.VerticalOnly,
        };
        EnableSmoothScroll(sv);
        return sv;
    }

    private static void EnableSmoothScroll(ScrollViewer sv)
    {
        double target = 0, current = 0;
        bool active = false;
        long lastTick = 0;

        void Stop()
        {
            if (!active) return;
            active = false;
            CompositionTarget.Rendering -= OnRender;
        }

        void OnRender(object? s, EventArgs e)
        {
            if (!sv.IsVisible) { Stop(); return; }
            long now = Environment.TickCount64;
            double dt = lastTick == 0 ? 1.0 / 60.0 : Math.Clamp((now - lastTick) / 1000.0, 0.001, 0.05);
            lastTick = now;

            target = Math.Clamp(target, 0, sv.ScrollableHeight);
            double diff = target - current;
            if (Math.Abs(diff) < 0.5)
            {
                sv.ScrollToVerticalOffset(target);
                current = target;
                Stop();
                return;
            }
            double speed = 16.0 / Math.Max(0.25, Anim.Factor);
            current += diff * (1.0 - Math.Exp(-speed * dt));
            sv.ScrollToVerticalOffset(current);
        }

        sv.PreviewMouseWheel += (_, e) =>
        {
            if (sv.ScrollableHeight <= 0) return;
            e.Handled = true;
            if (Anim.Factor <= 0)
            {
                target = Math.Clamp(sv.VerticalOffset - e.Delta * 0.85, 0, sv.ScrollableHeight);
                sv.ScrollToVerticalOffset(target);
                current = target;
                Stop();
                return;
            }
            if (!active) current = sv.VerticalOffset;
            target = Math.Clamp((active ? target : sv.VerticalOffset) - e.Delta * 0.85, 0, sv.ScrollableHeight);
            if (!active)
            {
                active = true;
                lastTick = Environment.TickCount64;
                CompositionTarget.Rendering += OnRender;
            }
        };

        sv.ScrollChanged += (_, e) =>
        {
            if (!active && e.VerticalChange != 0)
                target = current = sv.VerticalOffset;
        };
        sv.Unloaded += (_, _) => Stop();
    }

    // --- ピン留め ---
    private const string FolderPrefix = "folder:";
    private PinnedFolder? FindFolder(string id) => _settings.PinnedFolders.FirstOrDefault(f => id == FolderPrefix + f.Id);

    private FrameworkElement BuildPinned()
    {
        var dock = new DockPanel();
        var header = Header(L.T("ピン留め済み"), L.T("すべてのアプリ"), "", false, () => ShowPage(Page.AllApps));
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);

        int columns = Math.Clamp(_settings.PinnedColumns, 3, 8);
        // 下に「最近使った」「よく使う」（設定でオフにできる）。ピン留めとは別に一行ずつ
        var recommended = BuildRecommended(columns);
        if (recommended != null)
        {
            DockPanel.SetDock(recommended, Dock.Bottom);
            dock.Children.Add(recommended);
        }

        var grid = new UniformGrid { Columns = columns, VerticalAlignment = VerticalAlignment.Top };
        int count = 0;
        foreach (var id in _settings.PinnedStart)
        {
            if (id.StartsWith(FolderPrefix, StringComparison.Ordinal))
            {
                if (FindFolder(id) is { } f) { grid.Children.Add(FolderPinnedTile(f)); count++; }
                continue;
            }
            if (_catalog.Find(id) is { } app) { grid.Children.Add(PinnedTile(app)); count++; }
        }

        if (count == 0)
        {
            var hint = UiKit.Label(_catalog.Apps.Count == 0 ? L.T("アプリを読み込んでいます…") : L.T("「すべてのアプリ」で右クリック →「スタートにピン留め」"), Fs(13), Theme.Current.TextSecondary);
            hint.Margin = new Thickness(20);
            dock.Children.Add(hint);
        }
        else dock.Children.Add(Scroll(grid));
        return dock;
    }

    /// <summary>「最近使った」「よく使う」の一行ずつ。両方オフ・履歴がまだ無いときは null。</summary>
    private FrameworkElement? BuildRecommended(int columns)
    {
        if (!_settings.ShowRecentApps && !_settings.ShowFrequentApps) return null;
        var t = Theme.Current;
        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Section(string title, List<string> ids)
        {
            var apps = ids.Select(i => _catalog.Find(i)).Where(a => a != null).Cast<AppEntry>().Take(columns).ToList();
            if (apps.Count == 0) return;
            var h = UiKit.Label(title, Fs(13), t.Text, FontWeights.SemiBold);
            h.Margin = new Thickness(20, 6, 0, 2);
            panel.Children.Add(h);
            var row = new UniformGrid { Columns = columns };
            foreach (var a in apps) { row.Children.Add(PinnedTile(a, pinned: false)); shown.Add(a.Id); }
            panel.Children.Add(row);
        }

        if (_settings.ShowRecentApps) Section(L.T("最近使った"), UsageStats.Recent(columns * 3));
        if (_settings.ShowFrequentApps) Section(L.T("よく使う"), UsageStats.Frequent(columns * 3, shown));
        if (panel.Children.Count == 0) return null;
        panel.Children.Insert(0, new Border { Height = 1, Background = t.Stroke, Margin = new Thickness(16, 0, 16, 2) });
        return panel;
    }

    // ---- ピン留めのフォルダー ----

    private void SavePins()
    {
        _settings.Save();
        ShowPage(Page.Pinned);
    }

    /// <summary>アプリをフォルダーへ移す（ピン留めの並びからは外れ、フォルダーの中へ）。</summary>
    private void MoveToFolder(string appId, PinnedFolder folder)
    {
        _settings.PinnedStart.RemoveAll(x => x.Equals(appId, StringComparison.OrdinalIgnoreCase));
        foreach (var f in _settings.PinnedFolders) f.Items.RemoveAll(x => x.Equals(appId, StringComparison.OrdinalIgnoreCase));
        if (!folder.Items.Contains(appId, StringComparer.OrdinalIgnoreCase)) folder.Items.Add(appId);
        SavePins();
    }

    /// <summary>そのアプリがあった場所に、新しいフォルダーを作ってアプリを入れる。</summary>
    private void NewFolder(string appId)
    {
        var f = new PinnedFolder { Name = L.T("フォルダー") };
        int idx = _settings.PinnedStart.FindIndex(x => x.Equals(appId, StringComparison.OrdinalIgnoreCase));
        _settings.PinnedFolders.Add(f);
        _settings.PinnedStart.Insert(idx < 0 ? _settings.PinnedStart.Count : idx, FolderPrefix + f.Id);
        MoveToFolder(appId, f);
    }

    /// <summary>フォルダーからアプリを出して、ピン留めの並びに戻す（フォルダーが空になったら消す）。</summary>
    private void LeaveFolder(PinnedFolder f, string appId)
    {
        f.Items.RemoveAll(x => x.Equals(appId, StringComparison.OrdinalIgnoreCase));
        int idx = _settings.PinnedStart.IndexOf(FolderPrefix + f.Id);
        _settings.PinnedStart.Insert(idx < 0 ? _settings.PinnedStart.Count : idx + 1, appId);
        if (f.Items.Count == 0) RemoveFolder(f);
        SavePins();
    }

    private void RemoveFolder(PinnedFolder f)
    {
        _settings.PinnedStart.Remove(FolderPrefix + f.Id);
        _settings.PinnedFolders.Remove(f);
    }

    /// <summary>フォルダーを解除して、中のアプリをその場所に戻す。</summary>
    private void DissolveFolder(PinnedFolder f)
    {
        int idx = _settings.PinnedStart.IndexOf(FolderPrefix + f.Id);
        if (idx < 0) idx = _settings.PinnedStart.Count; else _settings.PinnedStart.RemoveAt(idx);
        _settings.PinnedStart.InsertRange(idx, f.Items.Where(i => !_settings.PinnedStart.Contains(i, StringComparer.OrdinalIgnoreCase)).ToList());
        _settings.PinnedFolders.Remove(f);
        SavePins();
    }

    private Tile FolderPinnedTile(PinnedFolder f)
    {
        var t = Theme.Current;
        var apps = f.Items.Select(i => _catalog.Find(i)).Where(a => a != null).Cast<AppEntry>().ToList();
        var mini = new UniformGrid { Columns = 2, Rows = 2, Width = 34, Height = 34 };
        foreach (var a in apps.Take(4))
        {
            var img = UiKit.Icon(null, 15);
            img.Margin = new Thickness(1);
            LoadIconAsync(img, a, 15);
            mini.Children.Add(img);
        }
        var holder = new Border
        {
            Width = 42, Height = 42, CornerRadius = t.Corner(8), Background = t.Surface, BorderBrush = t.Stroke, BorderThickness = new Thickness(1),
            Child = mini, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var label = UiKit.Label(f.Name, Fs(12));
        label.TextAlignment = TextAlignment.Center;
        label.TextWrapping = TextWrapping.Wrap;
        label.MaxHeight = 32;
        label.Margin = new Thickness(4, 4, 4, 0);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(holder);
        stack.Children.Add(label);
        var tile = new Tile { Height = 90, Margin = new Thickness(2), Child = stack, ToolTip = f.Name, AllowDrop = true };
        tile.Click += _ => ShowFolder(f.Name, apps, f);
        tile.RightClick += x => OpenFlyout(x, new[]
        {
            new MenuItemSpec("", L.T("名前を変更"), () => ShowFolder(f.Name, apps, f, rename: true)),
            new MenuItemSpec("", L.T("フォルダーを解除"), () => DissolveFolder(f)),
        });
        EnableReorder(tile, FolderPrefix + f.Id, f);
        return tile;
    }

    private Tile PinnedTile(AppEntry app, bool pinned = true)
    {
        var img = UiKit.Icon(null, 32);
        LoadIconAsync(img, app, 32);
        var label = UiKit.Label(app.Name, Fs(12));
        label.TextAlignment = TextAlignment.Center;
        label.TextWrapping = TextWrapping.Wrap;
        label.MaxHeight = 32;
        label.Margin = new Thickness(4, 6, 4, 0);
        label.HorizontalAlignment = HorizontalAlignment.Center;

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(img);
        stack.Children.Add(label);
        var tile = new Tile { Height = 90, Margin = new Thickness(2), Child = stack, Payload = app, ToolTip = app.Name, AllowDrop = pinned };
        tile.Click += _ => Launch(app);
        tile.RightClick += t => OpenFlyout(t, AppMenu(app, pinnedPage: pinned));
        if (pinned) EnableReorder(tile, app.Id);
        return tile;
    }

    // ピン留めのドラッグ＆ドロップ並べ替え
    private Point _dragStart;
    private void EnableReorder(Tile tile, string id, PinnedFolder? folder = null)
    {
        tile.PreviewMouseLeftButtonDown += (_, e) => _dragStart = e.GetPosition(this);
        tile.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - _dragStart;
            if (Math.Abs(d.X) < 8 && Math.Abs(d.Y) < 8) return;
            DragDrop.DoDragDrop(tile, new DataObject("ModernShell.App", id), DragDropEffects.Move);
        };
        tile.Drop += (_, e) =>
        {
            if (e.Data.GetData("ModernShell.App") is not string draggedId || draggedId == id) return;
            // アプリをフォルダーの上に落としたら、フォルダーに入れる
            if (folder != null && !draggedId.StartsWith(FolderPrefix, StringComparison.Ordinal)) { MoveToFolder(draggedId, folder); return; }
            var list = _settings.PinnedStart;
            list.Remove(draggedId);
            int idx = list.IndexOf(id);
            list.Insert(idx < 0 ? list.Count : idx, draggedId);
            _settings.Save();
            ShowPage(Page.Pinned);
        };
    }

    // --- すべてのアプリ ---
    private FrameworkElement BuildAllApps()
    {
        var dock = new DockPanel();
        var header = Header(L.T("すべてのアプリ"), L.T("戻る"), "", true, () => ShowPage(Page.Pinned));
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);

        var list = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
        // フォルダに入っていないアプリと、フォルダ（OS のスタートと同じく、中身が 2 つ以上のもの）を名前順に並べる
        var entries = _catalog.Apps.Where(a => a.Folder == null)
            .Select(a => (name: a.Name, app: (AppEntry?)a, items: (List<AppEntry>?)null))
            .Concat(_catalog.Apps.Where(a => a.Folder != null).GroupBy(a => a.Folder!, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => (name: g.Key, app: (AppEntry?)null, items: (List<AppEntry>?)g.ToList())))
            .OrderBy(e => e.name, StringComparer.CurrentCultureIgnoreCase);
        foreach (var group in entries.GroupBy(e => GroupKey(e.name)))
        {
            var h = UiKit.Label(group.Key, Fs(13), Theme.Current.Text, FontWeights.SemiBold);
            h.Margin = new Thickness(12, 12, 0, 4);
            list.Children.Add(h);
            foreach (var e in group)
                list.Children.Add(e.app != null ? ListTile(e.app, () => AppMenu(e.app, pinnedPage: false)) : FolderTile(e.name, e.items!));
        }
        dock.Children.Add(Scroll(list));
        return dock;
    }

    // ---- フォルダ ----

    private Tile FolderTile(string name, List<AppEntry> items)
    {
        var img = UiKit.Icon(null, 24);
        var path = new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs }
            .Select(f => System.IO.Path.Combine(Environment.GetFolderPath(f), name)).FirstOrDefault(System.IO.Directory.Exists);
        // フォルダーは Windows 標準のフォルダーのアイコンを表示サイズで直接取り出す（シェルに頼むと台紙付きになることがある）
        int px = (int)Math.Ceiling(24 * Math.Max(1.0, Win32.GetDpiForSystem() / 96.0));
        IconThread.Run(() => IconHelper.StockFolder(px) ?? (path != null ? IconHelper.Get(path, 48) : null))
            .ContinueWith(r => { if (r.Result != null) img.Dispatcher.BeginInvoke(() => img.Source = r.Result); }, TaskScheduler.Default);
        var label = UiKit.Label(name, Fs(13));
        label.Margin = new Thickness(14, 0, 0, 0);
        var row = UiKit.Row(img, label);
        row.VerticalAlignment = VerticalAlignment.Center;
        var tile = new Tile { Height = 40, Padding = new Thickness(12, 0, 12, 0), Child = row, ToolTip = L.F("{0}（{1} 個）", name, items.Count) };
        tile.Click += _ => ShowFolder(name, items);
        return tile;
    }

    /// <summary>OS のスタートと同じく、フォルダの中身をリストの上に重ねて表示する。外側クリック / Esc で閉じる。</summary>
    private void ShowFolder(string name, List<AppEntry> items, PinnedFolder? pf = null, bool rename = false)
    {
        CloseFolder();
        var t = Theme.Current;
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var app in pf != null ? items : items.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList())
        {
            var img = UiKit.Icon(null, 32);
            LoadIconAsync(img, app, 32);
            var label = UiKit.Label(app.Name, Fs(12));
            label.TextAlignment = TextAlignment.Center;
            label.TextWrapping = TextWrapping.Wrap;
            label.MaxHeight = 32;
            label.Margin = new Thickness(4, 6, 4, 0);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(img);
            stack.Children.Add(label);
            var tile = new Tile { Width = 110, Height = 90, Margin = new Thickness(2), Child = stack, ToolTip = app.Name };
            var a = app;
            tile.Click += _ => Launch(a);
            if (pf == null) tile.RightClick += x => OpenFlyout(x, AppMenu(a, pinnedPage: false));
            else tile.RightClick += x => OpenFlyout(x, FolderItemMenu(pf, a));
            wrap.Children.Add(tile);
        }
        FrameworkElement title;
        if (pf == null)
        {
            var label = UiKit.Label(name, Fs(20), t.Text, FontWeights.SemiBold);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            title = label;
        }
        else
        {
            // 自分で作ったフォルダーは、名前をその場で書き換えられる（Enter か、ほかを押すと確定）
            var box = new TextBox
            {
                Text = name, FontSize = Fs(20), FontWeight = FontWeights.SemiBold, Foreground = t.Text, CaretBrush = t.Text,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = t.Stroke,
                TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, MaxLength = 40,
                ToolTip = L.T("クリックして名前を変更"), Padding = new Thickness(0, 0, 0, 2),
            };
            void Commit()
            {
                var n = box.Text.Trim();
                if (n.Length == 0) n = L.T("フォルダー");
                if (n == pf.Name) return;
                pf.Name = n;
                _settings.SaveQuiet();
                _pageDirty = true;
            }
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); Keyboard.ClearFocus(); e.Handled = true; } };
            if (rename) box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
            title = box;
        }
        title.Margin = new Thickness(0, 0, 0, 20);
        var body = new StackPanel();
        body.Children.Add(title);
        body.Children.Add(new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, MaxHeight = 380, Focusable = false });

        var panel = new Border
        {
            Width = 520, MinHeight = 240, Padding = new Thickness(24, 24, 24, 24),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = t.SolidBackground, BorderBrush = t.Stroke, BorderThickness = new Thickness(1), CornerRadius = t.Corner(8),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.35 },
            Child = body,
        };
        panel.MouseLeftButtonDown += (_, e) => e.Handled = true; // 中身のクリックで閉じない
        // ほぼ透明の下敷きでクリックを受け、外側クリックで閉じる
        var overlay = new Grid { Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) };
        overlay.Children.Add(panel);
        overlay.MouseLeftButtonDown += (_, _) => CloseFolder();
        Grid.SetRowSpan(overlay, 2);
        _main.Children.Add(overlay);
        _folderOverlay = overlay;

        if (!_settings.AnimateStartMenu) return;
        var scale = new ScaleTransform(0.94, 0.94);
        panel.RenderTransformOrigin = new Point(0.5, 0.5);
        panel.RenderTransform = scale;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1, Anim.Ms(160)) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1, Anim.Ms(160)) { EasingFunction = ease });
        overlay.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Anim.Ms(120)));
    }

    private void CloseFolder()
    {
        if (_folderOverlay == null) return;
        _main.Children.Remove(_folderOverlay);
        _folderOverlay = null;
        // フォルダーの名前を変えていたら、ピン留めの表示を更新する（閉じる操作の途中で作り直さないよう、少し後に）
        if (_pageDirty && _page == Page.Pinned) Dispatcher.BeginInvoke(() => { if (_pageDirty && _folderOverlay == null) ShowPage(Page.Pinned); });
    }

    /// <summary>フォルダーの中のアプリの右クリック: フォルダーから出す / ピン留めを外す + 通常のメニュー。</summary>
    private IEnumerable<MenuItemSpec> FolderItemMenu(PinnedFolder pf, AppEntry app)
    {
        var items = new List<MenuItemSpec>
        {
            new("", L.T("フォルダーから出す"), () => LeaveFolder(pf, app.Id)),
            new("", L.T("スタートからピン留めを外す"), () =>
            {
                pf.Items.RemoveAll(x => x.Equals(app.Id, StringComparison.OrdinalIgnoreCase));
                if (pf.Items.Count == 0) RemoveFolder(pf);
                SavePins();
            }),
        };
        items.AddRange(AppMenu(app, pinnedPage: false).Skip(1)); // 先頭は「ピン留め」の切り替えなので、フォルダー用に置き換えた
        return items;
    }

    /// <param name="menu">右クリックメニューの中身。開くたびに作る（ピン留めの状態などが、行を作ったあとで変わっても正しく出すため）。</param>
    private Tile ListTile(AppEntry app, Func<IEnumerable<MenuItemSpec>> menu, string? subtitle = null)
    {
        var img = UiKit.Icon(null, 24);
        LoadIconAsync(img, app, 24);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        text.Children.Add(UiKit.Label(app.Name, Fs(13)));
        if (subtitle != null) text.Children.Add(UiKit.Label(subtitle, Fs(11), Theme.Current.TextSecondary));
        var tile = new Tile { Height = subtitle == null ? 40 : 48, Padding = new Thickness(12, 0, 12, 0), Payload = app, Child = UiKit.Row(img, text) };
        ((StackPanel)tile.Child).VerticalAlignment = VerticalAlignment.Center;
        tile.Click += _ => Launch(app);
        tile.RightClick += t => OpenFlyout(t, menu());
        return tile;
    }

    /// <summary>A–Z / # / 五十音の行（あかさたな…）でグループ化。</summary>
    internal static string GroupKey(string name)
    {
        if (string.IsNullOrEmpty(name)) return "#";
        char c = char.ToUpperInvariant(name[0]);
        if (c is >= 'A' and <= 'Z') return c.ToString();
        if (char.IsDigit(c) || char.IsPunctuation(c) || char.IsSymbol(c)) return "#";
        // 全角英字
        if (c is >= 'Ａ' and <= 'Ｚ') return ((char)('A' + (c - 'Ａ'))).ToString();
        if (c is >= 'ａ' and <= 'ｚ') return ((char)('A' + (c - 'ａ'))).ToString();
        // カタカナ → ひらがな
        if (c is >= 'ァ' and <= 'ヶ') c = (char)(c - 0x60);
        if (c is >= 'ぁ' and <= 'ゖ')
        {
            const string rows = "あかさたなはまやらわ";
            const string bounds = "ぁかさたなはまゃらゎ"; // 各行の先頭文字（小書き含む）
            for (int i = bounds.Length - 1; i >= 0; i--)
                if (c >= bounds[i]) return rows[i].ToString();
        }
        return L.T("その他");
    }

    // --- 検索 ---
    private void OnSearchChanged()
    {
        _placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_search.Text.Length == 0) { if (_page == Page.Search) ShowPage(Page.Pinned); return; }
        ShowPage(Page.Search);
    }

    private FrameworkElement BuildSearch(string query)
    {
        var t = Theme.Current;
        var list = new StackPanel { Margin = new Thickness(12, 8, 12, 12) };
        _results = new List<Tile>();

        var matches = Rank(_catalog.Apps, query).Take(12).ToList();
        if (matches.Count > 0)
        {
            var h = UiKit.Label(L.T("アプリ"), Fs(13), t.Text, FontWeights.SemiBold);
            h.Margin = new Thickness(12, 0, 0, 6);
            list.Children.Add(h);
            foreach (var app in matches)
            {
                var tile = ListTile(app, () => AppMenu(app, pinnedPage: false), app.IsStoreApp ? L.T("アプリ") : L.T("デスクトップアプリ"));
                _results.Add(tile);
                list.Children.Add(tile);
            }
        }

        var h2 = UiKit.Label(L.T("その他"), Fs(13), t.Text, FontWeights.SemiBold);
        h2.Margin = new Thickness(12, 12, 0, 6);
        list.Children.Add(h2);
        var run = ActionTile("", L.F("実行: {0}", query), () => { if (SystemActions.TryRun(query)) HideMenu(); });
        var web = ActionTile("", L.F("Web で検索: {0}", query), () => { HideMenu(); SystemActions.WebSearch(query); });
        _results.Add(run); list.Children.Add(run);
        _results.Add(web); list.Children.Add(web);

        _selected = 0;
        UpdateSelection();
        return Scroll(list);
    }

    private Tile ActionTile(string glyph, string text, Action action)
    {
        var box = new Border { Width = 24, Height = 24, Child = UiKit.Glyph(glyph, 16) };
        var label = UiKit.Label(text, Fs(13));
        label.Margin = new Thickness(14, 0, 0, 0);
        var row = UiKit.Row(box, label);
        row.VerticalAlignment = VerticalAlignment.Center;
        var tile = new Tile { Height = 40, Padding = new Thickness(12, 0, 12, 0), Child = row };
        tile.Click += _ => action();
        return tile;
    }

    /// <summary>前方一致 > 単語先頭一致 > 部分一致 > 頭文字一致 の順でスコアリング。</summary>
    internal static IEnumerable<AppEntry> Rank(IEnumerable<AppEntry> apps, string query)
    {
        var q = query.Trim();
        if (q.Length == 0) return Enumerable.Empty<AppEntry>();
        var cmp = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions opt = CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

        int Score(AppEntry a)
        {
            var n = a.Name;
            if (cmp.IsPrefix(n, q, opt)) return 100 - Math.Min(n.Length, 50);
            int idx = cmp.IndexOf(n, q, opt);
            if (idx > 0 && (n[idx - 1] == ' ' || n[idx - 1] == '-' || n[idx - 1] == '(')) return 60;
            if (idx >= 0) return 40;
            var initials = new string(n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]).ToArray());
            if (cmp.IsPrefix(initials, q, opt)) return 30;
            return 0;
        }

        return apps.Select(a => (a, s: Score(a))).Where(x => x.s > 0).OrderByDescending(x => x.s).ThenBy(x => x.a.Name).Select(x => x.a);
    }

    private void UpdateSelection()
    {
        for (int i = 0; i < _results.Count; i++) _results[i].IsSelected = i == _selected;
        if (_selected >= 0 && _selected < _results.Count) _results[_selected].BringIntoView();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                if (_folderOverlay != null) CloseFolder();
                else if (_search.Text.Length > 0) _search.Text = "";
                else if (_page == Page.AllApps) ShowPage(Page.Pinned);
                else HideMenu();
                e.Handled = true;
                break;
            case Key.Down when _page == Page.Search && _results.Count > 0:
                _selected = Math.Min(_selected + 1, _results.Count - 1); UpdateSelection(); e.Handled = true;
                break;
            case Key.Up when _page == Page.Search && _results.Count > 0:
                _selected = Math.Max(_selected - 1, 0); UpdateSelection(); e.Handled = true;
                break;
            case Key.Enter when _page == Page.Search && _results.Count > 0 && Keyboard.FocusedElement == _search:
                var tile = _results[Math.Clamp(_selected, 0, _results.Count - 1)];
                if (tile.Payload is AppEntry app) Launch(app, asAdmin: Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
                else tile.PerformClick();
                e.Handled = true;
                break;
        }
    }

    // ------------------------------------------------------------------

    private IEnumerable<MenuItemSpec> AppMenu(AppEntry app, bool pinnedPage)
    {
        bool pinned = _settings.PinnedStart.Contains(app.Id, StringComparer.OrdinalIgnoreCase);
        bool onBar = _settings.PinnedTaskbar.Contains(app.Id, StringComparer.OrdinalIgnoreCase);
        var items = new List<MenuItemSpec>
        {
            pinned
                ? new("", L.T("スタートからピン留めを外す"), () => { _settings.PinnedStart.RemoveAll(x => x.Equals(app.Id, StringComparison.OrdinalIgnoreCase)); _settings.Save(); ShowPage(_page); })
                : new("", L.T("スタートにピン留めする"), () => { _settings.PinnedStart.Add(app.Id); _settings.Save(); ShowPage(_page); }),
        };
        if (pinnedPage && pinned)
            items.Add(new("\uE8B7", L.T("フォルダーにまとめる"), () => { })
            {
                Children = () =>
                {
                    var folders = _settings.PinnedFolders.Select(f => new MenuItemSpec("", f.Name, () => MoveToFolder(app.Id, f))).ToList();
                    folders.Add(new MenuItemSpec("\uE710", L.T("新しいフォルダー"), () => NewFolder(app.Id)));
                    return folders;
                },
            });
        if (pinnedPage && pinned)
            items.Add(new("", L.T("先頭に移動"), () => { _settings.PinnedStart.Remove(app.Id); _settings.PinnedStart.Insert(0, app.Id); _settings.Save(); ShowPage(_page); }));
        // Windows と共有している場合、タスクバーのピン留めは Windows 側でしか変更できない
        if (_settings.TaskbarPinSource == TaskbarPinSource.ModernShell)
            items.Add(onBar
                ? new("", L.T("タスクバーからピン留めを外す"), () => { _settings.PinnedTaskbar.RemoveAll(x => x.Equals(app.Id, StringComparison.OrdinalIgnoreCase)); _settings.Save(); })
                : new("", L.T("タスクバーにピン留めする"), () => { _settings.PinnedTaskbar.Add(app.Id); _settings.Save(); }));
        if (app.ExePath != null)
        {
            items.Add(MenuItemSpec.Separator);
            items.Add(new("", L.T("管理者として実行"), () => Launch(app, asAdmin: true)));
            items.Add(new("", L.T("ファイルの場所を開く"), () => { HideMenu(); app.OpenFileLocation(); }));
        }
        // Windows 11 と同じく、Windows 標準の右クリックメニューは「その他のオプションを確認」の中に出す
        items.Add(MenuItemSpec.Separator);
        items.Add(new MenuItemSpec("\uE712", L.T("その他のオプションを確認"), () => { })
        {
            Children = () => ShellContextMenu.For(app.ShellPath, Handle),
        });
        return items;
    }

    private void Launch(AppEntry app, bool asAdmin = false)
    {
        HideMenu();
        app.Launch(asAdmin);
    }

    private static void LoadIconAsync(Image img, AppEntry app, int size)
    {
        // シェルのアイコンは専用スレッドで読む（スレッド プールから読むと UI スレッドで処理されて固まることがある）。
        // パッケージ版アプリ（ストアアプリなど）は、シェルの台紙付きのアイコンではなく、パッケージの中の「台紙なし」の画像を使う
        // （台紙の色がアイコンの周りの枠のように見えるため。純正のスタート・タスクバーと同じ）
        // デスクトップアプリはショートカット・exe のアイコンを表示サイズに合わせて直接取り出す（タスクバーと同じ順番）
        bool light = !Theme.Current.IsDark;
        int px = (int)Math.Ceiling(size * Math.Max(1.0, Win32.GetDpiForSystem() / 96.0)); // 表示倍率（画面に置く前なので Windows 全体の倍率）
        IconThread.Run(() => IconHelper.ForApp(app, px, light)).ContinueWith(t =>
        {
            if (t.Result != null) img.Dispatcher.BeginInvoke(() => img.Source = t.Result);
        }, TaskScheduler.Default);
    }
}
