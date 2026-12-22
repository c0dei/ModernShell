using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace ModernShell.UI;

/// <summary>
/// 画面の読み上げ（ナレーターなど）向けの情報。ボタンやスイッチは Border などから自作していて、そのままでは
/// 読み上げ側から見えないので、種類・名前・操作をここで伝える。
/// 名前を指定したいときは <see cref="AutomationProperties.NameProperty"/> を設定する。
/// </summary>
internal static class AccessibleText
{
    /// <summary>要素の中に見えている文字（アイコンのフォントの文字は除く）。入れ子の要素に付いた説明（ツールチップ）があれば、それを使う。</summary>
    public static string Of(object? element)
    {
        var parts = new List<string>();
        Collect(element, parts);
        return string.Join(" ", parts);
    }

    private static void Collect(object? element, List<string> parts)
    {
        if (element is UIElement { Visibility: not Visibility.Visible }) return;
        if (element is FrameworkElement { ToolTip: string tip } && tip.Length > 0) { parts.Add(tip); return; }
        switch (element)
        {
            case TextBlock t: Add(t.Text, parts); break;
            case Panel p: foreach (UIElement c in p.Children) Collect(c, parts); break;
            case Decorator d: Collect(d.Child, parts); break;
            case ContentControl c: Collect(c.Content, parts); break;
            case string s: Add(s, parts); break;
        }
    }

    private static void Add(string? text, List<string> parts)
    {
        // Segoe Fluent Icons の文字（私用領域）は読み上げない
        var clean = new string((text ?? "").Where(c => c is < '' or > '').ToArray()).Trim();
        if (clean.Length > 0) parts.Add(clean);
    }
}

/// <summary><see cref="Tile"/> はボタン。名前は、指定の名前 → 見出し（<see cref="Tile.AccessibleLabel"/>）+ ツールチップか中の文字。</summary>
internal sealed class TileAutomationPeer : FrameworkElementAutomationPeer, IInvokeProvider
{
    public TileAutomationPeer(Tile owner) : base(owner) { }

    private Tile Tile => (Tile)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
    protected override string GetClassNameCore() => nameof(Tile);
    protected override bool IsControlElementCore() => true;
    protected override bool IsContentElementCore() => true;

    protected override string GetNameCore()
    {
        var name = AutomationProperties.GetName(Tile);
        if (!string.IsNullOrWhiteSpace(name)) return name;
        var content = Tile.ToolTip is string tip && tip.Length > 0 ? tip : AccessibleText.Of(Tile.Child);
        if (Tile.AccessibleLabel is not { Length: > 0 } label) return content;
        return content.Length == 0 || content == label ? label : label + " " + content;
    }

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

    void IInvokeProvider.Invoke()
    {
        if (!Tile.IsEnabled) throw new ElementNotEnabledException();
        // 呼び出し元を待たせないよう、あとで実行する（クリックでダイアログが開くこともある）
        Tile.Dispatcher.BeginInvoke(new Action(Tile.PerformClick));
    }
}

/// <summary>トグル スイッチ。</summary>
internal sealed class ToggleSwitchAutomationPeer : FrameworkElementAutomationPeer, IToggleProvider
{
    public ToggleSwitchAutomationPeer(ToggleSwitch owner) : base(owner) { }

    private ToggleSwitch Switch => (ToggleSwitch)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
    protected override string GetClassNameCore() => nameof(ToggleSwitch);
    protected override bool IsControlElementCore() => true;
    protected override bool IsContentElementCore() => true;

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Toggle ? this : base.GetPattern(patternInterface);

    ToggleState IToggleProvider.ToggleState => Switch.IsOn ? ToggleState.On : ToggleState.Off;

    void IToggleProvider.Toggle()
    {
        if (!Switch.IsEnabled) throw new ElementNotEnabledException();
        Switch.Dispatcher.BeginInvoke(new Action(Switch.Flip));
    }
}

/// <summary>ドロップダウン。今の値を読み上げる。呼び出すと一覧を開く。</summary>
internal sealed class ComboBoxAutomationPeer : FrameworkElementAutomationPeer, IValueProvider, IInvokeProvider
{
    public ComboBoxAutomationPeer(FluentComboBox owner) : base(owner) { }

    private FluentComboBox Box => (FluentComboBox)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;
    protected override string GetClassNameCore() => nameof(FluentComboBox);
    protected override bool IsControlElementCore() => true;
    protected override bool IsContentElementCore() => true;

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface is PatternInterface.Value or PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

    string IValueProvider.Value => Box.SelectedLabel;
    bool IValueProvider.IsReadOnly => true;
    void IValueProvider.SetValue(string value) => throw new InvalidOperationException();

    void IInvokeProvider.Invoke()
    {
        if (!Box.IsEnabled) throw new ElementNotEnabledException();
        Box.Dispatcher.BeginInvoke(new Action(Box.Open));
    }
}

/// <summary>スライダー。</summary>
internal sealed class SliderAutomationPeer : FrameworkElementAutomationPeer, IRangeValueProvider
{
    public SliderAutomationPeer(FluentSlider owner) : base(owner) { }

    private FluentSlider Slider => (FluentSlider)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
    protected override string GetClassNameCore() => nameof(FluentSlider);
    protected override bool IsControlElementCore() => true;
    protected override bool IsContentElementCore() => true;

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);

    double IRangeValueProvider.Value => Slider.Value;
    double IRangeValueProvider.Minimum => Slider.Minimum;
    double IRangeValueProvider.Maximum => Slider.Maximum;
    double IRangeValueProvider.SmallChange => Slider.Step;
    double IRangeValueProvider.LargeChange => Math.Max(Slider.Step, (Slider.Maximum - Slider.Minimum) / 20);
    bool IRangeValueProvider.IsReadOnly => !Slider.IsEnabled;

    void IRangeValueProvider.SetValue(double value)
    {
        if (!Slider.IsEnabled) throw new ElementNotEnabledException();
        Slider.Dispatcher.BeginInvoke(new Action(() => Slider.Commit(value)));
    }
}
