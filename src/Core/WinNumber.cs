namespace ModernShell.Core;

/// <summary>Win + 数字キーでしたいこと（Windows のタスクバーと同じ組み合わせ）。</summary>
public enum WinNumberAction
{
    /// <summary>Win+数字: 起動していなければ起動、していれば前面に（前面なら最小化。複数ウィンドウは順に切り替え）。</summary>
    Activate,
    /// <summary>Win+Shift+数字: 新しいウィンドウを起動。</summary>
    NewInstance,
    /// <summary>Win+Ctrl+Shift+数字: 管理者として起動。</summary>
    AdminInstance,
    /// <summary>Win+Ctrl+数字: そのアプリで最後に使ったウィンドウを前面に。</summary>
    LastActive,
    /// <summary>Win+Alt+数字: そのボタンの右クリック メニュー。</summary>
    JumpList,
}

/// <summary>Win + 数字キーの読み取り。Windows のものは隠れている純正タスクバーの並びで動くので、ModernShell のタスクバーの並びで代わりに受ける。</summary>
public static class WinNumber
{
    /// <summary>キーボード上段の数字キーなら、左から何番目のボタンか（1 → 0, …, 9 → 8, 0 → 9）。ほかのキーは null（テンキーは Windows も対象外）。</summary>
    public static int? IndexOf(uint vk) => vk switch
    {
        0x30 => 9,
        >= 0x31 and <= 0x39 => (int)(vk - 0x31),
        _ => null,
    };

    /// <summary>同時に押している修飾キーから、何をするか。Windows に割り当ての無い組み合わせは null（そのまま通す）。</summary>
    public static WinNumberAction? Classify(bool ctrl, bool shift, bool alt) => (ctrl, shift, alt) switch
    {
        (false, false, false) => WinNumberAction.Activate,
        (false, true, false) => WinNumberAction.NewInstance,
        (true, true, false) => WinNumberAction.AdminInstance,
        (true, false, false) => WinNumberAction.LastActive,
        (false, false, true) => WinNumberAction.JumpList,
        _ => null,
    };
}
