# 発車標メーカー 開発者向け README

発車標メーカーは、C# / WPF で実装した Windows 用の発車標エディターです。画面の使い方と用語は [利用者向け README](README.md) を参照してください。

[開発環境](#開発環境) · [コードの構成](#コードの構成) · [保存形式と互換性](#保存形式と互換性) · [外部ソフトとの連携](#外部ソフトとの連携) · [動作確認](#動作確認) · [変更箇所別の確認例](#変更箇所別の確認例)

## 開発環境

Windows と .NET 10 SDK が必要です。ターゲットは `net10.0-windows` です。SVG の描画には NuGet の `Svg.Skia` を使用します。

リポジトリ直下で実行します。

```powershell
dotnet build .\DepartureBoardMaker.csproj
dotnet run --project .\DepartureBoardMaker.csproj
```

プロジェクト、アセンブリ、名前空間の識別名は `DepartureBoardMaker` です。既定の Debug ビルドでは `bin\Debug\net10.0-windows\DepartureBoardMaker.exe` が生成されます。

## コードの構成

| 領域 | 主なファイル | 役割 |
| --- | --- | --- |
| 編集・表示 | [MainWindow.xaml.cs](MainWindow.xaml.cs)、[BoardPreviewControl.xaml.cs](BoardPreviewControl.xaml.cs)、[DisplayWindow.xaml.cs](DisplayWindow.xaml.cs) | 編集操作、元に戻す／やり直す、プレビュー、選択モニターへの全画面表示 |
| データモデル | [BoardProject.cs](Models/BoardProject.cs) | プロジェクト、シーン、フレーム、セル、列車、各種ルールの定義 |
| レイアウトと描画 | [BoardLayoutService.cs](Services/BoardLayoutService.cs)、[TileContentResolver.cs](Services/TileContentResolver.cs)、[TileStyleResolver.cs](Services/TileStyleResolver.cs)、[LedDotRasterService.cs](Services/LedDotRasterService.cs) | セルの配置、列車情報と書式の解決、LEDドットの描画 |
| 自動切替 | [SceneRuleEngine.cs](Services/SceneRuleEngine.cs)、[DeparturePhaseEngine.cs](Services/DeparturePhaseEngine.cs)、[FrameSequenceEngine.cs](Services/FrameSequenceEngine.cs) | 時刻や列車の状態によるシーン選択、通常ループ、定期割込み、フェーズ専用フレーム |
| 時刻表 | [OudiaSecondV2Importer.cs](Services/OudiaSecondV2Importer.cs)、[OudiaDepartureEdits.cs](Services/OudiaDepartureEdits.cs)、[DepartureDisplayService.cs](Services/DepartureDisplayService.cs) | `.oud2` の読み込み、再読込時の編集引継ぎ、番線や列車種別による表示制御 |
| 保存 | [ProjectStore.cs](Services/ProjectStore.cs)、[ProjectPathService.cs](Services/ProjectPathService.cs)、[AppSettingsStore.cs](Services/AppSettingsStore.cs) | DBS の入出力と正規化、参照パスの解決、アプリ設定の保存 |

### 表示の決め方

プレビューや全画面表示での更新は、次の順に追うと切り分けできます。

1. `MainWindow` がシミュレーション時計と表示制御時計を更新します。編集中は選択したシーン・フレームを確認でき、プレビューと全画面では時刻に応じた表示を解決します。
2. `SceneRuleEngine.GetActiveScene` がシミュレーション時刻からシーンを選びます。ルールからシーンが得られないとき、表示側はプロジェクトの先頭シーンを使います。
3. `FrameSequenceEngine.GetActiveFrameSelections` が全体と行ごとのフレームを選びます。フレーム内のセルは `ActiveFrameTile` で元のフレームと関連付けられ、行を繰り下げるときは `LayoutRow` に描画先が反映されます。
4. `TileContentResolver` と `TileStyleResolver` が列車情報・表示文字・書式を解決し、表示側がセルを描画します。内容だけが更新されるケースと、行やセル結合を含むレイアウトが切り替わるケースを分けて確認してください。

- **シミュレーション時刻**は表示する列車、運行フェーズ、シーン切替の判定に使います。到着基準の運行フェーズは着時刻が空なら発時刻を使い、どちらの基準にも遅延秒を加算します。日付境界を有効にすると、終電後から境界時刻まで翌日分を表示しません。
- **表示制御時刻**は通常フレームや定期割込みの周期、フェーズ点滅の経過時間に使います。シミュレーション時刻の変更や倍速操作とは独立しています。
- シーン選択では運行フェーズによる切替を優先し、その次に表示ルールを評価します。表示ルールは優先度の降順、同値の場合は登録順で評価します。時刻範囲の開始と終了が同じなら終日です。
- フレーム選択では運行フェーズ専用フレームが定期割込みより優先されます。行単位の割込み中も対象外の行は通常のフレーム周期で進みます。競合する定期割込みが同時に開始できる場合は優先度で選び、開始済みの割込みは次の割込みへ途中で乗り換えません。スクロール完了待ちを有効にすると、実際の文字幅を使って必要な表示時間を計算します。

### 描画と時刻表の補足

- 行高・列幅はプロジェクトで共有し、セルの配置・結合範囲はフレームごとに保持します。行列の挿入・削除では各フレームのセル位置も補正します。
- セル内の複数要素は `BoardTextRun` で保持します。`{value}` を使ったテンプレート、値別の書式・画像、部分書式・部分点滅、点滅の状態別表示、時刻・遅延の数字画像に対応します。通常文字は本番表示でセル幅に合わせて縮小せず、横スクロールはセル内でクリップします。更新時は変化した文字を再構築し、ブラシ、画像、LEDマスクなどを再利用します。
- OuDiaSecond Ver.2.06.24 のソース実装と同梱サンプルを基準に読み込みを実装しています。分岐・環状線で接続された同一駅を考慮し、未設定の通過時刻を推定します。列車別編集の引継ぎには読込元の識別情報を使います。

### 時刻表を追う入り口

| 調べたいこと | 最初に見る処理 |
| --- | --- |
| 分岐駅・環状線で特定の列車が入ってこない | `OudiaSecondV2Importer` で駅の接続と列車の停車取扱を確認し、`GetDepartures` または `GetDeparturesAllDirections` の結果を比較します。 |
| 再読込で両数や備考が変わった | `OudiaDepartureEdits.Restore` に渡す読込前後の列車と `SourceKey` を確認します。同時刻に別の列車があるケースも比較します。 |
| 読み込み一覧にはいるが発車標に出ない | `DepartureDisplayService.GetVisibleDepartures` で番線・種別・通過の表示条件を確認し、`TileContentResolver.GetUpcoming` で時刻・日付境界と表示順を確認します。 |

### リモート接続で描画を比較する

既定では Chrome リモートデスクトップの接続中にソフトウェア描画へ切り替わります。比較するときはアプリを終了し、次のどちらかを実行して同じ DBS と時刻で確認します。

```powershell
dotnet run --project .\DepartureBoardMaker.csproj -- --software-rendering
dotnet run --project .\DepartureBoardMaker.csproj -- --hardware-rendering
```

`--hardware-rendering` は WPF の既定描画モードを選びます。起動時・接続状態の変化時の判定は、実行ファイルと同じフォルダーの `rendering-diagnostics.log` で確認できます。設定と接続状態の監視は [RenderingCompatibilityService.cs](Services/RenderingCompatibilityService.cs) にあります。

## 保存形式と互換性

- `.dbs` は JSON です。旧 `BoardScene.Tiles` は読み込み時に表示フレームへ移行します。旧形式の第1・第2文字／画像による交互表示も読み込めます。
- 外部画像と OuDia ファイルはパスで参照します。既定では DBS の保存フォルダーを基準に相対化し、別ドライブへの参照は絶対パスで保存します。未保存時のパスの基準はアプリのフォルダーです。別名保存では参照先を維持するようパスを再計算します。
- DBS には読み込み済みの列車情報と、OuDia の紐付け先・ダイヤ・駅・方向を保存します。アプリで開くと、紐付けがあれば元ファイルの再読込を試みます。アプリ設定の保存先は `%LOCALAPPDATA%\DepartureBoardMaker\settings.json` です。

## 外部ソフトとの連携

「外部ソフトからの列車情報・時刻操作を有効にする」をオンにすると、同じ Windows ユーザーのクライアントが名前付きパイプ経由で列車情報の取得・更新やシミュレーション時刻の操作を行えます。待受は起動時に無効で、有効化の状態は実行中だけ保持します。

| 項目 | 値 |
| --- | --- |
| パイプ名 | `DepartureBoardMaker.TrainControl.v1` |
| プロトコル識別子 | `departure-board-maker.train-control/1` |
| メッセージ形式 | UTF-8、1行につき1つの JSON（NDJSON） |

要求・応答の形式と PowerShell の例は [外部列車情報制御プロトコル v1](docs/external-train-control-protocol.md) を参照してください。

## 動作確認

以下はリポジトリ直下で実行します。例の入力パスは手元のファイルに置き換えてください。

### OuDia の読み込みとデータ処理

OuDiaSecond 同梱の `sample.oud2` と `sample2.oud2` を指定します。第3引数に対応する OuDia ファイルを参照した DBS を渡すと、そのデータでの再読込と編集引継ぎも確認できます。

```powershell
dotnet run --project .\tests\ImporterSmokeTest -- "C:\OuDiaSecond\sample.oud2" "C:\OuDiaSecond\sample2.oud2"
```

### WPF の表示と編集操作

Windows のデスクトップセッションで実行します。引数なしでは、WPF の描画や編集操作などのスモークテストが走ります。

```powershell
dotnet run --project .\tests\UiSmokeTest
```

DBS、出力先、任意の表示時刻を指定すると、編集操作のテストの代わりに発車標の描画を PNG へ書き出します。

```powershell
dotnet run --project .\tests\UiSmokeTest -- "C:\Boards\sample.dbs" "C:\Boards\preview.png" "17:30:00"
```

## 変更箇所別の確認例

| 変更箇所 | 手元での再現手順と確認点 |
| --- | --- |
| 運行フェーズ・遅延 | 08:15 発の列車に遅延秒 `90` を指定します。発時刻基準で `-30`〜`0` 秒のフェーズを設定し、シミュレーション時刻を `08:15:59`、`08:16:00`、`08:16:30` に変更して境界を確認します。 |
| 行単位の割込み | 1行目に定期割込みを作り、2行目で通常フレームを交互に表示します。割込みが5秒続く間も2行目が切り替わること、スクロール中の割込み行が2行目の再描画で巻き戻らないことを確認します。 |
| 保存と外部ファイルの参照 | DBS の隣に画像フォルダーを作って画像付きセルを保存します。別名保存で異なるフォルダーに DBS を作成し、開き直して同じ画像が表示されることを確認します。旧 DBS を扱う変更では、保存前に複製を作り、読み込み後のセル結合・交互表示も確認します。 |
| OuDia の編集引継ぎ | 同時刻の別列車がある駅を読み込み、片方の備考や両数を変更します。「再読込」後も変更した列車だけが編集値を保持していることを確認します。番線の絞り込みを使う場合は上下方向の両方を確認します。 |
