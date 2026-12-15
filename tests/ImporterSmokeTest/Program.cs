using DepartureBoardMaker.Models;
using DepartureBoardMaker.Services;

if (args.Length is < 2 or > 3)
    throw new ArgumentException("sample.oud2 と sample2.oud2 のパスを指定してください。");

var importer = new OudiaSecondV2Importer();
var large = await importer.ImportAsync(args[0]);
var small = await importer.ImportAsync(args[1]);

var coincidentTime = new TimeSpan(7, 59, 55);
var down = new Departure
{
    SourceKey = "down", DepartureTime = coincidentTime, Type = "準急", Destination = "大谷",
    Platform = "2", PlatformStationIndex = 8, PlatformTrackIndex = 1
};
Departure FreshUp() => new()
{
    SourceKey = "up", DepartureTime = coincidentTime, Type = "急行", Destination = "今宿芝居町",
    Platform = "3", PlatformStationIndex = 8, PlatformTrackIndex = 2
};
var savedDown = new Departure
{
    SourceKey = "down", DepartureTime = coincidentTime, Type = "準急", Destination = "大谷",
    Platform = "2", FormationCars = 8
};
var up = FreshUp();
OudiaDepartureEdits.Restore([down, up], [savedDown]);
Assert(up.Platform == "3" && up.FormationCars == 0 && down.FormationCars == 8,
    "無番号・同時刻の別列車へ編集内容を引き継がない");
var savedDuplicate = new Departure
{
    SourceKey = "up", DepartureTime = coincidentTime, Type = "準急", Destination = "大谷",
    Platform = "2", Remarks = "備考を保持"
};
up = FreshUp();
OudiaDepartureEdits.Restore([down, up], [savedDown, savedDuplicate]);
Assert(up.Platform == "3" && up.Destination == "今宿芝居町" && up.Remarks == "備考を保持",
    "旧版で複製された表示を原ダイヤへ戻し、備考を保持する");

if (args.Length == 3)
{
    var fixture = await ProjectStore.LoadAsync(args[2]);
    var source = await importer.ImportAsync(fixture.OudiaFilePath);
    var station = source.Stations.Select((item, index) => (item, index))
        .First(pair => pair.item.Name == fixture.OudiaStationName).index;
    var imported = source.GetDeparturesAllDirections(fixture.OudiaDiagramName, station, includePassing: true);
    OudiaDepartureEdits.Restore(imported, fixture.Departures);
    fixture.Departures = imported.ToList();
    var atTime = DepartureDisplayService.GetVisibleDepartures(fixture)
        .Where(train => train.DepartureTime == coincidentTime).ToList();
    Assert(atTime.Count == 1 && atTime[0].Destination == "大谷" && atTime[0].Platform == "2",
        "大角7:59:55は指定番線1・2の下り準急だけ出る");
    Console.WriteLine("OK: okado_down.dbs 大角7:59:55発は準急大谷行き1本");
}

Assert(large.FileType == "OuDiaSecond.1.17", "sample.oud2 のFileType");
Assert(large.Stations.Count == 93, "sample.oud2 の駅数");
Assert(large.TrainTypes.Count == 56, "sample.oud2 の列車種別数");
Assert(large.Diagrams.Count == 3, "sample.oud2 のダイヤ数");

Assert(small.Stations.Count == 38, "sample2.oud2 の駅数");
Assert(small.TrainTypes.Count == 13, "sample2.oud2 の列車種別数");
Assert(small.Diagrams.Count == 2, "sample2.oud2 のダイヤ数");
var departures = small.GetDepartures("平日ダイヤ", 13, "Kudari");
var departuresWithPassing = small.GetDepartures("平日ダイヤ", 13, "Kudari", includePassing: true);
Assert(small.Stations[13].Name == "団扇町", "選択駅名");
Assert(departures.Count > 5, "団扇町・平日・下りで分岐側を含む発車本数");
Assert(departuresWithPassing.Count >= departures.Count && departuresWithPassing.Count(item => item.IsPassing) == departuresWithPassing.Count - departures.Count,
    "通過列車を含むOuDia抽出");
Assert(departures.Any(item => item.TrainNumber == "101" && item.DepartureTime == new TimeSpan(0, 37, 0)),
    "従来の本線側列車も保持");
Assert(departures.All(item => !string.IsNullOrWhiteSpace(item.SourceKey)), "OuDia列車の再読込用識別子");
Assert(departures.All(item => item.PlatformStationIndex >= 0 && item.PlatformTrackIndex >= 0),
    "OuDia列車の内部番線識別子");
var firstNobori = small.Diagrams.First(item => item.Name == "平日ダイヤ").Trains
    .First(train => train.Direction == "Nobori" && train.Number == "102");
Assert(firstNobori.StationTimes[20].Departure == new TimeSpan(0, 28, 0) &&
       firstNobori.StationTimes[13].Arrival == new TimeSpan(0, 48, 0) &&
       firstNobori.StationTimes[24].Handling == 0,
    "上りEkiJikokuを路線の物理駅順へ反転");
var firstNoboriDeparture = small.GetDepartures("平日ダイヤ", 20, "Nobori", includePassing: true)
    .Single(item => item.TrainNumber == "102");
Assert(firstNoboriDeparture.DepartureTime == new TimeSpan(0, 28, 0) && firstNoboriDeparture.Destination == "団扇町",
    "上り列車を正しい駅・時刻・行先で取得");
Assert(small.GetDepartures("平日ダイヤ", 0, "Nobori", includePassing: true).Count == 0 &&
       small.GetDepartures("平日ダイヤ", 37, "Kudari", includePassing: true).Count == 0,
    "列車が存在しない方面へ反対方向の列車を混入しない");

var branchStationIndex = Enumerable.Range(0, small.Stations.Count)
    .First(index => small.Stations[index].BranchCoreStationIndex is not null);
var branchCoreStationIndex = small.Stations[branchStationIndex].BranchCoreStationIndex!.Value;
var connectedFromCore = small.GetConnectedStationIndices(branchCoreStationIndex);
var connectedFromBranch = small.GetConnectedStationIndices(branchStationIndex);
Assert(connectedFromCore.Contains(branchStationIndex) && connectedFromCore.SequenceEqual(connectedFromBranch),
    "分岐元・派生駅の双方向かつ推移的な同一駅判定");
var branchOnlyTrain = small.Diagrams[0].Trains.FirstOrDefault(train =>
    train.StationTimes[branchCoreStationIndex].Handling == 0 && connectedFromCore
        .Where(index => index != branchCoreStationIndex)
        .Any(index => train.StationTimes[index].Handling is 1 or 2 &&
            (train.StationTimes[index].Departure is not null || train.StationTimes[index].Arrival is not null)));
Assert(branchOnlyTrain is not null && small.GetDepartures(small.Diagrams[0].Name, branchCoreStationIndex,
        branchOnlyTrain.Direction, includePassing: true).Any(item => item.TrainNumber == branchOnlyTrain.Number),
    "分岐側だけを通る列車も分岐元駅から取得");
var allDirections = small.GetDeparturesAllDirections("平日ダイヤ", branchCoreStationIndex, includePassing: true);
var kudariAtBranch = small.GetDepartures("平日ダイヤ", branchCoreStationIndex, "Kudari", includePassing: true);
var noboriAtBranch = small.GetDepartures("平日ダイヤ", branchCoreStationIndex, "Nobori", includePassing: true);
Assert(allDirections.Count == kudariAtBranch.Count + noboriAtBranch.Count,
    "番線指定用の全方面抽出");

var estimatedTimeDocument = new OudiaDocument("OuDiaSecond.test", "推定試験線",
    [
        new OudiaStation("前駅", ["1"], null, null),
        new OudiaStation("通過駅", ["2"], null, null),
        new OudiaStation("次駅", ["1"], null, null)
    ], ["普通"],
    [new OudiaDiagram("試験ダイヤ",
        [new OudiaTrain("Kudari", "T1", "", "", 0,
            [
                new OudiaStationTime(1, null, new TimeSpan(10, 0, 0), 0),
                new OudiaStationTime(2, null, null, 0),
                new OudiaStationTime(1, new TimeSpan(10, 10, 0), null, 0)
            ])])]);
var estimatedPassing = estimatedTimeDocument.GetDepartures("試験ダイヤ", 1, "Kudari", includePassing: true).Single();
Assert(estimatedPassing.IsPassing && estimatedPassing.IsPassageTimeEstimated &&
       estimatedPassing.DepartureTime == new TimeSpan(10, 5, 0),
    "時刻未設定の通過列車を前後駅時刻から補間");

var tileDepartures = departures.OrderBy(item => item.DepartureTime).Take(2).ToList();
var timeTile = new BoardTile { ContentSource = TileContentSource.DepartureTime };
var destinationTile = new BoardTile { ContentSource = TileContentSource.Destination, Prefix = "行先 " };
var secondTrainTile = new BoardTile { ContentSource = TileContentSource.TrainNumber, DepartureOffset = 1 };
Assert(TileContentResolver.Resolve(timeTile, tileDepartures, TimeSpan.Zero) == tileDepartures[0].DepartureTime.ToString(@"hh\:mm"), "発時刻セルの解決");
Assert(TileContentResolver.Resolve(destinationTile, tileDepartures, TimeSpan.Zero).StartsWith("行先 "), "前置文字付き行先セルの解決");
Assert(TileContentResolver.Resolve(secondTrainTile, tileDepartures, TimeSpan.Zero) == tileDepartures[1].TrainNumber, "2本目の列車番号セルの解決");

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
var emptyDecoratedRun = new BoardTextRun
{
    ContentSource = TileContentSource.Remarks, Prefix = "【", Suffix = "】"
};
Assert(TileContentResolver.Resolve(emptyDecoratedRun, informationProject, new TimeSpan(9, 0, 0)) == "",
    "本文が空なら前置文字・後置文字も表示しない");
Assert(TileContentResolver.Resolve(new BoardTextRun { Text = "", Prefix = "前", Suffix = "後" },
           informationProject, new TimeSpan(9, 0, 0)) == "",
    "固定文字の本文が空の場合も前置文字・後置文字を表示しない");
emptyDecoratedRun.UseCustomText = true;
emptyDecoratedRun.Text = "運休";
Assert(TileContentResolver.Resolve(emptyDecoratedRun, informationProject, new TimeSpan(9, 0, 0)) == "",
    "元本文が空ならカスタム文字列があっても前置文字・後置文字を表示しない");
informationProject.Departures[0].Remarks = "運転変更";
Assert(TileContentResolver.Resolve(emptyDecoratedRun, informationProject, new TimeSpan(9, 0, 0)) == "【運休】",
    "元本文がある場合はカスタム文字列と前置文字・後置文字を表示");
informationProject.Departures[0].Remarks = "";
informationProject.Departures[0].DelaySeconds = 95;
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayDuration }, informationProject, new TimeSpan(9, 0, 0)) == "1分",
    "遅延時分は既定で分まで表示");
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayOrDepartureTime }, informationProject, new TimeSpan(9, 0, 0)) == "約1分遅れ",
    "遅延時は分までの遅延情報を表示");
informationProject.ShowDelayInWholeMinutes = false;
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayDuration }, informationProject, new TimeSpan(9, 0, 0)) == "1分35秒",
    "設定により秒単位の遅延時分も表示");
informationProject.ShowDelayInWholeMinutes = true;
informationProject.IncludePassingTrains = true;
informationProject.Departures[0].IsPassing = true;
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayDuration }, informationProject, new TimeSpan(9, 0, 0)) == "",
    "通過列車の遅延時分は空欄表示");
informationProject.Departures[0].IsPassing = false;
informationProject.DelayDisplayThresholdMinutes = 2;
informationProject.Departures[0].DelaySeconds = 119;
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayStatus }, informationProject, new TimeSpan(9, 0, 0)) == "定刻" &&
       TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayDuration }, informationProject, new TimeSpan(9, 0, 0)) == "" &&
       TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayOrDepartureTime }, informationProject, new TimeSpan(9, 0, 0)) == "10:00",
    "閾値未満の遅延を表示上は定刻扱い");
informationProject.Departures[0].DelaySeconds = 120;
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayDuration }, informationProject, new TimeSpan(9, 0, 0)) == "2分",
    "分単位の閾値と同値の遅延を遅延扱いで表示");
informationProject.UseMajorDelayDisplay = true;
informationProject.MajorDelayThresholdMinutes = 2;
informationProject.DelayDisplayThresholdMinutes = 0;
informationProject.Departures[0].DelaySeconds = 120;
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayDuration }, informationProject, new TimeSpan(9, 0, 0)) == "大幅" &&
       TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayStatus }, informationProject, new TimeSpan(9, 0, 0)) == "大幅遅れ" &&
       TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayOrDepartureTime }, informationProject, new TimeSpan(9, 0, 0)) == "大幅遅れ",
    "設定時間と同値以上の遅延を大幅表示");
informationProject.HidePrefixForMajorDelay = true;
Assert(TileContentResolver.Resolve(new BoardTextRun
       {
           ContentSource = TileContentSource.DelayDuration, Prefix = "遅れ", Suffix = "です"
       }, informationProject, new TimeSpan(9, 0, 0)) == "大幅です",
    "大幅遅れ時に前置文字だけを非表示");
informationProject.UseMajorDelayDisplay = false;
informationProject.HidePrefixForMajorDelay = false;
informationProject.Departures[0].DelaySeconds = 0;
informationProject.Departures[0].DelayMinutes = 0;
informationProject.DelayDisplayThresholdMinutes = 0;
Assert(TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayDuration }, informationProject, new TimeSpan(9, 0, 0)) == "" &&
       TileContentResolver.Resolve(new BoardTile { ContentSource = TileContentSource.DelayOrDepartureTime }, informationProject, new TimeSpan(9, 0, 0)) == "10:00",
    "定刻時は遅延時分を隠して発時刻を表示");

var serviceDayProject = new BoardProject
{
    UseServiceDayBoundary = true, ServiceDayBoundary = new TimeSpan(3, 0, 0),
    Departures =
    [
        new Departure { TrainNumber = "終電", DepartureTime = new TimeSpan(1, 0, 0) },
        new Departure { TrainNumber = "始発", DepartureTime = new TimeSpan(5, 0, 0) }
    ]
};
Assert(!TileContentResolver.GetUpcoming(serviceDayProject, new TimeSpan(2, 0, 0)).Any(),
    "日付境界前の終電後に翌営業日の始発を表示しない");
Assert(TileContentResolver.GetUpcoming(serviceDayProject, new TimeSpan(3, 0, 0)).First().TrainNumber == "始発",
    "日付境界到達後に新営業日の始発を表示");
var thresholdOrderProject = new BoardProject
{
    DelayDisplayThresholdMinutes = 2,
    Departures =
    [
        new Departure { TrainNumber = "A", DepartureTime = new TimeSpan(10, 0, 0), DelaySeconds = 95 },
        new Departure { TrainNumber = "B", DepartureTime = new TimeSpan(10, 1, 0) }
    ]
};
Assert(TileContentResolver.GetUpcoming(thresholdOrderProject, new TimeSpan(9, 59, 0)).First().TrainNumber == "B" &&
       TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.DelayStatus },
           thresholdOrderProject, new TimeSpan(9, 59, 0)) == "定刻",
    "遅延表示閾値に関係なく実遅延で列車順を入れ替える");
var arrivalBasisDeparture = new Departure
{
    ArrivalTime = new TimeSpan(9, 58, 0), DepartureTime = new TimeSpan(10, 0, 0)
};
var arrivalBasisRule = new DeparturePhaseRule
{
    TimeBasis = DeparturePhaseTimeBasis.Arrival, RelativeStartSeconds = -30, RelativeEndSeconds = 30
};
var arrivalBasisProject = new BoardProject
{
    Departures = [arrivalBasisDeparture], DeparturePhaseRules = [arrivalBasisRule]
};
Assert(DeparturePhaseEngine.GetActivePhase(arrivalBasisProject, arrivalBasisDeparture, new TimeSpan(9, 58, 0)) == arrivalBasisRule,
    "運行フェーズの到着時刻基準");
arrivalBasisDeparture.ArrivalTime = null;
Assert(DeparturePhaseEngine.GetActivePhase(arrivalBasisProject, arrivalBasisDeparture, new TimeSpan(10, 0, 0)) == arrivalBasisRule,
    "到着時刻未設定時の発時刻代用");

var detailedDeparture = new Departure
{
    DepartureTime = new TimeSpan(10, 0, 0), Type = "回送", Destination = "車庫", Platform = "2",
    PlatformStationIndex = 13, PlatformTrackIndex = 1,
    FormationCars = 10, Remarks = "当駅止まり", IsPassing = true
};
var displayProject = new BoardProject
{
    IncludePassingTrains = true,
    ShowPassingTrainTimes = false,
    ShowPlatformSuffix = false,
    LeftArrowPlatforms = "1, 2",
    RightArrowPlatforms = "2",
    Departures = [detailedDeparture],
    TrainTypeDisplayRules =
    [
        new TrainTypeDisplayRule
        {
            TrainType = "回送", ShowTypeInDestination = true, HideType = true, HideTime = true
        }
    ]
};
var passingProject = new BoardProject { IncludePassingTrains = true, Departures = [detailedDeparture] };
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.DepartureTime }, passingProject, TimeSpan.Zero) == "", "通過時刻の初期非表示");
passingProject.ShowPassingTrainTimes = true;
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.DepartureTime }, passingProject, TimeSpan.Zero) == "10:00", "通過時刻の表示切替");
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.DepartureTime }, displayProject, TimeSpan.Zero) == "", "通過列車・種別設定の時刻非表示");
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.TrainType }, passingProject, TimeSpan.Zero) == "", "通過列車の種別を初期状態で非表示");
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.Destination }, displayProject, TimeSpan.Zero) == "通過", "通過列車の行先欄に初期文字を表示");
displayProject.PassingDestinationText = "列車が通過します";
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.Destination }, displayProject, TimeSpan.Zero) == "列車が通過します", "通過表示文字のカスタマイズ");
displayProject.ShowPassingTextInDestination = false;
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.Destination }, displayProject, TimeSpan.Zero) == "回送", "通過表示無効時の種別表示ルール");
displayProject.ShowPassingTextInDestination = true;
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.FormationCars, Suffix = "両" }, displayProject, TimeSpan.Zero) == "10両", "編成両数表示");
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.Remarks }, displayProject, TimeSpan.Zero) == "当駅止まり", "列車備考表示");
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.Platform, Suffix = "番線" }, displayProject, TimeSpan.Zero) == "2", "番線接尾辞の非表示");
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.PlatformLeftArrow }, displayProject, TimeSpan.Zero) == "←" &&
       TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.PlatformRightArrow }, displayProject, TimeSpan.Zero) == "→", "同一番線で左右矢印の共存");
displayProject.FilterByPlatforms = true;
displayProject.PlatformFilter1 = "1";
displayProject.PlatformFilter2 = "3";
Assert(!TileContentResolver.GetUpcoming(displayProject, TimeSpan.Zero).Any(), "最大2番線による列車絞り込み");
displayProject.PlatformFilter2 = "2番線";
Assert(TileContentResolver.GetUpcoming(displayProject, TimeSpan.Zero).Single() == detailedDeparture, "2つ目の番線条件と番線表記の正規化");
displayProject.FilterByPlatforms = false;

var consecutiveProject = new BoardProject
{
    IncludePassingTrains = true,
    Departures =
    [
        new Departure { TrainNumber = "P1", DepartureTime = new TimeSpan(10, 0, 0), IsPassing = true },
        new Departure { TrainNumber = "P2", DepartureTime = new TimeSpan(10, 1, 0), IsPassing = true },
        new Departure { TrainNumber = "S1", DepartureTime = new TimeSpan(10, 2, 0) },
        new Departure { TrainNumber = "P3", DepartureTime = new TimeSpan(10, 3, 0), IsPassing = true },
        new Departure { TrainNumber = "P4", DepartureTime = new TimeSpan(10, 4, 0), IsPassing = true },
        new Departure { TrainNumber = "P5", DepartureTime = new TimeSpan(10, 5, 0), IsPassing = true }
    ]
};
consecutiveProject.CollapseConsecutivePassingTrains = true;
Assert(DepartureDisplayService.GetVisibleDepartures(consecutiveProject).Select(item => item.TrainNumber)
        .SequenceEqual(["P1", "S1", "P3"]),
    "連続通過列車を各まとまりの1列車分に集約");
consecutiveProject.CollapseConsecutivePassingTrains = false;
consecutiveProject.OnlyShowConsecutivePassingTrains = true;
consecutiveProject.MinimumConsecutivePassingCount = 3;
Assert(DepartureDisplayService.GetVisibleDepartures(consecutiveProject).Select(item => item.TrainNumber)
        .SequenceEqual(["S1", "P3", "P4", "P5"]),
    "指定本数以上連続する通過列車だけ表示");
consecutiveProject.CollapseConsecutivePassingTrains = true;
Assert(DepartureDisplayService.GetVisibleDepartures(consecutiveProject).Select(item => item.TrainNumber)
        .SequenceEqual(["S1", "P3"]),
    "連続通過のしきい値と1列車分表示の併用");

displayProject.TrainTypeDisplayRules[0].HideTrain = true;
Assert(!TileContentResolver.GetUpcoming(displayProject, TimeSpan.Zero).Any(), "指定種別を発車標から除外");
var restoredDisplayProject = ProjectStore.Deserialize(ProjectStore.Serialize(displayProject));
Assert(restoredDisplayProject.Departures[0].FormationCars == 10 && restoredDisplayProject.Departures[0].Remarks == "当駅止まり" &&
       restoredDisplayProject.Departures[0].PlatformStationIndex == 13 && restoredDisplayProject.Departures[0].PlatformTrackIndex == 1 &&
       restoredDisplayProject.TrainTypeDisplayRules[0].HideTrain && restoredDisplayProject.PlatformFilter2 == "2番線" &&
       restoredDisplayProject.ShowPassingTextInDestination && restoredDisplayProject.HidePassingTrainType &&
       restoredDisplayProject.PassingDestinationText == "列車が通過します",
    "列車追加情報・種別ルール・番線・通過表示設定の保存復元");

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
Assert(migrated.Scenes[0].Frames.Count == 1 && migrated.Scenes[0].Frames[0].Tiles[0].TextRuns[0].Text == "旧データ" &&
       migrated.ShowDelayInWholeMinutes,
    "旧Tiles形式からフレーム・文字要素への移行と分まで表示の既定値");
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

var templateSource = new BoardTextRun
{
    Name = "行先テンプレート", ContentSource = TileContentSource.Destination,
    Text = "[font=JF Dot jiskan24]{value}[/font]", UseCustomText = true,
    BreakBefore = true, Prefix = "行先 ", Suffix = " 行き", FontFamily = "JF Dot jiskan24",
    FontSize = 36, TextColor = "#FF12AB34", Bold = true, CharacterSpacing = 2.5,
    BaselineOffset = 4
};
var templateTarget = new BoardTextRun { ContentSource = TileContentSource.Destination, Text = "{value}" };
var sameDestinationOtherTrain = new BoardTextRun { ContentSource = TileContentSource.Destination, DepartureOffset = 1, Text = "{value}" };
var differentDestination = new BoardTextRun { ContentSource = TileContentSource.Destination, DepartureOffset = 2, Text = "{value}" };
var differentSource = new BoardTextRun { ContentSource = TileContentSource.DepartureTime, Text = "{value}" };
var otherFrameDestination = new BoardTextRun { ContentSource = TileContentSource.Destination, Text = "別フレーム" };
var templateFrame = new BoardFrame { Tiles =
[
    new BoardTile { TextRuns = [templateSource] },
    new BoardTile { TextRuns = [templateTarget] },
    new BoardTile { TextRuns = [sameDestinationOtherTrain] },
    new BoardTile { TextRuns = [differentDestination] },
    new BoardTile { TextRuns = [differentSource] }
] };
var templateProject = new BoardProject
{
    Departures =
    [
        new Departure { DepartureTime = TimeSpan.FromHours(1), Destination = "東京" },
        new Departure { DepartureTime = TimeSpan.FromHours(2), Destination = "東京" },
        new Departure { DepartureTime = TimeSpan.FromHours(3), Destination = "大阪" }
    ],
    Scenes = [new BoardScene { Frames =
    [
        templateFrame,
        new BoardFrame { Name = "別の表示フレーム", Tiles = [new BoardTile { TextRuns = [otherFrameDestination] }] }
    ] }]
};
var appliedTemplateCount = ProjectStore.ApplyTextTemplateToAllMatchingCells(
    templateProject, templateSource, frameScope: templateFrame);
Assert(appliedTemplateCount == 3 && templateTarget.ValueTemplates["東京"] == templateSource.Text && templateTarget.UseCustomText &&
       sameDestinationOtherTrain.ValueTemplates["東京"] == templateSource.Text &&
       differentDestination.ValueTemplates["東京"] == templateSource.Text &&
       !differentDestination.ValueTemplates.ContainsKey("大阪") && differentSource.Text == "{value}" &&
       templateTarget.ValuePresentations["東京"].BreakBefore &&
       templateTarget.ValuePresentations["東京"].Prefix == "行先 " &&
       templateTarget.ValuePresentations["東京"].Suffix == " 行き" &&
       templateTarget.ValuePresentations["東京"].FontFamily == "JF Dot jiskan24" &&
       templateTarget.ValuePresentations["東京"].FontSize == 36 &&
       templateTarget.ValuePresentations["東京"].TextColor == "#FF12AB34" &&
       templateTarget.ValuePresentations["東京"].Bold &&
       templateTarget.ValuePresentations["東京"].CharacterSpacing == 2.5 &&
       templateTarget.ValuePresentations["東京"].BaselineOffset == 4 &&
       templateTarget.TextColor == "#FFFFA000" && !templateTarget.Bold &&
       templateTarget.DepartureOffset == 0 && sameDestinationOtherTrain.DepartureOffset == 1 &&
       differentDestination.DepartureOffset == 2 && differentDestination.TextColor == "#FFFFA000" &&
       otherFrameDestination.ValueTemplates.Count == 0 && otherFrameDestination.Text == "別フレーム" &&
       TileContentResolver.Resolve(templateTarget, templateProject, TimeSpan.Zero).Contains("東京") &&
       TileContentResolver.Resolve(differentDestination, templateProject, TimeSpan.Zero) == "大阪",
    "行先テンプレートと文字書式を現在の表示フレーム内だけへ登録し、列車順は変更しない");
templateProject.Departures[2].Destination = "東京";
Assert(TileContentResolver.Resolve(differentDestination, templateProject, TimeSpan.Zero).Contains("東京"),
    "列車順が変わって同じ行先になった時にも一括適用済みテンプレートを使用");
var restoredTemplateProject = ProjectStore.Deserialize(ProjectStore.Serialize(templateProject));
var restoredTemplateTarget = restoredTemplateProject.Scenes[0].Frames[0].Tiles[1].TextRuns[0];
var restoredFutureDestination = restoredTemplateProject.Scenes[0].Frames[0].Tiles[3].TextRuns[0];
Assert(restoredTemplateTarget.ValueTemplates["東京"] == templateSource.Text &&
       restoredTemplateTarget.ValuePresentations["東京"].FontFamily == "JF Dot jiskan24" &&
       restoredTemplateTarget.ValuePresentations["東京"].FontSize == 36 &&
       restoredTemplateTarget.ValuePresentations["東京"].TextColor == "#FF12AB34" &&
       restoredTemplateTarget.ValuePresentations["東京"].Bold &&
       restoredTemplateTarget.ValuePresentations["東京"].BaselineOffset == 4 &&
       restoredFutureDestination.ValuePresentations["東京"].TextColor == "#FF12AB34" &&
       restoredFutureDestination.ValuePresentations["東京"].Bold,
    "行先欄へ一括適用した表示テンプレートと文字書式の保存復元");

var stationPresentationRun = new BoardTextRun
{
    ContentSource = TileContentSource.StationName,
    Text = "{value}",
    UseCustomText = true,
    FontFamily = "Yu Gothic UI",
    FontSize = 20,
    TextColor = "#FFFFFFFF",
    ValueTemplates = new Dictionary<string, string>
    {
        ["東京"] = "駅名:{value}",
        ["大阪"] = "大阪用:{value}"
    },
    ValuePresentations = new Dictionary<string, BoardTextPresentation>
    {
        ["東京"] = new()
        {
            Prefix = "駅名 ", Suffix = " 駅", FontFamily = "JF Dot jiskan24", FontSize = 36,
            TextColor = "#FF12AB34", Bold = true, CharacterSpacing = 2, VerticalCharacterSpacing = 3
        },
        ["大阪"] = new() { FontFamily = "Meiryo", FontSize = 18, TextColor = "#FFFF0000" }
    }
};
var stationPresentationProject = new BoardProject
{
    OudiaStationName = "東京", StationName = "東京",
    Scenes = [new BoardScene { Frames = [new BoardFrame
        { Tiles = [new BoardTile { TextRuns = [stationPresentationRun] }] }] }]
};
ProjectStore.Normalize(stationPresentationProject);
stationPresentationProject.StationName = "大阪";
var sharedStationPresentation = ProjectStore.ResolveTextPresentation(
    stationPresentationRun, stationPresentationProject, TimeSpan.Zero);
var sharedStationText = TileContentResolver.Resolve(
    stationPresentationRun, stationPresentationProject, TimeSpan.Zero);
Assert(stationPresentationRun.ValueTemplates.Count == 0 && stationPresentationRun.Text == "駅名:{value}" &&
       stationPresentationRun.UseCustomText && sharedStationText.Contains("駅名:大阪") &&
       !sharedStationText.Contains("大阪用") && stationPresentationRun.ValuePresentations.Count == 0 &&
       sharedStationPresentation.FontFamily == "JF Dot jiskan24" &&
       sharedStationPresentation.FontSize == 36 && sharedStationPresentation.TextColor == "#FF12AB34" &&
       sharedStationPresentation.Bold && sharedStationPresentation.Prefix == "駅名 " &&
       sharedStationPresentation.Suffix == " 駅" && sharedStationPresentation.CharacterSpacing == 2 &&
       sharedStationPresentation.VerticalCharacterSpacing == 3,
    "OuDia駅名の表示テンプレートと書式一式を現在駅から全駅共通へ移行");

var fixedTextSource = new BoardTextRun
{
    ContentSource = TileContentSource.StaticText, Text = "このフレーム専用", TextColor = "#FF00FFFF"
};
var fixedTextSameFrame = new BoardTextRun { ContentSource = TileContentSource.StaticText, Text = "変更前" };
var fixedTextOtherFrame = new BoardTextRun { ContentSource = TileContentSource.StaticText, Text = "別フレーム固定文字" };
var fixedTextFrame = new BoardFrame { Tiles =
[
    new BoardTile { TextRuns = [fixedTextSource] },
    new BoardTile { TextRuns = [fixedTextSameFrame] }
] };
var fixedTextProject = new BoardProject { Scenes = [new BoardScene { Frames =
[
    fixedTextFrame,
    new BoardFrame { Tiles = [new BoardTile { TextRuns = [fixedTextOtherFrame] }] }
] }] };
Assert(ProjectStore.ApplyTextTemplateToAllMatchingCells(fixedTextProject, fixedTextSource) == 1 &&
       fixedTextSameFrame.Text == "このフレーム専用" && fixedTextSameFrame.TextColor == "#FF00FFFF" &&
       fixedTextOtherFrame.Text == "別フレーム固定文字" && fixedTextOtherFrame.TextColor == "#FFFFA000",
    "固定文字と文字書式を現在の表示フレーム内だけへ適用");

var allFramesSourceTile = new BoardTile
{
    Row = 1, Column = 1, RowSpan = 1, ColumnSpan = 2, Layer = 4,
    BackgroundColor = "#FF123456", UseLedEffect = false,
    ImagePath = @"D:\images\frame-background.png",
    ForegroundImagePath = @"D:\images\frame-foreground.png",
    AnimationType = TileAnimationType.Marquee, ScrollSpeed = 42,
    TextRuns = [new BoardTextRun { Text = "全フレーム共通", FontFamily = "JF Dot jiskan24", FontSize = 30 }]
};
var allFramesSourceFrame = new BoardFrame { Tiles = [allFramesSourceTile] };
var preservedOtherCell = new BoardTile { Row = 1, Column = 3, Text = "隣接セルは変更しない" };
var allFramesTargetFrame = new BoardFrame
{
    Tiles =
    [
        preservedOtherCell,
        new BoardTile { Row = 1, Column = 1, Text = "変更前1" },
        new BoardTile { Row = 1, Column = 2, Text = "変更前2" }
    ]
};
var allFramesPeriodicFrame = new BoardFrame
    { Tiles = [new BoardTile { Row = 1, Column = 1, ColumnSpan = 2, Text = "割込み変更前" }] };
var allFramesScene = new BoardScene
{
    Frames = [allFramesSourceFrame, allFramesTargetFrame], PeriodicFrames = [allFramesPeriodicFrame]
};
var untouchedOtherSceneTile = new BoardTile { Row = 1, Column = 1, Text = "別シーン" };
var allFramesProject = new BoardProject
{
    Scenes =
    [
        allFramesScene,
        new BoardScene { Frames = [new BoardFrame { Tiles = [untouchedOtherSceneTile] }] }
    ]
};
ProjectStore.Normalize(allFramesProject);
Assert(ProjectStore.ApplyTileToAllFrames(allFramesScene, allFramesSourceFrame, allFramesSourceTile) == 2,
    "同一シーンの通常・定期割込みフレームへ選択セルを適用");
var copiedNormalTile = allFramesTargetFrame.Tiles.Single(tile => tile.Row == 1 && tile.Column == 1);
var copiedPeriodicTile = allFramesPeriodicFrame.Tiles.Single(tile => tile.Row == 1 && tile.Column == 1);
Assert(copiedNormalTile.ColumnSpan == 2 && copiedNormalTile.Layer == 4 &&
       copiedNormalTile.BackgroundColor == "#FF123456" && !copiedNormalTile.UseLedEffect &&
       copiedNormalTile.AnimationType == TileAnimationType.Marquee && copiedNormalTile.ScrollSpeed == 42 &&
       copiedNormalTile.TextRuns.Single().Text == "全フレーム共通" &&
       copiedPeriodicTile.ColumnSpan == 2 && copiedPeriodicTile.ForegroundImagePath?.EndsWith("frame-foreground.png") == true &&
       allFramesTargetFrame.Tiles.Contains(preservedOtherCell) && untouchedOtherSceneTile.Text == "別シーン" &&
       !ReferenceEquals(copiedNormalTile.TextRuns[0], allFramesSourceTile.TextRuns[0]),
    "同じ位置のセル全体だけを複製し、他セル・別シーン・複製元とは分離");

var selectiveSource = new BoardTextRun
{
    ContentSource = TileContentSource.Destination, Text = "東京専用", UseCustomText = true,
    FontFamily = "JF Dot jiskan24", FontSize = 40, TextColor = "#FF00FF00", Bold = true
};
var selectiveSameDestination = new BoardTextRun
{
    ContentSource = TileContentSource.Destination, DepartureOffset = 1, Text = "変更しない",
    FontFamily = "Yu Gothic UI", FontSize = 20, TextColor = "#FFFFFFFF"
};
var selectiveFutureDestination = new BoardTextRun
{
    ContentSource = TileContentSource.Destination, DepartureOffset = 2, Text = "変更しない",
    FontFamily = "Yu Gothic UI", FontSize = 20, TextColor = "#FFFFFFFF"
};
var selectiveProject = new BoardProject
{
    Departures =
    [
        new Departure { DepartureTime = TimeSpan.FromHours(1), Destination = "東京" },
        new Departure { DepartureTime = TimeSpan.FromHours(2), Destination = "東京" },
        new Departure { DepartureTime = TimeSpan.FromHours(3), Destination = "大阪" }
    ],
    Scenes = [new BoardScene { Frames = [new BoardFrame { Tiles =
    [
        new BoardTile { TextRuns = [selectiveSource] },
        new BoardTile { TextRuns = [selectiveSameDestination] },
        new BoardTile { TextRuns = [selectiveFutureDestination] }
    ] }] }]
};
Assert(ProjectStore.ApplyTextTemplateToAllMatchingCells(selectiveProject, selectiveSource, TimeSpan.Zero,
           TextTemplateApplyParts.TextColor) == 2 &&
       selectiveSameDestination.Text == "変更しない" && selectiveSameDestination.TextColor == "#FFFFFFFF" &&
       selectiveSameDestination.ValuePresentations["東京"].TextColor == "#FF00FF00" &&
       selectiveSameDestination.FontFamily == "Yu Gothic UI" && selectiveSameDestination.FontSize == 20 &&
       !selectiveSameDestination.Bold &&
       selectiveFutureDestination.TextColor == "#FFFFFFFF" &&
       selectiveFutureDestination.ValuePresentations["東京"].TextColor == "#FF00FF00" &&
       selectiveFutureDestination.ValuePresentations["東京"].FontFamily == "Yu Gothic UI" &&
       selectiveFutureDestination.ValuePresentations["東京"].FontSize == 20 &&
       !selectiveFutureDestination.ValuePresentations["東京"].Bold,
    "一括適用する内容を文字色だけに限定");
var typeByValueRun = new BoardTextRun
{
    ContentSource = TileContentSource.TrainType, UseCustomText = true,
    ValueTemplates = new Dictionary<string, string> { ["特急"] = "{value}" },
    FontFamily = "JF Dot jiskan24", FontSize = 34, TextColor = "#FFFF0000", Bold = true,
    CharacterSpacing = 3
};
var typeByValueProject = new BoardProject
{
    Departures =
    [
        new Departure { DepartureTime = TimeSpan.FromHours(1), Type = "特急", Destination = "東京" },
        new Departure { DepartureTime = TimeSpan.FromHours(2), Type = "普通", Destination = "東京" },
        new Departure { DepartureTime = TimeSpan.FromHours(3), Type = "特急", Destination = "大阪" }
    ],
    Scenes = [new BoardScene { Frames = [new BoardFrame { Tiles =
    [
        new BoardTile { TextRuns = [typeByValueRun] },
        new BoardTile { TextRuns = [new BoardTextRun { ContentSource = TileContentSource.TrainType, DepartureOffset = 1 }] },
        new BoardTile { TextRuns = [new BoardTextRun { ContentSource = TileContentSource.TrainType, DepartureOffset = 2 }] }
    ] }] }]
};
var otherTypeRun = typeByValueProject.Scenes[0].Frames[0].Tiles[1].TextRuns[0];
var sameTypeRun = typeByValueProject.Scenes[0].Frames[0].Tiles[2].TextRuns[0];
Assert(TileContentResolver.Resolve(typeByValueRun, typeByValueProject, TimeSpan.Zero).Contains("特急") &&
       ProjectStore.ApplyTextTemplateToAllMatchingCells(typeByValueProject, typeByValueRun) == 2 &&
       otherTypeRun.ValueTemplates["特急"] == "{value}" &&
       otherTypeRun.ValuePresentations["特急"].TextColor == "#FFFF0000" &&
       otherTypeRun.ValuePresentations["特急"].FontFamily == "JF Dot jiskan24" &&
       otherTypeRun.ValuePresentations["特急"].FontSize == 34 &&
       otherTypeRun.ValuePresentations["特急"].Bold &&
       otherTypeRun.TextColor == "#FFFFA000" && !otherTypeRun.Bold &&
       sameTypeRun.ValueTemplates["特急"] == "{value}" && sameTypeRun.TextColor == "#FFFFA000" &&
       sameTypeRun.ValuePresentations["特急"].FontFamily == "JF Dot jiskan24" &&
       sameTypeRun.ValuePresentations["特急"].FontSize == 34 &&
       sameTypeRun.ValuePresentations["特急"].Bold &&
       sameTypeRun.ValuePresentations["特急"].CharacterSpacing == 3 &&
       TileContentResolver.Resolve(otherTypeRun, typeByValueProject, TimeSpan.Zero) == "普通",
    "列車種別の値ごとの色を表示テンプレートとして全種別セルへ登録");
typeByValueProject.Departures[1].Type = "特急";
Assert(ProjectStore.ResolveTextPresentation(otherTypeRun, typeByValueProject, TimeSpan.Zero).TextColor == "#FFFF0000",
    "別セルが対象種別を表示した時に種別色テンプレートを使用");
typeByValueProject.Departures[1].Type = "普通";
Assert(ProjectStore.ResolveTextPresentation(otherTypeRun, typeByValueProject, TimeSpan.Zero).TextColor == "#FFFFA000",
    "同一セルが別種別へ変わった時に前の種別色を引き継がない");
var valueTemplateRestored = ProjectStore.Deserialize(ProjectStore.Serialize(typeByValueProject));
var restoredOtherTypeRun = valueTemplateRestored.Scenes[0].Frames[0].Tiles[1].TextRuns[0];
Assert(restoredOtherTypeRun.ValueTemplates["特急"] == "{value}" &&
       restoredOtherTypeRun.ValuePresentations["特急"].TextColor == "#FFFF0000" &&
       restoredOtherTypeRun.ValuePresentations["特急"].Bold,
    "種別欄の値ごとの表示テンプレートと文字書式の保存復元");
var passingDestinationSource = new BoardTextRun
{
    ContentSource = TileContentSource.Destination, Text = "[color=#FFFFFF00]{value}[/color]", UseCustomText = true
};
var passingDestinationTarget = new BoardTextRun { ContentSource = TileContentSource.Destination, DepartureOffset = 1 };
var passingDestinationProject = new BoardProject
{
    IncludePassingTrains = true, ShowPassingTextInDestination = true, PassingDestinationText = "通過",
    Departures =
    [
        new Departure { DepartureTime = TimeSpan.FromHours(1), Destination = "車庫A", IsPassing = true },
        new Departure { DepartureTime = TimeSpan.FromHours(2), Destination = "車庫B", IsPassing = true }
    ],
    Scenes = [new BoardScene { Frames = [new BoardFrame { Tiles =
    [
        new BoardTile { TextRuns = [passingDestinationSource] },
        new BoardTile { TextRuns = [passingDestinationTarget] }
    ] }] }]
};
Assert(TileContentResolver.GetTemplateKey(passingDestinationSource, passingDestinationProject, TimeSpan.Zero) == "通過" &&
       ProjectStore.ApplyTextTemplateToAllMatchingCells(passingDestinationProject, passingDestinationSource) == 1 &&
       passingDestinationTarget.ValueTemplates.ContainsKey("通過"),
    "通過表示を行先欄の値別テンプレートとして保存・一括適用");
var typeInDestinationRun = new BoardTextRun
{
    ContentSource = TileContentSource.Destination, UseCustomText = true,
    ValueTemplates = new Dictionary<string, string> { ["回送"] = "[color=#FFFF0000]{value}[/color]" }
};
var typeInDestinationProject = new BoardProject
{
    Departures = [new Departure { DepartureTime = TimeSpan.FromHours(1), Type = "回送", Destination = "車庫" }],
    TrainTypeDisplayRules = [new TrainTypeDisplayRule { TrainType = "回送", ShowTypeInDestination = true }]
};
Assert(TileContentResolver.GetTemplateKey(typeInDestinationRun, typeInDestinationProject, TimeSpan.Zero) == "回送" &&
       TileContentResolver.Resolve(typeInDestinationRun, typeInDestinationProject, TimeSpan.Zero).Contains("回送"),
    "種別を行先欄へ表示する場合の値別テンプレート");

var contentImageTile = new BoardTile
{
    ImagePath = @"D:\images\default-background.png",
    ForegroundImagePath = @"D:\images\default-foreground.png",
    UseContentSpecificImages = true,
    TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Destination }]
};
var contentImageProject = new BoardProject
{
    Departures =
    [
        new Departure { DepartureTime = TimeSpan.FromHours(1), Destination = "東京" },
        new Departure { DepartureTime = TimeSpan.FromHours(2), Destination = "大阪" }
    ]
};
var tokyoImageKey = TileImageResolver.GetContentKey(contentImageTile, contentImageProject, TimeSpan.Zero);
contentImageTile.ImagePathsByContent[tokyoImageKey] = @"D:\images\tokyo-background.png";
contentImageTile.ForegroundImagePathsByContent[tokyoImageKey] = @"D:\images\tokyo-foreground.png";
var osakaImageKey = TileImageResolver.GetContentKey(contentImageTile, contentImageProject, TimeSpan.FromHours(1.5));
contentImageTile.ImagePathsByContent[osakaImageKey] = @"D:\images\osaka-background.png";
contentImageTile.ForegroundImagePathsByContent[osakaImageKey] = "";
Assert(TileImageResolver.ResolveBackgroundPath(contentImageTile, contentImageProject, TimeSpan.Zero)?.EndsWith("tokyo-background.png") == true &&
       TileImageResolver.ResolveForegroundPath(contentImageTile, contentImageProject, TimeSpan.Zero)?.EndsWith("tokyo-foreground.png") == true &&
       TileImageResolver.ResolveBackgroundPath(contentImageTile, contentImageProject, TimeSpan.FromHours(1.5))?.EndsWith("osaka-background.png") == true &&
       TileImageResolver.ResolveForegroundPath(contentImageTile, contentImageProject, TimeSpan.FromHours(1.5)) is null,
    "表示内容ごとの背景・前面画像切替");
var contentImageRestored = ProjectStore.Deserialize(ProjectStore.Serialize(new BoardProject
{
    Scenes = [new BoardScene { Frames = [new BoardFrame { Tiles = [contentImageTile] }] }]
}));
Assert(contentImageRestored.Scenes[0].Frames[0].Tiles[0].UseContentSpecificImages &&
       contentImageRestored.Scenes[0].Frames[0].Tiles[0].ImagePathsByContent.Count == 2,
    "表示内容別画像設定の保存復元");

var valueImageSourceRun = new BoardTextRun
    { ContentSource = TileContentSource.Destination, Text = "東京用", UseCustomText = true, TextColor = "#FF00FF00" };
var valueImageTargetRun = new BoardTextRun
    { ContentSource = TileContentSource.Destination, DepartureOffset = 1 };
var valueImageSourceTile = new BoardTile { UseContentSpecificImages = true, TextRuns = [valueImageSourceRun] };
var valueImageTargetTile = new BoardTile { TextRuns = [valueImageTargetRun] };
var valueImageFrame = new BoardFrame { Tiles = [valueImageSourceTile, valueImageTargetTile] };
var valueImageProject = new BoardProject
{
    Departures =
    [
        new Departure { DepartureTime = TimeSpan.FromHours(1), Destination = "東京" },
        new Departure { DepartureTime = TimeSpan.FromHours(2), Destination = "大阪" }
    ],
    Scenes = [new BoardScene { Frames = [valueImageFrame] }]
};
ProjectStore.Normalize(valueImageProject);
var tokyoValueImageKey = TileImageResolver.GetValueKey(valueImageSourceRun, valueImageProject, TimeSpan.Zero);
valueImageSourceTile.ImagePathsByValue[tokyoValueImageKey] = @"D:\images\tokyo-value-background.png";
valueImageSourceTile.ForegroundImagePathsByValue[tokyoValueImageKey] = @"D:\images\tokyo-value-foreground.png";
Assert(ProjectStore.ApplyImagesToAllMatchingCells(valueImageProject, valueImageSourceTile, valueImageSourceRun,
           TimeSpan.Zero, @"D:\images\tokyo-value-background.png", @"D:\images\tokyo-value-foreground.png",
           true, true, valueImageFrame) == 1 &&
       valueImageTargetTile.ImagePathsByValue[tokyoValueImageKey].EndsWith("tokyo-value-background.png") &&
       valueImageTargetTile.ForegroundImagePathsByValue[tokyoValueImageKey].EndsWith("tokyo-value-foreground.png"),
    "同じ行先表示の背景・前面画像を全セルへ適用");
Assert(ProjectStore.ApplyTextTemplateToAllValues(valueImageProject, valueImageSourceRun, TimeSpan.Zero) == 2 &&
       ProjectStore.ApplyImagesToAllValues(valueImageProject, valueImageSourceTile, valueImageSourceRun,
           TimeSpan.Zero, @"D:\images\all-destinations-background.png", @"D:\images\all-destinations-foreground.png",
           true, true) == 2,
    "このセルの全行先へ文字・背景・前面画像を適用");
valueImageProject.Departures.RemoveAt(0);
valueImageProject.Departures[0].Destination = "京都"; // 一括適用時には存在しなかった値
Assert(TileContentResolver.Resolve(valueImageSourceRun, valueImageProject, TimeSpan.Zero) == "東京用" &&
       ProjectStore.ResolveTextPresentation(valueImageSourceRun, valueImageProject, TimeSpan.Zero).TextColor == "#FF00FF00" &&
       TileImageResolver.ResolveBackgroundPath(valueImageSourceTile, valueImageProject, TimeSpan.Zero)?
           .EndsWith("all-destinations-background.png") == true &&
       TileImageResolver.ResolveForegroundPath(valueImageSourceTile, valueImageProject, TimeSpan.Zero)?
           .EndsWith("all-destinations-foreground.png") == true,
    "一括適用後に追加された行先でもこのセルの全表示設定を使用");
var valueImageRestored = ProjectStore.Deserialize(ProjectStore.Serialize(valueImageProject));
Assert(valueImageRestored.Scenes[0].Frames[0].Tiles[0].ImagePathsByValue.Count == 0 &&
       valueImageRestored.Scenes[0].Frames[0].Tiles[0].ImagePath?.EndsWith("all-destinations-background.png") == true &&
       valueImageRestored.Scenes[0].Frames[0].Tiles[1].ForegroundImagePathsByValue.Count == 1,
    "値別画像とこのセルの全表示用画像の保存復元");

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
var periodicScene = new BoardScene
{
    Frames = [new BoardFrame { Name = "通常", DurationSeconds = 100 }],
    PeriodicFrames = [new BoardFrame { Name = "定期案内", DurationSeconds = 2, PeriodicIntervalSeconds = 10,
        Tiles = [new BoardTile { TextRuns = [new BoardTextRun { Text = "定期案内" }] }] }]
};
var periodicProject = new BoardProject { Scenes = [periodicScene], OudiaFilePath = @"D:\timetable.oud2" };
Assert(FrameSequenceEngine.GetActiveFrame(periodicScene, TimeSpan.FromSeconds(1))?.Name == "定期案内" &&
       FrameSequenceEngine.GetActiveFrame(periodicScene, TimeSpan.FromSeconds(3))?.Name == "通常" &&
       FrameSequenceEngine.GetActiveFrame(periodicScene, TimeSpan.FromSeconds(11))?.Name == "定期案内",
    "通常ループとは別枠の定期割込みフレーム");
var rotatingPeriodic1 = new BoardFrame
{
    Name = "60秒割込み①", DurationSeconds = 2, PeriodicIntervalSeconds = 60, PeriodicPriority = 5,
    Tiles = [new BoardTile { TextRuns = [new BoardTextRun { Text = "割込み①" }] }]
};
var rotatingPeriodic2 = new BoardFrame
{
    Name = "60秒割込み②", DurationSeconds = 2, PeriodicIntervalSeconds = 60, PeriodicPriority = 5,
    Tiles = [new BoardTile { TextRuns = [new BoardTextRun { Text = "割込み②" }] }]
};
var rotatingPeriodicScene = new BoardScene
{
    Frames = [new BoardFrame { Name = "通常", DurationSeconds = 100 }],
    PeriodicFrames = [rotatingPeriodic1, rotatingPeriodic2]
};
Assert(FrameSequenceEngine.GetActiveFrame(rotatingPeriodicScene, TimeSpan.FromSeconds(1)) == rotatingPeriodic1 &&
       FrameSequenceEngine.GetActiveFrame(rotatingPeriodicScene, TimeSpan.FromSeconds(3))?.Name == "通常" &&
       FrameSequenceEngine.GetActiveFrame(rotatingPeriodicScene, TimeSpan.FromSeconds(61)) == rotatingPeriodic2 &&
       FrameSequenceEngine.GetActiveFrame(rotatingPeriodicScene, TimeSpan.FromSeconds(121)) == rotatingPeriodic1,
    "同じ周期・同じ優先度の定期割込みを周期ごとに順次表示");
var lowPriorityPeriodic = new BoardFrame
{
    Name = "低優先度", DurationSeconds = 4, PeriodicIntervalSeconds = 60, PeriodicPriority = 1,
    Tiles = [new BoardTile { TextRuns = [new BoardTextRun { Text = "低優先度" }] }]
};
var highPriorityPeriodic = new BoardFrame
{
    Name = "高優先度", DurationSeconds = 2, PeriodicIntervalSeconds = 60, PeriodicPriority = 20,
    Tiles = [new BoardTile { TextRuns = [new BoardTextRun { Text = "高優先度" }] }]
};
var priorityPeriodicScene = new BoardScene
{
    Frames = [new BoardFrame { Name = "通常", DurationSeconds = 100 }],
    PeriodicFrames = [lowPriorityPeriodic, highPriorityPeriodic]
};
Assert(FrameSequenceEngine.GetActiveFrame(priorityPeriodicScene, TimeSpan.FromSeconds(1)) == highPriorityPeriodic &&
       FrameSequenceEngine.GetActiveFrame(priorityPeriodicScene, TimeSpan.FromSeconds(3))?.Name == "通常",
    "定期割込みの競合時は高優先度のみ表示し低優先度を繰り越さない");
var emptyRemarksDeparture = new Departure
{
    DepartureTime = TimeSpan.FromHours(10), Type = "特急", Destination = "東京", Remarks = ""
};
var remarksPeriodic = new BoardFrame
{
    Name = "備考割込み", DurationSeconds = 2, PeriodicIntervalSeconds = 60, PeriodicPriority = 20,
    Tiles = [new BoardTile { TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Remarks }] }]
};
var fallbackPeriodic = new BoardFrame
{
    Name = "一般割込み", DurationSeconds = 2, PeriodicIntervalSeconds = 60, PeriodicPriority = 1,
    Tiles = [new BoardTile { TextRuns = [new BoardTextRun { Text = "一般案内" }] }]
};
var remarksFallbackScene = new BoardScene
{
    Frames = [new BoardFrame { Name = "通常", DurationSeconds = 100 }],
    PeriodicFrames = [remarksPeriodic, fallbackPeriodic]
};
var remarksFallbackProject = new BoardProject
{
    Departures = [emptyRemarksDeparture], Scenes = [remarksFallbackScene]
};
Assert(FrameSequenceEngine.GetActiveFrame(remarksFallbackScene, remarksFallbackProject,
           TimeSpan.FromSeconds(1)) == fallbackPeriodic,
    "備考が空欄の高優先度割込みを存在しないものとし、低優先度へフォールバック");
emptyRemarksDeparture.Remarks = "運転変更";
Assert(FrameSequenceEngine.GetActiveFrame(remarksFallbackScene, remarksFallbackProject,
           TimeSpan.FromSeconds(61)) == remarksPeriodic,
    "備考が入力された次周期で高優先度割込みを表示");
emptyRemarksDeparture.Remarks = "";
Assert(FrameSequenceEngine.GetActiveFrame(remarksFallbackScene, remarksFallbackProject,
           TimeSpan.FromSeconds(61.2))?.Name == "通常",
    "表示開始後は内容が空になっても同じ周期の別割込みへ切り替えない");
var blockingPeriodic = new BoardFrame
{
    Name = "先行割込み", DurationSeconds = 3, PeriodicIntervalSeconds = 60, PeriodicPriority = 1,
    Tiles = [new BoardTile { TextRuns = [new BoardTextRun { Text = "先行" }] }]
};
var arrivingPeriodic = new BoardFrame
{
    Name = "後発高優先度割込み", DurationSeconds = 0.5, PeriodicIntervalSeconds = 3, PeriodicPriority = 100,
    Tiles = [new BoardTile { TextRuns = [new BoardTextRun { Text = "後発" }] }]
};
var nonPreemptivePeriodicScene = new BoardScene
{
    Frames = [new BoardFrame { Name = "通常", DurationSeconds = 100 }],
    PeriodicFrames = [blockingPeriodic, arrivingPeriodic]
};
Assert(FrameSequenceEngine.GetActiveFrame(nonPreemptivePeriodicScene, TimeSpan.FromSeconds(1)) == blockingPeriodic &&
       FrameSequenceEngine.GetActiveFrame(nonPreemptivePeriodicScene, TimeSpan.FromSeconds(3.2)) == blockingPeriodic &&
       FrameSequenceEngine.GetActiveFrame(nonPreemptivePeriodicScene, TimeSpan.FromSeconds(4.2))?.Name == "通常" &&
       FrameSequenceEngine.GetActiveFrame(nonPreemptivePeriodicScene, TimeSpan.FromSeconds(6.2)) == arrivingPeriodic,
    "表示中に到来した別割込みは高優先度でも割り込ませず終了後にも繰り越さない");
var emptyOnlyRemarksFrame = new BoardFrame
{
    Name = "空備考のみ", DurationSeconds = 2, PeriodicIntervalSeconds = 60,
    Tiles = [new BoardTile { TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Remarks }] }]
};
var emptyOnlyNormal = new BoardFrame { Name = "通常", DurationSeconds = 100 };
var emptyOnlyScene = new BoardScene { Frames = [emptyOnlyNormal], PeriodicFrames = [emptyOnlyRemarksFrame] };
var emptyOnlyProject = new BoardProject
{
    Departures = [new Departure { DepartureTime = TimeSpan.FromHours(10), Remarks = "" }], Scenes = [emptyOnlyScene]
};
Assert(FrameSequenceEngine.GetActiveFrame(emptyOnlyScene, emptyOnlyProject, TimeSpan.FromSeconds(1)) == emptyOnlyNormal,
    "備考が空欄で他候補もない場合は割込みフレーム自体を表示しない");
var whollyEmptyFrame = new BoardFrame
{
    Name = "全内容空", DurationSeconds = 2, PeriodicIntervalSeconds = 60,
    Tiles =
    [
        new BoardTile { TextRuns = [new BoardTextRun { Text = "" }] },
        new BoardTile { TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Remarks, DepartureOffset = 99 }] }
    ]
};
var whollyEmptyScene = new BoardScene { Frames = [emptyOnlyNormal], PeriodicFrames = [whollyEmptyFrame] };
var whollyEmptyProject = new BoardProject { Scenes = [whollyEmptyScene], Departures = emptyOnlyProject.Departures };
Assert(FrameSequenceEngine.GetActiveFrame(whollyEmptyScene, whollyEmptyProject, TimeSpan.FromSeconds(1)) == emptyOnlyNormal,
    "種類を問わず解決後の全内容が空なら定期割込みを存在しないものとして扱う");
var rowRemarksHigh = new BoardFrame
{
    Name = "2行目の備考", TargetRow = 1, DurationSeconds = 2, PeriodicIntervalSeconds = 60,
    PeriodicPriority = 20,
    Tiles =
    [
        new BoardTile { Row = 0, TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Remarks, DepartureOffset = 0 }] },
        new BoardTile { Row = 1, TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Remarks, DepartureOffset = 1 }] }
    ]
};
var rowRemarksFallback = new BoardFrame
{
    Name = "2行目の一般案内", TargetRow = 1, DurationSeconds = 2, PeriodicIntervalSeconds = 60,
    PeriodicPriority = 1,
    Tiles = [new BoardTile { Row = 1, TextRuns = [new BoardTextRun { Text = "一般案内" }] }]
};
var rowRemarksScene = new BoardScene
{
    Frames = [new BoardFrame { Name = "通常", DurationSeconds = 100 }],
    PeriodicFrames = [rowRemarksHigh, rowRemarksFallback]
};
var rowRemarksProject = new BoardProject
{
    Departures =
    [
        new Departure { DepartureTime = TimeSpan.FromHours(10), Remarks = "1行目は備考あり" },
        new Departure { DepartureTime = TimeSpan.FromHours(11), Remarks = "" }
    ],
    Scenes = [rowRemarksScene]
};
Assert(FrameSequenceEngine.GetActiveFrameSelections(rowRemarksScene, rowRemarksProject, TimeSpan.FromSeconds(1))
           .Any(item => item.TargetRow == 1 && item.Frame == rowRemarksFallback),
    "行指定割込みは描画対象行の備考だけを評価して次優先度へフォールバック");

var remarksCopySource = new Departure
{
    SourceKey = "oudia-source", Type = "特急", Destination = "東京", Platform = "1番線", TrainName = "ひかり",
    PlatformStationIndex = 13, PlatformTrackIndex = 0,
    IsPassing = false, Remarks = "旧備考", FormationCars = 16
};
var remarksCopySame = new Departure
{
    SourceKey = "oudia-same", Type = "特急", Destination = "東京", Platform = "1", TrainName = "ひかり",
    PlatformStationIndex = 13, PlatformTrackIndex = 0,
    IsPassing = false, Remarks = "旧備考", FormationCars = 16
};
var remarksCopyDifferent = new Departure
{
    SourceKey = "oudia-different", Type = "特急", Destination = "東京", Platform = "1番線", TrainName = "ひかり",
    PlatformStationIndex = 13, PlatformTrackIndex = 1,
    IsPassing = false, Remarks = "旧備考", FormationCars = 16
};
const DepartureMatchAttributes allRemarksAttributes = DepartureMatchAttributes.TrainType |
    DepartureMatchAttributes.Destination | DepartureMatchAttributes.Platform |
    DepartureMatchAttributes.TrainName | DepartureMatchAttributes.StopOrPass |
    DepartureMatchAttributes.Remarks | DepartureMatchAttributes.FormationCars;
var remarksCopyDepartures = new[] { remarksCopySource, remarksCopySame, remarksCopyDifferent };
Assert(DepartureRemarksCopyService.CopyRemarks(remarksCopyDepartures, remarksCopySource, "新備考",
       allRemarksAttributes, DepartureMatchMode.And) == 2 &&
       remarksCopySource.Remarks == "新備考" && remarksCopySame.Remarks == "新備考" &&
       remarksCopyDifferent.Remarks == "旧備考",
    "番線表示ではなく内部番線を含む7属性のAND一致で列車備考をコピー");
var unknownPlatformSource = new Departure { Platform = "1" };
var unknownPlatformTarget = new Departure { Platform = "1番線" };
Assert(DepartureRemarksCopyService.Matches(unknownPlatformSource, unknownPlatformSource,
           DepartureMatchAttributes.Platform, DepartureMatchMode.And) &&
       DepartureRemarksCopyService.Matches(unknownPlatformSource, unknownPlatformTarget,
           DepartureMatchAttributes.Platform, DepartureMatchMode.And),
    "手入力列車は従来どおり番線表示文字列を正規化して一致判定");
var legacyImportedPlatform = new Departure { SourceKey = "oudia-legacy", Platform = "1番線" };
Assert(!DepartureRemarksCopyService.Matches(remarksCopySource, legacyImportedPlatform,
           DepartureMatchAttributes.Platform, DepartureMatchMode.And),
    "OuDia列車同士では内部番線がない場合も表示文字列へフォールバックしない");
var orSource = new Departure { Type = "急行", Destination = "京都" };
var orTypeMatch = new Departure { Type = "急行", Destination = "奈良" };
var orDestinationMatch = new Departure { Type = "普通", Destination = "京都" };
var orNoMatch = new Departure { Type = "普通", Destination = "奈良" };
Assert(DepartureRemarksCopyService.CopyRemarks([orSource, orTypeMatch, orDestinationMatch, orNoMatch],
           orSource, "OR一致", DepartureMatchAttributes.TrainType | DepartureMatchAttributes.Destination,
           DepartureMatchMode.Or) == 3 && orTypeMatch.Remarks == "OR一致" &&
       orDestinationMatch.Remarks == "OR一致" && orNoMatch.Remarks.Length == 0,
    "選択属性のOR一致で列車備考をコピー");
Assert(DepartureRemarksCopyService.CopyFormationCars(remarksCopyDepartures, remarksCopySource, 8,
           allRemarksAttributes, DepartureMatchMode.And) == 2 &&
       remarksCopySource.FormationCars == 8 && remarksCopySame.FormationCars == 8 &&
       remarksCopyDifferent.FormationCars == 16 && remarksCopySame.Remarks == "新備考",
    "編成両数を条件に含めても更新前の値で全対象を確定し、備考を保持");
Assert(DepartureRemarksCopyService.CopyFormationCars([orSource, orTypeMatch, orDestinationMatch, orNoMatch],
           orSource, 6, DepartureMatchAttributes.TrainType | DepartureMatchAttributes.Destination,
           DepartureMatchMode.Or) == 3 && orSource.FormationCars == 6 && orTypeMatch.FormationCars == 6 &&
       orDestinationMatch.FormationCars == 6 && orNoMatch.FormationCars == 0,
    "選択属性のOR一致で編成両数をコピー");
var advancingNormalA = new BoardFrame { Name = "割込み背後A", DurationSeconds = 1 };
var advancingNormalB = new BoardFrame { Name = "割込み背後B", DurationSeconds = 1 };
var rowPeriodic = new BoardFrame
{
    Name = "行指定割込み", TargetRow = 0, DurationSeconds = 3, PeriodicIntervalSeconds = 10,
    Tiles = [new BoardTile { Row = 0, TextRuns = [new BoardTextRun { Text = "行指定" }] }]
};
var advancingPeriodicScene = new BoardScene
{
    Frames = [advancingNormalA, advancingNormalB],
    PeriodicFrames = [rowPeriodic]
};
var advancingAtStart = FrameSequenceEngine.GetActiveFrameSelections(
    advancingPeriodicScene, null, TimeSpan.FromSeconds(0.2));
var advancingAfterNormalBoundary = FrameSequenceEngine.GetActiveFrameSelections(
    advancingPeriodicScene, null, TimeSpan.FromSeconds(1.2));
var periodicAnimationElapsed = FrameSequenceEngine.GetFrameAnimationElapsedSeconds(
    rowPeriodic, TimeSpan.FromSeconds(1.2));
Assert(advancingAtStart.Any(item => item.Frame == advancingNormalA) &&
       advancingAtStart.Any(item => item.Frame == rowPeriodic) &&
       advancingAfterNormalBoundary.Any(item => item.Frame == advancingNormalB) &&
       advancingAfterNormalBoundary.Any(item => item.Frame == rowPeriodic) &&
       periodicAnimationElapsed is >= 0.99 and <= 1.01,
    "行指定の定期割込み中も対象外行は進み、割込みのアニメーション経過位置は保持");
var delayedPeriodicScene = new BoardScene
{
    Frames = [new BoardFrame { Name = "通常", DurationSeconds = 100 }],
    PeriodicFrames = [new BoardFrame { Name = "遅延検出案内", DurationSeconds = 2, PeriodicIntervalSeconds = 10,
        Tiles = [new BoardTile { TextRuns = [new BoardTextRun { Text = "遅延検出" }] }] }]
};
Assert(FrameSequenceEngine.GetActiveFrame(delayedPeriodicScene, TimeSpan.FromSeconds(1.9))?.Name == "遅延検出案内" &&
       FrameSequenceEngine.GetActiveFrame(delayedPeriodicScene, TimeSpan.FromSeconds(2.5))?.Name == "遅延検出案内" &&
       FrameSequenceEngine.GetActiveFrame(delayedPeriodicScene, TimeSpan.FromSeconds(4))?.Name == "通常",
    "割込み周期の途中で検出しても検出時点から表示時間を確保");
var priorityPhase = new DeparturePhaseRule
{
    Id = "priority-phase", RelativeStartSeconds = -1, RelativeEndSeconds = 1, Platform1 = "1", Platform2 = "2"
};
var priorityFrame = new BoardFrame { Name = "フェーズ優先", RequiredPhaseRuleId = priorityPhase.Id };
periodicScene.Frames.Add(priorityFrame);
periodicProject.DeparturePhaseRules = [priorityPhase];
periodicProject.Departures = [new Departure { DepartureTime = TimeSpan.FromSeconds(1), Platform = "2番線" }];
Assert(FrameSequenceEngine.GetActiveFrameSelections(periodicScene, periodicProject, TimeSpan.FromSeconds(1))
           .Any(item => item.Frame == priorityFrame),
    "定期割込みより運行フェーズフレームを優先");
Assert(DeparturePhaseEngine.GetActivePhase(periodicProject, periodicProject.Departures[0], TimeSpan.FromSeconds(1)) == priorityPhase,
    "運行フェーズの番線条件一致");
periodicProject.Departures[0].Platform = "3";
Assert(DeparturePhaseEngine.GetActivePhase(periodicProject, periodicProject.Departures[0], TimeSpan.FromSeconds(1)) is null,
    "運行フェーズの番線条件不一致");
periodicScene.PeriodicFrames[0].PeriodicPriority = 7;
var periodicRestored = ProjectStore.Deserialize(ProjectStore.Serialize(periodicProject));
Assert(periodicRestored.Scenes[0].PeriodicFrames.Count == 1 &&
       periodicRestored.Scenes[0].PeriodicFrames[0].PeriodicIntervalSeconds == 10 &&
       periodicRestored.Scenes[0].PeriodicFrames[0].PeriodicPriority == 7 &&
       !periodicRestored.Scenes[0].PeriodicFrames[0].WaitForMarqueeCompletion &&
       periodicRestored.DeparturePhaseRules[0].Platform2 == "2" &&
       periodicRestored.OudiaFilePath == @"D:\timetable.oud2", "定期割込みの優先度・フェーズ番線条件・OuDiaパスの保存復元");

var rowScene = new BoardScene { Name = "行別", Frames =
[
    new BoardFrame { Name = "全行", DurationSeconds = 4, Tiles =
        [new BoardTile { Row = 0 }, new BoardTile { Row = 1 }, new BoardTile { Row = 2 }] },
    new BoardFrame { Name = "1行専用", TargetRow = 0, DurationSeconds = 2, Tiles = [new BoardTile { Row = 0 }] },
    new BoardFrame { Name = "2行専用", TargetRow = 1, DurationSeconds = 2, Tiles = [new BoardTile { Row = 1 }] }
] };
var rowProject = new BoardProject { Rows = 3, Columns = 1, RowHeights = [40, 40, 40], ColumnWidths = [200] };
var rowTiles = FrameSequenceEngine.GetActiveTiles(rowScene, rowProject, TimeSpan.FromSeconds(0.5));
Assert(rowTiles.Count == 3 && rowTiles.Count(item => item.Tile.Row == 0) == 1 &&
       rowTiles.Count(item => item.Tile.Row == 1) == 1 && rowTiles.Count(item => item.Tile.Row == 2) == 1,
    "全行フレームを行専用フレームで合成");

var shiftPhaseRule = new DeparturePhaseRule
    { Id = "shift-phase", RelativeStartSeconds = -60, RelativeEndSeconds = 0 };
var shiftNormalFrame = new BoardFrame
{
    Name = "通常3段", DurationSeconds = 100,
    Tiles =
    [
        new BoardTile { Row = 0, TextRuns = [new BoardTextRun { Text = "通常1段目" }] },
        new BoardTile { Row = 1, TextRuns = [new BoardTextRun { Text = "通常2段目" }] },
        new BoardTile { Row = 2, TextRuns = [new BoardTextRun { Text = "通常3段目" }] },
        new BoardTile { Row = 3, TextRuns = [new BoardTextRun { Text = "通常4段目" }] }
    ]
};
var shiftPhaseFrame = new BoardFrame
{
    Name = "2段目割込み", TargetRow = 1, RequiredPhaseRuleId = shiftPhaseRule.Id,
    ShiftRowsDownOnInterrupt = true, ShiftRowsDownCount = 2,
    Tiles = [new BoardTile { Row = 1, TextRuns = [new BoardTextRun { Text = "割込み" }] }]
};
var shiftScene = new BoardScene { Frames = [shiftNormalFrame, shiftPhaseFrame] };
var shiftProject = new BoardProject
{
    Rows = 4, Columns = 1, RowHeights = [40, 40, 40, 40], ColumnWidths = [200],
    Scenes = [shiftScene], DeparturePhaseRules = [shiftPhaseRule],
    Departures = [new Departure { DepartureTime = new TimeSpan(10, 0, 0) }]
};
var shiftedPhaseTiles = FrameSequenceEngine.GetActiveTiles(
    shiftScene, shiftProject, new TimeSpan(9, 59, 30));
Assert(shiftedPhaseTiles.Count == 4 &&
       shiftedPhaseTiles.Any(item => item.LayoutRow == 0 && item.Tile.TextRuns[0].Text == "通常1段目") &&
       shiftedPhaseTiles.Any(item => item.LayoutRow == 1 && item.Tile.TextRuns[0].Text == "割込み") &&
       shiftedPhaseTiles.Any(item => item.LayoutRow == 2 && item.Tile.TextRuns[0].Text == "通常2段目") &&
       shiftedPhaseTiles.Any(item => item.LayoutRow == 3 && item.Tile.TextRuns[0].Text == "通常3段目") &&
       shiftedPhaseTiles.All(item => item.Tile.TextRuns[0].Text != "通常4段目"),
    "2段目の運行フェーズ割込み時に指定した2行を繰り下げ");
shiftPhaseFrame.ShiftRowsDownCount = 1;
var oneRowShiftedTiles = FrameSequenceEngine.GetActiveTiles(
    shiftScene, shiftProject, new TimeSpan(9, 59, 30));
Assert(oneRowShiftedTiles.Any(item => item.LayoutRow == 2 && item.Tile.TextRuns[0].Text == "通常2段目") &&
       oneRowShiftedTiles.Any(item => item.LayoutRow == 3 && item.Tile.TextRuns[0].Text == "通常4段目") &&
       oneRowShiftedTiles.All(item => item.Tile.TextRuns[0].Text != "通常3段目"),
    "割込み時に繰り下げる通常行数を1行へ制限");
shiftPhaseFrame.ShiftRowsDownCount = 2;
var shiftPeriodicFrame = ProjectStore.CloneFrame(shiftPhaseFrame);
shiftPeriodicFrame.RequiredPhaseRuleId = "";
shiftPeriodicFrame.PeriodicIntervalSeconds = 10;
shiftPeriodicFrame.DurationSeconds = 2;
var shiftPeriodicScene = new BoardScene
    { Frames = [shiftNormalFrame], PeriodicFrames = [shiftPeriodicFrame] };
var shiftedPeriodicTiles = FrameSequenceEngine.GetActiveTiles(
    shiftPeriodicScene, shiftProject, TimeSpan.FromSeconds(0.5));
Assert(shiftedPeriodicTiles.Any(item => item.LayoutRow == 1 && item.Frame == shiftPeriodicFrame) &&
       shiftedPeriodicTiles.Any(item => item.LayoutRow == 2 && item.Tile.TextRuns[0].Text == "通常2段目"),
    "2段目の定期割込み時に通常2段目を3段目へ繰り下げ");
var restoredShiftProject = ProjectStore.Deserialize(ProjectStore.Serialize(shiftProject));
Assert(restoredShiftProject.Scenes[0].Frames[1].ShiftRowsDownOnInterrupt,
    "割込み時の行繰り下げ設定を保存復元");
Assert(restoredShiftProject.Scenes[0].Frames[1].ShiftRowsDownCount == 2,
    "割込み時に繰り下げる通常行数を保存復元");

var scrollingFrame = new BoardFrame { DurationSeconds = 1, WaitForMarqueeCompletion = true, Tiles =
[
    new BoardTile { Column = 0, AnimationType = TileAnimationType.Marquee, ScrollSpeed = 20,
        TextRuns = [new BoardTextRun { Text = new string('案', 30), ContentSource = TileContentSource.StaticText, FontSize = 24 }] }
] };
Assert(FrameSequenceEngine.GetDuration(scrollingFrame, rowProject, TimeSpan.Zero) > scrollingFrame.DurationSeconds,
    "スクロール完了待ちで実効表示時間を延長");

var phase = new DeparturePhaseRule { Id = "approach", RelativeStartSeconds = -60, RelativeEndSeconds = 0 };
var framePhaseProject = new BoardProject { DeparturePhaseRules = [phase],
    Departures = [new Departure { DepartureTime = new TimeSpan(10, 0, 0) }] };
var phaseOnly = new BoardFrame { Name = "接近", RequiredPhaseRuleId = phase.Id };
var normal = new BoardFrame { Name = "通常" };
var phaseFrames = new BoardScene { Frames = [normal, phaseOnly] };
Assert(FrameSequenceEngine.GetActiveFrameSelections(phaseFrames, framePhaseProject, new TimeSpan(9, 59, 30))
           .Any(item => item.Frame == phaseOnly) &&
       FrameSequenceEngine.GetActiveFrameSelections(phaseFrames, framePhaseProject, new TimeSpan(9, 59, 30))
           .All(item => item.Frame != normal) &&
       FrameSequenceEngine.GetActiveFrameSelections(phaseFrames, framePhaseProject, new TimeSpan(9, 58, 30))
           .Any(item => item.Frame == normal),
    "運行フェーズ限定フレームが通常表示へ割り込み、終了後に通常表示へ復帰");

var animatedPhaseRule = new DeparturePhaseRule
    { Id = "animated-approach", RelativeStartSeconds = -60, RelativeEndSeconds = 0 };
var animatedPhaseFrame = new BoardFrame
    { Name = "行指定接近A", TargetRow = 0, DurationSeconds = 1, RequiredPhaseRuleId = animatedPhaseRule.Id };
var animatedPhaseFrameB = new BoardFrame
    { Name = "行指定接近B", TargetRow = 0, DurationSeconds = 1, RequiredPhaseRuleId = animatedPhaseRule.Id };
var phaseBackgroundA = new BoardFrame { Name = "接近背後A", DurationSeconds = 1 };
var phaseBackgroundB = new BoardFrame { Name = "接近背後B", DurationSeconds = 1 };
var animatedPhaseScene = new BoardScene
    { Frames = [phaseBackgroundA, phaseBackgroundB, animatedPhaseFrame, animatedPhaseFrameB] };
var animatedPhaseProject = new BoardProject
{
    DeparturePhaseRules = [animatedPhaseRule],
    Departures = [new Departure { DepartureTime = new TimeSpan(10, 0, 0) }],
    Scenes = [animatedPhaseScene]
};
var phaseAnimationStart = new TimeSpan(9, 59, 30) + TimeSpan.FromSeconds(0.2);
var phaseAnimationAfterBoundary = phaseAnimationStart + TimeSpan.FromSeconds(1);
var phaseAtStart = FrameSequenceEngine.GetActiveFrameSelections(
    animatedPhaseScene, animatedPhaseProject, phaseAnimationStart);
var phaseAfterNormalBoundary = FrameSequenceEngine.GetActiveFrameSelections(
    animatedPhaseScene, animatedPhaseProject, phaseAnimationAfterBoundary);
var phaseAnimationElapsed = FrameSequenceEngine.GetFrameAnimationElapsedSeconds(
    animatedPhaseFrameB, phaseAnimationAfterBoundary);
Assert(phaseAtStart.Any(item => item.Frame == phaseBackgroundA) &&
       phaseAtStart.Any(item => item.Frame == animatedPhaseFrame) &&
       phaseAfterNormalBoundary.Any(item => item.Frame == phaseBackgroundB) &&
       phaseAfterNormalBoundary.Any(item => item.Frame == animatedPhaseFrameB) &&
       phaseAnimationElapsed is >= 0.99 and <= 1.01,
    "運行フェーズフレーム切替時も対象外行とフェーズ側アニメーションの経過位置を保持");

var syncTarget = new BoardFrame { Name = "同期先", TargetRow = 0, DurationSeconds = 1 };
var syncOther = new BoardFrame { Name = "同期先の次", TargetRow = 0, DurationSeconds = 1 };
var syncSource = new BoardFrame { Name = "同期元", DurationSeconds = 1, SyncTargetRow = 0, SyncTargetFrameId = syncTarget.Id };
var syncScene = new BoardScene { Frames = [syncSource, new BoardFrame { Name = "全行2", DurationSeconds = 1 }, syncTarget, syncOther] };
Assert(FrameSequenceEngine.GetActiveFrameSelections(syncScene, rowProject, TimeSpan.FromSeconds(1.2))
    .Any(item => item.TargetRow == 0 && item.Frame == syncTarget), "フレーム終了後の別行同期");
Assert(frameScene.Frames[0].Tiles[0].ColumnSpan != frameScene.Frames[1].Tiles[0].ColumnSpan, "フレームごとのセル結合状態");
Assert(frameScene.Frames[0].Tiles[0].TextRuns[0].Text != frameScene.Frames[1].Tiles[0].TextRuns[0].Text,
    "フレームごとの列車種別表示カスタマイズ");

var ledProject = new BoardProject
{
    LedModeEnabled = true, LedScale = 6, LedDotDiameter = 0.65,
    LedAppearance = LedAppearanceMode.Realistic, LedDotShape = LedDotShape.RoundedSquare,
    LedInactiveDotBrightness = 0.12, LedGlowIntensity = 0.62,
    Scenes = [new BoardScene { Tiles = [new BoardTile { UseLedEffect = false }] }]
};
var ledRestored = ProjectStore.Deserialize(ProjectStore.Serialize(ledProject));
Assert(ledRestored.LedModeEnabled && ledRestored.LedScale == 6 &&
       Math.Abs(ledRestored.LedDotDiameter - 0.65) < 0.001 &&
       ledRestored.LedAppearance == LedAppearanceMode.Realistic &&
       ledRestored.LedDotShape == LedDotShape.RoundedSquare &&
       Math.Abs(ledRestored.LedInactiveDotBrightness - 0.12) < 0.001 &&
       Math.Abs(ledRestored.LedGlowIntensity - 0.62) < 0.001,
    "LEDモードの表現・形状・消灯輝度・発光設定の保存復元");
Assert(!ledRestored.Scenes[0].Frames[0].Tiles[0].UseLedEffect, "セル単位のLED表現除外設定");

var phaseScene = new BoardScene { Name = "発車直前" };
var phaseProject = new BoardProject
{
    DepartureRowAdvanceSeconds = 5,
    Scenes = [phaseScene],
    Departures =
    [
        new Departure { DepartureTime = new TimeSpan(10, 0, 0), DelayMinutes = 5, Type = "急行", Destination = "東京" },
        new Departure { DepartureTime = new TimeSpan(10, 10, 0), Type = "普通" }
    ],
    DeparturePhaseRules =
    [
        new DeparturePhaseRule { Name = "案内", RelativeStartSeconds = -120, RelativeEndSeconds = -31, StatusText = "発車まで{minutes}分", TextColor = "#FFFFFF00", Priority = 10 },
        new DeparturePhaseRule { Name = "直前", RelativeStartSeconds = -30, RelativeEndSeconds = 0, StatusText = "まもなく発車", AnimationType = TileAnimationType.BlinkDiscrete, UseSceneOverride = true, SceneId = phaseScene.Id, Priority = 20 },
        new DeparturePhaseRule { Name = "発車済", RelativeStartSeconds = 1, RelativeEndSeconds = 5, StatusText = "発車しました", Priority = 30 }
    ]
};
var phaseTargetProject = new BoardProject
{
    Departures =
    [
        new Departure { TrainNumber = "S", DepartureTime = new TimeSpan(12, 0, 0) },
        new Departure { TrainNumber = "P", DepartureTime = new TimeSpan(12, 0, 0), IsPassing = true }
    ],
    DeparturePhaseRules =
    [
        new DeparturePhaseRule
        {
            Name = "停車用", Target = DeparturePhaseTarget.StoppingTrains,
            RelativeStartSeconds = -60, RelativeEndSeconds = 0, StatusText = "まもなく発車", Priority = 10
        },
        new DeparturePhaseRule
        {
            Name = "通過用", Target = DeparturePhaseTarget.PassingTrains,
            RelativeStartSeconds = -60, RelativeEndSeconds = 0, StatusText = "列車が通過します", Priority = 10
        }
    ]
};
Assert(DeparturePhaseEngine.GetStatusText(phaseTargetProject, phaseTargetProject.Departures[0], new TimeSpan(11, 59, 30)) == "まもなく発車" &&
       DeparturePhaseEngine.GetStatusText(phaseTargetProject, phaseTargetProject.Departures[1], new TimeSpan(11, 59, 30)) == "列車が通過します",
    "停車列車・通過列車ごとの運行フェーズ分離");
var restoredPhaseTargetProject = ProjectStore.Deserialize(ProjectStore.Serialize(phaseTargetProject));
Assert(restoredPhaseTargetProject.DeparturePhaseRules[0].Target == DeparturePhaseTarget.StoppingTrains &&
       restoredPhaseTargetProject.DeparturePhaseRules[1].Target == DeparturePhaseTarget.PassingTrains,
    "運行フェーズ対象列車の保存復元");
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
var phaseImageRun = new BoardTextRun { ContentSource = TileContentSource.Destination };
var phaseImageTile = new BoardTile
{
    ForegroundImagePath = "normal-foreground.png", UseContentSpecificImages = true,
    TextRuns = [phaseImageRun]
};
phaseImageTile.ForegroundImagePathsByValue[
    TileImageResolver.GetValueKey(phaseImageRun, phaseProject, new TimeSpan(10, 3, 0))] =
    "destination-foreground.png";
var phaseStyle = TileStyleResolver.Resolve(phaseImageTile, phaseProject, new TimeSpan(10, 4, 40));
Assert(phaseStyle.AnimationOverride == TileAnimationType.BlinkDiscrete &&
       TileImageResolver.ResolveForegroundPath(phaseImageTile, phaseProject, new TimeSpan(10, 4, 40)) ==
       "destination-foreground.png",
    "複数文字要素セルの前面画像へ運行フェーズの表示演出を適用");
phaseProject.DeparturePhaseRules[1].HideDeparture = true;
Assert(TileContentResolver.Resolve(new BoardTextRun { ContentSource = TileContentSource.Destination }, phaseProject, new TimeSpan(10, 4, 40)) == "",
    "行を保持したまま運行フェーズ中の列車を非表示");
Assert(TileImageResolver.ResolveForegroundPath(phaseImageTile, phaseProject, new TimeSpan(10, 4, 40)) is null,
    "運行フェーズで文字が非表示になった列車の前面画像も非表示");
Assert(TileContentResolver.GetUpcoming(phaseProject, new TimeSpan(10, 4, 40)).First() == delayedDeparture,
    "フェーズ非表示中も列車行を保持");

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
BoardLayoutService.InsertRow(layoutProject, 1);
BoardLayoutService.InsertColumn(layoutProject, 1);
Assert(layoutProject.Rows == 3 && layoutProject.Columns == 3, "選択位置相当への行列挿入");
BoardLayoutService.RemoveRow(layoutProject, 1);
BoardLayoutService.RemoveColumn(layoutProject, 1);
BoardLayoutService.RemoveLastRow(layoutProject);
BoardLayoutService.RemoveLastColumn(layoutProject);
Assert(layoutProject.Rows == 1 && layoutProject.Columns == 1, "行列の削除");

var mediaTile = new BoardTile
{
    UseTimeGlyphForegroundImages = true,
    TimeGlyphForegroundImagePaths = new Dictionary<string, string>
    {
        ["0"] = @"D:\images\0.svg",
        [":"] = @"D:\images\colon.png"
    },
    UseDelayGlyphForegroundImages = true,
    DelayGlyphMaximumDigits = 3,
    DelayGlyphForegroundImagePaths = new Dictionary<string, string>
    {
        ["5"] = @"D:\images\5.svg",
        [DelayGlyphImageService.BlankKey] = @"D:\images\blank.png"
    },
    DelayGlyphPrefixImagePath = @"D:\images\delay-prefix.svg",
    DelayGlyphSuffixImagePath = @"D:\images\delay-suffix.png",
    TextRuns = [new BoardTextRun { Text = "縦字間", VerticalCharacterSpacing = 7.5, BaselineOffset = 4.5 }]
};
var mediaProject = new BoardProject
{
    HidePrefixForMajorDelay = true,
    Scenes = [new BoardScene { Frames = [new BoardFrame { Tiles = [mediaTile] }] }]
};
var mediaRestored = ProjectStore.Deserialize(ProjectStore.Serialize(mediaProject));
var restoredMediaTile = mediaRestored.Scenes[0].Frames[0].Tiles[0];
Assert(restoredMediaTile.UseTimeGlyphForegroundImages &&
       restoredMediaTile.TimeGlyphForegroundImagePaths["0"] == @"D:\images\0.svg" &&
       restoredMediaTile.TimeGlyphForegroundImagePaths[":"] == @"D:\images\colon.png" &&
       restoredMediaTile.UseDelayGlyphForegroundImages &&
       restoredMediaTile.DelayGlyphMaximumDigits == 3 &&
       restoredMediaTile.DelayGlyphForegroundImagePaths["5"] == @"D:\images\5.svg" &&
       restoredMediaTile.DelayGlyphForegroundImagePaths[DelayGlyphImageService.BlankKey] == @"D:\images\blank.png" &&
       restoredMediaTile.DelayGlyphPrefixImagePath == @"D:\images\delay-prefix.svg" &&
       restoredMediaTile.DelayGlyphSuffixImagePath == @"D:\images\delay-suffix.png" &&
       mediaRestored.HidePrefixForMajorDelay &&
       Math.Abs(restoredMediaTile.TextRuns[0].VerticalCharacterSpacing - 7.5) < 0.001 &&
       Math.Abs(restoredMediaTile.TextRuns[0].BaselineOffset - 4.5) < 0.001,
    "時刻・遅延分割前面画像と大幅遅れ設定、縦字間・文字基準高さの保存復元");

var realBase = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
var simulatedBase = new DateTime(2026, 1, 1, 10, 0, 0);
var clock = new SimulationClock(simulatedBase, realBase);
clock.SetSpeed(2.5, realBase);
clock.Tick(realBase.AddSeconds(2));
Assert(clock.Current == simulatedBase.AddSeconds(5), "任意の2.5倍速でのシミュレーション時刻進行");
clock.Toggle();
clock.Tick(realBase.AddSeconds(5));
Assert(clock.Current == simulatedBase.AddSeconds(5), "一時停止中の時刻固定");

var separatedClockFrameA = new BoardFrame { Name = "実時間A", DurationSeconds = 1 };
var separatedClockFrameB = new BoardFrame { Name = "実時間B", DurationSeconds = 1 };
var separatedClockScene = new BoardScene { Frames = [separatedClockFrameA, separatedClockFrameB] };
var separatedClockProject = new BoardProject { Scenes = [separatedClockScene] };
Assert(FrameSequenceEngine.GetActiveFrame(separatedClockScene, separatedClockProject,
           TimeSpan.FromHours(10), TimeSpan.FromSeconds(1.2)) == separatedClockFrameB,
    "フレーム周期はシミュレーション時刻ではなく表示制御時刻で進行");

var separatedPhase = new DeparturePhaseRule
    { Id = "separated-phase", RelativeStartSeconds = -60, RelativeEndSeconds = 0 };
var separatedPhaseFrame = new BoardFrame { Name = "接近", RequiredPhaseRuleId = separatedPhase.Id };
separatedClockScene.Frames.Add(separatedPhaseFrame);
separatedClockProject.DeparturePhaseRules = [separatedPhase];
separatedClockProject.Departures = [new Departure { DepartureTime = new TimeSpan(10, 0, 0) }];
Assert(FrameSequenceEngine.GetActiveFrameSelections(separatedClockScene, separatedClockProject,
           new TimeSpan(9, 59, 30), TimeSpan.FromSeconds(20))
       .Any(item => item.Frame == separatedPhaseFrame),
    "運行フェーズ判定は表示制御時刻ではなくシミュレーション時刻を使用");

var externalTarget = new Departure
{
    SourceKey = "source-before", DepartureTime = new TimeSpan(10, 3, 0), ArrivalTime = new TimeSpan(10, 2, 0),
    TrainNumber = "1234M", Type = "快速", Destination = "東京", Platform = "1番線"
};
var externalProject = new BoardProject
{
    Departures =
    [
        externalTarget,
        new Departure { DepartureTime = new TimeSpan(11, 0, 0), TrainNumber = "DUP", Type = "普通", Destination = "大阪" },
        new Departure { DepartureTime = new TimeSpan(12, 0, 0), TrainNumber = "DUP", Type = "普通", Destination = "神戸" }
    ]
};
var externalByNumber = ExternalTrainProtocol.Process(externalProject,
    """{"protocol":"departure-board-maker.train-control/1","requestId":"number","command":"updateTrain","selector":{"mode":"trainNumber","trainNumber":"1234m"},"changes":{"sourceKey":"source-after","departureTime":"10:05:30","arrivalTime":null,"trainNumber":"5678M","trainName":"あおば","trainNameNumber":"12","destination":"新宿","platform":"2番線","platformStationIndex":4,"platformTrackIndex":1,"trainType":"特急","delaySeconds":150,"formationCars":10,"remarks":"接続待ち","isPassing":true,"isPassageTimeEstimated":true}}""");
Assert(externalByNumber.Changed && externalByNumber.Departure == externalTarget &&
       externalTarget.SourceKey == "source-after" && externalTarget.DepartureTime == new TimeSpan(10, 5, 30) &&
       externalTarget.ArrivalTime is null && externalTarget.TrainNumber == "5678M" &&
       externalTarget.TrainName == "あおば" && externalTarget.TrainNameNumber == "12" &&
       externalTarget.Destination == "新宿" && externalTarget.Platform == "2番線" &&
       externalTarget.PlatformStationIndex == 4 && externalTarget.PlatformTrackIndex == 1 &&
       externalTarget.Type == "特急" && externalTarget.DelaySeconds == 150 &&
       externalTarget.FormationCars == 10 && externalTarget.Remarks == "接続待ち" &&
       externalTarget.IsPassing && externalTarget.IsPassageTimeEstimated,
    "外部プロトコルの列車番号指定ですべての列車情報を更新");
var externalByComposite = ExternalTrainProtocol.Process(externalProject,
    """{"protocol":"departure-board-maker.train-control/1","requestId":"composite","command":"updateTrain","selector":{"mode":"composite","departureTime":"10:05:30","trainType":"特急","destination":"新宿"},"changes":{"delayMinutes":5,"remarks":"複合指定"}}""");
Assert(externalByComposite.Changed && externalTarget.DelaySeconds == 300 &&
       externalTarget.Remarks == "複合指定", "外部プロトコルの発時刻・種別・行先による複合指定");
var ambiguousExternal = ExternalTrainProtocol.Process(externalProject,
    """{"protocol":"departure-board-maker.train-control/1","requestId":"ambiguous","command":"updateTrain","selector":{"mode":"trainNumber","trainNumber":"DUP"},"changes":{"remarks":"更新禁止"}}""");
Assert(!ambiguousExternal.Changed && ambiguousExternal.Response.Contains("AMBIGUOUS_MATCH", StringComparison.Ordinal) &&
       externalProject.Departures.Skip(1).All(item => item.Remarks != "更新禁止"),
    "外部プロトコルは複数一致時に誤更新しない");
var externalClock = new SimulationClock(new DateTime(2026, 1, 1, 8, 0, 0), realBase);
externalClock.SetSpeed(2.5, realBase);
var externalClockResult = ExternalTrainProtocol.Process(externalProject,
    """{"protocol":"departure-board-maker.train-control/1","requestId":"clock","command":"setSimulationTime","simulationTime":"15:24:30"}""",
    externalClock);
Assert(externalClockResult.SimulationClockChanged &&
       externalClock.Current.TimeOfDay == new TimeSpan(15, 24, 30) &&
       Math.Abs(externalClock.SpeedMultiplier - 2.5) < 0.0001 && externalClock.IsRunning,
    "外部プロトコルで再生状態と倍率を維持したままシミュレーション時刻を変更");
var externalClockRead = ExternalTrainProtocol.Process(externalProject,
    """{"protocol":"departure-board-maker.train-control/1","requestId":"clock-read","command":"getSimulationTime"}""",
    externalClock);
Assert(externalClockRead.Response.Contains("15:24:30", StringComparison.Ordinal) &&
       externalClockRead.Response.Contains("2.5", StringComparison.Ordinal),
    "外部プロトコルでシミュレーション時刻と倍率を取得");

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
Console.WriteLine($"OK: 団扇町 平日ダイヤ 下り（分岐側を含む）{departures.Count}本");
Console.WriteLine("OK: セル割当 発時刻/行先/列車番号");
Console.WriteLine("OK: 駅名/現在時刻/遅延/案内セル");
Console.WriteLine("OK: 通過列車の推定時刻・表示文字・種別非表示・連続表示制御、編成両数・備考、全方面番線絞り込み・分岐駅・矢印");
Console.WriteLine("OK: 種別・遅延スタイル、シーン複製、スタイル保存");
Console.WriteLine("OK: 旧形式移行、複数文字・フォント・途中色、任意フレーム、フレーム別結合、セル別LED設定");
Console.WriteLine("OK: 遅延反映、停車／通過別の運行フェーズ、シーン切替、行保持・繰り上げ");
Console.WriteLine("OK: セル結合/解除、行列削除");
Console.WriteLine("OK: 時刻分割前面画像・SVGパス・縦字間・文字基準高さの保存復元");
Console.WriteLine("OK: 倍率時刻進行、一時停止、発車前後のシーン切替");
Console.WriteLine("OK: 横スクロール速度、フェード点滅、表示／非表示点滅、交互表示間隔");
Console.WriteLine("OK: 同周期の定期割込み順次表示、競合時の優先度選択");
Console.WriteLine("OK: 列車備考の7属性AND/ORコピー、空備考割込みのフォールバック");

static void Assert(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException($"検証失敗: {description}");
}
