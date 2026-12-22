# ModernShell

Start11 のような **モダンなスタートメニュー / タスクバー置き換え** を、
**explorer.exe に一切コードを注入しない** 方式で実現する Windows 11 / 10 向けアプリです。

> ExplorerPatcher / Windhawk はどちらも explorer.exe のプロセス内にコードを入れて（DLL 注入・関数フック）
> 純正 UI を書き換えます。Windows Update で内部実装が変わると、それが explorer のクラッシュに直結します。
> ModernShell は **別プロセスで自前の UI を描画し、公開 API だけで純正 UI を「横取り・非表示」にする** ため、
> ModernShell が落ちても explorer は落ちません。

## 入手と起動

[Releases](https://github.com/c0dei/ModernShell/releases) の `ModernShell-<版>-win-x64.zip` を好きな場所に展開して、中の `ModernShell.exe` を起動します。
.NET ランタイム同梱なので、インストールは不要です。

アップデートするときは、ModernShell を終了してから新しいファイルに置き換えます（設定は引き継がれます）。
新しい版が公開されると、アプリ内（設定の「バージョン情報」・トレイの ModernShell アイコンのメニュー）で知らせます。
確認では GitHub の公開 API を読むだけで、設定や利用状況は送りません。設定でオフにできます。

## 機能

### スタートメニュー
- Win キー単押し / 純正スタートボタンのクリックを横取りして独自スタートを表示（Win+E などの組み合わせはそのまま）
- 背景は単色 / 透過 / ぼかし、角丸、ライト/ダーク自動追従、アクセントカラー
- ピン留め（右クリックでピン留め/解除、ドラッグ＆ドロップで並べ替え、フォルダー）、「最近使った」「よく使う」
- すべてのアプリ（A–Z / 五十音の行でグループ化。ストアアプリ含む `shell:AppsFolder` を列挙）
- インクリメンタル検索（前方一致・単語先頭・部分一致・頭文字、ひらがな/カタカナ・全角/半角を同一視）
  ↑↓ で選択、Enter で起動、Ctrl+Shift+Enter で管理者として起動、コマンド実行 / Web 検索
- 電源メニュー（ロック / スリープ / サインアウト / 再起動 / シャットダウン / ModernShell の終了）
- ウィジェット（右側の列。個別にオン/オフ）: 時計とカレンダー、天気（Open-Meteo）、システム（CPU/メモリ/ディスク）、フォルダー、最近使ったファイル、メモ

### タスクバー（任意・既定 OFF）
- 純正タスクバーを隠し、AppBar として独自タスクバーを表示（作業領域も正しく確保）
- 帯 / アイランド（Mac のドック風に浮いた島）、画面の下・上・左・右、3 段階の大きさ、中央 / 左寄せ、自動的に隠す、マルチモニター
- ピン留めアプリは「Windows と共有」（Windows のタスクバーと同じ内容・並び順を自動で表示。Windows がピン留め変更の API を
  提供していないため Windows → ModernShell の一方向）か「ModernShell で管理」（右クリックでピン留め、ドラッグで並べ替え、Windows から取り込み）
- クリックで前面化 / 最小化、中クリックで新規起動、右クリックでジャンプリスト・ウィンドウの配置・閉じる
- ウィンドウのプレビュー（横並び / 重ね、再生中は操作ボタン）、進捗バーと通知の印、点滅表示、ホバー時のアイコン拡大
- **Win + 数字キー**: バーに並んでいる順のボタンを操作（下の表）
- フォルダー: バーの空いている場所を右クリック →「フォルダーを追加」
- トレイアイコン: 常に表示するものと「^」の中を、ドラッグで切り替え・並べ替え
- ウィジェット（バーを右クリック →「ウィジェットを追加」。ドラッグで移動）: 検索、Everything、CPU・メモリ、ネットワーク、通信速度、音量、
  クイック設定、IME、タスク ビュー、通知、バッテリー、再生中の曲、天気、カレンダー、時計、ポモドーロ、区切り線・スペース

| キー | 動作（左または上から 1〜9 番目、0 は 10 番目） |
|---|---|
| Win + 数字 | 起動。起動中なら前面に（前面なら最小化。ウィンドウが複数あれば順に切り替え） |
| Win + Shift + 数字 | 新しく起動 |
| Win + Ctrl + Shift + 数字 | 管理者として起動 |
| Win + Ctrl + 数字 | 最後に使ったウィンドウを前面に |
| Win + Alt + 数字 | そのボタンの右クリック メニュー |

管理者として動いているアプリが前面のときは、Windows の制限でキーを受け取れないため、Windows 標準の動作になります
（ModernShell を管理者として起動すれば受け取れます）。

### アクセシビリティ
- ボタン・スイッチ・ドロップダウン・スライダーは、画面の読み上げ向けの名前と操作に対応
- Windows のコントラスト テーマ（ハイ コントラスト）では、Windows の色と単色の背景を使用
- Windows の「アニメーション効果」がオフなら、動きを止める

## 安全装置
- **Ctrl + Alt + Shift + F12** でいつでも終了して純正タスクバーに戻る（画面の処理が固まっていても効きます）
- **ウォッチドッグ**: 本体が強制終了・クラッシュしても、見張り役のプロセスが純正タスクバーとトレイアイコンを戻す
- 起動直後に続けて落ちた場合は、次の起動をセーフ モードにする
- 終了時・例外時・次回起動時に純正タスクバーを自動で元に戻す。万一隠れたままになったら `ModernShell.exe --restore`
- explorer が再起動しても (`TaskbarCreated`) 状態を再適用
- キーとマウスのフックは専用スレッドに置き、スリープ復帰 / ロック解除時に付け直す

## 設定とログ

`%AppData%\ModernShell` に保存します。

| ファイル | 内容 |
|---|---|
| `settings.json` | 設定 |
| `settings.json.bak` | 直近に正常だった設定の控え。`settings.json` が読めないときは、ここから戻す |
| `settings.broken-日時.json` | 読めなかった設定ファイル（新しいものから 5 つ） |
| `settings.before-replace.json` | 設定の読み込み・初期化の直前の設定 |
| `modernshell.log` | エラーと警告（常に記録）。「デバッグ ログ」をオンにすると詳しい動作も記録。大きくなると `modernshell.old.log` へ |

読めない項目が一部だけのとき（新しい版の選択肢を古い版で開いたなど）は、その項目だけを初期値にします。

## ビルドとテスト

Windows + .NET 8 SDK:

```bash
dotnet build ModernShell.csproj -c Release
```

```bash
dotnet test tests/ModernShell.Tests -c Release
```

テストは画面を出さず、設定フォルダーは一時フォルダーに差し替えて実行します。

単一 exe にする場合（常駐時の使用メモリは多くなります）:

```bash
dotnet publish ModernShell.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

### GitHub Actions（自動ビルド / リリース）

- `main` への push・PR ごとに windows-latest でテストとビルドをして、Actions の Artifacts に置きます。
- `v` から始まるタグを push すると、Releases にランタイム込みの zip（x64）を添付します。単一 exe と ARM64 は、今は作っていません。

```bash
git tag v1.4.0
```

```bash
git push origin v1.4.0
```

## アーキテクチャ

```
src/
  App.cs                  エントリポイント、単一インスタンス、各部品の配線、例外/復元処理
  Native/Win32.cs         P/Invoke 定義
  Core/
    Hooks.cs              入力専用スレッド: WH_KEYBOARD_LL / WH_MOUSE_LL と緊急ホットキー
    Diagnostics.cs        セーフ モード、診断情報の書き出し
    Settings.cs           JSON 設定（控えと復元）、ログ
    AtomicFile.cs         途中で壊れないファイル書き込み
    UpdateCheck.cs        新しい版の確認
    NativeTaskbar.cs      純正タスクバーの非表示/復元、UIA でスタートボタン位置取得
    ShellHost.cs          ManagedShell（トレイ・タスク一覧・純正タスクバー非表示）の起動と後始末
    AppCatalog.cs         shell:AppsFolder 列挙（デスクトップ + ストアアプリ）、起動
    WidgetData.cs         ウィジェット用データ（天気・CPU/メモリ・フォルダー・最近使ったファイル・メモ）
    Loc.cs / LocStrings.cs  日本語 / 英語の表示
  UI/
    StartMenuWindow.cs    スタートメニュー
    TaskbarController*.cs タスクバー全体（アプリボタン・トレイ・フォルダー・自動非表示・キー操作など）
    BarWidgets.cs ほか *Widget.cs  バーのウィジェット
    SettingsWindow.cs     設定画面（Fluent デザイン）
    Theme.cs / SurfacePaint.cs     配色と背景
    Accessibility.cs      画面の読み上げ向けの情報
    Controls.cs / FluentControls.cs  自作のボタン・メニュー・ドロップダウン・スライダー
tests/ModernShell.Tests   テスト
verify/Verify.csproj      Linux 上でのコンパイル検証用（Windows では不要）
```

### 「注入しない」ための技術選択

| やりたいこと | ModernShell の方法 | 注入型ツールの方法 |
|---|---|---|
| Win キーで独自スタート | 低レベルキーボードフック + マスクキー送出（AutoHotkey と同じ手法） | explorer 内の関数をフック |
| 純正スタートボタンのクリック | UIA で位置取得 + 低レベルマウスフック | XAML ツリー改変 |
| タスクバー置き換え | 純正を `ShowWindow(SW_HIDE)` + 自前 AppBar | explorer 内の描画を改変 |
| ウィンドウ一覧 | シェルフック（ManagedShell の TasksService） | explorer 内部状態を参照 |
| トレイアイコン | 自前の `Shell_TrayWnd` でアイコン登録を受け取る（ManagedShell の TrayService、RetroBar と同じ） | explorer 内の通知領域を改変 |

低レベルフック (`WH_*_LL`) は DLL 注入を伴わず、自プロセスのメッセージループで呼ばれます。
コールバックは判定だけをして、処理は画面のスレッドに回しています（遅いと OS にフックを外されるため）。
画面のスレッドが固まっている間は、キーを横取りせずにそのまま通します。

## 既知の制限

- インストーラと自動更新はありません（新しい版の通知のみ）
- 「Windows と共有」のピン留めは、ModernShell から変更できません
- 検索はアプリの検索とコマンド実行・Web 検索です。ファイル検索は Everything のウィジェットを使います

## ライセンス表記

ModernShell は [MIT License](LICENSE) です。

通知領域とタスク一覧に [ManagedShell](https://github.com/cairoshell/ManagedShell)（Apache-2.0）を使用しています。
そのほかの同梱物を含む詳細は [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
