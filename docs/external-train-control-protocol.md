# 外部列車情報制御プロトコル v1

発車標メーカーを起動すると、同じWindowsユーザーから接続できる名前付きパイプを開きます。

- パイプ名: `\\.\pipe\DepartureBoardMaker.TrainControl.v1`
- 方式: UTF-8、1行につき1つのJSON（NDJSON）
- 通信: 1つの接続で複数の要求を送信可能。各要求に対して同じ順序で1行の応答を返す
- 最大メッセージ長: 1 MiB
- アクセス範囲: アプリを起動したWindowsユーザーのみ
- プロトコル識別子: `departure-board-maker.train-control/1`

アプリの「列車ごとの内容編集」にある
「外部ソフトからの列車情報・時刻操作を有効にする」で、パイプの待受を切り替えられます。
起動時は必ず無効です。有効／無効の状態は実行中だけ保持され、DBSファイルには保存されません。
無効化すると既存接続を終了し、新しい接続も受け付けません。

## 共通形式

要求には、呼出元が応答を対応付けるための任意の `requestId` を指定できます。

```json
{"protocol":"departure-board-maker.train-control/1","requestId":"req-001","command":"ping"}
```

成功応答:

```json
{"protocol":"departure-board-maker.train-control/1","requestId":"req-001","ok":true,"command":"ping","data":{"serverTime":"2026-10-14T12:34:56.0000000+09:00"}}
```

失敗応答:

```json
{"protocol":"departure-board-maker.train-control/1","requestId":"req-001","ok":false,"error":{"code":"NOT_FOUND","message":"条件に一致する列車がありません。","matched":0}}
```

更新は一致する列車が1本の場合だけ実行します。0本なら `NOT_FOUND`、2本以上なら
`AMBIGUOUS_MATCH` を返し、列車情報は変更しません。

## シミュレーション時刻

現在のシミュレーション時刻を取得します。

```json
{"protocol":"departure-board-maker.train-control/1","requestId":"clock-1","command":"getSimulationTime"}
```

応答の `data` には `simulationTime`、`isRunning`、`speedMultiplier` が含まれます。

```json
{"protocol":"departure-board-maker.train-control/1","requestId":"clock-1","ok":true,"command":"getSimulationTime","data":{"simulationTime":"10:03:00","isRunning":true,"speedMultiplier":2.5}}
```

シミュレーション時刻を変更します。設定後も時計の再生／一時停止状態と倍率は維持されます。

```json
{"protocol":"departure-board-maker.train-control/1","requestId":"clock-2","command":"setSimulationTime","simulationTime":"15:24:30"}
```

時刻は `HH:mm` または `HH:mm:ss` 形式で指定します。変更はアプリの時計、列車選択、
運行フェーズ、プレビュー、全画面表示へ即時反映されます。

## 列車の特定方法

### 1. 列車番号

`mode` に `trainNumber` を指定します。列車番号は前後の空白と英字の大小を無視して照合します。

```json
"selector":{"mode":"trainNumber","trainNumber":"1234M"}
```

同じ列車番号が複数存在する場合は曖昧一致として更新しません。その場合は次の複合条件を使用します。

### 2. 発時刻・種別・行先の組み合わせ

`mode` に `composite` を指定します。3項目すべての完全一致で照合します。

```json
"selector":{
  "mode":"composite",
  "departureTime":"10:03:00",
  "trainType":"快速",
  "destination":"東京"
}
```

時刻は `HH:mm` または `HH:mm:ss` 形式です。

## 列車情報の取得

```json
{"protocol":"departure-board-maker.train-control/1","requestId":"get-1","command":"getTrain","selector":{"mode":"trainNumber","trainNumber":"1234M"}}
```

## 列車情報の更新

`changes` に含めた項目だけを更新します。照合は更新前の値で行われます。

```json
{
  "protocol":"departure-board-maker.train-control/1",
  "requestId":"update-1",
  "command":"updateTrain",
  "selector":{"mode":"trainNumber","trainNumber":"1234M"},
  "changes":{
    "departureTime":"10:05:30",
    "arrivalTime":"10:04:00",
    "trainNumber":"1234M",
    "trainName":"あおば",
    "trainNameNumber":"12",
    "trainType":"快速",
    "destination":"東京",
    "platform":"2番線",
    "delaySeconds":150,
    "formationCars":10,
    "remarks":"途中駅で接続待ち",
    "isPassing":false
  }
}
```

更新可能な全項目:

| 項目 | 型・範囲 | 内容 |
|---|---|---|
| `sourceKey` | 文字列 | OuDia読込元の識別子 |
| `departureTime` | `HH:mm[:ss]` | 発時刻 |
| `arrivalTime` | `HH:mm[:ss]` または `null` | 着時刻 |
| `trainNumber` | 文字列 | 列車番号 |
| `trainName` | 文字列 | 列車名 |
| `trainNameNumber` | 文字列 | 号数 |
| `destination` | 文字列 | 行先 |
| `platform` | 文字列 | 表示用番線 |
| `platformStationIndex` | -1以上の整数 | OuDia上の物理駅内部番号。未設定は-1 |
| `platformTrackIndex` | -1以上の整数 | OuDia上の番線内部番号。未設定は-1 |
| `trainType` | 文字列 | 列車種別 |
| `delaySeconds` | 0～86400 | 秒単位の遅延 |
| `delayMinutes` | 0～1440 | 分単位の遅延。秒指定がない場合は秒へ変換 |
| `formationCars` | 0～99 | 編成両数 |
| `remarks` | 文字列 | 備考。文字書式構文も使用可能 |
| `isPassing` | 真偽値 | 通過列車か |
| `isPassageTimeEstimated` | 真偽値 | 通過時刻が推定値か |

`delaySeconds` と `delayMinutes` を同時に送る場合は、同じ遅延を表す値にしてください。

## プロトコル情報の取得

`describe` は使用可能な照合方式と更新項目を返します。

```json
{"protocol":"departure-board-maker.train-control/1","requestId":"describe-1","command":"describe"}
```

## PowerShellからの最小例

```powershell
$pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', 'DepartureBoardMaker.TrainControl.v1', [System.IO.Pipes.PipeDirection]::InOut)
$pipe.Connect(3000)
$writer = [System.IO.StreamWriter]::new($pipe, [System.Text.UTF8Encoding]::new($false), 4096, $true)
$reader = [System.IO.StreamReader]::new($pipe, [System.Text.UTF8Encoding]::new($false), $false, 4096, $true)
$writer.AutoFlush = $true
$writer.WriteLine('{"protocol":"departure-board-maker.train-control/1","requestId":"ps-1","command":"updateTrain","selector":{"mode":"composite","departureTime":"10:03:00","trainType":"快速","destination":"東京"},"changes":{"delaySeconds":120,"remarks":"2分遅れ"}}')
$reader.ReadLine()
$reader.Dispose()
$writer.Dispose()
$pipe.Dispose()
```

外部更新は画面へ即時反映され、アプリ内の「元に戻す」の対象にもなります。DBSファイルへ
永続化するには、外部更新後にアプリで保存してください。
