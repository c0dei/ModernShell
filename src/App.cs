using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using ModernShell.Core;
using ModernShell.Native;
using ModernShell.UI;
using Forms = System.Windows.Forms;

namespace ModernShell;

/// <summary>
/// エントリポイント。
/// 安定性のための原則:
///  1. explorer.exe へ DLL/コードを注入しない（Windhawk / ExplorerPatcher 型のクラッシュを避ける）
///  2. ModernShell 側が落ちても explorer は無傷。純正タスクバーは
///     終了時 / ウォッチドッグ（強制終了時）/ 次回起動時 / Ctrl+Alt+Shift+F12 / --restore のどれかで必ず戻る
///  3. 例外はログに記録して握りつぶし、常駐を継続する
/// </summary>
public static class Program
{
    private const string MutexName = @"Local\ModernShell.SingleInstance";
    private const string ShowSettingsEvent = @"Local\ModernShell.ShowSettings";

    private static Settings _settings = null!;
    private static AppCatalog _catalog = null!;
    private static ShellHost? _shell;
    private static InputHooks _hooks = null!;
    private static StartMenuWindow _start = null!;
    private static TaskbarController? _taskbar;
    private static SettingsWindow? _settingsWindow;
    private static Forms.NotifyIcon? _tray;
    private static Timer? _startButtonWatcher;
    private static string _themeKey = "";
    private static System.Windows.Threading.DispatcherTimer? _autoThemeTimer;
    private static bool _customTaskbarApplied;
    /// <summary>このプロセスで一度でも ManagedShell を起動したか（同じプロセスでは 2 回目の起動ができない）。</summary>
    private static bool _shellStartedOnce;
    private static bool _openSettingsOnStart, _forceSafe, _forceNormal;
    private static DispatcherTimer? _updateTimer;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--restore", StringComparer.OrdinalIgnoreCase))
        {
            // 緊急用: 強制終了等で純正タスクバーが隠れたままになったときに実行
            NativeTaskbar.Restore();
            return 0;
        }

        int wd = Array.FindIndex(args, a => a.Equals("--watchdog", StringComparison.OrdinalIgnoreCase));
        if (wd >= 0 && wd + 1 < args.Length && int.TryParse(args[wd + 1], out int parentPid))
        {
            RunWatchdog(parentPid);
            return 0;
        }

        // 再起動時は前のプロセスの終了を待ってから二重起動チェックをする
        int after = Array.FindIndex(args, a => a.Equals("--after", StringComparison.OrdinalIgnoreCase));
        if (after >= 0 && after + 1 < args.Length && int.TryParse(args[after + 1], out int prevPid))
        {
            try { using var prev = Process.GetProcessById(prevPid); prev.WaitForExit(15000); } catch { }
        }
        _openSettingsOnStart = args.Contains("--settings", StringComparer.OrdinalIgnoreCase);
        _forceSafe = args.Contains("--safe", StringComparer.OrdinalIgnoreCase);
        _forceNormal = args.Contains("--normal", StringComparer.OrdinalIgnoreCase);

        using var mutex = new Mutex(true, MutexName, out bool created);
        if (!created)
        {
            // 既に起動中 → 既存インスタンスに設定画面を開かせる
            try { EventWaitHandle.OpenExisting(ShowSettingsEvent).Set(); } catch { }
            return 0;
        }

        // 前回クラッシュで隠れたままの純正タスクバーがあれば戻しておく
        NativeTaskbar.Restore();
        StartWatchdog();

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("unhandled", (Exception)e.ExceptionObject);
            NativeTaskbar.Restore();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => NativeTaskbar.Restore();

        // トレイメニュー（WinForms）経由の例外でも .NET のエラーダイアログを出さず、ログに記録して続行する
        Forms.Application.SetUnhandledExceptionMode(Forms.UnhandledExceptionMode.CatchException);
        Forms.Application.ThreadException += (_, e) => Log.Error("winforms", e.Exception);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        FluentScrollBar.Install();
        // PC の終了・再起動では最後の後片付けまでたどり着かないことがあるので、終了の知らせが来た時点で
        // 純正タスクバーの「自動的に隠す」設定を戻しておく（次回の起動直後もタスクバーが見えるように）
        app.SessionEnding += (_, _) => { Log.Info("session ending"); NativeTaskbar.RestoreAutoHideSetting(); };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Error("dispatcher", e.Exception);
            e.Handled = true; // 1 つの UI 例外で常駐ごと落とさない
        };
        app.Startup += (_, _) => Start(app);
        app.Exit += (_, _) => Cleanup();
        return app.Run();
    }

    private static void Start(Application app)
    {
        Log.Info("start");
        Log.Timing("start");
        StallDetector.Start(app.Dispatcher);
        // 続けて起動直後に落ちていたら、今回はセーフ モードで起動する
        Diagnostics.BeginStartup(_forceSafe, _forceNormal);
        _settings = Settings.Load();
        if (Diagnostics.SafeMode) Diagnostics.ApplySafeOverrides(_settings);
        Log.Info($"start (safe mode: {Diagnostics.SafeMode} {Diagnostics.SafeReason})");
        // 一定時間落ちずに動けたら、起動は安定したとみなす
        var stableTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Diagnostics.StableAfterSeconds) };
        stableTimer.Tick += (_, _) => { stableTimer.Stop(); Diagnostics.MarkStable(); };
        stableTimer.Start();
        // 「サインイン時に起動」の登録を今の exe の場所に合わせる（単一 exe 版から zip 版へ移したときなど、古い場所を指したままにしない）
        // 普通の権限での自動起動なら、登録を今の exe の場所に合わせる。管理者での自動起動は、管理者で動いているときに登録し直す（場所が変わった場合に備えて）
        if (_settings.RunAtStartup && !_settings.RunElevatedAtStartup) SystemActions.SetRunAtStartup(true);
        else if (_settings.RunAtStartup && _settings.RunElevatedAtStartup && Launcher.IsElevated)
            System.Threading.Tasks.Task.Run(() => SystemActions.SetStartup(true, elevated: true));
        MemoryHousekeeping.StartMonitoring();
        // GPU を使わない描画（ウィンドウを作る前に決める必要がある）
        if (!_settings.UseGpuRendering) System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        Theme.Apply(_settings);
        _themeKey = ThemeKey();

        _catalog = new AppCatalog();
        _hooks = new InputHooks(app.Dispatcher);

        Log.Timing("before start menu");
        CreateStartMenu();
        Log.Timing("start menu created");

        // 以下の判定は入力スレッドから呼ばれる。画面の処理が固まっている間は、横取りせずに通す
        _hooks.InterceptWinKey = () => _settings.ReplaceStartMenu && !StallDetector.UiStalled;
        _hooks.InterceptStartButton = () => _settings.ReplaceStartMenu && !StallDetector.UiStalled;
        _hooks.InterceptNumberKeys = () => _taskbar != null && !StallDetector.UiStalled;
        _hooks.WinNumberPressed += (index, action) => _taskbar?.ActivateNumber(index, action);
        // 緊急用ホットキー: Ctrl+Alt+Shift+F12 で純正タスクバーに戻して終了
        _hooks.EmergencyHotkey += () => EmergencyExit(app);
        _hooks.StartRequested += () => _start.Toggle();
        // メニューを Esc / 他の場所のクリックで閉じる（タスクバーはアクティブにならないので全体の入力を見て判断する）
        _hooks.IsMenuOpen = () => FluentSurface.HasOpenForInput && !StallDetector.UiStalled;
        _hooks.MenuMouseDown += FluentSurface.CloseIfOutside;
        _hooks.MenuEscape += FluentSurface.CloseTopmost;
        _hooks.ImeKeyReleased += () => _taskbar?.ImeMayHaveChanged();
        _hooks.ImeToggleKeyPressed += vk => _taskbar?.ImeToggleKey(vk);
        _hooks.WinSpacePressed += () => _taskbar?.MoveImeSwitcher();
        _hooks.Install();

        // 天気は、起動したらすぐ裏で取っておく（初めてスタートメニューを開いたときに「読み込み中」にならないように）
        if (_settings.ShowWidgets && _settings.WidgetWeather)
            _ = System.Threading.Tasks.Task.Run(() => Weather.GetAsync(_settings.WeatherCity));
        _ = _catalog.LoadAsync().ContinueWith(_ => app.Dispatcher.BeginInvoke(() => { _catalog.Watch(); _catalog.NotifyChanged(); }));

        ApplyTaskbarMode();

        StallDetector.Phase = "start: after taskbar";
        // 純正スタートボタン位置の監視（純正タスクバー使用時のみ意味がある）
        _startButtonWatcher = NativeTaskbar.WatchStartButton(
            r => _hooks.NativeStartButtonRect = r,
            () => _settings.ReplaceStartMenu && !_settings.UseCustomTaskbar);

        _settings.Changed += () => app.Dispatcher.BeginInvoke(OnSettingsChanged);
        _autoThemeTimer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMinutes(1), System.Windows.Threading.DispatcherPriority.Background, (_, _) =>
        {
            if (_settings.AutoThemeMode == AutoThemeMode.Off) return;
            var key = ThemeKey();
            if (key != _themeKey) { _themeKey = key; Theme.Apply(_settings); }
        }, app.Dispatcher);
        _autoThemeTimer.Start();
        StallDetector.Phase = "start: system events";
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility)
                app.Dispatcher.BeginInvoke(() => Theme.Apply(_settings));
        };
        // ハイ コントラストとアニメーション効果の切り替え（WPF が値を読み直したあとに届く）
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
                app.Dispatcher.BeginInvoke(() => Theme.Apply(_settings));
        };
        // スリープ復帰・ロック解除後は低レベルフックが外れていることがあるので付け直す
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Resume) app.Dispatcher.BeginInvoke(_hooks.Reinstall); };
        SystemEvents.SessionSwitch += (_, e) => { if (e.Reason == SessionSwitchReason.SessionUnlock) app.Dispatcher.BeginInvoke(_hooks.Reinstall); };

        var showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEvent);
        new Thread(() => { while (showSettings.WaitOne()) app.Dispatcher.BeginInvoke(ShowSettings); }) { IsBackground = true }.Start();

        StallDetector.Phase = "start: ModernShell tray icon";
        CreateTrayIcon();
        ShowStartupNotices();
        StartUpdateChecks(app);
        StallDetector.Phase = "start: done";
        if (_openSettingsOnStart) app.Dispatcher.BeginInvoke(ShowSettings, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>起動したときに知らせること（セーフ モード・設定の復元）を、トレイの通知で出す。</summary>
    private static void ShowStartupNotices()
    {
        var notices = new System.Collections.Generic.List<string>();
        if (Settings.SaveBlocked)
            notices.Add(L.T("設定ファイルを読めず、控えも残せないため、今回は設定を保存しません"));
        switch (Settings.LastLoad)
        {
            case SettingsLoadResult.Salvaged:
                notices.Add(L.T("設定ファイルに読めない項目があったので、その項目だけ初期値に戻しました（元のファイルは設定フォルダーに残しています）"));
                break;
            case SettingsLoadResult.RestoredFromBackup:
                notices.Add(L.T("設定ファイルを読めなかったので、控えから戻しました（元のファイルは設定フォルダーに残しています）"));
                break;
            case SettingsLoadResult.ResetToDefaults:
                notices.Add(L.T("設定ファイルを読めなかったので、初期設定で起動しました（元のファイルは設定フォルダーに残しています）"));
                break;
        }
        if (Diagnostics.SafeMode)
            notices.Add(L.T("セーフ モードで起動しました（起動に続けて失敗したため）。純正タスクバーのままで、設定は保存されません。右クリックの「通常モードで再起動」で戻せます"));
        // 通知は続けて出すと前のものが消えるので、まとめて 1 つにする
        if (notices.Count > 0) Notify(string.Join("\n", notices), Forms.ToolTipIcon.Warning);
    }

    private static void Notify(string text, Forms.ToolTipIcon icon)
    {
        try { _tray?.ShowBalloonTip(8000, "ModernShell", text, icon); }
        catch (Exception ex) { Log.Error("balloon", ex); }
    }

    /// <summary>起動の 1 分後と、そのあと 1 日ごとに、新しい版があるかを確認する（設定がオンのとき）。</summary>
    private static void StartUpdateChecks(Application app)
    {
        UpdateCheck.Changed += () => app.Dispatcher.BeginInvoke(OnUpdateChecked);
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromDays(1);
            if (_settings.CheckForUpdates && !Diagnostics.SafeMode) _ = UpdateCheck.CheckAsync();
        };
        _updateTimer.Start();
    }

    private static void OnUpdateChecked()
    {
        if (UpdateCheck.State != UpdateCheck.Status.Available || UpdateCheck.Available is not { } release) return;
        if (_settings.NotifiedUpdateTag == release.Tag) return;
        _settings.NotifiedUpdateTag = release.Tag;
        _settings.SaveQuiet();
        Notify(L.F("新しい版 {0} があります。設定の「バージョン情報」からダウンロード ページを開けます", release.Version), Forms.ToolTipIcon.Info);
    }

    /// <summary>
    /// 緊急ホットキー（入力スレッドで呼ばれる）。ふつうに終了を頼み、画面の処理が固まっていて終われないときは、
    /// 純正タスクバーを戻してから強制的に終わらせる。
    /// </summary>
    private static void EmergencyExit(Application app)
    {
        Log.Warn("emergency hotkey");
        bool stalled = StallDetector.UiStalled;
        app.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(Exit));
        new Thread(() =>
        {
            Thread.Sleep(stalled ? 1500 : 8000);
            Log.Warn("emergency exit: forcing");
            var restore = new Thread(() => { try { NativeTaskbar.Restore(); } catch (Exception ex) { Log.Error("emergency restore", ex); } }) { IsBackground = true };
            restore.Start();
            restore.Join(3000); // 戻せなくても、見張り役が戻す
            using var self = Process.GetCurrentProcess();
            self.Kill();
        }) { IsBackground = true, Name = "EmergencyExit" }.Start();
    }

    /// <summary>管理者として再起動する（UAC の確認で断られたら何もしない）。</summary>
    private static void RestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--after {Environment.ProcessId} --settings") { UseShellExecute = true, Verb = "runas" });
            Exit();
        }
        catch (Exception ex) { Log.Info($"restart elevated cancelled: {ex.Message}"); }
    }

    private static void Restart(bool openSettings, string extraArgs = "")
    {
        try
        {
            var args = $"--after {Environment.ProcessId}" + (openSettings ? " --settings" : "") + extraArgs;
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = false });
            Exit();
        }
        catch (Exception ex) { Log.Error("restart", ex); }
    }

    /// <summary>スタートメニューを作る（描画方式の設定が変わったときは作り直す）。</summary>
    private static void CreateStartMenu()
    {
        _start?.Close();
        _start = new StartMenuWindow(_settings, _catalog) { AnchorProvider = StartAnchor, RaiseTaskbar = () => _taskbar?.RaiseBars() };
        _start.OpenSettingsRequested += ShowSettings;
        _start.ExitRequested += Exit;
        HwndSource.FromHwnd(_start.Handle)!.AddHook(BroadcastHook);
        // 管理者で動いているときは、普通の権限のエクスプローラーからの「タスクバーができた」通知（エクスプローラーの再起動）も
        // Windows に止められるので、受け取りを許可する
        if (Launcher.IsElevated)
            ChangeWindowMessageFilterEx(_start.Handle, Win32.RegisterWindowMessage("TaskbarCreated"), 1 /*MSGFLT_ALLOW*/, IntPtr.Zero);
    }

    private static string ThemeKey() => $"{_settings.Theme}|{_settings.AutoThemeMode}|{Theme.ResolveIsDark(_settings)}|{_settings.AccentColor}|{_settings.CornerRadius}|{_settings.UiFont}";

    private static void OnSettingsChanged()
    {
        ApplyTaskbarMode();
        SyncNativeStartAlignment();
        var key = ThemeKey();
        if (key != _themeKey) { _themeKey = key; Theme.Apply(_settings); }
        // 表示言語が変わったら、トレイの ModernShell アイコンのメニューも作り直す
        if (_settings.Language != _trayLanguage)
        {
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            CreateTrayIcon();
        }
    }

    private static string? _trayLanguage;

    private static void ApplyTaskbarMode()
    {
        if (_settings.UseCustomTaskbar == _customTaskbarApplied) return;
        _customTaskbarApplied = _settings.UseCustomTaskbar;

        if (_settings.UseCustomTaskbar)
        {
            if (_shellStartedOnce)
            {
                // ManagedShell は一度終了すると同じプロセスで再初期化できないため、自分を再起動して有効化する
                Log.Info("restarting to re-enable custom taskbar");
                Restart(openSettings: _settingsWindow != null);
                return;
            }
            _shellStartedOnce = true;
            try
            {
                _shell = new ShellHost(_settings);
            }
            catch (Exception ex)
            {
                // シェル機能が起動できない環境では純正タスクバーのまま続行する
                Log.Error("shell host", ex);
                _shell?.Dispose();
                _shell = null;
                _customTaskbarApplied = false;
                NativeTaskbar.Restore();
                return;
            }
            _taskbar = new TaskbarController(_settings, _catalog, _shell, Application.Current.Dispatcher);
            // スタートボタンで開くのは設定どおり（ModernShell のスタート / Windows 標準のスタート）
            _taskbar.StartClicked += () => { if (_settings.ReplaceStartMenu) _start.Toggle(); else Input.NativeStart(); };
            // 検索のウィジェット: ModernShell のスタートなら検索にフォーカスして開く。Windows 標準のスタートの設定なら Windows の検索（Win+S）
            SearchBarWidget.OpenStartSearch = () => { if (_settings.ReplaceStartMenu) _start.ToggleSearch(); else SystemActions.WindowsSearch(); };
            SearchBarWidget.OpenStartSearchWith = text =>
            {
                if (_settings.ReplaceStartMenu) { _start.ShowMenu(text); return; }
                // Windows 標準のスタート: Windows の検索を開いて、言葉を入力する
                SystemActions.WindowsSearch();
                _ = System.Threading.Tasks.Task.Delay(450).ContinueWith(_ => Application.Current.Dispatcher.BeginInvoke(() => Input.TypeText(text)));
            };
            _taskbar.OpenSettingsRequested += ShowSettings;
            _taskbar.ExitRequested += Exit;
            _taskbar.KeepBarVisible = () => _start.IsVisible; // スタートメニューを開いている間は、自動非表示のバーを隠さない
            // 純正タスクバーは、ModernShell のタスクバーが実際に描かれてから隠す（それまでは純正のまま使える）
            var shell = _shell;
            _taskbar.FirstDrawn += () => shell?.HideNativeTaskbar();
            Log.Info($"render: tier {System.Windows.Media.RenderCapability.Tier >> 16}, mode {(_settings.UseGpuRendering ? "GPU" : "software")}");
            Log.Timing("before taskbar");
            _taskbar.Start();
            Log.Timing("taskbar built");
            StallDetector.Phase = "taskbar: waiting for WPF to draw";
            SyncNativeStartAlignment();
        }
        else
        {
            _taskbar?.Dispose();
            _taskbar = null;
            _shell?.Dispose();
            _shell = null;
        }
    }

    /// <summary>スタートメニューを出す基準位置（タスクバー矩形・上下・中央寄せ）。</summary>
    private static (Win32.RECT bar, TaskbarEdge edge, bool center)? StartAnchor()
    {
        if (_taskbar != null)
            return (_taskbar.StartBarRect, _taskbar.StartEdge, StartCentered(_taskbar.StartCentered));

        if (NativeTaskbar.GetTaskbarRect() is not { } r) return null;
        bool center = true;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            if (k?.GetValue("TaskbarAl") is int al) center = al == 1;
            else center = Environment.OSVersion.Version.Build >= 22000;
        }
        catch { }
        var dpi = Win32.GetDpiForWindow(_start.Handle) / 96.0;
        var screenH = (int)(SystemParameters.PrimaryScreenHeight * dpi);
        var screenW = (int)(SystemParameters.PrimaryScreenWidth * dpi);
        // 純正タスクバーの向き: 幅より高さが大きければ縦（Windows 10 などで左右に置いた場合）
        var edge = r.Width < r.Height
            ? (r.Left <= 0 && r.Right < screenW / 2 ? TaskbarEdge.Left : TaskbarEdge.Right)
            : (r.Top <= 0 && r.Bottom < screenH / 2 ? TaskbarEdge.Top : TaskbarEdge.Bottom);
        return (r, edge, StartCentered(center));
    }

    /// <summary>スタートメニューを中央に開くか（設定の「開く位置」。自動ならスタートボタンの位置に合わせる）。</summary>
    private static bool StartCentered(bool auto) => _settings.StartMenuPosition switch
    {
        StartMenuPosition.Left => false,
        StartMenuPosition.Center => true,
        _ => auto,
    };

    /// <summary>ModernShell のタスクバー使用中は、Windows 標準のスタートも同じ位置に開くよう Windows の配置を合わせる。</summary>
    private static void SyncNativeStartAlignment()
    {
        if (_taskbar != null) NativeTaskbar.SetStartAlignment(StartCentered(_taskbar.StartCentered));
    }

    private static uint _taskbarCreatedMsg;

    /// <summary>explorer 再起動時の "TaskbarCreated" ブロードキャストを受けて状態を再適用。</summary>
    private static IntPtr BroadcastHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMsg == 0) _taskbarCreatedMsg = Win32.RegisterWindowMessage("TaskbarCreated");
        if (msg == _taskbarCreatedMsg)
        {
            // 純正タスクバーの再隠しは ManagedShell が監視して行う。こちらは作業領域の予約だけやり直す
            Log.Info("TaskbarCreated");
            _taskbar?.Reapply();
        }
        return IntPtr.Zero;
    }

    private static void CreateTrayIcon()
    {
        _trayLanguage = _settings.Language;
        try
        {
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add(L.T("スタートを開く"), null, (_, _) => _start.ShowMenu());
            menu.Items.Add(L.T("設定"), null, (_, _) => ShowSettings());
            var profilesMenu = new Forms.ToolStripMenuItem(L.T("プロファイル"));
            menu.Items.Add(profilesMenu);
            // 新しい版が見つかっている間だけ出す
            var update = new Forms.ToolStripMenuItem("", null, (_, _) => { if (UpdateCheck.Available is { } r) Launcher.Open(r.Url); }) { Visible = false };
            menu.Items.Add(update);
            menu.Opening += (_, _) =>
            {
                update.Visible = UpdateCheck.Available != null;
                if (UpdateCheck.Available is { } r) update.Text = L.F("新しい版 {0} のダウンロード ページを開く", r.Version);

                profilesMenu.DropDownItems.Clear();
                if (_settings.Profiles.Count == 0)
                {
                    profilesMenu.DropDownItems.Add(new Forms.ToolStripMenuItem(L.T("保存されたプロファイルはありません")) { Enabled = false });
                }
                else
                {
                    foreach (var name in _settings.Profiles.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase))
                    {
                        var item = new Forms.ToolStripMenuItem(name, null, (_, _) => _settings.ApplyProfile(name))
                        {
                            Checked = name == _settings.ActiveProfile,
                        };
                        profilesMenu.DropDownItems.Add(item);
                    }
                }
                profilesMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
                profilesMenu.DropDownItems.Add(L.T("プロファイルを管理..."), null, (_, _) => ShowSettings());
            };
            menu.Items.Add(new Forms.ToolStripSeparator());
            if (Diagnostics.SafeMode)
                menu.Items.Add(L.T("通常モードで再起動"), null, (_, _) => Restart(openSettings: false, " --normal"));
            menu.Items.Add(L.T("純正タスクバーに戻して終了"), null, (_, _) => Exit());

            _tray = new Forms.NotifyIcon
            {
                Text = "ModernShell",
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
                ContextMenuStrip = menu,
                Visible = true,
            };
            _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) _start.Toggle(); };
        }
        catch (Exception ex) { Log.Error("tray", ex); }
    }

    private static void ShowSettings()
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow(_settings);
            _settingsWindow.ImportWindowsPins = () =>
            {
                using var pins = new WindowsPins(_catalog);
                return pins.Apps.Select(x => x.Id).ToList();
            };
            _settingsWindow.ExitRequested += Exit;
            _settingsWindow.RestartRequested += () => Restart(openSettings: true);
            _settingsWindow.RestartSafeRequested += () => Restart(openSettings: false, " --safe");
            _settingsWindow.RestartElevatedRequested += RestartElevated;
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        _settingsWindow.Activate();
        Foregrounder.Force(new WindowInteropHelper(_settingsWindow).Handle);
    }

    private static void Exit() => Application.Current.Shutdown();

    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint msg, uint action, IntPtr changeInfo);

    /// <summary>
    /// 自分自身を「--watchdog 親PID」で起動しておく。本体が強制終了・クラッシュしても、
    /// ウォッチドッグが純正タスクバーとトレイアイコンを explorer に戻す。
    /// </summary>
    private static void StartWatchdog()
    {
        try
        {
            // Windows は起動したアプリが画面を出すまで「起動中」のカーソル（砂時計付き矢印）を出す。
            // ウォッチドッグは画面を出さないので、そのままだとタスクバーの上で砂時計が数十秒出続ける。
            // STARTF_FORCEOFFFEEDBACK で、この起動中の表示をしないように起動する
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), dwFlags = 0x80 /*STARTF_FORCEOFFFEEDBACK*/ };
            var cmd = $"\"{Environment.ProcessPath}\" --watchdog {Environment.ProcessId}";
            if (!CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x08000000 /*CREATE_NO_WINDOW*/, IntPtr.Zero, null, ref si, out var pi))
                throw new System.ComponentModel.Win32Exception();
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
        }
        catch (Exception ex) { Log.Error("watchdog start", ex); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string? app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags,
        IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    private static void RunWatchdog(int parentPid)
    {
        try
        {
            using var parent = Process.GetProcessById(parentPid);
            parent.WaitForExit();
        }
        catch { /* 既に終了している */ }
        // 正常終了なら記録は消えているので何もしない。記録が残っていれば元に戻す
        if (NativeTaskbar.Restore()) Log.Info("watchdog restored native taskbar");
    }

    private static void Cleanup()
    {
        Log.Info("exit");
        Diagnostics.MarkStable(); // 正常に終了した
        try { _hooks?.Dispose(); } catch { }
        try { _startButtonWatcher?.Dispose(); } catch { }
        try { _taskbar?.Dispose(); } catch { }
        try { _shell?.Dispose(); } catch { }
        try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
        NativeTaskbar.Restore();
    }
}
