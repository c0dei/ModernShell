using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ModernShell.Core;

public enum ThemeMode { System, Light, Dark }
public enum AutoThemeMode { Off, Sun, Schedule }
public enum TaskbarAlignment { Center, Left, AllCenter }
/// <summary>
/// タスクバーの大きさ（3 段階）。バーの高さ（縦のバーでは幅）・ボタンの高さ・アプリ アイコンの大きさは、この段階で一緒に決まる。
/// ウィジェットや機能は、この 3 つの大きさだけで見え方を確かめればよい。
/// </summary>
public enum TaskbarSize { Small, Medium, Large }
/// <summary>タスクバーを置く画面の端。Left / Right は縦向きのタスクバー。</summary>
public enum TaskbarEdge { Bottom, Top, Left, Right }
/// <summary>スタート・検索・タスクビューの位置。WithApps: アプリと一緒（中央 or 左） / LeftEdge: 常に左端（3 分割）</summary>
public enum StartButtonPosition { WithApps, LeftEdge }
/// <summary>
/// タスクバー・スタートメニューの背景。どれも ModernShell が自分で描くので、GPU が無い PC でも同じ見た目になる。
/// Solid: テーマ色（ライト/ダーク）の単色 / Transparent: テーマ色を半透明で（ぼかし無し） / Blur: 壁紙を強くぼかした下地にテーマ色を重ねる（Mica と同じ考え方）
/// </summary>
public enum SurfaceStyle { Solid, Transparent, Blur }
/// <summary>開くときのアニメーションの速さ（Fast = 短く / Slow = ゆっくり）。</summary>
public enum AnimationSpeed { Fast, Normal, Slow }
/// <summary>時計の文字の揃え。</summary>
public enum ClockAlign { Left, Center, Right }
/// <summary>時計ウィジェットの表示スタイル（TwoLines = 時刻+日付の 2 行 / OneLine = 1 行 / DateTile = 日付タイル+時刻 / Progress = 時刻+日付+1 日の進み具合）。</summary>
public enum ClockStyle { TwoLines, OneLine, DateTile, Progress }
/// <summary>時刻の書式。System: Windows の地域設定（短い時刻）に合わせる。</summary>
public enum ClockTimeFormat { System, H24, H24Pad, H12, Hidden }
/// <summary>日付の書式。System: Windows の地域設定（短い日付）に合わせる。</summary>
public enum ClockDateFormat { System, YearMonthDay, MonthDay, WithWeekday, Hidden }
/// <summary>時計・カレンダーのウィジェットをクリックしたときに開くもの。</summary>
public enum ClickOpens { Windows, App }
/// <summary>タスクバーの背景に重ねる色（Theme: ライト/ダークの色 / Accent: アクセント色 / Custom: 好きな色）。</summary>
public enum BarTintMode { Theme, Accent, Custom, Wallpaper }
/// <summary>バーの「再生中の曲」の見た目。Standard = サムネイル・曲名・波形・下線の再生位置（幅 250px 固定）/ Compact = サムネイルと再生ボタンだけ。縦のバーは常に Compact。Ring は廃止（古い設定ファイルを読めるよう、値だけ残す。Compact として扱う）。</summary>
public enum NowPlayingStyle { Standard, Slim, Ring, Compact }
/// <summary>CPU・メモリのウィジェットの見た目（横のバーのみ。縦のバーは常に Ring）。</summary>
public enum SystemStyle { Ring, HBar, VBar, Underline, Sparkline, Segments, Tile, Text }
/// <summary>タスク ビューのウィジェットの見た目。Icon = アイコンのみ / Dots = ドット（現在位置が長いピル）/ Chips = 番号チップ。</summary>
public enum TaskViewStyle { Icon, Dots, Chips }
/// <summary>検索・Everything のウィジェットの見た目。Icon: アイコンのみ / Box: 検索ボックスの形</summary>
public enum SearchStyle { Icon, Box }
/// <summary>Everything のウィジェットをクリックして開くもの。Panel: アプリ独自の検索ウィンドウ（Everything SDK） / Window: Everything 本体のウィンドウ</summary>
public enum EverythingOpens { Panel, Window }
/// <summary>通信速度のウィジェットの見た目（横のバーのみ。縦のバーは常に Ring）。</summary>
public enum NetSpeedStyle { Ring, TwoLine, HBar, Sparkline, VBar, Compact, Text, Tile }
/// <summary>「再生中の曲」の再生位置の線。Wave =波線（再生済みが波で流れ、これからは直線。一時停止中は直線）/ Line = 常に直線。</summary>
public enum NowPlayingProgressStyle { Wave, Line }
/// <summary>「再生中の曲」の波形の置き場所。Right = 曲名の右（アクセント色）/ Overlay = サムネイルに重ねる（暗い膜と白い棒。横幅の節約）。</summary>
public enum NowPlayingWavePlacement { Right, Overlay }
/// <summary>タスクバーのフォルダーの見た目。Grid: 2×2 のグリッド（中身のアイコンを 4 つまで並べる）/ Stack: 重ね（アイコンを少しずらして重ねる）。</summary>
public enum TaskbarFolderStyle { Grid, Stack }
/// <summary>ウィンドウが複数あるときのプレビューの並べ方。Row: 横並び / Stack: 1 つを手前に出して重ね、切り替えて見る。</summary>
public enum PreviewLayout { Row, Stack }
/// <summary>音量ウィジェットの見た目（横のバー）。</summary>
public enum VolumeStyle { VerticalBar, IconNumber, HorizontalSlider, Ring, Underline, Equalizer, Tile, IconOnly }
/// <summary>スタート・タスクバーのピン留めのフォルダー（Items はアプリの ID）。</summary>
public sealed class PinnedFolder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<string> Items { get; set; } = new();
}
/// <summary>ボタンやカーソルの位置に対して、メニューをどこ基準で出すか（左・中央・右。縦のバーでは上・中央・下）。</summary>
public enum MenuAlign { Left, Center, Right }
/// <summary>スタートメニューを開く位置。Auto: スタートボタンの位置に合わせる</summary>
public enum StartMenuPosition { Auto, Left, Center }
/// <summary>タスクバーのピン留めの出どころ。Windows: Windows のタスクバーと同じ内容・並び順（読み取り） / ModernShell: 独自に管理</summary>
public enum TaskbarPinSource { Windows, ModernShell }
/// <summary>Band: 画面端に密着した帯 / Floating: 画面端から浮いた島（アイランド） / Dock: 上部ステータスバー＋下部アプリドック</summary>
public enum TaskbarStyle { Band, Floating, Dock }

public sealed class Settings
{
    // --- スタートメニュー ---
    /// <summary>Win キー / スタートボタン（どちらのタスクバーでも）を横取りして独自スタートメニューを表示する。false なら Windows 標準のスタート。</summary>
    public bool ReplaceStartMenu { get; set; } = true;
    public int PinnedColumns { get; set; } = 6;
    /// <summary>スタートメニュー（ModernShell / Windows 標準どちらも）を開く位置。</summary>
    public StartMenuPosition StartMenuPosition { get; set; } = StartMenuPosition.Auto;
    public bool ShowAllAppsFirst { get; set; } = false;
    public List<string> PinnedStart { get; set; } = new();
    /// <summary>スタートのピン留めのフォルダー。PinnedStart の中には "folder:&lt;Id&gt;" の形で並ぶ。</summary>
    public List<PinnedFolder> PinnedFolders { get; set; } = new();
    /// <summary>ピン留めの下に「最近使った」を表示する。</summary>
    public bool ShowRecentApps { get; set; } = true;
    /// <summary>ピン留めの下に「よく使う」を表示する。</summary>
    public bool ShowFrequentApps { get; set; } = true;

    // --- タスクバー ---
    /// <summary>純正タスクバーを隠し、独自タスクバー（AppBar）を表示する。</summary>
    public bool UseCustomTaskbar { get; set; } = false;
    public TaskbarAlignment TaskbarAlignment { get; set; } = TaskbarAlignment.Center;
    public TaskbarEdge TaskbarEdge { get; set; } = TaskbarEdge.Bottom;
    public TaskbarSize TaskbarSize { get; set; } = TaskbarSize.Medium;
    /// <summary>バーの高さ（縦のバーでは幅）(DIP)。<see cref="TaskbarSize"/> から決まる。</summary>
    [JsonIgnore] public int TaskbarHeight => TaskbarSize switch { TaskbarSize.Small => 40, TaskbarSize.Large => 48, _ => 44 };
    /// <summary>ボタン・ウィジェットの高さ（縦のバーでは幅）(DIP)。バーより少し小さい。</summary>
    [JsonIgnore] public int TaskbarTileHeight => TaskbarSize switch { TaskbarSize.Small => 34, TaskbarSize.Large => 42, _ => 38 };
    /// <summary>アプリ アイコンの大きさ (DIP)。<see cref="TaskbarSize"/> から決まる。</summary>
    [JsonIgnore] public int TaskbarIconSize => TaskbarSize switch { TaskbarSize.Small => 20, TaskbarSize.Large => 28, _ => 24 };
    public StartButtonPosition StartButtonPosition { get; set; } = StartButtonPosition.WithApps;
    /// <summary>タスクバーに常に表示するトレイアイコン（ManagedShell の NotifyIcon.Identifier）。それ以外は「^」の中。</summary>
    public List<string> PinnedTrayIcons { get; set; } = new();
    /// <summary>「^」の一覧の中のトレイアイコンの並び順（NotifyIcon.Identifier）。載っていないアイコンは末尾。</summary>
    public List<string> OverflowTrayOrder { get; set; } = new();
    public TaskbarStyle TaskbarStyle { get; set; } = TaskbarStyle.Band;
    /// <summary>
    /// アイランド型の余白 (DIP)。X = 左右、Y = 上下（画面を基準にした向き。下に置くなら Y は画面の下端との距離、
    /// X は島の左右の端と画面の端との距離。左右に置くときは X が画面の端との距離になる）。
    /// </summary>
    public int IslandMarginX { get; set; } = 8;
    public int IslandMarginY { get; set; } = 8;
    /// <summary>帯型の余白 (DIP)。X = 左右、Y = 上下。0 より大きいと帯は画面の端から離れて角丸になる。</summary>
    public int BandMarginX { get; set; } = 0;
    /// <summary>画面端に密着した帯の位置の微調整（px。0 = ぴったり、マイナス = 画面の端の外へ動かす）。端との隙間が見えるときだけ使う。</summary>
    public int TaskbarEdgeOffset { get; set; } = 0;
    public int BandMarginY { get; set; } = 0;
    /// <summary>Dock スタイルのとき、上部ステータスバーにアクティブなアプリ名を表示する。</summary>
    public bool ShowActiveAppTitle { get; set; } = true;
    /// <summary>Dock スタイルのとき、上部ステータスバーの高さ (DIP)。</summary>
    public int StatusBarHeight { get; set; } = 30;
    /// <summary>Dock スタイルのとき、下部ドックだけを自動で隠す（上部ステータスバーは常に表示）。</summary>
    public bool AutoHideDock { get; set; } = false;
    /// <summary>Dock スタイルのとき、下部ドックの作業領域を確保せずウィンドウに重ねて表示する。</summary>
    public bool OverlayDock { get; set; } = false;
    /// <summary>アイランド型のときホバーでアイコンを拡大する。</summary>
    public bool MagnifyOnHover { get; set; } = true;
    /// <summary>アイコンの拡大率（%）。バーの太さ・ボタンの大きさに収まる範囲で効く。</summary>
    public int MagnifyScale { get; set; } = 130;
    /// <summary>カーソルの下だけでなく、両隣のアイコンも距離に応じて拡大する（Mac のドック風）。</summary>
    public bool MagnifyNeighbors { get; set; } = false;
    /// <summary>タスクバーに IME の状態（あ / A）を表示する。</summary>
    /// <summary>開くときのアニメーション（それぞれ切り替えられる）。</summary>
    public bool AnimateStartMenu { get; set; } = true;
    public bool AnimatePreviews { get; set; } = true;
    public bool AnimateTrayOverflow { get; set; } = true;
    public bool AnimateMenus { get; set; } = true;
    /// <summary>開くときのアニメーション全体の速さ。</summary>
    public AnimationSpeed AnimationSpeed { get; set; } = AnimationSpeed.Normal;
    /// <summary>アプリのアイコン（右クリックのメニュー・ウィンドウ名のリスト）の基準。</summary>
    public MenuAlign IconMenuAlign { get; set; } = MenuAlign.Center;
    /// <summary>GPU が無い PC（ソフトウェア描画）を自動で判定して、アニメーションを短くするなど軽く動かす。</summary>
    public bool AutoLightMode { get; set; } = true;
    /// <summary>詳しい動作の記録（デバッグ ログ）も modernshell.log に書くか。通常はオフ。エラーと警告は、オフでも書く。</summary>
    public bool DebugLog { get; set; } = false;
    /// <summary>プレビューをオフにしたときの、ウィンドウ名のリストの基準。</summary>
    public MenuAlign WindowListAlign { get; set; } = MenuAlign.Center;
    /// <summary>ウィンドウのプレビュー（サムネイル）の基準。</summary>
    public MenuAlign PreviewAlign { get; set; } = MenuAlign.Center;
    /// <summary>仮想デスクトップの一覧（タスク ビューのウィジェット）の基準。</summary>
    public MenuAlign DesktopsAlign { get; set; } = MenuAlign.Center;
    /// <summary>「^」（隠れているトレイアイコンの一覧）の基準。</summary>
    public MenuAlign TrayOverflowAlign { get; set; } = MenuAlign.Center;
    /// <summary>タスクバーの空いている場所の右クリックメニューの基準（カーソル位置が基準）。</summary>
    public MenuAlign BarMenuAlign { get; set; } = MenuAlign.Center;
    /// <summary>メイン以外のモニターにもタスクバーを出す（そのモニターのウィンドウだけ並べる）。</summary>
    public bool MultiMonitorTaskbar { get; set; } = false;
    /// <summary>タスクバーを自動的に隠す（画面の端にカーソルを当てると出る）。</summary>
    public bool AutoHideTaskbar { get; set; } = false;
    /// <summary>タスクバーに並べるウィジェット（ID の並び順がそのまま表示順）。</summary>
    public List<string> BarWidgets { get; set; } = new() { "tray" };
    /// <summary>トレイアイコンがウィジェットになったときの移行済みの印（保存ファイルにこの項目がなければ、移行する）。</summary>
    public bool TrayWidgetAdded { get; set; } = true;
    /// <summary>ウィジェットごとの表示位置（"Left" = スタートボタンの隣 / "Apps" = アプリの右隣 / "End" = バーの右端（時計の右）/ 既定 "Tray" = トレイの手前）。</summary>
    public Dictionary<string, string> BarWidgetZones { get; set; } = new();
    /// <summary>半透明の背景（カードの地と縁）を出さないウィジェットの ID。</summary>
    public List<string> BarWidgetsNoBackground { get; set; } = new();
    public bool HasWidgetBackground(string id) => !BarWidgetsNoBackground.Contains(id);
    public void SetWidgetBackground(string id, bool on)
    {
        BarWidgetsNoBackground.Remove(id);
        if (!on) BarWidgetsNoBackground.Add(id);
    }
    /// <summary>バーの角をピル型にする（高さの半分まで丸める）。</summary>
    public bool TaskbarPill { get; set; } = false;
    /// <summary>スタート・アプリ・ウィジェット・トレイのあいだに、細い区切り線を引く。</summary>
    public bool ShowBarDividers { get; set; } = false;
    /// <summary>バーの背景に重ねる色。</summary>
    public BarTintMode TaskbarTint { get; set; } = BarTintMode.Theme;
    /// <summary>TaskbarTint が Custom のときの色（#RRGGBB）。</summary>
    public string TaskbarCustomColor { get; set; } = "";
    /// <summary>時計（横のバー）の文字の揃え。</summary>
    public ClockAlign ClockAlign { get; set; } = ClockAlign.Right;
    /// <summary>時計ウィジェットの表示スタイル（横のバー）。</summary>
    public ClockStyle ClockStyle { get; set; } = ClockStyle.TwoLines;
    public ClockTimeFormat ClockTimeFormat { get; set; } = ClockTimeFormat.System;
    public ClockDateFormat ClockDateFormat { get; set; } = ClockDateFormat.System;
    /// <summary>時計のウィジェットをクリックしたときに開くもの（既定: Windows の通知センター）。</summary>
    public ClickOpens ClockWidgetOpens { get; set; } = ClickOpens.Windows;
    /// <summary>カレンダーのウィジェットをクリックしたときに開くもの（既定: アプリのカレンダー）。</summary>
    public ClickOpens CalendarWidgetOpens { get; set; } = ClickOpens.App;
    /// <summary>通知のウィジェットをクリックしたときに開くもの（既定: アプリの通知ポップアップ）。</summary>
    public ClickOpens NotificationWidgetOpens { get; set; } = ClickOpens.App;
    public ClickOpens QuickSettingsWidgetOpens { get; set; } = ClickOpens.App;
    public bool GroupTaskbarButtons { get; set; } = true;
    public bool ShowTaskbarLabels { get; set; } = false;
    /// <summary>アプリが付ける進捗バーとオーバーレイ アイコン（通知の数など）をボタンに表示する。</summary>
    public bool ShowTaskbarBadges { get; set; } = true;
    /// <summary>同じアプリのウィンドウが複数あるとき、実行中の印を、ウィンドウの数（最大 3）だけ並べる。</summary>
    public bool ShowWindowCountDots { get; set; } = true;
    /// <summary>自動的に隠している間、画面の端に細い線（開いているアプリの数ぶんの区切り）を残す。</summary>
    public bool AutoHideHairline { get; set; } = true;
    public bool ShowSeconds { get; set; } = false;
    /// <summary>タスクバーのボタンにカーソルを置くとウィンドウのプレビューを表示する。</summary>
    public bool ShowThumbnailPreview { get; set; } = true;
    /// <summary>音楽や動画を再生中のアプリのプレビューに、前の曲・再生/一時停止・次の曲のボタンを出す。</summary>
    public bool ShowPreviewMediaControls { get; set; } = true;
    public NowPlayingStyle NowPlayingStyle { get; set; } = NowPlayingStyle.Standard;
    /// <summary>CPU・メモリのウィジェットの見た目（旧設定互換用）。</summary>
    public SystemStyle SystemWidgetStyle { get; set; } = SystemStyle.Ring;
    /// <summary>CPU ウィジェットの見た目。</summary>
    public SystemStyle CpuWidgetStyle { get; set; } = SystemStyle.Ring;
    /// <summary>メモリ ウィジェットの見た目。</summary>
    public SystemStyle MemoryWidgetStyle { get; set; } = SystemStyle.Ring;
    /// <summary>ディスク ウィジェットの見た目。</summary>
    public SystemStyle DiskWidgetStyle { get; set; } = SystemStyle.Ring;
    /// <summary>GPU ウィジェットの見た目。</summary>
    public SystemStyle GpuWidgetStyle { get; set; } = SystemStyle.Ring;
    /// <summary>音量ウィジェットの見た目。</summary>
    public VolumeStyle VolumeWidgetStyle { get; set; } = VolumeStyle.VerticalBar;
    /// <summary>通信速度のウィジェットの見た目。</summary>
    public NetSpeedStyle NetSpeedWidgetStyle { get; set; } = NetSpeedStyle.Ring;
    /// <summary>タスク ビューのウィジェットの見た目。</summary>
    public TaskViewStyle TaskViewWidgetStyle { get; set; } = TaskViewStyle.Icon;
    /// <summary>検索のウィジェットの見た目。</summary>
    public SearchStyle SearchWidgetStyle { get; set; } = SearchStyle.Icon;
    /// <summary>Everything のウィジェットの見た目。</summary>
    public SearchStyle EverythingWidgetStyle { get; set; } = SearchStyle.Icon;
    /// <summary>Everything のウィジェットをクリックしたとき（検索ボックスで Enter を押したとき）に開くもの。</summary>
    public EverythingOpens EverythingWidgetOpens { get; set; } = EverythingOpens.Panel;
    /// <summary>「再生中の曲」にジャケット・動画の画像を出す（オフは音符のアイコン）。</summary>
    public bool NowPlayingThumbnail { get; set; } = true;
    /// <summary>再生中だけ動く波形（棒）を出す。</summary>
    public bool NowPlayingWave { get; set; } = true;
    /// <summary>標準の形で、曲名・アーティストが入りきらないとき横へスクロールする（オフは「…」で省略）。</summary>
    public bool NowPlayingScroll { get; set; } = true;
    public NowPlayingProgressStyle NowPlayingProgressStyle { get; set; } = NowPlayingProgressStyle.Wave;
    public NowPlayingWavePlacement NowPlayingWavePlacement { get; set; } = NowPlayingWavePlacement.Right;
    /// <summary>曲のどのあたりかを（下線または輪で）出す。</summary>
    public bool NowPlayingProgress { get; set; } = true;
    /// <summary>（廃止: 標準の形は幅 250px 固定で、入りきらない文字はスクロールする。古い設定ファイルのために残す）</summary>
    public int NowPlayingTextWidth { get; set; } = 220;
    /// <summary>タスクビューボタンにカーソルを置くと仮想デスクトップの一覧を表示する。</summary>
    public bool ShowDesktopsOnTaskView { get; set; } = true;
    /// <summary>プレビューを表示するまでの待ち時間 (ミリ秒)。</summary>
    public int PreviewDelayMs { get; set; } = 400;
    /// <summary>プレビューの大きさ（Small / Medium / Large）。</summary>
    public string PreviewSize { get; set; } = "Medium";
    public PreviewLayout PreviewLayout { get; set; } = PreviewLayout.Row;
    public List<string> PinnedTaskbar { get; set; } = new();
    public TaskbarPinSource TaskbarPinSource { get; set; } = TaskbarPinSource.Windows;
    /// <summary>「Windows と共有」のとき、Windows のピン留めの後ろに ModernShell 側で追加したピン留め。</summary>
    public List<string> PinnedTaskbarExtra { get; set; } = new();
    /// <summary>
    /// タスクバーのフォルダー。バーの上の位置は、ピン留めの一覧（<see cref="PinnedTaskbar"/> / <see cref="PinnedTaskbarExtra"/>）の中に
    /// "folder:&lt;Id&gt;" の形で並ぶ。中に入れたアプリはバーには単独で出さず、フォルダーのボタンにまとめる。
    /// </summary>
    public List<PinnedFolder> TaskbarFolders { get; set; } = new();
    /// <summary>タスクバーのフォルダーのボタンの見た目。</summary>
    public TaskbarFolderStyle TaskbarFolderStyle { get; set; } = TaskbarFolderStyle.Grid;
    /// <summary>タスクバーのアプリごとのアイコンの差し替え（アプリ ID → "ファイルパス|番号"）。</summary>
    public Dictionary<string, string> CustomIcons { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // --- 外観 ---
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    /// <summary>時間帯・日の出/日の入りによる自動テーマ切り替え。</summary>
    public AutoThemeMode AutoThemeMode { get; set; } = AutoThemeMode.Off;
    /// <summary>自動テーマ（時刻指定）でライトモードにする時刻 (HH:mm)。</summary>
    public string LightStartTime { get; set; } = "06:30";
    /// <summary>自動テーマ（時刻指定）でダークモードにする時刻 (HH:mm)。</summary>
    public string DarkStartTime { get; set; } = "18:30";
    /// <summary>空ならシステムのアクセントカラー。#RRGGBB 形式。</summary>
    public string AccentColor { get; set; } = "";
    public double CornerRadius { get; set; } = 8;
    /// <summary>メニュー（右クリック・ジャンプリスト・サブメニュー）の文字サイズ (px)。</summary>
    public int MenuFontSize { get; set; } = 14;
    /// <summary>スタートメニュー（ウィジェットを含む）の文字の大きさ (%)。100 が標準。</summary>
    public int StartMenuTextScale { get; set; } = 100;
    /// <summary>タスクバー（とそこから開くプレビュー・一覧・メニュー）の背景。</summary>
    public SurfaceStyle TaskbarBackground { get; set; } = SurfaceStyle.Blur;
    /// <summary>タスクバー背景の上に重ねるテーマ色の濃さ (0 = 下地のまま ～ 100 = 不透明)。透過・ぼかしのとき有効。</summary>
    public int TaskbarOpacity { get; set; } = 60;
    /// <summary>スタートメニュー（とそこから開くメニュー）の背景。</summary>
    public SurfaceStyle StartMenuBackground { get; set; } = SurfaceStyle.Blur;
    /// <summary>スタートメニュー背景の上に重ねるテーマ色の濃さ (0–100)。</summary>
    public int StartMenuOpacity { get; set; } = 70;

    // --- ウィジェット（スタートメニュー右側） ---
    public bool ShowWidgets { get; set; } = true;
    public bool WidgetClock { get; set; } = true;
    public bool WidgetWeather { get; set; } = true;
    public bool WidgetSystem { get; set; } = true;
    public bool WidgetFolders { get; set; } = true;
    public bool WidgetRecent { get; set; } = true;
    public bool WidgetNotes { get; set; } = false;
    /// <summary>ウィジェットの並び順（clock / weather / system / folders / recent / notes）。</summary>
    public List<string> WidgetOrder { get; set; } = new(WidgetIds);

    public static readonly string[] WidgetIds = { "clock", "weather", "system", "folders", "recent" };

    /// <summary>保存された並び順を正規化（未知の ID を除き、足りない ID を末尾に補う）。</summary>
    public List<string> OrderedWidgets()
    {
        var list = WidgetOrder.Where(id => WidgetIds.Contains(id)).Distinct().ToList();
        list.AddRange(WidgetIds.Where(id => !list.Contains(id)));
        return list;
    }

    public bool IsWidgetEnabled(string id) => id switch
    {
        "clock" => WidgetClock, "weather" => WidgetWeather, "system" => WidgetSystem,
        "folders" => WidgetFolders, "recent" => WidgetRecent, _ => false,
    };

    public void SetWidgetEnabled(string id, bool on)
    {
        switch (id)
        {
            case "clock": WidgetClock = on; break;
            case "weather": WidgetWeather = on; break;
            case "system": WidgetSystem = on; break;
            case "folders": WidgetFolders = on; break;
            case "recent": WidgetRecent = on; break;
            case "notes": WidgetNotes = on; break;
        }
    }

    /// <summary>ウィジェット <paramref name="id"/> を <paramref name="index"/> 番目へ移動。</summary>
    public void MoveWidget(string id, int index)
    {
        var list = OrderedWidgets();
        int from = list.IndexOf(id);
        if (from < 0) return;
        list.RemoveAt(from);
        if (from < index) index--;
        list.Insert(Math.Clamp(index, 0, list.Count), id);
        WidgetOrder = list;
    }
    /// <summary>天気の地点（都市名。Open-Meteo のジオコーディングで検索）。</summary>
    public string WeatherCity { get; set; } = "Tokyo";
    /// <summary>天気の更新間隔（分）。</summary>
    public int WeatherRefreshMinutes { get; set; } = 20;

    // --- 一般 ---
    /// <summary>新しい版が公開されているかを、自動で確認する（起動の少しあとと、そのあと 1 日 1 回）。</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>通知で知らせた版のタグ（同じ版を何度も知らせないため）。</summary>
    public string NotifiedUpdateTag { get; set; } = "";
    public bool RunAtStartup { get; set; } = false;
    /// <summary>サインイン時に管理者として起動する（タスクスケジューラ）。RunAtStartup がオンのときだけ有効。</summary>
    public bool RunElevatedAtStartup { get; set; } = false;
    /// <summary>
    /// WPF の描画に GPU を使うか。オフにすると GPU ドライバー（NVIDIA なら 100 MB 超の DLL 群）を読み込まないので
    /// 使用メモリが減る。背景（透過・ぼかし）は CPU で描いているので見た目は変わらない。変更は再起動で反映。
    /// </summary>
    public bool UseGpuRendering { get; set; } = false;
    /// <summary>表示言語。"" = Windows に合わせる / "ja" / "en"。</summary>
    public string Language { get; set; } = "";
    /// <summary>タスクバー・スタートメニュー・メニューの文字のフォント。空なら標準（Segoe UI Variable）。設定画面には使わない。</summary>
    public string UiFont { get; set; } = "";
    /// <summary>全画面アプリ実行中はウィジェットや状態の定期更新を一時停止する（ゲームモード）。</summary>
    public bool GameModeOnFullscreen { get; set; } = true;
    /// <summary>保存されたレイアウト／外観プロファイル。</summary>
    public Dictionary<string, LayoutProfile> Profiles { get; set; } = new();
    /// <summary>最後に適用または保存したプロファイル名（空なら未選択）。</summary>
    public string ActiveProfile { get; set; } = "";

    public void SaveProfile(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        Profiles[name] = LayoutProfile.Capture(this);
        ActiveProfile = name;
        Save();
    }

    public bool ApplyProfile(string name)
    {
        if (!Profiles.TryGetValue(name, out var p)) return false;
        p.ApplyTo(this);
        ActiveProfile = name;
        Save();
        return true;
    }

    public bool DeleteProfile(string name)
    {
        if (!Profiles.Remove(name)) return false;
        if (ActiveProfile == name) ActiveProfile = "";
        Save();
        return true;
    }

    // ---------------------------------------------------------------
    [JsonIgnore]
    public static string Directory => DirectoryOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ModernShell");
    /// <summary>テストで、本物の設定フォルダーの代わりに使う場所。</summary>
    internal static string? DirectoryOverride { get; set; }
    [JsonIgnore]
    public static string FilePath => Path.Combine(Directory, "settings.json");
    /// <summary>直近に正常だった設定の控え（1 世代）。設定ファイルが壊れていたときに、ここから戻す。</summary>
    [JsonIgnore]
    public static string BackupPath => FilePath + ".bak";
    /// <summary>設定の読み込み・初期化で置き換える直前の設定。</summary>
    [JsonIgnore]
    public static string BeforeReplacePath => Path.Combine(Directory, "settings.before-replace.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public event Action? Changed;

    /// <summary>現在の設定（メニュー部品など、設定を受け取らない場所から参照する）。</summary>
    [JsonIgnore] public static Settings? Current { get; private set; }

    public static Settings Load()
    {
        var loaded = LoadCore();
        Current = loaded;
        return loaded;
    }

    /// <summary>直近の読み込みの結果。Ok 以外は、起動したときに知らせる。</summary>
    [JsonIgnore] public static SettingsLoadResult LastLoad { get; private set; }
    /// <summary>読めなかった設定ファイルを退避できなかったので、上書きしないように保存を止めているか。</summary>
    [JsonIgnore] public static bool SaveBlocked { get; private set; }

    private static Settings LoadCore()
    {
        LastLoad = SettingsLoadResult.Ok;
        SaveBlocked = false;
        _frozen = false;
        if (!File.Exists(FilePath)) return Fresh();

        var text = ReadWithRetry(FilePath);
        if (text != null && TryParse(text) is { } loaded)
        {
            Migrate(loaded, text);
            // 読めた内容を控えておく
            try { AtomicFile.WriteAllText(BackupPath, text); }
            catch (Exception ex) { Log.Error("settings backup", ex); }
            return loaded;
        }

        // ここからは読めなかったとき。まず元のファイルを別名で残す。残せなければ、上書きしないように保存を止める
        SaveBlocked = !AtomicFile.Preserve(FilePath);
        Log.Warn($"settings: could not load {FilePath} (kept a copy: {!SaveBlocked})");

        // 1) JSON としては読める: 読めない項目だけを除いて、ほかの項目は今の内容を使う
        if (text != null && Salvage(text) is { } salvaged)
        {
            Migrate(salvaged, text);
            LastLoad = SettingsLoadResult.Salvaged;
            return salvaged;
        }
        // 2) 控えから戻す
        if (File.Exists(BackupPath) && ReadWithRetry(BackupPath) is { } backup && TryParse(backup) is { } restored)
        {
            Migrate(restored, backup);
            LastLoad = SettingsLoadResult.RestoredFromBackup;
            return restored;
        }
        // 3) 初期状態
        LastLoad = SettingsLoadResult.ResetToDefaults;
        return Fresh();
    }

    /// <summary>初めて起動したときの設定。</summary>
    private static Settings Fresh()
    {
        var s = new Settings();
        s.PinnedStart.AddRange(Defaults.PinnedStart);
        s.PinnedTaskbar.AddRange(Defaults.PinnedTaskbar);
        return s;
    }

    /// <summary>ウイルス対策ソフトなどが一瞬開いていても読めるように、少し待って 3 回まで試す。</summary>
    private static string? ReadWithRetry(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            catch (Exception ex) when (attempt < 2 && ex is IOException or UnauthorizedAccessException) { System.Threading.Thread.Sleep(100); }
            catch (Exception ex) { Log.Error("settings read", ex); return null; }
        }
    }

    /// <summary>そのまま読めるなら設定を返す。JSON の誤り・知らない値・null の項目があれば null。</summary>
    private static Settings? TryParse(string text)
    {
        try
        {
            using (var doc = JsonDocument.Parse(text))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
                // null の項目は読めてしまうが、使う側で落ちるので、壊れた項目として扱う
                if (doc.RootElement.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Null)) return null;
            }
            return JsonSerializer.Deserialize<Settings>(text, Json);
        }
        catch (Exception ex) { Log.Error("settings load", ex); return null; }
    }

    /// <summary>
    /// 項目を 1 つずつ確かめて、読めるものだけで設定を作る（新しい版の選択肢が入った設定を古い版で開いたときや、
    /// 手で直して 1 か所だけ間違えたときに、ほかの設定まで失わないように）。JSON として読めなければ null。
    /// </summary>
    private static Settings? Salvage(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root) return null;
            var good = new JsonObject();
            var dropped = new List<string>();
            foreach (var (name, value) in root.ToList())
            {
                if (value == null) { dropped.Add(name); continue; }
                try
                {
                    var probe = new JsonObject { [name] = value.DeepClone() };
                    probe.Deserialize<Settings>(Json);
                    good[name] = value.DeepClone();
                }
                catch (Exception) { dropped.Add(name); }
            }
            Log.Warn("settings: ignored unreadable items: " + string.Join(", ", dropped));
            return good.Deserialize<Settings>(Json);
        }
        catch (Exception ex) { Log.Error("settings salvage", ex); return null; }
    }

    /// <summary>保存して Changed を発火（UI が作り直される）。</summary>
    public void Save()
    {
        SaveQuiet();
        Changed?.Invoke();
    }

    /// <summary>保存のみ（UI を作り直さない。トレイのピン留めなど細かい変更用）。</summary>
    public void SaveQuiet()
    {
        if (_frozen || SafeMode || SaveBlocked) return;
        try
        {
            lock (SaveGate)
            {
                // 置き換える前の内容を控えに回す（読める内容のときだけ。壊れた内容で控えを上書きしない）
                try
                {
                    if (File.Exists(FilePath) && File.ReadAllText(FilePath) is var previous && IsValid(previous))
                        AtomicFile.WriteAllText(BackupPath, previous);
                }
                catch (Exception ex) { Log.Error("settings backup", ex); }
                AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
            }
        }
        catch (Exception ex) { Log.Error("settings save", ex); }
    }

    private static readonly object SaveGate = new();
    private static bool _frozen;
    /// <summary>セーフ モード中か（設定を上書きしているので、保存しない）。</summary>
    [JsonIgnore] public static bool SafeMode { get; set; }

    /// <summary>
    /// 古い背景の設定（Windows の背景効果を使っていた頃の「素材」）を、今の 3 択に読み替える。
    /// 新しい項目がまだ保存されていないときだけ行う。
    /// </summary>
    private static void Migrate(Settings s, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? Old(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (!root.TryGetProperty(nameof(TaskbarBackground), out _) && Old("TaskbarMaterial") is { } material)
                s.TaskbarBackground = material switch { "Solid" => SurfaceStyle.Solid, "Clear" => SurfaceStyle.Transparent, _ => SurfaceStyle.Blur };
            // 高さ・アイコンの大きさは以前は数値（px）だった。いちばん近い 3 段階に読み替える
            if (!root.TryGetProperty(nameof(TaskbarSize), out _) && root.TryGetProperty("TaskbarHeight", out var th) && th.TryGetInt32(out var thv))
                s.TaskbarSize = thv < 42 ? TaskbarSize.Small : thv < 46 ? TaskbarSize.Medium : TaskbarSize.Large;
            // 余白は以前は 1 つ（上下左右とも同じ値）だった
            if (!root.TryGetProperty(nameof(BandMarginX), out _) && root.TryGetProperty("BandMargin", out var bm) && bm.TryGetInt32(out var bmv))
                s.BandMarginX = s.BandMarginY = bmv;
            if (!root.TryGetProperty(nameof(IslandMarginX), out _) && root.TryGetProperty("IslandMargin", out var im) && im.TryGetInt32(out var imv))
                s.IslandMarginX = s.IslandMarginY = imv;
            // バー標準の IME 表示はなくなり、IME のウィジェットだけになった。表示していた人には、ウィジェットを追加する
            // （この項目は次の保存で消えるので、あとでウィジェットを外しても、また追加されることはない）
            if (root.TryGetProperty("ShowImeIndicator", out var ime) && ime.ValueKind == JsonValueKind.True && !s.BarWidgets.Contains("ime"))
                s.BarWidgets.Add("ime");
            // トレイアイコン（「^」と常に表示のアイコン）はウィジェットになった。これまで見えていた人には、ウィジェットを追加する
            // （次の保存でこの項目が書かれるので、あとでウィジェットを外しても、また追加されることはない）
            // バーに埋め込みのタスク ビュー ボタンはなくなり、ウィジェットだけになった。表示していた人には、同じ場所（スタートの隣）にウィジェットを追加する
            if (root.TryGetProperty("ShowTaskViewButton", out var tv) && tv.ValueKind == JsonValueKind.True && !s.BarWidgets.Contains("taskview"))
            {
                s.BarWidgets.Add("taskview");
                s.BarWidgetZones["taskview"] = "Left";
            }
            // バーに埋め込みの検索ボタンはなくなり、ウィジェットだけになった。表示していた人には、同じ場所（スタートの隣）にウィジェットを追加する
            if (root.TryGetProperty("ShowSearchButton", out var sb) && sb.ValueKind == JsonValueKind.True && !s.BarWidgets.Contains("search"))
            {
                s.BarWidgets.Add("search");
                s.BarWidgetZones["search"] = "Left";
            }
            // 検索のウィジェットの「クリックで開く」に Everything を選んでいた人は、Everything のウィジェットに置き換える（Windows の検索と Everything は別のウィジェットになった）
            if (Old("SearchWidgetOpens") == "Everything" && s.BarWidgets.IndexOf("search") is int si and >= 0 && !s.BarWidgets.Contains("everything"))
            {
                s.BarWidgets[si] = "everything";
                if (s.BarWidgetZones.Remove("search", out var sz)) s.BarWidgetZones["everything"] = sz;
            }
            if (!root.TryGetProperty(nameof(TrayWidgetAdded), out _) && !s.BarWidgets.Contains("tray"))
                s.BarWidgets.Add("tray");
            // 統合版 "system" (CPU・メモリ) を廃止し、個別の "cpu" / "memory" に移行
            if (!root.TryGetProperty(nameof(CpuWidgetStyle), out _)) s.CpuWidgetStyle = s.SystemWidgetStyle;
            if (!root.TryGetProperty(nameof(MemoryWidgetStyle), out _)) s.MemoryWidgetStyle = s.SystemWidgetStyle;
            if (!root.TryGetProperty(nameof(DiskWidgetStyle), out _)) s.DiskWidgetStyle = s.SystemWidgetStyle;
            if (!root.TryGetProperty(nameof(GpuWidgetStyle), out _)) s.GpuWidgetStyle = s.SystemWidgetStyle;
            if (s.BarWidgets.IndexOf("system") is int sysIdx and >= 0)
            {
                s.BarWidgets.RemoveAt(sysIdx);
                s.BarWidgetZones.TryGetValue("system", out var sysZone);
                s.BarWidgetZones.Remove("system");
                if (!s.BarWidgets.Contains("memory"))
                {
                    s.BarWidgets.Insert(sysIdx, "memory");
                    if (sysZone != null) s.BarWidgetZones["memory"] = sysZone;
                }
                if (!s.BarWidgets.Contains("cpu"))
                {
                    s.BarWidgets.Insert(sysIdx, "cpu");
                    if (sysZone != null) s.BarWidgetZones["cpu"] = sysZone;
                }
            }
            if (!root.TryGetProperty(nameof(StartMenuBackground), out _))
            {
                if (Old("Backdrop") == "Solid") s.StartMenuBackground = SurfaceStyle.Solid;
                if (s.StartMenuOpacity == 0) s.StartMenuOpacity = 70; // 以前の 0 は「Windows 標準の濃さ」という意味だった
            }
        }
        catch (Exception ex) { Log.Error("settings migrate", ex); }
    }

    /// <summary>ModernShell の設定として読める JSON か。</summary>
    public static bool IsValid(string json)
    {
        try { return json.TrimStart().StartsWith("{") && JsonSerializer.Deserialize<Settings>(json, Json) != null; }
        catch { return false; }
    }

    /// <summary>
    /// 設定ファイルを置き換える（null なら削除して初期状態に戻す）。このあと再起動して読み込み直す前提なので、
    /// 終了処理などで今の設定が上書き保存されないよう、以降の保存を止める。
    /// 置き換える前の設定は <see cref="BeforeReplacePath"/> に残す。残せないときは、置き換えずに例外を返す。
    /// </summary>
    public static void Replace(string? json)
    {
        System.IO.Directory.CreateDirectory(Directory);
        if (File.Exists(FilePath)) File.Copy(FilePath, BeforeReplacePath, overwrite: true);
        _frozen = true;
        if (json == null) { if (File.Exists(FilePath)) File.Delete(FilePath); }
        else AtomicFile.WriteAllText(FilePath, json);
    }

    public static IReadOnlyList<string> DefaultPinnedStart => Defaults.PinnedStart;

    private static class Defaults
    {
        // shell:AppsFolder の解析名 (AppUserModelID)。存在しなければ無視される。
        public static readonly string[] PinnedStart =
        {
            "Microsoft.Windows.Explorer",
            "MSEdge",
            "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel",
            "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App",
            "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App",
            "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
        };
        public static readonly string[] PinnedTaskbar =
        {
            "Microsoft.Windows.Explorer",
            "MSEdge",
        };
    }
}

/// <summary>
/// ログ（modernshell.log）。エラーと警告は、あとで原因を調べられるように常に書く。
/// 詳しい動作の記録（<see cref="Info"/>）は、設定の「デバッグ ログ」がオンのときだけ書く。
/// </summary>
internal static class Log
{
    private static readonly object Gate = new();
    private const long MaxBytes = 2_000_000;
    /// <summary>同じ内容のエラー・警告は、この間隔に 1 回だけ書く（1 秒ごとの処理が失敗し続けても、ログが埋まらないように）。</summary>
    private static readonly TimeSpan RepeatInterval = TimeSpan.FromMinutes(1);
    private static readonly Dictionary<string, (DateTime at, int skipped)> Repeats = new();
    internal static string PathName => System.IO.Path.Combine(Settings.Directory, "modernshell.log");
    /// <summary>1 つ前のログ（大きくなったら入れ替える）。</summary>
    internal static string PreviousPathName => System.IO.Path.Combine(Settings.Directory, "modernshell.old.log");

    /// <summary>デバッグ ログがオンか。オフのときは、ログ用の重い調べもの（モジュール一覧など）を省くために使う。</summary>
    public static bool Enabled => Settings.Current?.DebugLog == true;

    public static void Info(string msg) { if (Enabled) Write("INFO ", msg); }
    /// <summary>エラーではないが、あとで必要になる出来事（設定の復元、異常終了後の再起動など）。常に書く。</summary>
    public static void Warn(string msg) => WriteThrottled("WARN ", msg, msg);

    /// <summary>起動からの経過時間付きで記録する（どこで時間がかかっているかを調べるため）。</summary>
    public static void Timing(string phase)
    {
        if (!Enabled) return;
        double ms;
        try { using var p = System.Diagnostics.Process.GetCurrentProcess(); ms = (DateTime.Now - p.StartTime).TotalMilliseconds; }
        catch { ms = -1; }
        Write("INFO ", $"timing: {phase} (+{ms:0} ms from launch)");
    }
    public static void Error(string where, Exception ex) => WriteThrottled("ERROR", $"{where}: {ex}", $"{where}|{ex.GetType().FullName}|{ex.Message}");

    private static void WriteThrottled(string level, string msg, string key)
    {
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            if (Repeats.TryGetValue(key, out var r))
            {
                if (now - r.at < RepeatInterval) { Repeats[key] = (r.at, r.skipped + 1); return; }
                if (r.skipped > 0) msg += $"{Environment.NewLine}  (repeated {r.skipped} more times since the last entry)";
            }
            if (Repeats.Count > 200) Repeats.Clear();
            Repeats[key] = (now, 0);
        }
        Write(level, msg);
    }

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Settings.Directory);
                var fi = new FileInfo(PathName);
                if (fi.Exists && fi.Length > MaxBytes) fi.MoveTo(PreviousPathName, overwrite: true);
                File.AppendAllText(PathName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {msg}{Environment.NewLine}");
            }
        }
        catch { /* ログ失敗は握りつぶす */ }
    }
}

/// <summary>タスクバー・外観・ウィジェット構成のスナップショット。</summary>
public sealed class LayoutProfile
{
    public TaskbarEdge TaskbarEdge { get; set; } = TaskbarEdge.Bottom;
    public TaskbarSize TaskbarSize { get; set; } = TaskbarSize.Medium;
    public TaskbarAlignment TaskbarAlignment { get; set; } = TaskbarAlignment.Center;
    public TaskbarStyle TaskbarStyle { get; set; } = TaskbarStyle.Band;
    public bool TaskbarPill { get; set; } = false;
    public bool AutoHideTaskbar { get; set; } = false;
    public bool ShowActiveAppTitle { get; set; } = true;
    public int StatusBarHeight { get; set; } = 30;
    public bool AutoHideDock { get; set; } = false;
    public bool OverlayDock { get; set; } = false;
    public List<string> BarWidgets { get; set; } = new();
    public Dictionary<string, string> BarWidgetZones { get; set; } = new();
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public AutoThemeMode AutoThemeMode { get; set; } = AutoThemeMode.Off;
    public string AccentColor { get; set; } = "";
    public double CornerRadius { get; set; } = 8;
    public SurfaceStyle TaskbarBackground { get; set; } = SurfaceStyle.Blur;
    public int TaskbarOpacity { get; set; } = 60;
    public SurfaceStyle StartMenuBackground { get; set; } = SurfaceStyle.Blur;
    public int StartMenuOpacity { get; set; } = 70;
    public BarTintMode TaskbarTint { get; set; } = BarTintMode.Theme;

    public static LayoutProfile Capture(Settings s) => new()
    {
        TaskbarEdge = s.TaskbarEdge,
        TaskbarSize = s.TaskbarSize,
        TaskbarAlignment = s.TaskbarAlignment,
        TaskbarStyle = s.TaskbarStyle,
        TaskbarPill = s.TaskbarPill,
        AutoHideTaskbar = s.AutoHideTaskbar,
        ShowActiveAppTitle = s.ShowActiveAppTitle,
        StatusBarHeight = s.StatusBarHeight,
        AutoHideDock = s.AutoHideDock,
        OverlayDock = s.OverlayDock,
        BarWidgets = new List<string>(s.BarWidgets),
        BarWidgetZones = new Dictionary<string, string>(s.BarWidgetZones),
        Theme = s.Theme,
        AutoThemeMode = s.AutoThemeMode,
        AccentColor = s.AccentColor,
        CornerRadius = s.CornerRadius,
        TaskbarBackground = s.TaskbarBackground,
        TaskbarOpacity = s.TaskbarOpacity,
        StartMenuBackground = s.StartMenuBackground,
        StartMenuOpacity = s.StartMenuOpacity,
        TaskbarTint = s.TaskbarTint,
    };

    public void ApplyTo(Settings s)
    {
        s.TaskbarEdge = TaskbarEdge;
        s.TaskbarSize = TaskbarSize;
        s.TaskbarAlignment = TaskbarAlignment;
        s.TaskbarStyle = TaskbarStyle;
        s.TaskbarPill = TaskbarPill;
        s.AutoHideTaskbar = AutoHideTaskbar;
        s.ShowActiveAppTitle = ShowActiveAppTitle;
        s.StatusBarHeight = StatusBarHeight;
        s.AutoHideDock = AutoHideDock;
        s.OverlayDock = OverlayDock;
        s.BarWidgets = new List<string>(BarWidgets);
        s.BarWidgetZones = new Dictionary<string, string>(BarWidgetZones);
        s.Theme = Theme;
        s.AutoThemeMode = AutoThemeMode;
        s.AccentColor = AccentColor;
        s.CornerRadius = CornerRadius;
        s.TaskbarBackground = TaskbarBackground;
        s.TaskbarOpacity = TaskbarOpacity;
        s.StartMenuBackground = StartMenuBackground;
        s.StartMenuOpacity = StartMenuOpacity;
        s.TaskbarTint = TaskbarTint;
    }
}

/// <summary>設定の読み込みの結果。</summary>
public enum SettingsLoadResult
{
    /// <summary>正常（初めての起動を含む）。</summary>
    Ok,
    /// <summary>読めない項目があったので、その項目だけ初期値にした。</summary>
    Salvaged,
    /// <summary>ファイルを読めなかったので、控えから戻した。</summary>
    RestoredFromBackup,
    /// <summary>ファイルも控えも読めなかったので、初期状態にした。</summary>
    ResetToDefaults,
}
