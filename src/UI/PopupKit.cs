using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ModernShell.UI;

/// <summary>
/// タスクバーのウィジェットから開くポップアップ（システム・音量・通知・ネットワーク・カレンダー等）の
/// 共通 UI 部品。ヘッダー・カード・フッターリンクの余白・枠線・文字階層を Windows 11 Fluent Design に揃える。
/// </summary>
internal static class PopupKit
{
    /// <summary>ポップアップ上部の見出し行（14px SemiBold + 右側の補足またはトグル）。</summary>
    public static Grid Header(string title, UIElement? right = null, Thickness? margin = null)
    {
        var t = Theme.Current;
        var g = new Grid { Margin = margin ?? new Thickness(2, 0, 2, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = UiKit.Label(title, 14, t.Text, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(label);
        if (right != null)
        {
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
        }
        return g;
    }

    /// <summary>Windows 11 標準カード（澄んだ地色 + 立体感のある 1px 枠線）。</summary>
    public static Border Card(UIElement child, Thickness? padding = null, double radius = 8)
    {
        var t = Theme.Current;
        return new Border
        {
            Background = t.CardFill,
            BorderBrush = t.ControlBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = t.Corner(radius),
            Padding = padding ?? new Thickness(12, 10, 12, 10),
            Child = child,
        };
    }

    /// <summary>クリックできるカード型ボタン（ホバー解除時も元の地色・枠線を保つ）。</summary>
    public static Tile CardTile(UIElement child, Action onClick, Thickness? padding = null, double radius = 8)
    {
        var t = Theme.Current;
        var tile = new Tile
        {
            RestBackground = t.CardFill,
            RestBorderBrush = t.ControlBorder,
            CornerRadius = t.Corner(radius),
            Padding = padding ?? new Thickness(12, 10, 12, 10),
            Child = child,
        };
        tile.Click += _ => onClick();
        return tile;
    }

    /// <summary>アクセント色の薄い背景を持つアイコンボックス。</summary>
    public static Border AccentIconBox(string glyph, double boxSize = 38, double glyphSize = 16, double radius = 8)
    {
        var t = Theme.Current;
        Brush bg = t.IsHighContrast ? t.SolidBackground : new SolidColorBrush(Color.FromArgb(t.IsDark ? (byte)0x26 : (byte)0x1A, t.Accent.R, t.Accent.G, t.Accent.B));
        Brush fg = t.IsHighContrast ? t.Text : t.AccentBrush;
        return new Border
        {
            Width = boxSize,
            Height = boxSize,
            CornerRadius = t.Corner(radius),
            Background = bg,
            BorderBrush = t.ControlBorder,
            BorderThickness = new Thickness(1),
            Child = UiKit.Glyph(glyph, glyphSize, fg),
        };
    }

    /// <summary>ポップアップ下部の設定リンク（上に 1px 区切り線 + 右端にシェブロン）。</summary>
    public static StackPanel FooterLink(string glyph, string text, Action onClick, Thickness? topMargin = null)
    {
        var t = Theme.Current;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(UiKit.Glyph(glyph, 14, t.TextSecondary));
        var label = UiKit.Label(text, 13);
        label.TextWrapping = TextWrapping.Wrap;
        label.TextTrimming = TextTrimming.None;
        label.Margin = new Thickness(12, 0, 8, 0);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        var chev = UiKit.Glyph("\uE76C", 11, t.TextSecondary);
        Grid.SetColumn(chev, 2);
        row.Children.Add(chev);

        var tile = new Tile { Padding = new Thickness(10, 9, 10, 9), Margin = new Thickness(0, 6, 0, 0), Child = row };
        tile.Click += _ => onClick();

        var wrap = new StackPanel { Margin = topMargin ?? new Thickness(0, 10, 0, 0) };
        wrap.Children.Add(new Border { Height = 1, Background = t.Stroke, Margin = new Thickness(2, 0, 2, 0) });
        wrap.Children.Add(tile);
        return wrap;
    }
}
