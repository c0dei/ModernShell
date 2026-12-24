using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using ModernShell.Core;
using ModernShell.Native;

namespace ModernShell.UI;

/// <summary>ライト/ダーク・アクセントカラーから算出したブラシ一式。</summary>
public sealed class Theme
{
    public bool IsDark { get; init; }
    public Color Accent { get; init; }
    public Brush AccentBrush { get; init; } = Brushes.DodgerBlue;
    public Brush OnAccent { get; init; } = Brushes.White;
    public Brush Text { get; init; } = Brushes.White;
    public Brush TextSecondary { get; init; } = Brushes.Gray;
    public Brush Surface { get; init; } = Brushes.Transparent;     // カード/検索欄
    public Brush Hover { get; init; } = Brushes.Transparent;
    public Brush Pressed { get; init; } = Brushes.Transparent;
    public Brush Stroke { get; init; } = Brushes.Transparent;
    /// <summary>バーの区切り線。枠の色（<see cref="Stroke"/>）は 1px の線を単独で置くと見えないので、濃くしてある。</summary>
    public Brush Divider { get; init; } = Brushes.Transparent;
    public Brush FooterBand { get; init; } = Brushes.Transparent;
    /// <summary>背景効果が使えないとき（Solid / ポップアップ）の不透明背景。</summary>
    public Brush SolidBackground { get; init; } = Brushes.Black;
    public Color SolidColor { get; init; }
    public double Radius { get; init; } = 8;
    /// <summary>Windows のハイ コントラスト（コントラスト テーマ）中か。色は Windows の色を使い、背景は単色にする。</summary>
    public bool IsHighContrast { get; init; }
    /// <summary>タスクバー・スタートメニュー・メニューの文字のフォント（設定の「フォント」。設定画面は常に <see cref="TextFont"/>）。</summary>
    public FontFamily UiFont { get; init; } = TextFont;

    // ---- Windows 11 (WinUI) のコントロール配色 ----
    private static SolidColorBrush F(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    /// <summary>ボタン/ドロップダウンの地の色（通常・ホバー・押下）。</summary>
    public Brush ControlFill => IsHighContrast ? SolidBackground : IsDark ? F(0x0F, 255, 255, 255) : F(0xB3, 255, 255, 255);
    public Brush ControlFillHover => IsHighContrast ? Hover : IsDark ? F(0x15, 255, 255, 255) : F(0x80, 0xF9, 0xF9, 0xF9);
    public Brush ControlFillPressed => IsHighContrast ? Pressed : IsDark ? F(0x08, 255, 255, 255) : F(0x4D, 0xF9, 0xF9, 0xF9);
    /// <summary>タスクバーのウィジェットカードの地色。ライト時は明るい半透明の白、ダーク時はホバーより落ち着いた薄塗り。</summary>
    public Brush CardFill => IsHighContrast ? SolidBackground : IsDark ? F(0x0D, 255, 255, 255) : F(0x88, 255, 255, 255);
    /// <summary>危険・破壊的なメニュー項目の文字色（WinUI 3 Critical）。</summary>
    public Brush DangerBrush => IsHighContrast ? Text : IsDark ? F(255, 0xFF, 0x99, 0xA4) : F(255, 0xC4, 0x2B, 0x1C);
    /// <summary>サーフェス（帯・島・ポップアップ）の 1px 外枠。上辺にわずかなハイライトを入れて WinUI 3 の立体感を出す。</summary>
    public Brush SurfaceBorder
    {
        get
        {
            if (IsHighContrast) return Stroke;
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), MappingMode = BrushMappingMode.RelativeToBoundingBox };
            if (IsDark)
            {
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x28, 255, 255, 255), 0));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x16, 255, 255, 255), 0.2));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x10, 255, 255, 255), 1));
            }
            else
            {
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x12, 0, 0, 0), 0));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x18, 0, 0, 0), 0.85));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x26, 0, 0, 0), 1));
            }
            b.Freeze();
            return b;
        }
    }
    /// <summary>透過・ぼかしサーフェスの上端にごく薄く乗せる光のツヤ（ハイコントラスト時は透明）。</summary>
    public Brush SurfaceSheen
    {
        get
        {
            if (IsHighContrast) return Brushes.Transparent;
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), MappingMode = BrushMappingMode.RelativeToBoundingBox };
            byte top = IsDark ? (byte)0x0B : (byte)0x38;
            b.GradientStops.Add(new GradientStop(Color.FromArgb(top, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.35));
            b.Freeze();
            return b;
        }
    }
    /// <summary>コントロールの枠。WinUI と同じく下端だけ色を変えて立体感を出す。</summary>
    public Brush ControlBorder
    {
        get
        {
            if (IsHighContrast) return Stroke;
            var top = IsDark ? Color.FromArgb(0x18, 255, 255, 255) : Color.FromArgb(0x0F, 0, 0, 0);
            var bottom = IsDark ? Color.FromArgb(0x12, 255, 255, 255) : Color.FromArgb(0x29, 0, 0, 0);
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), MappingMode = BrushMappingMode.RelativeToBoundingBox };
            b.GradientStops.Add(new GradientStop(top, 0));
            b.GradientStops.Add(new GradientStop(top, 0.92));
            b.GradientStops.Add(new GradientStop(bottom, 0.92));
            b.GradientStops.Add(new GradientStop(bottom, 1));
            b.Freeze();
            return b;
        }
    }
    /// <summary>標準 (8px) のときに <paramref name="standard"/> px になる角丸を、設定の「角の丸み」に比例させて返す。</summary>
    public CornerRadius Corner(double standard) => new(Radius <= 0 ? 0 : standard * Radius / 8);

    /// <summary>
    /// ウィンドウ外周の角の形（DWM に指定する値）。Windows が描けるのは「なし / 小 (4px) / 標準 (8px)」の 3 種類だけなので、
    /// 設定の「大」はウィンドウ外周では標準と同じになり、内側のカードやボタンだけが大きく丸くなる。
    /// </summary>
    public int WindowCorner => Radius <= 0 ? Win32.DWMWCP_DONOTROUND : Radius <= 4 ? Win32.DWMWCP_ROUNDSMALL : Win32.DWMWCP_ROUND;

    /// <summary>メニュー/ドロップダウン一覧の地の色。</summary>
    public Color FlyoutColor => IsHighContrast ? SolidColor : IsDark ? Color.FromRgb(0x2C, 0x2C, 0x2C) : Color.FromRgb(0xFC, 0xFC, 0xFC);

    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily TextFont = new("Segoe UI Variable Text, Segoe UI, Yu Gothic UI");

    /// <summary>選んだフォントを先頭にし、無い文字（日本語など）は標準のフォントで表示する。</summary>
    private static FontFamily UiFontOf(Settings s) =>
        string.IsNullOrWhiteSpace(s.UiFont) ? TextFont : new FontFamily(s.UiFont.Trim() + ", " + TextFont.Source);

    public static Theme Current { get; private set; } = Build(new Settings());
    public static event Action? Changed;

    /// <summary>
    /// 設定と Windows の状態からテーマを作り直す。見た目（ライト/ダーク・アクセント色・角の丸み）が変わったときだけ
    /// Changed を出す。Windows の「設定が変わった」通知は、作業領域の変化や他のアプリの通知などでも頻繁に来るので、
    /// 毎回出すとそのたびにタスクバーやスタートメニューが丸ごと作り直されてしまう。
    /// </summary>
    public static void Apply(Settings s)
    {
        var next = Build(s);
        // アニメーションのオン/オフも含める（流れる曲名などは、作り直すと反映される）
        static string Key(Theme t) => $"{t.IsDark}|{t.Accent}|{t.Radius}|{t.UiFont.Source}|{t.IsHighContrast}|{t.SolidColor}|{t.Text}|{t.AnimationsEnabled}";
        bool changed = Key(next) != Key(Current);
        Current = next;
        if (changed) Changed?.Invoke();
    }

    /// <summary>このテーマを作ったときの、Windows の「アニメーション効果」。</summary>
    public bool AnimationsEnabled { get; init; } = true;

    /// <summary>ハイ コントラストで使う Windows の色。</summary>
    internal sealed record SystemPalette(Color Window, Color Text, Color Highlight, Color HighlightText);

    /// <summary>テストで、Windows の設定の代わりに使う値（null なら Windows に合わせる）。</summary>
    internal static SystemPalette? HighContrastOverride { get; set; }

    private static SystemPalette? CurrentHighContrast() => HighContrastOverride
        ?? (SystemParameters.HighContrast
            ? new SystemPalette(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor)
            : null);

    private static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

    /// <summary>ハイ コントラストのテーマ: Windows が決めた色だけを使い、薄い色や半透明の背景を使わない。</summary>
    private static Theme HighContrast(Settings s, SystemPalette p)
    {
        static SolidColorBrush C(Color c) { var x = new SolidColorBrush(c); x.Freeze(); return x; }
        SolidColorBrush Highlight(byte a) => C(Color.FromArgb(a, p.Highlight.R, p.Highlight.G, p.Highlight.B));
        var window = C(p.Window);
        var text = C(p.Text);
        return new Theme
        {
            IsHighContrast = true, IsDark = Luminance(p.Window) < 0.5, Accent = p.Highlight, AccentBrush = C(p.Highlight), OnAccent = C(p.HighlightText),
            Text = text, TextSecondary = text, Surface = window, Hover = Highlight(0x59), Pressed = Highlight(0x80),
            Stroke = text, Divider = text, FooterBand = window, SolidBackground = window, SolidColor = p.Window,
            Radius = s.CornerRadius, UiFont = UiFontOf(s), AnimationsEnabled = Anim.SystemEnabled,
        };
    }

    internal static bool ResolveIsDark(Settings s)
    {
        if (s.AutoThemeMode == AutoThemeMode.Sun)
        {
            var more = Weather.Cached(s.WeatherCity)?.More;
            if (more != null && TryParseHm(more.Sunrise, out var sunrise) && TryParseHm(more.Sunset, out var sunset) && sunrise < sunset)
            {
                var now = DateTime.Now.TimeOfDay;
                return now < sunrise || now >= sunset;
            }
        }
        if (s.AutoThemeMode is AutoThemeMode.Schedule or AutoThemeMode.Sun)
        {
            if (TryParseHm(s.LightStartTime, out var light) && TryParseHm(s.DarkStartTime, out var darkTime))
            {
                var now = DateTime.Now.TimeOfDay;
                if (light < darkTime) return now < light || now >= darkTime;
                if (light > darkTime) return now >= darkTime && now < light;
            }
        }
        return s.Theme switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => SystemIsDark(),
        };
    }

    private static bool TryParseHm(string? s, out TimeSpan result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        return TimeSpan.TryParse(s.Trim(), System.Globalization.CultureInfo.InvariantCulture, out result)
            && result >= TimeSpan.Zero && result < TimeSpan.FromDays(1);
    }

    internal static Theme Build(Settings s)
    {
        if (CurrentHighContrast() is { } palette) return HighContrast(s, palette);
        bool dark = ResolveIsDark(s);
        var accent = ParseColor(s.AccentColor) ?? SystemAccent();

        static SolidColorBrush B(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
        static SolidColorBrush C(Color c) { var x = new SolidColorBrush(c); x.Freeze(); return x; }

        var solid = dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
        double lum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255;

        return dark
            ? new Theme
            {
                IsDark = true, Accent = accent, AccentBrush = C(accent), OnAccent = lum > 0.6 ? Brushes.Black : Brushes.White,
                Text = B(255, 255, 255, 255), TextSecondary = B(255, 0xC5, 0xC5, 0xC5),
                Surface = B(0x14, 255, 255, 255), Hover = B(0x15, 255, 255, 255), Pressed = B(0x0B, 255, 255, 255),
                Stroke = B(0x18, 255, 255, 255), Divider = B(0x4D, 255, 255, 255), FooterBand = B(0x30, 0, 0, 0),
                SolidBackground = C(solid), SolidColor = solid, Radius = s.CornerRadius, UiFont = UiFontOf(s), AnimationsEnabled = Anim.SystemEnabled,
            }
            : new Theme
            {
                IsDark = false, Accent = accent, AccentBrush = C(accent), OnAccent = lum > 0.6 ? Brushes.Black : Brushes.White,
                Text = B(255, 0x1A, 0x1A, 0x1A), TextSecondary = B(255, 0x5D, 0x5D, 0x5D),
                Surface = B(0xB0, 255, 255, 255), Hover = B(0x0F, 0, 0, 0), Pressed = B(0x08, 0, 0, 0),
                Stroke = B(0x14, 0, 0, 0), Divider = B(0x40, 0, 0, 0), FooterBand = B(0x0A, 0, 0, 0),
                SolidBackground = C(solid), SolidColor = solid, Radius = s.CornerRadius, UiFont = UiFontOf(s), AnimationsEnabled = Anim.SystemEnabled,
            };
    }

    /// <summary>スタート/タスクバーは「アプリモード」ではなく「Windows モード」の配色に従う。</summary>
    public static bool SystemIsDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("SystemUsesLightTheme") is int v ? v == 0 : true;
        }
        catch { return true; }
    }

    public static Color SystemAccent()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (k?.GetValue("AccentColorMenu") is int abgr)
                return Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
            if (Win32.DwmGetColorizationColor(out uint argb, out _) == 0)
                return Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        }
        catch { }
        return Color.FromRgb(0x00, 0x78, 0xD4);
    }

    public static Color? ParseColor(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        try { return (Color)ColorConverter.ConvertFromString(s.Trim()); } catch { return null; }
    }
}

/// <summary>
/// 設定画面だけが使う Windows の背景効果（Mica）。設定画面は普通のウィンドウ（アクティブになる）なので公式 API で付けられる。
/// GPU が無い PC では Windows が単色で描く。タスクバー・スタートメニュー・メニューは <see cref="SurfacePaint"/> で自分で描く。
/// </summary>
public static class Backdrop
{
    private static readonly bool Is22H2 = Environment.OSVersion.Version.Build >= 22621;
    private static readonly bool IsWin11 = Environment.OSVersion.Version.Build >= 22000;

    public static void ApplyMica(Window w, Theme t)
    {
        var hwnd = new WindowInteropHelper(w).EnsureHandle();
        var src = HwndSource.FromHwnd(hwnd);

        int dark = t.IsDark ? 1 : 0;
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        if (IsWin11)
        {
            int corner = t.WindowCorner;
            Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        }
        if (!Is22H2 || t.IsHighContrast)
        {
            // ハイ コントラストに切り替わったときは、付けていた背景効果を外して単色にする
            if (Is22H2)
            {
                int none = 1 /*DWMSBT_NONE*/;
                Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, ref none, sizeof(int));
                if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = t.SolidColor;
            }
            w.Background = t.SolidBackground;
            return;
        }
        // DWM に描かせるため WPF 側の背景は完全透過にし、クライアント領域全体にフレームを広げる
        w.Background = Brushes.Transparent;
        if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
        var m = new Win32.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        Win32.DwmExtendFrameIntoClientArea(hwnd, ref m);
        int type = Win32.DWMSBT_MAINWINDOW;
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
    }
}
