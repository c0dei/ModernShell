using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ModernShell.Core;

namespace ModernShell.UI;

internal static class VolumeGlyph
{
    /// <summary>音量に合わせたスピーカーのアイコン（Segoe Fluent Icons）。</summary>
    public static string For(int volume, bool muted) =>
        muted ? "" : volume <= 0 ? "" : volume < 34 ? "" : volume < 67 ? "" : "";
}

/// <summary>バーの音量のカード: スピーカーのアイコンと音量表示（8 種の表示形式）。ホイールで音量を変え、クリックで詳細（出力デバイス・アプリごとの音量）。</summary>
public sealed class VolumeBarWidget : BarWidget
{
    public override string Id => "volume";
    private VolumeStyle _style;
    private TextBlock? _icon, _label;
    private Border? _fill, _thumb;
    private Ring? _ring;
    private Border[]? _eqBars;
    private const double BarLen = 22, BarThick = 6, SliderW = 36, UnderlineW = 38, TileW = 64;
    private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x75));

    protected override FrameworkElement BuildContent()
    {
        _style = Vertical ? VolumeStyle.VerticalBar : (Settings.Current ?? new Settings()).VolumeWidgetStyle;
        FrameworkElement content = _style switch
        {
            VolumeStyle.IconNumber => BuildIconNumber(),
            VolumeStyle.HorizontalSlider => BuildHorizontalSlider(),
            VolumeStyle.Ring => BuildRing(),
            VolumeStyle.Underline => BuildUnderline(),
            VolumeStyle.Equalizer => BuildEqualizer(),
            VolumeStyle.Tile => BuildTile(),
            VolumeStyle.IconOnly => BuildIconOnly(),
            _ => BuildVerticalBar(),
        };

        content.Loaded += (_, _) => { if (Card != null) { Card.MouseWheel -= OnWheel; Card.MouseWheel += OnWheel; } Apply(); };
        if (Vertical) return content;
        if (_style is not (VolumeStyle.Tile or VolumeStyle.Underline or VolumeStyle.IconOnly) && content is FrameworkElement fe)
            fe.Margin = new Thickness(10, 0, 10, 0);
        PadOverride = new Thickness(0);
        return Frame(content);
    }

    private FrameworkElement BuildVerticalBar()
    {
        _icon = UiKit.Glyph("", Vertical ? 14 : 16, T.Text);
        _fill = new Border
        {
            CornerRadius = new CornerRadius(BarThick / 2), Background = T.AccentBrush,
            VerticalAlignment = Vertical ? VerticalAlignment.Stretch : VerticalAlignment.Bottom,
            HorizontalAlignment = Vertical ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
        };
        var bar = new Border
        {
            CornerRadius = new CornerRadius(BarThick / 2), Background = Track, Child = _fill,
            Width = Vertical ? 20 : BarThick, Height = Vertical ? BarThick : BarLen,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        var row = new StackPanel
        {
            Orientation = Vertical ? Orientation.Vertical : Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        bar.Margin = Vertical ? new Thickness(0, 4, 0, 0) : new Thickness(6, 0, 0, 0);
        row.Children.Add(_icon);
        row.Children.Add(bar);
        return row;
    }

    private FrameworkElement BuildIconNumber()
    {
        _icon = UiKit.Glyph("", 15, T.Text);
        _label = UiKit.Label("0", 12.5, T.Text, FontWeights.SemiBold);
        System.Windows.Documents.Typography.SetNumeralAlignment(_label, FontNumeralAlignment.Tabular);
        _label.Margin = new Thickness(6, 0, 0, 0);
        _label.VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(_icon);
        row.Children.Add(_label);
        return row;
    }

    private FrameworkElement BuildHorizontalSlider()
    {
        _icon = UiKit.Glyph("", 15, T.Text);
        _fill = new Border { Height = 4, Width = 0, CornerRadius = new CornerRadius(2), Background = T.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) };
        _thumb = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = T.AccentBrush, BorderBrush = T.SolidBackground, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var g = new Grid { Width = SliderW + 10, Height = 14, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(new Border { Height = 4, Margin = new Thickness(5, 0, 5, 0), CornerRadius = new CornerRadius(2), Background = Track, VerticalAlignment = VerticalAlignment.Center });
        g.Children.Add(_fill);
        g.Children.Add(_thumb);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(_icon);
        row.Children.Add(g);
        return row;
    }

    private FrameworkElement BuildRing()
    {
        _ring = new Ring(28, 3, T.AccentBrush, Track, T.Text, 9);
        return _ring;
    }

    private FrameworkElement BuildUnderline()
    {
        _icon = UiKit.Glyph("", 14, T.Text);
        _label = UiKit.Label("0", 12, T.Text, FontWeights.SemiBold);
        System.Windows.Documents.Typography.SetNumeralAlignment(_label, FontNumeralAlignment.Tabular);
        _label.Margin = new Thickness(5, 0, 0, 0);
        _label.VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(_icon);
        row.Children.Add(_label);

        _fill = new Border { Height = 3, Width = 0, CornerRadius = new CornerRadius(1.5), Background = T.AccentBrush, HorizontalAlignment = HorizontalAlignment.Left };
        var barBg = new Border { Height = 3, Width = UnderlineW, CornerRadius = new CornerRadius(1.5), Background = Track, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 6, 3), Child = _fill };

        var g = new Grid { MinWidth = 48, VerticalAlignment = VerticalAlignment.Stretch };
        g.Children.Add(row);
        g.Children.Add(barBg);
        return g;
    }

    private FrameworkElement BuildEqualizer()
    {
        _icon = UiKit.Glyph("", 15, T.Text);
        var bars = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0) };
        double[] heights = { 7, 11, 15, 19 };
        _eqBars = new Border[4];
        for (int i = 0; i < 4; i++)
        {
            _eqBars[i] = new Border
            {
                Width = 3.5, Height = heights[i], CornerRadius = new CornerRadius(1.5),
                Background = Track, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(i == 0 ? 0 : 2.5, 0, 0, 0),
            };
            bars.Children.Add(_eqBars[i]);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(_icon);
        row.Children.Add(bars);
        return row;
    }

    private FrameworkElement BuildTile()
    {
        var accent = (T.AccentBrush as SolidColorBrush)?.Color ?? Color.FromRgb(0x60, 0xCD, 0xFF);
        _fill = new Border
        {
            Width = 0, HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromArgb(0x45, accent.R, accent.G, accent.B)),
        };
        _icon = UiKit.Glyph("", 14, T.Text);
        _label = UiKit.Label("0%", 11.5, T.Text, FontWeights.SemiBold);
        System.Windows.Documents.Typography.SetNumeralAlignment(_label, FontNumeralAlignment.Tabular);
        _label.Margin = new Thickness(5, 0, 0, 0);
        _label.VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_icon);
        row.Children.Add(_label);

        var g = new Grid { Width = TileW, VerticalAlignment = VerticalAlignment.Stretch, ClipToBounds = true };
        g.Children.Add(_fill);
        g.Children.Add(row);
        return g;
    }

    private FrameworkElement BuildIconOnly()
    {
        _icon = UiKit.Glyph("", 16, T.Text);
        var box = new Grid { Width = 36, VerticalAlignment = VerticalAlignment.Stretch };
        box.Children.Add(_icon);
        return box;
    }

    private void OnWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        int step = Math.Sign(e.Delta) * 2;
        if (step == 0) return;
        if (AudioControl.GetMuted()) AudioControl.SetMuted(false);
        AudioControl.SetVolume(AudioControl.GetVolume() + step);
        Apply();
        e.Handled = true;
    }

    public override void Tick(int count) => Apply();

    private void Apply()
    {
        bool avail = AudioControl.Available;
        SetVisible(true);
        int v = avail ? AudioControl.GetVolume() : 0;
        bool m = avail && AudioControl.GetMuted();
        bool muteOrOff = m || !avail;
        int shown = muteOrOff ? 0 : v;

        if (_icon != null)
        {
            _icon.Text = avail ? VolumeGlyph.For(v, m) : "";
            _icon.Foreground = muteOrOff ? MutedBrush : T.Text;
        }
        if (_label != null)
        {
            _label.Text = _style switch
            {
                VolumeStyle.IconNumber => muteOrOff ? "MUTE" : $"{v}",
                VolumeStyle.Tile => muteOrOff ? "MUTE" : $"{v}%",
                _ => $"{shown}",
            };
            _label.Foreground = muteOrOff ? MutedBrush : T.Text;
        }
        if (_ring != null)
        {
            _ring.Set(shown, muteOrOff ? "×" : $"{v}");
            _ring.SetColor(muteOrOff ? MutedBrush : T.AccentBrush);
        }
        if (_eqBars != null)
        {
            for (int i = 0; i < _eqBars.Length; i++)
            {
                bool on = !muteOrOff && v >= (i + 1) * 20 - 10;
                _eqBars[i].Background = on ? T.AccentBrush : Track;
            }
        }
        if (_fill != null)
        {
            switch (_style)
            {
                case VolumeStyle.VerticalBar:
                    double len = (Vertical ? 20 : BarLen) * shown / 100.0;
                    if (Vertical) _fill.Width = len; else _fill.Height = len;
                    _fill.Opacity = len <= 0 ? 0 : 1;
                    break;
                case VolumeStyle.HorizontalSlider:
                    double fw = SliderW * shown / 100.0;
                    _fill.Width = fw;
                    if (_thumb != null)
                    {
                        _thumb.Visibility = muteOrOff ? Visibility.Collapsed : Visibility.Visible;
                        _thumb.Margin = new Thickness(fw, 0, 0, 0);
                    }
                    break;
                case VolumeStyle.Underline:
                    _fill.Width = UnderlineW * shown / 100.0;
                    break;
                case VolumeStyle.Tile:
                    _fill.Width = TileW * shown / 100.0;
                    break;
            }
        }
        if (Card != null) Card.ToolTip = m ? L.T("ミュート中") : L.F("音量: {0}%", v);
    }

    public override FrameworkElement? BuildDetailsView() => new VolumeDetailsView();

    public override IEnumerable<MenuItemSpec> ExtraMenu() => new[]
    {
        WidgetSettingsMenu.Choice("", L.T("表示の形"), (Settings.Current ?? new Settings()).VolumeWidgetStyle, new[]
        {
            (VolumeStyle.VerticalBar, L.T("縦バー（標準）")),
            (VolumeStyle.IconNumber, L.T("スピーカー + 数値")),
            (VolumeStyle.HorizontalSlider, L.T("横ミニスライダー")),
            (VolumeStyle.Ring, L.T("リング")),
            (VolumeStyle.Underline, L.T("下線バー")),
            (VolumeStyle.Equalizer, L.T("イコライザー")),
            (VolumeStyle.Tile, L.T("塗りつぶしタイル")),
            (VolumeStyle.IconOnly, L.T("アイコンのみ")),
        }, (c, v) => c.VolumeWidgetStyle = v),
        MenuItemSpec.Separator,
        new MenuItemSpec(AudioControl.GetMuted() ? "" : "", AudioControl.GetMuted() ? L.T("ミュートを解除") : L.T("ミュート"), () => { AudioControl.SetMuted(!AudioControl.GetMuted()); Apply(); }),
        new MenuItemSpec("", L.T("サウンドの設定"), () => Launcher.Open("ms-settings:sound")),
        new MenuItemSpec("", L.T("音量ミキサー"), () => Launcher.Open("ms-settings:apps-volume")),
    };
}

// ---------------------------------------------------------------------------

/// <summary>音量のポップアップ: 出力デバイス（切り替え可）・全体の音量・アプリごとの音量。</summary>
internal sealed class VolumeDetailsView : Border
{
    private readonly Theme _t = Theme.Current;
    private readonly TextBlock _devName, _devSub, _masterGlyph, _masterValue;
    // 全体の画面と、出力デバイスを選ぶ子画面。横にスライドして切り替える（ポップアップの高さは変えない）
    private const double ViewWidth = 380;
    private readonly Grid _pages = new() { ClipToBounds = true };
    private readonly StackPanel _main = new() { Margin = new Thickness(14, 12, 14, 10), RenderTransform = new TranslateTransform() };
    private readonly DockPanel _devicePage = new() { Margin = new Thickness(14, 12, 14, 10), Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform(ViewWidth, 0) };
    private readonly StackPanel _devList = new();
    private bool _devicesShown;
    private readonly FluentSlider _master;
    private readonly StackPanel _apps = new();
    private readonly TextBlock _appsHeader;
    private readonly List<AppRow> _rows = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string _appsSig = "\0";

    private sealed record AppRow(uint Pid, FluentSlider Slider, TextBlock Value, FrameworkElement Icon, Border MuteBadge)
    {
        public bool Muted { get; private set; }
        public int Volume { get; set; }
        public void Show(int volume, bool muted)
        {
            Volume = volume; Muted = muted;
            MuteBadge.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
            Icon.Opacity = Value.Opacity = Slider.Opacity = muted ? 0.45 : 1;
        }
    }

    public VolumeDetailsView()
    {
        Width = ViewWidth;
        System.Windows.Documents.TextElement.SetForeground(this, _t.Text);
        var body = _main;
        _pages.Children.Add(_main);
        _pages.Children.Add(_devicePage);
        Child = _pages;

        body.Children.Add(PopupKit.Header(L.T("音量"), margin: new Thickness(4, 2, 4, 8)));

        // 出力デバイス（押すと一覧が開く）
        var dg = new Grid();
        dg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dg.Children.Add(PopupKit.AccentIconBox("", 40, 17, 10));
        _devName = UiKit.Label("", 15, _t.Text, FontWeights.SemiBold);
        _devSub = UiKit.Label("", 12, _t.TextSecondary);
        var names = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(_devName);
        names.Children.Add(_devSub);
        Grid.SetColumn(names, 1);
        dg.Children.Add(names);
        var toDevices = UiKit.Glyph("", 12, _t.TextSecondary);
        Grid.SetColumn(toDevices, 2);
        dg.Children.Add(toDevices);
        var devTile = PopupKit.CardTile(dg, () => ShowDevices(true), new Thickness(12), 10);
        body.Children.Add(devTile);
        BuildDevicePage();

        // 全体の音量
        var mg = new Grid();
        mg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        var muteTile = new Tile { Padding = new Thickness(8), Width = 40, Height = 40 };
        _masterGlyph = UiKit.Glyph("", 20, _t.Text);
        muteTile.Child = _masterGlyph;
        muteTile.Click += _ => { AudioControl.SetMuted(!AudioControl.GetMuted()); Refresh(); };
        mg.Children.Add(muteTile);
        _master = new FluentSlider(0, 100, 0) { Width = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(8, 0, 8, 0) };
        _master.ValueChanged += v =>
        {
            if (AudioControl.GetMuted()) AudioControl.SetMuted(false);
            AudioControl.SetVolume((int)v);
            ShowMaster((int)v, false);
        };
        Grid.SetColumn(_master, 1);
        mg.Children.Add(_master);
        _masterValue = UiKit.Label("0", 22, _t.Text, FontWeights.SemiBold);
        System.Windows.Documents.Typography.SetNumeralAlignment(_masterValue, FontNumeralAlignment.Tabular);
        _masterValue.TextTrimming = TextTrimming.None;
        _masterValue.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(_masterValue, 2);
        mg.Children.Add(_masterValue);
        var masterCard = PopupKit.Card(mg, new Thickness(10, 8, 12, 8), 10);
        masterCard.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(masterCard);

        // アプリごと
        _appsHeader = UiKit.Label(L.T("アプリごとの音量"), 13, _t.TextSecondary, FontWeights.SemiBold);
        body.Children.Add(Pad(_appsHeader, new Thickness(4, 14, 4, 6)));
        body.Children.Add(_apps);

        body.Children.Add(PopupKit.FooterLink("", L.T("サウンドの設定を開く"), () => Launcher.Open("ms-settings:sound")));

        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { Refresh(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        Refresh();
    }

    private static FrameworkElement Pad(FrameworkElement el, Thickness m) { el.Margin = m; return el; }

    private void ShowMaster(int v, bool muted)
    {
        _masterGlyph.Text = VolumeGlyph.For(v, muted);
        _masterValue.Text = v.ToString();
        _masterValue.Opacity = muted ? 0.5 : 1;
    }

    private void Refresh()
    {
        int v = AudioControl.GetVolume();
        bool m = AudioControl.GetMuted();
        if (!_master.IsMouseCaptured) _master.SetValue(v);
        ShowMaster(v, m);
        string name = AudioControl.DefaultName(out var sub);
        _devName.Text = name == "" ? L.T("出力デバイスがありません") : name;
        _devSub.Text = (sub == "" ? "" : sub + " ・ ") + L.T("出力デバイス");
        RefreshApps();
    }

    private void RefreshApps()
    {
        var apps = AudioControl.Apps();
        string sig = string.Join(",", apps.Select(a => a.Pid));
        if (sig != _appsSig)
        {
            _appsSig = sig;
            _rows.Clear();
            _apps.Children.Clear();
            foreach (var a in apps) _apps.Children.Add(MakeRow(a));
            _appsHeader.Visibility = apps.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            return;
        }
        foreach (var a in apps)
        {
            var r = _rows.FirstOrDefault(x => x.Pid == a.Pid);
            if (r == null) continue;
            if (!r.Slider.IsMouseCaptured) r.Slider.SetValue(a.Volume);
            r.Value.Text = a.Volume.ToString();
            r.Show(a.Volume, a.Muted);
        }
    }

    private FrameworkElement MakeRow(AudioApp a)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

        FrameworkElement icon;
        ImageSource? src = null;
        try { if (a.ExePath != null) src = IconHelper.Get(a.ExePath, 48); } catch { }
        icon = src != null
            ? UiKit.Icon(src, 28)
            : new Border { Width = 28, Height = 28, CornerRadius = _t.Corner(6), Background = _t.ControlFill, BorderBrush = _t.ControlBorder, BorderThickness = new Thickness(1), Child = UiKit.Glyph("", 14, _t.TextSecondary) };
        var muteBadge = new Border
        {
            Width = 15, Height = 15, CornerRadius = new CornerRadius(7.5),
            Background = _t.SolidBackground, BorderBrush = _t.ControlBorder, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -2, -2), Visibility = Visibility.Collapsed,
            Child = UiKit.Glyph("", 8, _t.TextSecondary),
        };
        var iconWrap = new Grid { Width = 30, Height = 30, Children = { icon, muteBadge } };
        var iconTile = new Tile
        {
            Width = 38, Height = 38, CornerRadius = _t.Corner(8), Margin = new Thickness(2, 0, 8, 0),
            Child = iconWrap, ToolTip = L.T("ミュート"),
        };
        g.Children.Add(iconTile);

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(UiKit.Label(a.Name, 14, _t.Text, FontWeights.SemiBold));
        names.Children.Add(UiKit.Label(a.Active ? L.T("再生中") : L.T("停止中"), 12, _t.TextSecondary));
        Grid.SetColumn(names, 1);
        g.Children.Add(names);

        var slider = new FluentSlider(0, 100, a.Volume) { Width = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(6, 0, 6, 0) };
        var val = UiKit.Label(a.Volume.ToString(), 14, _t.TextSecondary);
        System.Windows.Documents.Typography.SetNumeralAlignment(val, FontNumeralAlignment.Tabular);
        val.TextTrimming = TextTrimming.None;
        val.HorizontalAlignment = HorizontalAlignment.Right;
        uint pid = a.Pid;
        var row = new AppRow(pid, slider, val, icon, muteBadge);
        iconTile.Click += _ =>
        {
            AudioControl.SetAppMuted(pid, !row.Muted);
            row.Show(row.Volume, !row.Muted);
        };
        slider.ValueChanged += v =>
        {
            if (row.Muted) AudioControl.SetAppMuted(pid, false);
            AudioControl.SetAppVolume(pid, (int)v);
            val.Text = ((int)v).ToString();
            row.Show((int)v, false);
        };
        Grid.SetColumn(slider, 2);
        g.Children.Add(slider);
        Grid.SetColumn(val, 3);
        g.Children.Add(val);
        row.Show(a.Volume, a.Muted);
        _rows.Add(row);
        return g;
    }

    private void BuildDevicePage()
    {
        var back = new Tile { Width = 32, Height = 32, Child = UiKit.Glyph("", 14, _t.Text), ToolTip = L.T("戻る") };
        back.Click += _ => ShowDevices(false);
        var title = UiKit.Label(L.T("出力デバイス"), 13, _t.TextSecondary, FontWeights.SemiBold);
        title.Margin = new Thickness(8, 0, 0, 0);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(back, Dock.Left);
        header.Children.Add(back);
        header.Children.Add(title);
        DockPanel.SetDock(header, Dock.Top);
        _devicePage.Children.Add(header);
        _devicePage.Children.Add(new ScrollViewer
        {
            Content = _devList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
        });
    }

    private void FillDevices()
    {
        _devList.Children.Clear();
        foreach (var d in AudioControl.Devices())
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (d.IsDefault) row.Children.Add(UiKit.Glyph("", 13, _t.AccentBrush));
            var label = UiKit.Label(d.Name + (d.Sub == "" ? "" : " (" + d.Sub + ")"), 13);
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            var tile = new Tile { Padding = new Thickness(10, 10, 10, 10), Child = row, Margin = new Thickness(0, 1, 0, 1), ToolTip = label.Text };
            var id = d.Id;
            tile.Click += _ =>
            {
                AudioControl.SetDefault(id);
                _appsSig = "\0";
                Refresh();
                ShowDevices(false);
            };
            _devList.Children.Add(tile);
        }
    }

    /// <summary>出力デバイスの子画面を、右から滑り込ませる／戻す。子画面の間は高さを固定し、一覧が長いときは中をスクロールする。</summary>
    private void ShowDevices(bool show)
    {
        if (show)
        {
            FillDevices();
            _pages.Height = _pages.ActualHeight;
        }
        _devicesShown = show;
        _main.Visibility = _devicePage.Visibility = Visibility.Visible;
        Slide(_main, show ? -ViewWidth : 0);
        Slide(_devicePage, show ? 0 : ViewWidth, () =>
        {
            if (_devicesShown) _main.Visibility = Visibility.Hidden;
            else
            {
                _devicePage.Visibility = Visibility.Collapsed;
                _pages.Height = double.NaN;
            }
        });
    }

    private static void Slide(FrameworkElement page, double to, Action? done = null)
    {
        var move = (TranslateTransform)page.RenderTransform;
        double from = move.X;
        move.BeginAnimation(TranslateTransform.XProperty, null);
        move.X = to;
        if (Settings.Current?.AnimateMenus == false) { done?.Invoke(); return; }
        var a = new DoubleAnimation(from, to, Anim.Ms(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        if (done != null) a.Completed += (_, _) => done();
        move.BeginAnimation(TranslateTransform.XProperty, a);
    }
}

/// <summary>
/// マイクのミュート状態ウィジェット。クリックで既定の録音デバイスをミュート／解除する。
/// </summary>
public sealed class MicBarWidget : BarWidget
{
    public override string Id => "mic";
    private const string GlyphMic = "\uE720";
    private static readonly Brush MutedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x5E)));
    private TextBlock? _glyph;
    private System.Windows.Shapes.Line? _slash;

    private static Brush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    protected override FrameworkElement BuildContent()
    {
        double sz = Vertical ? 16 : 18;
        _glyph = UiKit.Glyph(GlyphMic, sz, T.Text);
        _slash = new System.Windows.Shapes.Line
        {
            X1 = 2, Y1 = 2, X2 = sz - 2, Y2 = sz - 2,
            Stroke = MutedBrush, StrokeThickness = 1.8,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = sz, Height = sz, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        };
        var g = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        g.Children.Add(_glyph);
        g.Children.Add(_slash);

        Refresh();
        if (Vertical) return g;
        g.Margin = new Thickness(10, 0, 10, 0);
        PadOverride = new Thickness(0);
        return Frame(g);
    }

    public override void Tick(int count) => Refresh();

    private void Refresh()
    {
        if (_glyph == null || _slash == null) return;
        bool avail = AudioControl.MicAvailable;
        bool muted = avail && AudioControl.GetMicMuted();
        _glyph.Foreground = muted ? MutedBrush : T.Text;
        _glyph.Opacity = avail ? (muted ? 0.85 : 1.0) : 0.4;
        _slash.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
        if (Card != null)
        {
            string name = AudioControl.DefaultMicName();
            string state = !avail ? L.T("マイクなし") : muted ? L.T("ミュート中") : L.T("オン");
            Card.ToolTip = (name.Length > 0 ? name + "\n" : "") + L.F("マイク: {0}（クリックで切り替え）", state);
        }
    }

    public override bool OnClick()
    {
        if (!AudioControl.MicAvailable) return true;
        AudioControl.SetMicMuted(!AudioControl.GetMicMuted());
        Refresh();
        return true;
    }

    public override IEnumerable<MenuItemSpec> ExtraMenu() => new[]
    {
        new MenuItemSpec(GlyphMic, AudioControl.GetMicMuted() ? L.T("ミュートを解除") : L.T("ミュート"), () => { OnClick(); }),
        new MenuItemSpec("\uE767", L.T("サウンドの設定"), () => Launcher.Open("ms-settings:sound")),
    };
}
