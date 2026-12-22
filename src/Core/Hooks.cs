using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using ModernShell.Native;

namespace ModernShell.Core;

internal static class Input
{
    /// <summary>自分が SendInput した入力を識別するタグ（フックで無視するため）。</summary>
    public static readonly IntPtr Tag = new(0x4D534831); // "MSH1"

    public static void Send(params (ushort vk, bool up)[] keys)
    {
        var inputs = new Win32.INPUT[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            inputs[i].type = Win32.INPUT_KEYBOARD;
            inputs[i].U.ki = new Win32.KEYBDINPUT
            {
                wVk = keys[i].vk,
                dwFlags = keys[i].up ? Win32.KEYEVENTF_KEYUP : 0,
                dwExtraInfo = Tag,
            };
        }
        Win32.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Win32.INPUT>());
    }

    public static void Tap(ushort vk) => Send((vk, false), (vk, true));

    /// <summary>文字列を、キー入力として送る（Unicode のまま）。</summary>
    public static void TypeText(string text)
    {
        var inputs = new Win32.INPUT[text.Length * 2];
        for (int i = 0; i < text.Length; i++)
            for (int up = 0; up < 2; up++)
            {
                inputs[i * 2 + up].type = Win32.INPUT_KEYBOARD;
                inputs[i * 2 + up].U.ki = new Win32.KEYBDINPUT { wVk = 0, wScan = text[i], dwFlags = 0x0004 /*KEYEVENTF_UNICODE*/ | (up == 1 ? Win32.KEYEVENTF_KEYUP : 0), dwExtraInfo = Tag };
            }
        if (inputs.Length > 0) Win32.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Win32.INPUT>());
    }

    /// <summary>Win+X のようなショートカットを送る（フックはタグで素通りさせる）。</summary>
    public static void WinCombo(ushort vk) =>
        Send((Win32.VK_LWIN, false), (vk, false), (vk, true), (Win32.VK_LWIN, true));

    /// <summary>純正スタートメニューを開く（置き換え無効時のフォールバック）。</summary>
    public static void NativeStart() => Send((Win32.VK_LWIN, false), (Win32.VK_LWIN, true));
}

/// <summary>
/// 低レベルキーボード/マウスフックと、緊急終了のホットキー。
/// WH_*_LL はグローバルでも DLL 注入を伴わない（自プロセスのメッセージループで呼ばれる）ため explorer を不安定にしない。
/// コールバックは LowLevelHooksTimeout (~300ms〜1s) 以内に返す必要があり、超えると OS に黙って外される。
/// フックは入力専用のスレッドに置く。画面（UI スレッド）の処理が重いときや固まったときに、PC 全体のキー・マウスが
/// 引っかかったり、フックが外されたり、緊急終了が効かなくなったりしないように。
/// そのため、コールバックでは判定だけをして、処理はすべて UI スレッドの Dispatcher.BeginInvoke で後回しにする。
/// <see cref="IsMenuOpen"/> などの判定用の関数は入力スレッドから呼ばれるので、画面の部品には触らないこと。
/// </summary>
public sealed class InputHooks : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Win32.LowLevelProc _kbProc, _msProc;
    private IntPtr _kbHook, _msHook;
    private Thread? _thread;
    private uint _threadId;

    // 以下の状態は入力スレッドだけが読み書きする
    private bool _winDown;
    private bool _comboUsed;
    private bool _swallowStartUp;
    /// <summary>Win + 数字キーとして受け取った数字キー（離したときも、前面のアプリに渡さない）。ビット = 何番目のボタンか。</summary>
    private int _swallowedDigits;

    private const int HotkeyEmergencyId = 0x4D53;
    private const uint MsgReinstall = 0x8000 + 1 /*WM_APP+1*/, MsgQuit = 0x8000 + 2, WM_HOTKEY = 0x0312;

    /// <summary>Win キー単押し、または純正スタートボタンのクリック時に発火（UI スレッドで実行）。</summary>
    public event Action? StartRequested;

    /// <summary>ModernShell のメニューが開いているか。開いている間は Esc と外側クリックを監視する。</summary>
    public Func<bool> IsMenuOpen { get; set; } = () => false;
    /// <summary>メニュー表示中に画面のどこかでマウスボタンが押された（物理ピクセル座標）。UI スレッドで実行。</summary>
    public event Action<Win32.POINT>? MenuMouseDown;
    /// <summary>メニュー表示中に Esc が押された。UI スレッドで実行。</summary>
    public event Action? MenuEscape;

    /// <summary>IME の状態を変えうるキー（半角/全角・変換・無変換・Win+Space など）が離された。UI スレッドで実行。</summary>
    public event Action? ImeKeyReleased;

    /// <summary>
    /// 日本語入力のオン/オフを切り替えるキーが押された（vk を渡す。UI スレッドで実行）。
    /// IME の状態を問い合わせても答えないアプリ（Windows Terminal など）で、状態を推測するのに使う。
    /// </summary>
    public event Action<uint>? ImeToggleKeyPressed;

    /// <summary>
    /// IME の状態を変えうるキー。文字キーは含めない（打つたびに問い合わせないように）。
    /// 修飾キーは Alt+Shift・Win+Space・Ctrl+Space などの組み合わせで入力言語や IME を切り替えるため含める。
    /// </summary>
    private static bool IsImeKey(uint vk) => vk is 0x14 /*CapsLock（Ctrl/Shift+Caps でかな・カタカナ）*/
        or 0x15 /*かな*/ or 0x16 /*IME オン*/ or 0x19 /*漢字*/ or 0x1A /*IME オフ*/ or 0x1C /*変換*/ or 0x1D /*無変換*/
        or >= 0xF0 and <= 0xF4 /*英数・カタカナひらがな・半角/全角*/
        or 0x20 /*Space（Win/Ctrl+Space）*/ or 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5 /*Shift・Ctrl・Alt*/
        or Win32.VK_LWIN or Win32.VK_RWIN;

    /// <summary>ここが true の間だけ純正タスクバーのスタートボタンのクリックを横取りする（Win キーとは別に設定できる）。</summary>
    public Func<bool> InterceptStartButton { get; set; } = () => true;

    /// <summary>ここが true の間だけ Win キーを横取りする。</summary>
    public Func<bool> InterceptWinKey { get; set; } = () => true;

    /// <summary>ここが true の間だけ Win + 数字キーを受け取る（ModernShell のタスクバーを出している間）。</summary>
    public Func<bool> InterceptNumberKeys { get; set; } = () => false;

    /// <summary>Win + 数字キーが押された（左から何番目か 0〜9 と、すること）。UI スレッドで実行。</summary>
    public event Action<int, WinNumberAction>? WinNumberPressed;

    /// <summary>緊急終了のホットキー（Ctrl+Alt+Shift+F12）。入力スレッドで呼ぶ（UI スレッドが固まっていても届くように）。</summary>
    public event Action? EmergencyHotkey;

    /// <summary>純正スタートボタンの矩形（物理ピクセル）。null なら横取りしない。別スレッドから更新される。</summary>
    public Win32.RECT? NativeStartButtonRect
    {
        get => _startRect?.Value;
        set => _startRect = value is { } r ? new Box(r) : null;
    }
    private volatile Box? _startRect;
    private sealed record Box(Win32.RECT Value);

    /// <summary>Win+Space（入力方式の切り替えポップアップを出す操作）が押された。押し下げのたびに発火（UI スレッドで実行）。</summary>
    public event Action? WinSpacePressed;

    private uint _lastImeKeyDown;

    /// <param name="dispatcher">イベントを受け取る UI スレッド。</param>
    public InputHooks(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _kbProc = KeyboardProc;
        _msProc = MouseProc;
    }

    /// <summary>入力スレッドを起こして、フックと緊急ホットキーを登録する。イベントと判定の関数を設定したあとに呼ぶ。</summary>
    public void Install()
    {
        if (_thread != null) return;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "InputHooks", Priority = ThreadPriority.Highest };
        _thread.Start();
        if (!ready.Wait(5000)) Log.Warn("input hook thread did not start in time");
    }

    /// <summary>OS にフックを外された場合に備えて付け直す（スリープ復帰・ロック解除のあと）。どのスレッドから呼んでもよい。</summary>
    public void Reinstall()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, MsgReinstall, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>入力スレッド本体: フックとホットキーを登録して、終わりを知らされるまでメッセージを回す。</summary>
    private void Run(ManualResetEventSlim ready)
    {
        try
        {
            // 先にメッセージ キューを作っておく（作る前に送ったメッセージは届かないため）
            PeekMessage(out _, IntPtr.Zero, 0x0400, 0x0400, 0 /*PM_NOREMOVE*/);
            _threadId = Win32.GetCurrentThreadId();
            InstallHooks();
            // ウィンドウを指定しない登録: WM_HOTKEY はこのスレッドのメッセージとして届く
            if (!RegisterHotKey(IntPtr.Zero, HotkeyEmergencyId, 0x0001 | 0x0002 | 0x0004 | 0x4000 /*ALT|CTRL|SHIFT|NOREPEAT*/, 0x7B /*F12*/))
                Log.Warn($"emergency hotkey registration failed: err={Marshal.GetLastWin32Error()}");
            ready.Set();

            while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
            {
                try
                {
                    bool mine = m.hwnd == IntPtr.Zero;
                    if (mine && m.message == MsgQuit) break;
                    if (mine && m.message == MsgReinstall) { Uninstall(); InstallHooks(); }
                    else if (mine && m.message == WM_HOTKEY && (int)m.wParam == HotkeyEmergencyId) EmergencyHotkey?.Invoke();
                    else DispatchMessage(ref m);
                }
                catch (Exception ex) { Log.Error("input thread message", ex); }
            }
        }
        catch (Exception ex) { Log.Error("input thread", ex); }
        finally
        {
            Uninstall();
            UnregisterHotKey(IntPtr.Zero, HotkeyEmergencyId);
            ready.Set();
        }
    }

    private void InstallHooks()
    {
        var hMod = Win32.GetModuleHandle(null);
        _kbHook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, _kbProc, hMod, 0);
        _msHook = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, _msProc, hMod, 0);
        if (_kbHook == IntPtr.Zero || _msHook == IntPtr.Zero)
            Log.Warn($"hook install failed: err={Marshal.GetLastWin32Error()}");
    }

    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // コールバックの例外は呼び出し元（OS）へ抜けるとプロセスごと落ちるので、ここで止めて入力はそのまま通す
        try { return HandleKey(nCode, wParam, lParam); }
        catch (Exception ex) { Log.Error("keyboard hook", ex); return Win32.CallNextHookEx(_kbHook, nCode, wParam, lParam); }
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try { return HandleMouse(nCode, wParam, lParam); }
        catch (Exception ex) { Log.Error("mouse hook", ex); return Win32.CallNextHookEx(_msHook, nCode, wParam, lParam); }
    }

    private static bool KeyHeld(int vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Win + 数字キーなら受け取って true（前面のアプリや Windows には渡さない）。</summary>
    private bool HandleWinNumber(uint vk, bool down, bool up)
    {
        if (WinNumber.IndexOf(vk) is not { } index) return false;
        int bit = 1 << index;
        if (up)
        {
            if ((_swallowedDigits & bit) == 0) return false;
            _swallowedDigits &= ~bit;
            return true;
        }
        if (!down) return false;
        if (!KeyHeld((int)Win32.VK_LWIN) && !KeyHeld((int)Win32.VK_RWIN)) { _swallowedDigits &= ~bit; return false; }
        if ((_swallowedDigits & bit) != 0) return true; // 押しっぱなしの繰り返しは 1 回と数える
        if (!InterceptNumberKeys() || WinNumber.Classify(KeyHeld(0x11 /*Ctrl*/), KeyHeld(0x10 /*Shift*/), KeyHeld(0x12 /*Alt*/)) is not { } action) return false;
        _swallowedDigits |= bit;
        _comboUsed = true;
        // 数字キーを Windows に渡さないので、そのままだと Win キー単押し（スタートが開く）に見える。ダミーキーを挟んで防ぐ
        Input.Send((Win32.VK_MASK, false), (Win32.VK_MASK, true));
        _dispatcher.BeginInvoke(() => WinNumberPressed?.Invoke(index, action));
        return true;
    }

    private IntPtr HandleKey(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return Win32.CallNextHookEx(_kbHook, nCode, wParam, lParam);
        var k = Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam);
        if (k.dwExtraInfo == Input.Tag) return Win32.CallNextHookEx(_kbHook, nCode, wParam, lParam);

        int msg = (int)wParam;
        bool down = msg is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
        bool up = msg is Win32.WM_KEYUP or Win32.WM_SYSKEYUP;
        if (HandleWinNumber(k.vkCode, down, up)) return (IntPtr)1;
        if (down && k.vkCode == 0x20 && WinSpacePressed != null
            && (KeyHeld((int)Win32.VK_LWIN) || KeyHeld((int)Win32.VK_RWIN)))
            _dispatcher.BeginInvoke(() => WinSpacePressed?.Invoke());
        if (up && ImeKeyReleased != null && IsImeKey(k.vkCode)) _dispatcher.BeginInvoke(() => ImeKeyReleased?.Invoke());
        // 半角/全角（0xF3/0xF4）・漢字（Alt+` など 0x19）・IME オン（0x16）・IME オフ（0x1A）。押し下げのたびに 1 回（押しっぱなしの繰り返しは除く）
        if (down && ImeToggleKeyPressed != null && k.vkCode is 0x19 or 0xF3 or 0xF4 or 0x16 or 0x1A && _lastImeKeyDown != k.vkCode)
        {
            var vk = k.vkCode;
            _dispatcher.BeginInvoke(() => ImeToggleKeyPressed?.Invoke(vk));
        }
        if (k.vkCode is 0x19 or 0xF3 or 0xF4 or 0x16 or 0x1A) _lastImeKeyDown = down ? k.vkCode : 0;

        // メニュー表示中の Esc はメニューを閉じるのに使い、前面のアプリには渡さない（Windows のメニューと同じ）
        if (k.vkCode == Win32.VK_ESCAPE && IsMenuOpen())
        {
            if (down) _dispatcher.BeginInvoke(() => MenuEscape?.Invoke());
            return (IntPtr)1;
        }
        bool isWin = k.vkCode is Win32.VK_LWIN or Win32.VK_RWIN;

        if (isWin)
        {
            if (down)
            {
                if (!_winDown && InterceptWinKey()) { _winDown = true; _comboUsed = false; }
            }
            else if (up && _winDown)
            {
                _winDown = false;
                // 押してから離すまでの間に横取りしないことになった（画面が固まったなど）ときは、そのまま通す
                if (!_comboUsed && InterceptWinKey())
                {
                    // Win の UP を握りつぶし、「マスク用ダミーキー → Win UP」を自分で送る。
                    // OS 側から見ると Win+(ダミー) の組み合わせになり、純正スタートは開かない。
                    Input.Send((Win32.VK_MASK, false), (Win32.VK_MASK, true), ((ushort)k.vkCode, true));
                    _dispatcher.BeginInvoke(() => StartRequested?.Invoke());
                    return (IntPtr)1;
                }
            }
        }
        else if (down && _winDown)
        {
            _comboUsed = true; // Win+E 等はそのまま通す
        }

        return Win32.CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    private IntPtr HandleMouse(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = (int)wParam;
            if (_winDown && msg == Win32.WM_LBUTTONDOWN) _comboUsed = true;
            if (msg is Win32.WM_LBUTTONDOWN or 0x0204 /*RBUTTONDOWN*/ or 0x0207 /*MBUTTONDOWN*/ && IsMenuOpen())
            {
                var pt = Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam).pt;
                _dispatcher.BeginInvoke(() => MenuMouseDown?.Invoke(pt));
            }

            if (msg == Win32.WM_LBUTTONUP && _swallowStartUp)
            {
                _swallowStartUp = false;
                return (IntPtr)1;
            }
            if (msg == Win32.WM_LBUTTONDOWN && _startRect?.Value is { } r && InterceptStartButton())
            {
                var m = Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam);
                if (m.dwExtraInfo != Input.Tag && r.Contains(m.pt))
                {
                    _swallowStartUp = true;
                    _dispatcher.BeginInvoke(() => StartRequested?.Invoke());
                    return (IntPtr)1;
                }
            }
        }
        return Win32.CallNextHookEx(_msHook, nCode, wParam, lParam);
    }

    private void Uninstall()
    {
        if (_kbHook != IntPtr.Zero) { Win32.UnhookWindowsHookEx(_kbHook); _kbHook = IntPtr.Zero; }
        if (_msHook != IntPtr.Zero) { Win32.UnhookWindowsHookEx(_msHook); _msHook = IntPtr.Zero; }
    }

    public void Dispose()
    {
        if (_thread == null) return;
        if (_threadId != 0) PostThreadMessage(_threadId, MsgQuit, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(2000);
        _thread = null;
        _threadId = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam, lParam;
        public uint time;
        public int x, y;
    }

    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
