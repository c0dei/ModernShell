using System;
using System.Collections.Generic;
using System.Linq;
using ManagedShell.WindowsTasks;
using ModernShell.Core;
using ModernShell.Native;

namespace ModernShell.UI;

/// <summary>
/// Win + 数字キー: タスクバーに並んでいる順（ピン留め・フォルダー → そのほかの起動中のアプリ）で、左（縦のバーでは上）から数えたボタンを操作する。
/// </summary>
public sealed partial class TaskbarController
{
    /// <summary>今バーに出ているアプリのボタン（並び順）。ボタンを作り直すたびに入れ直す。</summary>
    private readonly List<(Tile Tile, Group? Group, PinnedFolder? Folder)> _numberSlots = new();

    /// <param name="index">左から何番目か（0 始まり）。</param>
    public void ActivateNumber(int index, WinNumberAction action)
    {
        if (_disposed || index < 0 || index >= _numberSlots.Count) return;
        var (tile, group, folder) = _numberSlots[index];
        if (folder != null)
        {
            ShowBarForKeys();
            TakeForeground(tile);
            if (action == WinNumberAction.JumpList) ShowIconMenu(tile, FolderMenu(tile, folder));
            else OpenFolder(tile, folder, edit: false);
            return;
        }
        if (group == null) return;
        _preview.Cancel();
        var windows = group.Windows.Where(w => IsWindow(w.Handle)).ToList();
        switch (action)
        {
            case WinNumberAction.Activate:
                if (windows.Count == 0) { TakeForeground(tile); group.Pinned?.Launch(); }
                else if (windows.Count == 1) ToggleWindow(windows[0], tile);
                else
                {
                    // 複数あるとき: そのアプリが前面なら次のウィンドウへ、そうでなければ最後に使ったウィンドウへ
                    int current = windows.FindIndex(w => w.State == ApplicationWindow.WindowState.Active && !w.IsMinimized);
                    Bring(current >= 0 ? windows[(current + 1) % windows.Count] : Topmost(windows), tile);
                }
                break;
            case WinNumberAction.LastActive:
                if (windows.Count > 0) Bring(Topmost(windows), tile);
                else { TakeForeground(tile); group.Pinned?.Launch(); }
                break;
            case WinNumberAction.NewInstance:
            case WinNumberAction.AdminInstance:
                TakeForeground(tile);
                try { (group.Pinned ?? FindApp(windows.FirstOrDefault()))?.Launch(asAdmin: action == WinNumberAction.AdminInstance); }
                catch (Exception ex) { Log.Error("win+number launch", ex); }
                break;
            case WinNumberAction.JumpList:
                ShowBarForKeys();
                TakeForeground(tile);
                ShowIconMenu(tile, GroupMenu(group));
                break;
        }
    }

    private static void Bring(ApplicationWindow w, Tile from)
    {
        TakeForeground(from);
        w.BringToFront();
    }

    /// <summary>重なりがいちばん手前のウィンドウ（最後に使ったもの。最小化したものは後ろになる）。</summary>
    private static ApplicationWindow Topmost(List<ApplicationWindow> windows)
    {
        ApplicationWindow? found = null;
        Win32.EnumWindows((h, _) =>
        {
            found = windows.FirstOrDefault(w => w.Handle == h);
            return found == null;
        }, IntPtr.Zero);
        return found ?? windows[0];
    }

    /// <summary>
    /// 自動的に隠しているバーは、メニューやフォルダーを出す前に表示する。
    /// 動いている途中のボタンを基準にすると出る場所がずれるので、スライドせずにすぐ出す。
    /// </summary>
    private void ShowBarForKeys()
    {
        if (!AutoHideActive || !_barHidden) return;
        HideHairline();
        _autoHideAnim?.Stop();
        _barHidden = false;
        _leftBarAt = DateTime.Now.AddSeconds(1.5);
        foreach (var s in _surfaces) { s.OffsetX = s.OffsetY = 0; s.ShowBar(); }
    }
}
