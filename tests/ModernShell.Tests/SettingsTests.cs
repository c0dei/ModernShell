using System;
using System.IO;
using System.Linq;
using ModernShell.Core;
using Xunit;

namespace ModernShell.Tests;

public class SettingsTests
{
    private readonly string _dir = TestEnvironment.FreshDirectory();

    private static string[] BrokenCopies(string dir) => Directory.GetFiles(dir, "settings.broken-*.json");

    /// <summary>ピン留めと都市名を変えた設定を保存して、控えもある状態にする。</summary>
    private static void SaveSample(string city = "Osaka")
    {
        var s = Settings.Load();
        s.WeatherCity = city;
        s.PinnedStart.Add("sample.app");
        s.SaveQuiet();
        Settings.Load(); // 読めた内容が控えになる
    }

    [Fact]
    public void FirstRun_UsesDefaults()
    {
        var s = Settings.Load();
        Assert.Equal(SettingsLoadResult.Ok, Settings.LastLoad);
        Assert.NotEmpty(s.PinnedStart);
        Assert.Empty(BrokenCopies(_dir));
    }

    [Fact]
    public void SaveAndLoad_RoundTrips_AndKeepsBackup()
    {
        SaveSample();
        var s = Settings.Load();
        Assert.Equal("Osaka", s.WeatherCity);
        Assert.Contains("sample.app", s.PinnedStart);
        Assert.True(File.Exists(Settings.BackupPath));
        Assert.False(File.Exists(Settings.FilePath + ".tmp"));
    }

    [Fact]
    public void Save_KeepsPreviousContentAsBackup()
    {
        var s = Settings.Load();
        s.WeatherCity = "Osaka";
        s.SaveQuiet();
        s.WeatherCity = "Nagoya";
        s.SaveQuiet();
        Assert.Contains("Osaka", File.ReadAllText(Settings.BackupPath));
        Assert.Contains("Nagoya", File.ReadAllText(Settings.FilePath));
    }

    [Theory]
    [InlineData("{ \"WeatherCity\": \"Os")] // 途中で切れた
    [InlineData("")]
    [InlineData("\0\0\0\0\0\0")]            // 電源断で中身が 0 になった
    [InlineData("[1, 2]")]
    public void UnreadableFile_IsRestoredFromBackup_AndPreserved(string broken)
    {
        SaveSample();
        File.WriteAllText(Settings.FilePath, broken);

        var s = Settings.Load();

        Assert.Equal(SettingsLoadResult.RestoredFromBackup, Settings.LastLoad);
        Assert.Equal("Osaka", s.WeatherCity);
        Assert.False(Settings.SaveBlocked);
        Assert.Equal(broken, File.ReadAllText(Assert.Single(BrokenCopies(_dir))));
        // 壊れた内容で控えを上書きしない
        s.SaveQuiet();
        Assert.Contains("Osaka", File.ReadAllText(Settings.BackupPath));
    }

    [Theory]
    [InlineData("\"TaskbarSize\": \"Huge\"")]   // 新しい版の選択肢
    [InlineData("\"TaskbarSize\": [1]")]
    [InlineData("\"PinnedTaskbar\": null")]
    public void UnreadableItem_ResetsOnlyThatItem(string bad)
    {
        File.WriteAllText(Settings.FilePath, "{ \"WeatherCity\": \"Kobe\", " + bad + ", \"PinnedStart\": [\"a\"] }");

        var s = Settings.Load();

        Assert.Equal(SettingsLoadResult.Salvaged, Settings.LastLoad);
        Assert.Equal("Kobe", s.WeatherCity);
        Assert.Equal(new[] { "a" }, s.PinnedStart);
        Assert.Equal(TaskbarSize.Medium, s.TaskbarSize);
        Assert.NotNull(s.PinnedTaskbar);
        Assert.Single(BrokenCopies(_dir));
    }

    [Fact]
    public void BrokenFileAndBackup_FallsBackToDefaults_ButKeepsTheFile()
    {
        File.WriteAllText(Settings.FilePath, "broken");
        File.WriteAllText(Settings.BackupPath, "also broken");

        var s = Settings.Load();

        Assert.Equal(SettingsLoadResult.ResetToDefaults, Settings.LastLoad);
        Assert.NotEmpty(s.PinnedStart);
        Assert.Equal("broken", File.ReadAllText(Assert.Single(BrokenCopies(_dir))));
    }

    [Fact]
    public void PreservedCopies_AreLimited()
    {
        for (int i = 0; i < 9; i++)
        {
            File.WriteAllText(Settings.FilePath, "broken " + i);
            Settings.Load();
            System.Threading.Thread.Sleep(5);
        }
        var copies = BrokenCopies(_dir);
        Assert.Equal(5, copies.Length);
        Assert.Contains(copies, f => File.ReadAllText(f) == "broken 8");
    }

    [Fact]
    public void LoadFailure_IsLogged_EvenWithoutDebugLog()
    {
        File.WriteAllText(Settings.FilePath, "broken for log");
        Settings.Load();
        Assert.Contains("could not load", File.ReadAllText(Path.Combine(_dir, "modernshell.log")));
    }

    [Fact]
    public void Replace_KeepsCurrentSettings_AndStopsSaving()
    {
        SaveSample();
        var old = Settings.Load();

        Settings.Replace(null);
        old.SaveQuiet(); // 終了処理などで今の設定が書き戻されない

        Assert.False(File.Exists(Settings.FilePath));
        Assert.Contains("Osaka", File.ReadAllText(Settings.BeforeReplacePath));
        Assert.NotEqual("Osaka", Settings.Load().WeatherCity);
    }

    [Fact]
    public void Replace_WithImportedFile()
    {
        SaveSample();
        Settings.Replace("{ \"WeatherCity\": \"Sendai\" }");
        Assert.Equal("Sendai", Settings.Load().WeatherCity);
        Assert.Contains("Osaka", File.ReadAllText(Settings.BeforeReplacePath));
    }

    [Fact]
    public void Migrate_OldItems()
    {
        File.WriteAllText(Settings.FilePath,
            "{ \"TaskbarHeight\": 56, \"BandMargin\": 6, \"IslandMargin\": 12, \"ShowImeIndicator\": true, \"ShowSearchButton\": true, \"TaskbarMaterial\": \"Clear\", \"BarWidgets\": [] }");

        var s = Settings.Load();

        Assert.Equal(TaskbarSize.Large, s.TaskbarSize);
        Assert.Equal((6, 6), (s.BandMarginX, s.BandMarginY));
        Assert.Equal((12, 12), (s.IslandMarginX, s.IslandMarginY));
        Assert.Equal(SurfaceStyle.Transparent, s.TaskbarBackground);
        Assert.Equal(new[] { "ime", "search", "tray" }, s.BarWidgets.OrderBy(x => x));
        Assert.Equal("Left", s.BarWidgetZones["search"]);
    }

    [Fact]
    public void Notes_AreWrittenAtomically()
    {
        Notes.Save("memo");
        Assert.Equal("memo", Notes.Load());
        Assert.False(File.Exists(Path.Combine(_dir, "notes.txt.tmp")));
    }

    [Fact]
    public void Notes_UnreadableFile_IsNotOverwrittenWithNothing()
    {
        var path = Path.Combine(_dir, "notes.txt");
        File.WriteAllText(path, "important");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal("", Notes.Load());
            Notes.Save("");        // 空の欄からフォーカスが外れた
            Notes.Save("new text"); // 退避できないので書かない
        }
        Assert.Equal("important", File.ReadAllText(path));

        Notes.Save("new text");     // 退避できるようになったら、残してから書く
        Assert.Equal("new text", File.ReadAllText(path));
        Assert.Equal("important", File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "notes.broken-*.txt"))));
    }

    [Fact]
    public void DockStyle_And_LayoutProfile_RoundTrip()
    {
        var s = new Settings
        {
            TaskbarStyle = TaskbarStyle.Dock,
            ShowActiveAppTitle = false,
            StatusBarHeight = 28,
            AutoHideDock = true,
            OverlayDock = true,
            QuickSettingsWidgetOpens = ClickOpens.Windows,
        };
        s.Save();

        var loaded = Settings.Load();
        Assert.Equal(TaskbarStyle.Dock, loaded.TaskbarStyle);
        Assert.False(loaded.ShowActiveAppTitle);
        Assert.Equal(28, loaded.StatusBarHeight);
        Assert.True(loaded.AutoHideDock);
        Assert.True(loaded.OverlayDock);
        Assert.Equal(ClickOpens.Windows, loaded.QuickSettingsWidgetOpens);

        var profile = LayoutProfile.Capture(loaded);
        var target = new Settings();
        profile.ApplyTo(target);
        Assert.Equal(TaskbarStyle.Dock, target.TaskbarStyle);
        Assert.False(target.ShowActiveAppTitle);
        Assert.Equal(28, target.StatusBarHeight);
        Assert.True(target.AutoHideDock);
        Assert.True(target.OverlayDock);
    }
}
