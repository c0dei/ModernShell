using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using ModernShell.Core;
using Xunit;

// 設定やテーマは全体で 1 つ（static）なので、テストは 1 つずつ実行する
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ModernShell.Tests;

internal static class TestEnvironment
{
    public static readonly string Root = Path.Combine(Path.GetTempPath(), "ModernShell.Tests-" + Environment.ProcessId);

    /// <summary>どのテストよりも先に、設定フォルダーを一時フォルダーに差し替える（ログも本物の場所に書かない）。</summary>
    [ModuleInitializer]
    public static void Redirect() => Settings.DirectoryOverride = Path.Combine(Root, "default");

    /// <summary>空の設定フォルダーを用意して、そこを使うようにする。</summary>
    public static string FreshDirectory()
    {
        var dir = Path.Combine(Root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Settings.DirectoryOverride = dir;
        return dir;
    }

    /// <summary>画面の部品は STA スレッドで作る必要がある。ウィンドウは出さない。</summary>
    public static void OnUiThread(Action action)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }
}
