using DepartureBoardSimulator.Models;
using DepartureBoardSimulator.Services;

if (args.Length != 2)
    throw new ArgumentException("sample.oud2 と sample2.oud2 のパスを指定してください。");

var importer = new OudiaSecondV2Importer();
var large = await importer.ImportAsync(args[0]);
var small = await importer.ImportAsync(args[1]);

Assert(large.FileType == "OuDiaSecond.1.17", "sample.oud2 のFileType");
Assert(large.Stations.Count == 93, "sample.oud2 の駅数");
Assert(large.TrainTypes.Count == 56, "sample.oud2 の列車種別数");
Assert(large.Diagrams.Count == 3, "sample.oud2 のダイヤ数");

Assert(small.Stations.Count == 38, "sample2.oud2 の駅数");
Assert(small.TrainTypes.Count == 13, "sample2.oud2 の列車種別数");
Assert(small.Diagrams.Count == 2, "sample2.oud2 のダイヤ数");
var departures = small.GetDepartures("平日ダイヤ", 13, "Kudari");
Assert(small.Stations[13].Name == "団扇町", "選択駅名");
Assert(departures.Count == 5, "団扇町・平日・下りの発車本数");
Assert(departures[0].TrainNumber == "101", "最初の列車番号");
Assert(departures[0].DepartureTime == new TimeSpan(0, 37, 0), "最初の発時刻");
var timeTile = new BoardTile { ContentSource = TileContentSource.DepartureTime };
var destinationTile = new BoardTile { ContentSource = TileContentSource.Destination, Prefix = "行先 " };
var secondTrainTile = new BoardTile { ContentSource = TileContentSource.TrainNumber, DepartureOffset = 1 };
Assert(TileContentResolver.Resolve(timeTile, departures, TimeSpan.Zero) == "00:37", "発時刻セルの解決");
Assert(TileContentResolver.Resolve(destinationTile, departures, TimeSpan.Zero).StartsWith("行先 "), "前置文字付き行先セルの解決");
Assert(TileContentResolver.Resolve(secondTrainTile, departures, TimeSpan.Zero) == "303", "2本目の列車番号セルの解決");

var informationProject = new BoardProject
{
    StationName = "団扇町",
    NoticeText = "本日もご利用ありがとうございます。",
    Departures = [new Departure { DepartureTime = new TimeSpan(10, 0, 0), DelayMinutes = 7 }]
};
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.StationName }, informationProject, new TimeSpan(9, 0, 0)) == "団扇町", "駅名セルの解決");
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.CurrentTime }, informationProject, new TimeSpan(9, 8, 7)) == "09:08:07", "現在時刻セルの解決");
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayStatus }, informationProject, new TimeSpan(9, 0, 0)) == "約7分遅れ", "遅延セルの解決");
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.Notice }, informationProject, new TimeSpan(9, 0, 0)).StartsWith("本日も"), "案内セルの解決");

var styleProject = new BoardProject
{
    Departures = [new Departure { DepartureTime = new TimeSpan(10, 0, 0), Type = "特急" }],
    TrainStyleRules =
    [
        new TrainStyleRule { Name = "特急", TrainType = "特急", TextColor = "#FFFF0000", FontSizeMultiplier = 1.2, Priority = 10 },
        new TrainStyleRule { Name = "遅延", MinimumDelayMinutes = 1, TextColor = "#FFFFFF00", Priority = 100 }
    ]
};
var styledTile = new BoardTile { ContentSource = TileContentSource.TrainType, FontSize = 20, TextColor = "#FFFFFFFF" };
var typeStyle = TileStyleResolver.Resolve(styledTile, styleProject, new TimeSpan(9, 0, 0));
Assert(typeStyle.TextColor == "#FFFF0000" && typeStyle.FontSize == 24, "列車種別スタイルの適用");
styleProject.Departures[0].DelayMinutes = 5;
Assert(TileStyleResolver.Resolve(styledTile, styleProject, new TimeSpan(9, 0, 0)).TextColor == "#FFFFFF00", "遅延スタイルの優先適用");

var cloneSource = new BoardScene { Name = "複製元", Tiles = [new BoardTile { Text = "A" }] };
var clonedScene = ProjectStore.CloneScene(cloneSource);
Assert(clonedScene.Id != cloneSource.Id && clonedScene.Tiles[0] != cloneSource.Tiles[0], "シーンのディープコピー");
var restoredStyleProject = ProjectStore.Deserialize(ProjectStore.Serialize(styleProject));
Assert(restoredStyleProject.TrainStyleRules.Count == 2, "表示スタイルの保存・復元");

var legacyJson = """
{
  "Rows": 1, "Columns": 1, "RowHeights": [40], "ColumnWidths": [120],
  "Scenes": [{ "Name": "旧形式", "Tiles": [{ "Text": "旧データ", "FontSize": 18 }] }]
}
""";
var migrated = ProjectStore.Deserialize(legacyJson);
Assert(migrated.Scenes[0].Frames.Count == 1 && migrated.Scenes[0].Frames[0].Tiles[0].TextRuns[0].Text == "旧データ",
    "旧Tiles形式からフレーム・文字要素への移行");
var newJson = ProjectStore.Serialize(migrated);
Assert(newJson.Contains("\"Frames\"") && !newJson.Contains("\"Tiles\": null"), "新フレーム形式での保存");

var multiRunTile = new BoardTile
{
    TextRuns =
    [
        new BoardTextRun { Name = "接頭", Text = "急行 ", TextColor = "#FFFF0000", FontFamily = "Meiryo" },
        new BoardTextRun
        {
            Name = "行先", ContentSource = TileContentSource.Destination, Text = "行先: {value}", UseCustomText = true,
            BreakBefore = true, TextColor = "#FFFFFFFF", FontFamily = "Yu Gothic UI"
        }
    ]
};
var multiRunProject = new BoardProject { Departures = [new Departure { DepartureTime = new TimeSpan(10, 0, 0), Destination = "東京" }] };
Assert(TileContentResolver.Resolve(multiRunTile.TextRuns[1], multiRunProject, TimeSpan.Zero) == "行先: 東京",
    "OuDia値の表示テンプレート");
Assert(multiRunTile.TextRuns[1].BreakBefore && multiRunTile.TextRuns.Select(run => run.TextColor).Distinct().Count() == 2 &&
       multiRunTile.TextRuns.Select(run => run.FontFamily).Distinct().Count() == 2,
    "途中改行・途中色・途中フォント用文字要素");

var frameScene = new BoardScene
{
    Frames =
    [
        new BoardFrame { Name = "A", DurationSeconds = 1, Tiles = [new BoardTile { RowSpan = 1, ColumnSpan = 1, TextRuns = [new BoardTextRun { ContentSource = TileContentSource.TrainType, Text = "特急", UseCustomText = true }] }] },
        new BoardFrame { Name = "B", DurationSeconds = 2, Tiles = [new BoardTile { RowSpan = 2, ColumnSpan = 2, TextRuns = [new BoardTextRun { ContentSource = TileContentSource.TrainType, Text = "快速", UseCustomText = true }] }] },
        new BoardFrame { Name = "C", DurationSeconds = 3 }
    ]
};
Assert(FrameSequenceEngine.GetActiveFrame(frameScene, TimeSpan.FromSeconds(0.5))?.Name == "A", "任意フレーム1の表示");
Assert(FrameSequenceEngine.GetActiveFrame(frameScene, TimeSpan.FromSeconds(1.5))?.Name == "B", "任意フレーム2の表示");
Assert(FrameSequenceEngine.GetActiveFrame(frameScene, TimeSpan.FromSeconds(3.5))?.Name == "C", "任意フレーム3の表示");
Assert(frameScene.Frames[0].Tiles[0].ColumnSpan != frameScene.Frames[1].Tiles[0].ColumnSpan, "フレームごとのセル結合状態");
Assert(frameScene.Frames[0].Tiles[0].TextRuns[0].Text != frameScene.Frames[1].Tiles[0].TextRuns[0].Text,
    "フレームごとの列車種別表示カスタマイズ");

var ledProject = new BoardProject
{
    LedModeEnabled = true, LedScale = 6, LedDotDiameter = 0.65,
    Scenes = [new BoardScene { Tiles = [new BoardTile { UseLedEffect = false }] }]
};
var ledRestored = ProjectStore.Deserialize(ProjectStore.Serialize(ledProject));
Assert(ledRestored.LedModeEnabled && ledRestored.LedScale == 6 && Math.Abs(ledRestored.LedDotDiameter - 0.65) < 0.001,
    "LEDモード設定の保存・復元");
Assert(!ledRestored.Scenes[0].Frames[0].Tiles[0].UseLedEffect, "セル単位のLED表現除外設定");

var phaseScene = new BoardScene { Name = "発車直前" };
var phaseProject = new BoardProject
{
    DepartureRowAdvanceSeconds = 5,
    Scenes = [phaseScene],
    Departures =
    [
        new Departure { DepartureTime = new TimeSpan(10, 0, 0), DelayMinutes = 5, Type = "急行" },
        new Departure { DepartureTime = new TimeSpan(10, 10, 0), Type = "普通" }
    ],
    DeparturePhaseRules =
    [
        new DeparturePhaseRule { Name = "案内", RelativeStartSeconds = -120, RelativeEndSeconds = -31, StatusText = "発車まで{minutes}分", TextColor = "#FFFFFF00", Priority = 10 },
        new DeparturePhaseRule { Name = "直前", RelativeStartSeconds = -30, RelativeEndSeconds = 0, StatusText = "まもなく発車", AnimationType = TileAnimationType.BlinkDiscrete, UseSceneOverride = true, SceneId = phaseScene.Id, Priority = 20 },
        new DeparturePhaseRule { Name = "発車済", RelativeStartSeconds = 1, RelativeEndSeconds = 5, StatusText = "発車しました", Priority = 30 }
    ]
};
var delayedDeparture = phaseProject.Departures[0];
Assert(DeparturePhaseEngine.GetEffectiveDepartureTime(delayedDeparture) == new TimeSpan(10, 5, 0), "遅延を反映した実発車時刻");
Assert(DeparturePhaseEngine.GetStatusText(phaseProject, delayedDeparture, new TimeSpan(10, 3, 0)) == "発車まで2分", "発車案内フェーズ");
Assert(DeparturePhaseEngine.GetStatusText(phaseProject, delayedDeparture, new TimeSpan(10, 4, 40)) == "まもなく発車", "発車直前フェーズ");
Assert(DeparturePhaseEngine.GetSceneOverride(phaseProject, new TimeSpan(10, 4, 40)) == phaseScene, "フェーズによるシーン切替");
Assert(DeparturePhaseEngine.GetStatusText(phaseProject, delayedDeparture, new TimeSpan(10, 5, 3)) == "発車しました", "発車済みフェーズ");
Assert(SceneRuleEngine.IsMatch(new DisplayRule
{
    TriggerType = SceneTriggerType.RelativeToDeparture, RelativeStartSeconds = -60, RelativeEndSeconds = 0
}, phaseProject.Departures, new TimeSpan(10, 4, 30)), "遅延を反映した発車基準シーンルール");
Assert(TileContentResolver.GetUpcoming(phaseProject, new TimeSpan(10, 5, 3)).First() == delayedDeparture, "発車後の行保持");
Assert(TileContentResolver.GetUpcoming(phaseProject, new TimeSpan(10, 5, 6)).First() == phaseProject.Departures[1], "保持終了後の行繰り上げ");
var phaseStyle = TileStyleResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DeparturePhase }, phaseProject, new TimeSpan(10, 4, 40));
Assert(phaseStyle.AnimationOverride == TileAnimationType.BlinkDiscrete, "フェーズによる表示演出");

var editScene = new BoardScene
{
    Tiles =
    [
        new() { Row = 0, Column = 0, Text = "A" },
        new() { Row = 0, Column = 1, Text = "B" },
        new() { Row = 1, Column = 0, Text = "C" },
        new() { Row = 1, Column = 1, Text = "D" }
    ]
};
var merged = BoardLayoutService.Merge(editScene, 0, 0, 1, 1, out var mergeError);
Assert(mergeError.Length == 0 && merged is not null, "2×2セルの結合");
var mergedTile = merged ?? throw new InvalidOperationException("結合セルが生成されませんでした。");
Assert(editScene.Tiles.Count == 1 && mergedTile.RowSpan == 2 && mergedTile.ColumnSpan == 2, "結合後のセル範囲");
Assert(BoardLayoutService.Unmerge(editScene, 1, 1), "結合セル内部からの結合解除");
Assert(mergedTile.RowSpan == 1 && mergedTile.ColumnSpan == 1, "結合解除後のセル範囲");

var layoutProject = new BoardProject { Rows = 2, Columns = 2, RowHeights = [80, 90], ColumnWidths = [100, 110], Scenes = [editScene] };
BoardLayoutService.RemoveLastRow(layoutProject);
BoardLayoutService.RemoveLastColumn(layoutProject);
Assert(layoutProject.Rows == 1 && layoutProject.Columns == 1, "行列の削除");

var realBase = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
var simulatedBase = new DateTime(2026, 1, 1, 10, 0, 0);
var clock = new SimulationClock(simulatedBase, realBase);
clock.SetSpeed(10, realBase);
clock.Tick(realBase.AddSeconds(2));
Assert(clock.Current == simulatedBase.AddSeconds(20), "10倍速でのシミュレーション時刻進行");
clock.Toggle();
clock.Tick(realBase.AddSeconds(5));
Assert(clock.Current == simulatedBase.AddSeconds(20), "一時停止中の時刻固定");

var normalScene = new BoardScene { Name = "通常" };
var beforeScene = new BoardScene { Name = "発車前" };
var afterScene = new BoardScene { Name = "発車後" };
var ruleProject = new BoardProject
{
    Scenes = [normalScene, beforeScene, afterScene],
    Departures = [new Departure { DepartureTime = new TimeSpan(10, 15, 0) }],
    Rules =
    [
        new DisplayRule { Name = "通常", Start = new TimeOnly(0, 0), End = new TimeOnly(0, 0), SceneId = normalScene.Id },
        new DisplayRule { Name = "発車60秒前", TriggerType = SceneTriggerType.RelativeToDeparture, RelativeStartSeconds = -60, RelativeEndSeconds = 0, Priority = 10, SceneId = beforeScene.Id },
        new DisplayRule { Name = "発車30秒後", TriggerType = SceneTriggerType.RelativeToDeparture, RelativeStartSeconds = 1, RelativeEndSeconds = 30, Priority = 10, SceneId = afterScene.Id }
    ]
};
Assert(SceneRuleEngine.GetActiveScene(ruleProject, new TimeSpan(10, 14, 30)) == beforeScene, "発車前シーンへの切替");
Assert(SceneRuleEngine.GetActiveScene(ruleProject, new TimeSpan(10, 15, 10)) == afterScene, "発車後シーンへの切替");
Assert(SceneRuleEngine.GetActiveScene(ruleProject, new TimeSpan(10, 16, 0)) == normalScene, "通常シーンへの復帰");

var animationTile = new BoardTile { AnimationIntervalSeconds = 2, ScrollSpeed = 60 };
Assert(!TileAnimationEngine.IsAlternateFrame(animationTile, TimeSpan.FromSeconds(1.99)), "交互表示の第1表示");
Assert(TileAnimationEngine.IsAlternateFrame(animationTile, TimeSpan.FromSeconds(2)), "交互表示の第2表示への切替");
Assert(!TileAnimationEngine.IsAlternateFrame(animationTile, TimeSpan.FromSeconds(4)), "交互表示の第1表示への復帰");
Assert(TileAnimationEngine.IsDiscreteBlinkVisible(animationTile, TimeSpan.FromSeconds(1.99)), "表示／非表示点滅の表示期間");
Assert(!TileAnimationEngine.IsDiscreteBlinkVisible(animationTile, TimeSpan.FromSeconds(2)), "表示／非表示点滅の非表示期間");
animationTile.AnimationIntervalSeconds = 0.01;
animationTile.ScrollSpeed = 5000;
Assert(TileAnimationEngine.GetIntervalSeconds(animationTile) == 0.2, "表示間隔の下限補正");
Assert(TileAnimationEngine.GetScrollSpeed(animationTile) == 2000, "スクロール速度の上限補正");

Console.WriteLine($"OK: {large.RouteName} {large.Stations.Count}駅/{large.Diagrams.Count}ダイヤ");
Console.WriteLine($"OK: {small.RouteName} {small.Stations.Count}駅/{small.Diagrams.Count}ダイヤ");
Console.WriteLine($"OK: 団扇町 平日ダイヤ 下り {departures.Count}本、初列車 {departures[0].TrainNumber} {departures[0].DepartureTime:hh\\:mm}");
Console.WriteLine("OK: セル割当 発時刻/行先/列車番号");
Console.WriteLine("OK: 駅名/現在時刻/遅延/案内セル");
Console.WriteLine("OK: 種別・遅延スタイル、シーン複製、スタイル保存");
Console.WriteLine("OK: 旧形式移行、複数文字・フォント・途中色、任意フレーム、フレーム別結合、セル別LED設定");
Console.WriteLine("OK: 遅延反映、運行フェーズ、シーン切替、行保持・繰り上げ");
Console.WriteLine("OK: セル結合/解除、行列削除");
Console.WriteLine("OK: 倍率時刻進行、一時停止、発車前後のシーン切替");
Console.WriteLine("OK: 横スクロール速度、フェード点滅、表示／非表示点滅、交互表示間隔");

static void Assert(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException($"検証失敗: {description}");
}
