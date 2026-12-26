using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ModernShell.Core;

namespace ModernShell.UI;

/// <summary>
/// ホバー/押下の背景だけを持つフラットなボタン。
/// WPF 標準 Button のテンプレートは古い見た目なので、Border ベースで自作している。
/// </summary>
public class Tile : Border
{
    public event Action<Tile>? Click;
    public event Action<Tile>? RightClick;
    public event Action<Tile>? MiddleClick;

    private bool _pressed;
    private bool _selected;
    private bool _active;
    private Brush? _restBackground;
    private Brush? _restBorderBrush;
    private SolidColorBrush? _animBg;
    private ScaleTransform? _pressScale;
    public object? Payload { get; set; }
    /// <summary>アクセント塗りボタンか。true のとき、ホバー・押下で背景色を灰色に置き換えず不透明度で反応する。</summary>
    public bool IsAccent { get; set; }

    /// <summary>通常時（非ホバー・非押下）の背景。ホバー解除時に透明へ戻さず、この色へ戻す。</summary>
    public Brush? RestBackground
    {
        get => _restBackground;
        set { _restBackground = value; Refresh(); }
    }

    /// <summary>通常時（非ホバー・非フォーカス）の枠線。ホバー解除時に透明へ戻さず、この枠線へ戻す。</summary>
    public Brush? RestBorderBrush
    {
        get => _restBorderBrush;
        set { _restBorderBrush = value; Refresh(); }
    }

    public Tile()
    {
        CornerRadius = Theme.Current.Corner(6);
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(1);
        BorderBrush = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Arrow;
        SnapsToDevicePixels = true;
    }

    public void PerformClick() => Click?.Invoke(this);

    /// <summary>読み上げ用の見出し（中の文字の前に付けて読む。ウィジェットの名前など）。</summary>
    public string? AccessibleLabel { get; set; }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new TileAutomationPeer(this);

    /// <summary>キーボード選択中（検索結果の先頭など）。</summary>
    public bool IsSelected
    {
        get => _selected;
        set { _selected = value; Refresh(); }
    }

    /// <summary>このボタンが開いたポップアップ（メニュー・詳細）が表示されている間、枠を強調する。</summary>
    /// <summary>ホバー時に背景や輪郭を強調するか。子要素に別の Tile を持つコンテナでは false にする。</summary>
    public bool HoverHighlight { get; set; } = true;

    public bool IsActive
    {
        get => _active;
        set { _active = value; Refresh(); }
    }

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Refresh(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _pressed = false; Refresh(); }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); Refresh(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); Refresh(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressed = true; Refresh();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        bool fire = _pressed && IsMouseOver;
        _pressed = false; Refresh();
        if (fire) Click?.Invoke(this);
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (RightClick != null) { RightClick(this); e.Handled = true; }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Middle && MiddleClick != null) { MiddleClick(this); e.Handled = true; }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Enter or Key.Space) { Click?.Invoke(this); e.Handled = true; }
        else if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
        {
            RightClick?.Invoke(this); e.Handled = true;
        }
    }

    public void Refresh()
    {
        var t = Theme.Current;
        bool hot = (HoverHighlight && (IsMouseOver || IsKeyboardFocused)) || _selected || _active;
        var targetBg = IsAccent ? (_restBackground ?? t.AccentBrush) : _pressed ? t.Pressed : hot ? t.Hover : _restBackground ?? Brushes.Transparent;
        if (IsAccent) Opacity = _pressed ? 0.78 : hot ? 0.88 : 1.0;

        if (_active)
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xC0, t.Accent.R, t.Accent.G, t.Accent.B));
        else if (HoverHighlight && IsKeyboardFocused)
            BorderBrush = t.Stroke;
        else if (HoverHighlight && IsMouseOver && _restBorderBrush == null && !t.IsHighContrast)
            // Fluent Light: ホバー中のタイルに控えめな光の輪郭を添える
            BorderBrush = new SolidColorBrush(t.IsDark ? Color.FromArgb(0x22, 255, 255, 255) : Color.FromArgb(0x18, 0, 0, 0));
        else
            BorderBrush = _restBorderBrush ?? Brushes.Transparent;

        ApplyBackground(targetBg, hot);
        ApplyPressScale();
    }

    private void ApplyBackground(Brush target, bool hot)
    {
        bool animate = IsLoaded && Anim.SystemEnabled && !Anim.LightMode && !Theme.Current.IsHighContrast;
        if (!animate || target is not SolidColorBrush sb)
        {
            _animBg?.BeginAnimation(SolidColorBrush.ColorProperty, null);
            Background = target;
            return;
        }
        var to = sb.Color;
        Color from;
        if (Background is SolidColorBrush cur && cur.Color.A > 0)
        {
            from = cur.Color;
        }
        else
        {
            // 透明からの補間時は、黒ずみや白濁りを防ぐため目標色の RGB (A=0) から始める
            from = Color.FromArgb(0, to.R, to.G, to.B);
        }
        if (to.A == 0 && from.A > 0) to = Color.FromArgb(0, from.R, from.G, from.B);

        if (_animBg == null || !ReferenceEquals(Background, _animBg))
        {
            _animBg = new SolidColorBrush(from);
            Background = _animBg;
        }
        if (from == to) return;
        int ms = _pressed ? 40 : hot ? 90 : 140;
        var anim = new ColorAnimation(from, to, Anim.Fixed(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        _animBg.BeginAnimation(SolidColorBrush.ColorProperty, anim);
    }

    private void ApplyPressScale()
    {
        if (Child is not FrameworkElement el) return;
        // LiveReorder は Tile 自身を、MagnifyEngine は内側の icon を動かすため、Child へのスケールは競合しない
        if (_pressScale == null)
        {
            if (el.RenderTransform != null && !el.RenderTransform.Value.IsIdentity) return;
            _pressScale = new ScaleTransform(1, 1);
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = _pressScale;
        }
        double dim = Math.Max(ActualWidth, ActualHeight);
        double dip = _pressed && dim > 0 ? 1.0 - Math.Clamp(2.8 / dim, 0.015, 0.065) : 1.0;
        if (!IsLoaded || !Anim.SystemEnabled || Anim.LightMode)
        {
            _pressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _pressScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _pressScale.ScaleX = _pressScale.ScaleY = dip;
            return;
        }
        var dur = Anim.Fixed(_pressed ? 70 : 150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _pressScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(dip, dur) { EasingFunction = ease });
        _pressScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(dip, dur) { EasingFunction = ease });
    }
}

public static class UiKit
{
    public static TextBlock Glyph(string glyph, double size = 16, Brush? fg = null) => new()
    {
        Text = glyph,
        FontFamily = Theme.IconFont,
        FontSize = size,
        Foreground = fg ?? Theme.Current.Text,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Label(string text, double size = 13, Brush? fg = null, FontWeight? weight = null) => new()
    {
        Text = text,
        // フォントは置かれたウィンドウから受け継ぐ（タスクバー・スタートは設定のフォント、設定画面はシステムのフォント）
        FontSize = size,
        FontWeight = weight ?? FontWeights.Normal,
        Foreground = fg ?? Theme.Current.Text,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// ポップアップ（ウィジェットの詳細・フォルダーなど）の倍率。設定の「メニューの文字サイズ」÷ 標準の 14px。
    /// 各ポップアップの文字の大きさは、標準の 14px に合わせて書いてある。
    /// </summary>
    public static double PopupScale => Math.Clamp(Settings.Current?.MenuFontSize ?? 14, 10, 20) / 14.0;

    /// <summary>ポップアップの中身を、文字・アイコン・余白ごと <see cref="PopupScale"/> 倍にする。</summary>
    public static void ScalePopup(FrameworkElement content)
    {
        double s = PopupScale;
        content.LayoutTransform = new ScaleTransform(s, s);
    }

    public static Image Icon(ImageSource? src, double size)
    {
        var img = new Image { Source = src, Width = size, Height = size, Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
        // 大きめの絵を縮小して表示するので、なめらかに縮小する（既定の縮小は粗くギザギザになりやすい）
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    /// <summary>Windows ロゴ風の 4 枚タイル（グリフに頼らず描画）。</summary>
    public static FrameworkElement StartLogo(double size, Brush fill)
    {
        var g = new Grid { Width = size, Height = size };
        double gap = Math.Max(1, size / 14), half = (size - gap) / 2;
        for (int i = 0; i < 4; i++)
        {
            g.Children.Add(new Border
            {
                Width = half, Height = half, Background = fill, CornerRadius = new CornerRadius(size / 16),
                HorizontalAlignment = i % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                VerticalAlignment = i < 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom,
            });
        }
        return g;
    }

    public static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static void FadeSlideIn(FrameworkElement el, double fromY, int ms = 160)
    {
        var tt = new TranslateTransform(0, fromY);
        el.RenderTransform = tt;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, Anim.Fixed(ms)) { EasingFunction = ease });
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Anim.Fixed(ms)) { EasingFunction = ease });
    }
}

/// <summary>メニュー項目。Glyph は Segoe Fluent Icons の文字。</summary>
public sealed record MenuItemSpec(string Glyph, string Text, Action Action, bool Danger = false)
{
    public static MenuItemSpec Separator => new("", "-", () => { });
    /// <summary>カテゴリ見出し（クリック不可）。ジャンプリストの「タスク」「最近使ったもの」など。</summary>
    public static MenuItemSpec Header(string text) => new("", text, () => { }) { IsHeader = true };
    public bool IsSeparator => Text == "-";
    public bool IsHeader { get; init; }
    /// <summary>グリフの代わりに表示するアイコン画像（アプリやファイルのアイコン）。</summary>
    public ImageSource? Icon { get; init; }
    /// <summary>この項目を右クリックしたときに出すメニュー（Windows のジャンプリストと同じ）。</summary>
    public Func<IEnumerable<MenuItemSpec>>? SubMenu { get; init; }
    /// <summary>クリックで開く子メニュー（「送る」など）。指定すると Action の代わりに子メニューを開く。</summary>
    public Func<IEnumerable<MenuItemSpec>>? Children { get; init; }
    public bool Enabled { get; init; } = true;
    /// <summary>既定の動作（Windows のメニューで太字の項目）。</summary>
    public bool IsDefault { get; init; }
}

/// <summary>標準 ContextMenu の代わりのモダンなポップアップメニュー。</summary>
public static class Flyout
{
    /// <summary>
    /// ポップアップを開いたボタンを、開いている間だけヒットテスト対象外にする。
    /// （StaysOpen=false のポップアップは外側の押下で閉じるが、その押下がボタンにも届くと閉じた直後に開き直してしまうため）
    /// </summary>
    public static void ToggleGuard(Popup popup, UIElement target)
    {
        if (!popup.IsOpen) return;
        target.IsHitTestVisible = false;
        popup.Closed += (_, _) => target.Dispatcher.BeginInvoke(() => target.IsHitTestVisible = true,
            System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>
    /// メニューを開く。開いている間は呼び出し元のボタンをクリック不可にしておくことで、
    /// ボタンをもう一度押したとき「外側クリックで閉じる」だけが起きて再オープンされない（開閉トグルになる）。
    /// </summary>
    /// <param name="taskbarLook">タスクバーと同じ背景にする（タスクバーのポップアップの中から開くとき。バーのウィンドウから直接開くときは自動でそうなる）。</param>
    public static Popup Show(UIElement target, IEnumerable<MenuItemSpec> items, PlacementMode placement = PlacementMode.MousePoint, bool taskbarLook = false) =>
        Show(target, items, placement, parent: null, taskbarLook);

    private static Popup Show(UIElement target, IEnumerable<MenuItemSpec> items, PlacementMode placement, Popup? parent, bool taskbarLook = false)
    {
        var t = Theme.Current;
        var panel = new StackPanel { Margin = new Thickness(4) };
        var popup = FluentSurface.Create(panel, target, placement);
        popup.Tag = parent;
        // タスクバーから開いたメニュー（スタートボタン・アプリ・空いている場所の右クリック、そのサブメニュー）は
        // タスクバーと同じ背景にする。スタートメニューなどから開いたものはこれまでどおり
        if (parent != null ? FluentSurface.HasTaskbarLook(parent) : taskbarLook || Window.GetWindow(target) is BarSurface)
            FluentSurface.UseTaskbarLook(popup);

        foreach (var spec in items)
        {
            if (spec.IsSeparator)
            {
                panel.Children.Add(new Border { Height = 1, Background = t.Stroke, Margin = new Thickness(-4, 3, -4, 3) });
                continue;
            }
            if (spec.IsHeader)
            {
                var h = UiKit.Label(spec.Text, Math.Max(10, (Settings.Current?.MenuFontSize ?? 14) - 2), t.TextSecondary, FontWeights.SemiBold);
                h.Margin = new Thickness(12, 8, 12, 4);
                panel.Children.Add(h);
                continue;
            }
            // 文字サイズは設定の「メニューの文字サイズ」（1 段目もサブメニューも同じ）。行の高さもそれに合わせる
            double fs = Math.Clamp(Settings.Current?.MenuFontSize ?? 14, 10, 20);
            double pad = Math.Round(fs * 0.45);
            var fg = spec.Danger ? t.DangerBrush : null;
            var row = new Grid { Margin = new Thickness(fs - 2, pad, fs + 6, pad) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fs * 2) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement g = spec.Icon != null ? UiKit.Icon(spec.Icon, fs + 2) : UiKit.Glyph(spec.Glyph, fs, fg);
            g.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(g);
            var l = UiKit.Label(spec.Text, fs, fg, spec.IsDefault ? FontWeights.SemiBold : FontWeights.Normal);
            Grid.SetColumn(l, 1);
            row.Children.Add(l);
            if (spec.Children != null)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var chevron = UiKit.Glyph("\uE76C", 10, t.TextSecondary);
                chevron.HorizontalAlignment = HorizontalAlignment.Right;
                chevron.Margin = new Thickness(16, 0, 0, 0);
                Grid.SetColumn(chevron, 2);
                row.Children.Add(chevron);
            }
            var tile = new Tile { Child = row, MinWidth = 220, Margin = new Thickness(0, 1, 0, 1), IsEnabled = spec.Enabled, Opacity = spec.Enabled ? 1 : 0.4 };
            var action = spec.Action;
            if (spec.Children is { } children)
            {
                tile.Click += x =>
                {
                    popup.StaysOpen = true;
                    var child = Show(x, children(), PlacementMode.Right, popup);
                    child.Closed += (_, _) => { if (popup.IsOpen) popup.StaysOpen = false; };
                };
            }
            else tile.Click += _ =>
            {
                // 選んだら、子メニューから親メニューまで全部閉じる
                for (var p = popup; p != null; p = p.Tag as Popup) p.IsOpen = false;
                action();
            };
            if (spec.SubMenu is { } sub)
            {
                // 右クリックでサブメニュー。開いている間は親メニューが閉じないよう固定する
                tile.RightClick += x =>
                {
                    popup.StaysOpen = true;
                    var child = Show(x, sub(), PlacementMode.MousePoint, popup);
                    child.Closed += (_, _) => { if (popup.IsOpen) popup.StaysOpen = false; };
                };
            }
            panel.Children.Add(tile);
        }

        bool animate = Settings.Current?.AnimateMenus != false;
        // バーから画面の内側へ向かって出る（Top = 下のバー、Right = 左のバー など）
        bool fromBar = placement is PlacementMode.Top or PlacementMode.Bottom or PlacementMode.Left or PlacementMode.Right;
        if (animate && fromBar)
            FluentSurface.SlideIn(popup, placement switch
            {
                PlacementMode.Top => TaskbarEdge.Bottom,
                PlacementMode.Bottom => TaskbarEdge.Top,
                PlacementMode.Right => TaskbarEdge.Left,
                _ => TaskbarEdge.Right,
            });
        popup.IsOpen = true;
        ToggleGuard(popup, target);
        if (animate && !fromBar) FluentSurface.AnimateOpen(panel, 0);
        if (panel.Children.Count > 0 && panel.Children[0] is Tile first) first.Focus();
        return popup;
    }
}
