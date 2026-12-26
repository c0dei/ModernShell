using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ModernShell.Core;

namespace ModernShell.UI;

/// <summary>
/// クイック設定のウィジェット: ネットワーク（Wi-Fi / 有線 / 機内モード）・Bluetooth（つながっているとき）・音量を 1 つのカードにまとめる。
/// オンにすると、バー標準のクイック設定のボタンの代わりになる。クリックで Windows のクイック設定（Win+A）、ホイールで音量。
/// </summary>
public sealed class QuickSettingsBarWidget : BarWidget
{
    public override string Id => "quicksettings";

    // Segoe Fluent Icons
    private const string GlyphWifi = "", GlyphWired = "", GlyphAirplane = "", GlyphBluetooth = "", GlyphMuted = "";
    private static readonly Brush Warn = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x5E)));

    private TextBlock? _bt, _net, _vol;
    private Line? _slash;
    private Border? _fill;
    private bool _busy;
    private string _netName = "";
    private const double BarLen = 22, BarThick = 6;

    private static Brush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    protected override FrameworkElement BuildContent()
    {
        double size = Vertical ? 15 : 17;
        _bt = UiKit.Glyph(GlyphBluetooth, size, T.Text);
        _bt.Visibility = Visibility.Collapsed;
        _net = UiKit.Glyph(GlyphWifi, size, T.Text);
        // つながっていないときは、アイコンに赤い斜線を重ねる
        _slash = new Line { X1 = 1, Y1 = 1, X2 = size - 1, Y2 = size - 1, Stroke = Warn, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Visibility = Visibility.Collapsed, Width = size, Height = size, IsHitTestVisible = false };
        var netGrid = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        netGrid.Children.Add(_net);
        netGrid.Children.Add(_slash);
        _vol = UiKit.Glyph(VolumeGlyph.For(50, false), size, T.Text);

        // 音量バー: 細い丸みのあるトラックを、下から（縦のバーでは左から）アクセント色で満たす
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

        var row = new StackPanel { Orientation = Vertical ? Orientation.Vertical : Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        Thickness gap = Vertical ? new Thickness(0, 5, 0, 0) : new Thickness(10, 0, 0, 0);
        // Bluetooth が非表示のときは余白ごと畳まれるよう、右/下にマージンを持たせる（Wi-Fi 側に左マージンを付けると非表示時に右へずれる）
        _bt.Margin = Vertical ? new Thickness(0, 0, 0, 5) : new Thickness(0, 0, 10, 0);
        netGrid.Margin = new Thickness(0);
        _vol.Margin = gap;
        bar.Margin = Vertical ? new Thickness(0, 5, 0, 0) : new Thickness(8, 0, 0, 0);
        row.Children.Add(_bt);
        row.Children.Add(netGrid);
        row.Children.Add(_vol);
        row.Children.Add(bar);

        row.Loaded += (_, _) =>
        {
            NetworkControl.Hook(); NetworkControl.Changed += OnOsEvent;
            if (Card != null) { Card.MouseWheel -= OnWheel; Card.MouseWheel += OnWheel; }
            _ = RefreshAsync();
        };
        row.Unloaded += (_, _) => NetworkControl.Changed -= OnOsEvent;

        ApplyVolume();
        if (Vertical) return row;
        row.Margin = new Thickness(12, 0, 12, 0);
        PadOverride = new Thickness(0);
        return Frame(row);
    }

    private void OnOsEvent()
    {
        try { Application.Current?.Dispatcher.BeginInvoke(new Action(() => _ = RefreshAsync())); } catch { }
    }

    public override void Tick(int count)
    {
        ApplyVolume();
        if (count % 4 == 0) _ = RefreshAsync();
    }

    private async System.Threading.Tasks.Task RefreshAsync()
    {
        if (_busy || _net == null || _slash == null || _bt == null) return;
        _busy = true;
        try
        {
            var s = await NetworkControl.GetStatusAsync();
            bool airplane = await RadioControl.AirplaneAsync();
            bool bt = !airplane && await RadioControl.BluetoothConnectedAsync();
            ApplyNetwork(s, airplane, bt);
        }
        catch (Exception ex) { Log.Error("quick settings widget", ex); }
        finally { _busy = false; }
    }

    private void ApplyNetwork(NetStatus s, bool airplane, bool bluetooth)
    {
        if (_net == null || _slash == null || _bt == null) return;
        _bt.Visibility = bluetooth ? Visibility.Visible : Visibility.Collapsed;
        bool slash = false;
        double opacity = 1;
        string glyph;
        if (airplane) { glyph = GlyphAirplane; _netName = L.T("機内モード"); }
        else if (s.Connected && s.Wired) { glyph = GlyphWired; _netName = s.Name; }
        else if (s.Connected) { glyph = GlyphWifi; _netName = s.Name; opacity = s.Bars <= 1 ? 0.45 : 1; } // 電波が弱いときは薄く
        else
        {
            // つながっていない: Wi-Fi の無い PC（有線のみ）は有線のアイコン、あるときは Wi-Fi のアイコンに斜線
            glyph = s.HasWifi ? GlyphWifi : GlyphWired;
            slash = true;
            opacity = 0.6;
            _netName = s.HasWifi && !s.RadioOn ? L.T("Wi-Fi オフ") : L.T("未接続");
        }
        _net.Text = glyph;
        _net.Opacity = opacity;
        _slash.Visibility = slash ? Visibility.Visible : Visibility.Collapsed;
        UpdateTip();
    }

    private void OnWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        int step = Math.Sign(e.Delta) * 2;
        if (step == 0) return;
        if (AudioControl.GetMuted()) AudioControl.SetMuted(false);
        AudioControl.SetVolume(AudioControl.GetVolume() + step);
        ApplyVolume();
        e.Handled = true;
    }

    private void ApplyVolume()
    {
        if (_vol == null || _fill == null) return;
        bool avail = AudioControl.Available;
        int v = avail ? AudioControl.GetVolume() : 0;
        bool m = avail && AudioControl.GetMuted();
        _vol.Text = avail ? VolumeGlyph.For(v, m) : GlyphMuted;
        double len = (Vertical ? 20 : BarLen) * (m || !avail ? 0 : v) / 100.0;
        if (Vertical) _fill.Width = len; else _fill.Height = len;
        _fill.Opacity = len <= 0 ? 0 : 1;
        UpdateTip();
    }

    private void UpdateTip()
    {
        if (Card == null) return;
        bool m = AudioControl.Available && AudioControl.GetMuted();
        string vol = m ? L.T("ミュート中") : L.F("音量: {0}%", AudioControl.Available ? AudioControl.GetVolume() : 0);
        Card.ToolTip = L.T("クイック設定 (Win+A)") + (_netName.Length > 0 ? "\n" + _netName : "") + "\n" + vol;
    }

    private static ClickOpens Opens => (Settings.Current ?? new Settings()).QuickSettingsWidgetOpens;

    public override bool OpensSystemPanel => Opens == ClickOpens.Windows;

    public override bool OnClick()
    {
        if (Opens != ClickOpens.Windows) return false;
        // タスクバーを先に前面にしてから Win+A を送る（管理者として動くアプリが前面だと、キー操作が届かないため）
        if (Outer != null) TaskbarController.TakeForeground(Outer);
        SystemActions.QuickSettings();
        return true;
    }

    public override FrameworkElement? BuildDetailsView() => Opens == ClickOpens.App ? new QuickSettingsDetailsView(ApplyVolume) : null;

    public override IEnumerable<MenuItemSpec> ExtraMenu() => new[]
    {
        new MenuItemSpec("\uE713", L.T("クリックしたとき"), () => { })
        {
            Children = () => new[]
            {
                new MenuItemSpec(Opens == ClickOpens.Windows ? "\uE73E" : "", L.T("Windows のクイック設定"), () =>
                {
                    if (Settings.Current is { } c) { c.QuickSettingsWidgetOpens = ClickOpens.Windows; c.Save(); }
                }),
                new MenuItemSpec(Opens == ClickOpens.App ? "\uE73E" : "", L.T("アプリのクイック設定"), () =>
                {
                    if (Settings.Current is { } c) { c.QuickSettingsWidgetOpens = ClickOpens.App; c.Save(); }
                }),
            },
        },
        new MenuItemSpec("", L.T("クイック設定を開く"), () => { if (Outer != null) TaskbarController.TakeForeground(Outer); SystemActions.QuickSettings(); }),
        new MenuItemSpec(AudioControl.GetMuted() ? "" : "", AudioControl.GetMuted() ? L.T("ミュートを解除") : L.T("ミュート"), () => { AudioControl.SetMuted(!AudioControl.GetMuted()); ApplyVolume(); }),
        new MenuItemSpec("", L.T("ネットワークとインターネットの設定"), () => Launcher.Open("ms-settings:network")),
        new MenuItemSpec("", L.T("サウンドの設定"), () => Launcher.Open("ms-settings:sound")),
        MenuItemSpec.Separator,
    };
}

/// <summary>上部ステータスバーや上端配置でも違和感なく開ける、Windows 11 クイック設定風の独自パネル。</summary>
internal sealed class QuickSettingsDetailsView : Border
{
    private readonly Action _onVolumeChanged;
    private readonly Grid _pageHost = new();
    private readonly StackPanel _mainPage = new();
    private readonly StackPanel _wifiPage = new();
    private readonly StackPanel _btPage = new();

    private Tile _wifiBtn = null!, _wifiMore = null!, _btBtn = null!, _btMore = null!, _themeBtn = null!, _airBtn = null!;
    private Border _wifiDiv = null!, _btDiv = null!;
    private TextBlock _wifiLabel = null!, _btLabel = null!, _themeLabel = null!, _airLabel = null!, _volText = null!;
    private FluentSlider _volSlider = null!;
    private StackPanel _wifiList = null!, _btList = null!;
    private ToggleSwitch _wifiSwitch = null!, _btSwitch = null!;
    private bool _wifiOn, _btOn, _airOn, _syncing;

    public QuickSettingsDetailsView(Action onVolumeChanged)
    {
        _onVolumeChanged = onVolumeChanged;
        Width = 272;
        Padding = new Thickness(12);

        BuildMainPage();
        BuildSubPage(_wifiPage, "Wi-Fi", out _wifiSwitch, out _wifiList, L.T("その他の Wi-Fi 設定"), "ms-settings:network-wifi",
            async on => { await NetworkControl.SetRadioAsync(on); await RefreshMainAsync(); await LoadWifiListAsync(false); },
            () => _ = LoadWifiListAsync(true));
        BuildSubPage(_btPage, "Bluetooth", out _btSwitch, out _btList, L.T("その他の Bluetooth 設定"), "ms-settings:bluetooth",
            async on => { await RadioControl.SetBluetoothAsync(on); await RefreshMainAsync(); await LoadBtListAsync(); },
            () => _ = LoadBtListAsync());

        _wifiPage.Visibility = Visibility.Collapsed;
        _btPage.Visibility = Visibility.Collapsed;
        _pageHost.Children.Add(_mainPage);
        _pageHost.Children.Add(_wifiPage);
        _pageHost.Children.Add(_btPage);
        Child = _pageHost;

        Loaded += async (_, _) => await RefreshMainAsync();
    }

    private void ShowPage(StackPanel page)
    {
        _mainPage.Visibility = page == _mainPage ? Visibility.Visible : Visibility.Collapsed;
        _wifiPage.Visibility = page == _wifiPage ? Visibility.Visible : Visibility.Collapsed;
        _btPage.Visibility = page == _btPage ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildMainPage()
    {
        var t = Theme.Current;
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());

        var (wCell, wBtn, wMore, wDiv, wLbl) = MakeSplitCell("\uE701", "Wi-Fi", async () =>
        {
            await NetworkControl.SetRadioAsync(!_wifiOn);
            await RefreshMainAsync();
        }, () => { ShowPage(_wifiPage); _ = LoadWifiListAsync(true); });
        _wifiBtn = wBtn; _wifiMore = wMore; _wifiDiv = wDiv; _wifiLabel = wLbl;

        var (bCell, bBtn, bMore, bDiv, bLbl) = MakeSplitCell("\uE702", "Bluetooth", async () =>
        {
            await RadioControl.SetBluetoothAsync(!_btOn);
            await RefreshMainAsync();
        }, () => { ShowPage(_btPage); _ = LoadBtListAsync(); });
        _btBtn = bBtn; _btMore = bMore; _btDiv = bDiv; _btLabel = bLbl;

        var (tCell, tBtn, tLbl) = MakeToggleCell("\uE793", L.T("ライト / ダーク"), ToggleTheme);
        _themeBtn = tBtn; _themeLabel = tLbl;

        var (aCell, aBtn, aLbl) = MakeToggleCell("\uE709", L.T("機内モード"), async () =>
        {
            await RadioControl.SetAllRadiosAsync(_airOn);
            await RefreshMainAsync();
        });
        _airBtn = aBtn; _airLabel = aLbl;

        Grid.SetColumn(wCell, 0); Grid.SetRow(wCell, 0); wCell.Margin = new Thickness(0, 0, 8, 10);
        Grid.SetColumn(bCell, 1); Grid.SetRow(bCell, 0); bCell.Margin = new Thickness(0, 0, 0, 10);
        Grid.SetColumn(tCell, 0); Grid.SetRow(tCell, 1); tCell.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(aCell, 1); Grid.SetRow(aCell, 1);

        grid.Children.Add(wCell);
        grid.Children.Add(bCell);
        grid.Children.Add(tCell);
        grid.Children.Add(aCell);
        _mainPage.Children.Add(grid);

        // 音量スライダー
        var volRow = new Grid { Margin = new Thickness(0, 2, 0, 10) };
        volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        volRow.ColumnDefinitions.Add(new ColumnDefinition());
        volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        bool muted = AudioControl.Available && AudioControl.GetMuted();
        int vol = AudioControl.Available ? AudioControl.GetVolume() : 0;
        var muteBtn = new Tile
        {
            Width = 30, Height = 30, CornerRadius = t.Corner(6),
            Child = UiKit.Glyph(muted ? "\uE74F" : "\uE767", 14, t.Text),
            ToolTip = L.T("ミュート"),
        };
        muteBtn.Click += _ =>
        {
            if (!AudioControl.Available) return;
            AudioControl.SetMuted(!AudioControl.GetMuted());
            bool m = AudioControl.GetMuted();
            muteBtn.Child = UiKit.Glyph(m ? "\uE74F" : "\uE767", 14, t.Text);
            _onVolumeChanged();
        };
        Grid.SetColumn(muteBtn, 0);

        _volSlider = new FluentSlider(0, 100, vol) { Width = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(8, 0, 8, 0) };
        _volText = UiKit.Label(vol + "%", 12, t.TextSecondary);
        _volText.VerticalAlignment = VerticalAlignment.Center;
        _volText.MinWidth = 32;
        _volText.TextAlignment = TextAlignment.Right;
        _volSlider.ValueChanged += v =>
        {
            int iv = (int)Math.Round(v);
            if (AudioControl.Available) AudioControl.SetVolume(iv);
            _volText.Text = iv + "%";
            _onVolumeChanged();
        };
        Grid.SetColumn(_volSlider, 1);
        Grid.SetColumn(_volText, 2);
        var soundBtn = new Tile
        {
            Width = 26, Height = 26, CornerRadius = t.Corner(6), Margin = new Thickness(4, 0, 0, 0),
            Child = UiKit.Glyph("\uE9E9", 12, t.TextSecondary), ToolTip = L.T("サウンドの設定"),
        };
        soundBtn.Click += _ => Launcher.Open("ms-settings:sound");
        Grid.SetColumn(soundBtn, 3);
        volRow.Children.Add(muteBtn);
        volRow.Children.Add(_volSlider);
        volRow.Children.Add(_volText);
        volRow.Children.Add(soundBtn);
        _mainPage.Children.Add(volRow);

        // フッター
        var footer = new Border { BorderBrush = t.Divider, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0) };
        var settingsBtn = new Tile
        {
            Width = 30, Height = 28, CornerRadius = t.Corner(6), HorizontalAlignment = HorizontalAlignment.Right,
            Child = UiKit.Glyph("\uE713", 13, t.TextSecondary), ToolTip = L.T("Windows の設定"),
        };
        settingsBtn.Click += _ => Launcher.Open("ms-settings:");
        footer.Child = settingsBtn;
        _mainPage.Children.Add(footer);
    }

    private (StackPanel cell, Tile left, Tile right, Border div, TextBlock label) MakeSplitCell(string glyph, string title, Func<System.Threading.Tasks.Task> onToggle, Action onMore)
    {
        var t = Theme.Current;
        var split = new Grid { Height = 40 };
        split.ColumnDefinitions.Add(new ColumnDefinition());
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

        var left = new Tile
        {
            CornerRadius = new CornerRadius(t.Radius, 0, 0, t.Radius),
            RestBackground = t.Surface, RestBorderBrush = t.Stroke, BorderThickness = new Thickness(1, 1, 0, 1),
            Child = UiKit.Glyph(glyph, 15, t.Text),
        };
        left.Click += async _ => await onToggle();
        Grid.SetColumn(left, 0);

        var div = new Border { Background = t.Stroke };
        Grid.SetColumn(div, 1);

        var right = new Tile
        {
            CornerRadius = new CornerRadius(0, t.Radius, t.Radius, 0),
            RestBackground = t.Surface, RestBorderBrush = t.Stroke, BorderThickness = new Thickness(0, 1, 1, 1),
            Child = UiKit.Glyph("\uE76C", 10, t.Text),
        };
        right.Click += _ => onMore();
        Grid.SetColumn(right, 2);

        split.Children.Add(left);
        split.Children.Add(div);
        split.Children.Add(right);

        var lbl = UiKit.Label(title, 11.5, t.TextSecondary);
        lbl.HorizontalAlignment = HorizontalAlignment.Center;
        lbl.Margin = new Thickness(0, 5, 0, 0);

        var cell = new StackPanel();
        cell.Children.Add(split);
        cell.Children.Add(lbl);
        return (cell, left, right, div, lbl);
    }

    private (StackPanel cell, Tile btn, TextBlock label) MakeToggleCell(string glyph, string title, Func<System.Threading.Tasks.Task> onToggle)
    {
        var t = Theme.Current;
        var btn = new Tile
        {
            Height = 40, CornerRadius = t.Corner(t.Radius),
            RestBackground = t.Surface, RestBorderBrush = t.Stroke, BorderThickness = new Thickness(1),
            Child = UiKit.Glyph(glyph, 15, t.Text),
        };
        btn.Click += async _ => await onToggle();
        var lbl = UiKit.Label(title, 11.5, t.TextSecondary);
        lbl.HorizontalAlignment = HorizontalAlignment.Center;
        lbl.Margin = new Thickness(0, 5, 0, 0);
        var cell = new StackPanel();
        cell.Children.Add(btn);
        cell.Children.Add(lbl);
        return (cell, btn, lbl);
    }

    private (StackPanel cell, Tile btn, TextBlock label) MakeToggleCell(string glyph, string title, Action onToggle)
        => MakeToggleCell(glyph, title, () => { onToggle(); return System.Threading.Tasks.Task.CompletedTask; });

    private void BuildSubPage(StackPanel page, string title, out ToggleSwitch toggle, out StackPanel listPanel, string moreLabel, string moreUri, Func<bool, System.Threading.Tasks.Task> onToggle, Action onRefresh)
    {
        var t = Theme.Current;
        var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var back = new Tile { Width = 28, Height = 28, CornerRadius = t.Corner(6), Child = UiKit.Glyph("\uE72B", 13, t.Text) };
        back.Click += _ => { ShowPage(_mainPage); var __ = RefreshMainAsync(); };
        Grid.SetColumn(back, 0);

        var titleLbl = UiKit.Label(title, 14, t.Text, FontWeights.SemiBold);
        titleLbl.VerticalAlignment = VerticalAlignment.Center;
        titleLbl.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(titleLbl, 1);

        toggle = new ToggleSwitch(false);
        var sw = toggle;
        toggle.Toggled += async v => { if (!_syncing) await onToggle(v); };
        Grid.SetColumn(toggle, 2);

        header.Children.Add(back);
        header.Children.Add(titleLbl);
        header.Children.Add(toggle);
        page.Children.Add(header);

        listPanel = new StackPanel();
        var scroll = new ScrollViewer
        {
            MaxHeight = 230, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = listPanel,
        };
        page.Children.Add(scroll);

        var footer = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var more = new Tile
        {
            Padding = new Thickness(8, 5, 8, 5), CornerRadius = t.Corner(6), HorizontalAlignment = HorizontalAlignment.Left,
            Child = UiKit.Label(moreLabel, 11.5, t.TextSecondary),
        };
        more.Click += _ => Launcher.Open(moreUri);
        var refresh = new Tile
        {
            Width = 28, Height = 28, CornerRadius = t.Corner(6),
            Child = UiKit.Glyph("\uE72C", 13, t.TextSecondary), ToolTip = L.T("再スキャン"),
        };
        refresh.Click += _ => onRefresh();
        Grid.SetColumn(more, 0);
        Grid.SetColumn(refresh, 1);
        footer.Children.Add(more);
        footer.Children.Add(refresh);
        page.Children.Add(footer);
    }

    private static void PaintActive(Tile btn, bool on)
    {
        var t = Theme.Current;
        btn.RestBackground = on ? t.AccentBrush : t.Surface;
        btn.RestBorderBrush = on ? t.AccentBrush : t.Stroke;
        if (btn.Child is TextBlock tb) tb.Foreground = on ? t.OnAccent : t.Text;
    }

    private static void PaintSplit(Tile left, Tile right, Border div, bool on)
    {
        PaintActive(left, on);
        PaintActive(right, on);
        if (on)
        {
            var b = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
            b.Freeze();
            div.Background = b;
        }
        else div.Background = Theme.Current.Stroke;
    }

    private void ToggleTheme()
    {
        if (Settings.Current is not { } s) return;
        bool nextDark = !Theme.Current.IsDark;
        s.Theme = nextDark ? ThemeMode.Dark : ThemeMode.Light;
        if (s.TaskbarTint == BarTintMode.Custom && Theme.ParseColor(s.TaskbarCustomColor) is { } c)
        {
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            if (nextDark ? lum > 0.55 : lum < 0.45) s.TaskbarTint = BarTintMode.Theme;
        }
        s.Save();
        _themeLabel.Text = nextDark ? L.T("ダーク") : L.T("ライト");
        PaintActive(_themeBtn, !nextDark);
    }

    private async System.Threading.Tasks.Task RefreshMainAsync()
    {
        var t = Theme.Current;
        _themeLabel.Text = t.IsDark ? L.T("ダーク") : L.T("ライト");
        PaintActive(_themeBtn, !t.IsDark);

        try
        {
            var net = await NetworkControl.GetStatusAsync();
            _wifiOn = net.RadioOn;
            _wifiLabel.Text = net.Wired ? "Ethernet"
                : net.Connected ? (string.IsNullOrEmpty(net.Name) ? L.T("オン") : net.Name)
                : net.RadioOn ? L.T("オン") : L.T("オフ");
            PaintSplit(_wifiBtn, _wifiMore, _wifiDiv, _wifiOn);
        }
        catch { }

        try
        {
            var (hasBt, btOn) = await RadioControl.GetBluetoothStateAsync();
            _btOn = hasBt && btOn;
            bool btConn = _btOn && await RadioControl.BluetoothConnectedAsync();
            _btLabel.Text = !hasBt || !_btOn ? L.T("オフ") : btConn ? L.T("接続済み") : L.T("未接続");
            PaintSplit(_btBtn, _btMore, _btDiv, _btOn);
        }
        catch { }

        try
        {
            _airOn = await RadioControl.AirplaneAsync();
            _airLabel.Text = L.T("機内モード");
            PaintActive(_airBtn, _airOn);
        }
        catch { }
    }

    private async System.Threading.Tasks.Task LoadWifiListAsync(bool rescan)
    {
        var t = Theme.Current;
        _wifiList.Children.Clear();
        _wifiList.Children.Add(UiKit.Label(L.T("読み込み中..."), 12, t.TextSecondary));
        var st = await NetworkControl.GetStatusAsync();
        _syncing = true; _wifiSwitch.IsOn = st.RadioOn; _syncing = false;
        if (!st.RadioOn)
        {
            _wifiList.Children.Clear();
            _wifiList.Children.Add(UiKit.Label(L.T("オフ"), 12, t.TextSecondary));
            return;
        }
        var nets = await NetworkControl.NetworksAsync(rescan);
        _wifiList.Children.Clear();
        if (nets.Count == 0)
        {
            _wifiList.Children.Add(UiKit.Label(L.T("ネットワークが見つかりません"), 12, t.TextSecondary));
            return;
        }
        foreach (var n in nets)
        {
            bool connected = st.Connected && string.Equals(st.Name, n.Ssid, StringComparison.OrdinalIgnoreCase);
            _wifiList.Children.Add(MakeListItem(n.Secure ? "\uE874" : "\uE701", n.Ssid, connected, async status =>
            {
                if (connected) NetworkControl.Disconnect();
                else
                {
                    status.Text = L.T("接続中...");
                    await NetworkControl.ConnectAsync(n.Ssid);
                }
                await RefreshMainAsync();
                await LoadWifiListAsync(false);
            }));
        }
    }

    private async System.Threading.Tasks.Task LoadBtListAsync()
    {
        var t = Theme.Current;
        _btList.Children.Clear();
        _btList.Children.Add(UiKit.Label(L.T("読み込み中..."), 12, t.TextSecondary));
        var (_, btOn) = await RadioControl.GetBluetoothStateAsync();
        _syncing = true; _btSwitch.IsOn = btOn; _syncing = false;
        if (!btOn)
        {
            _btList.Children.Clear();
            _btList.Children.Add(UiKit.Label(L.T("オフ"), 12, t.TextSecondary));
            return;
        }
        var devs = await RadioControl.GetBluetoothDevicesAsync();
        _btList.Children.Clear();
        if (devs.Count == 0)
        {
            _btList.Children.Add(UiKit.Label(L.T("デバイスが見つかりません"), 12, t.TextSecondary));
            return;
        }
        foreach (var d in devs)
        {
            _btList.Children.Add(MakeListItem("\uE702", d.Name, d.Connected, async status =>
            {
                status.Text = d.Connected ? L.T("切断") : L.T("接続中...");
                bool ok = await RadioControl.ToggleBluetoothAudioAsync(d.Id, !d.Connected);
                if (!ok) Launcher.Open("ms-settings:bluetooth");
                else
                {
                    await RefreshMainAsync();
                    await LoadBtListAsync();
                }
            }));
        }
    }

    private static Tile MakeListItem(string glyph, string nameText, bool connected, Func<TextBlock, System.Threading.Tasks.Task> onClick)
    {
        var t = Theme.Current;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var ic = UiKit.Glyph(glyph, 15, connected ? t.AccentBrush : t.Text);
        ic.Margin = new Thickness(0, 0, 10, 0);
        var name = UiKit.Label(nameText, 12.5, t.Text, connected ? FontWeights.SemiBold : FontWeights.Normal);
        name.VerticalAlignment = VerticalAlignment.Center;
        var status = UiKit.Label(connected ? L.T("接続済み") : "", 11, t.AccentBrush);
        status.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(ic, 0); Grid.SetColumn(name, 1); Grid.SetColumn(status, 2);
        row.Children.Add(ic); row.Children.Add(name); row.Children.Add(status);

        var item = new Tile
        {
            Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 1, 0, 1),
            CornerRadius = t.Corner(6), Child = row,
        };
        item.Click += async _ => await onClick(status);
        return item;
    }
}
