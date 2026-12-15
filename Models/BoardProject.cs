using System.Text.Json.Serialization;

namespace DepartureBoardMaker.Models;

public sealed class BoardProject
{
    public bool UseRelativePaths { get; set; } = true;
    [JsonIgnore]
    public string ProjectDirectory { get; set; } = AppContext.BaseDirectory;
    public string OudiaFilePath { get; set; } = "";
    public string OudiaDiagramName { get; set; } = "";
    public string OudiaStationName { get; set; } = "";
    public string OudiaDirection { get; set; } = "下り";
    public int Rows { get; set; } = 3;
    public int Columns { get; set; } = 2;
    public List<double> RowHeights { get; set; } = [96, 96, 96];
    public List<double> ColumnWidths { get; set; } = [420, 220];
    public List<BoardScene> Scenes { get; set; } = [];
    public List<DisplayRule> Rules { get; set; } = [];
    public List<TrainStyleRule> TrainStyleRules { get; set; } = [];
    public List<DeparturePhaseRule> DeparturePhaseRules { get; set; } = [];
    public List<Departure> Departures { get; set; } = [];
    public int DepartureRowAdvanceSeconds { get; set; } = 5;
    /// <summary>この分数以上の遅延だけを表示上の遅延として扱う。運行順序には影響しない。</summary>
    public int DelayDisplayThresholdMinutes { get; set; }
    /// <summary>遅延時分の秒部分を省略し、分までで表示する。</summary>
    public bool ShowDelayInWholeMinutes { get; set; } = true;
    /// <summary>一定以上の遅延時分を数値ではなく「大幅」と表示する。</summary>
    public bool UseMajorDelayDisplay { get; set; }
    /// <summary>「大幅」と表示し始める遅延時間（分）。この値以上を対象とする。</summary>
    public int MajorDelayThresholdMinutes { get; set; } = 30;
    /// <summary>大幅遅れ表示では、表示項目に設定された前置文字を表示しない。</summary>
    public bool HidePrefixForMajorDelay { get; set; }
    /// <summary>終電後に翌営業日の列車へ循環させない。</summary>
    public bool UseServiceDayBoundary { get; set; }
    /// <summary>営業日の切替時刻。切替前の時刻は前営業日の24時以降として扱う。</summary>
    public TimeSpan ServiceDayBoundary { get; set; } = TimeSpan.FromHours(3);
    public bool IncludePassingTrains { get; set; }
    public bool ShowPassingTrainTimes { get; set; }
    public bool ShowPassingTextInDestination { get; set; } = true;
    public string PassingDestinationText { get; set; } = "通過";
    public bool HidePassingTrainType { get; set; } = true;
    public bool CollapseConsecutivePassingTrains { get; set; }
    public bool OnlyShowConsecutivePassingTrains { get; set; }
    public int MinimumConsecutivePassingCount { get; set; } = 2;
    public bool FilterByPlatforms { get; set; }
    public string PlatformFilter1 { get; set; } = "";
    public string PlatformFilter2 { get; set; } = "";
    public bool ShowPlatformSuffix { get; set; } = true;
    public string LeftArrowPlatforms { get; set; } = "";
    public string RightArrowPlatforms { get; set; } = "";
    public List<TrainTypeDisplayRule> TrainTypeDisplayRules { get; set; } = [];
    public string StationName { get; set; } = "駅名未設定";
    public string NoticeText { get; set; } = "お知らせは編集画面から設定できます。";
    public bool LedModeEnabled { get; set; }
    public int LedScale { get; set; } = 4;
    public double LedDotDiameter { get; set; } = 0.72;
    public LedAppearanceMode LedAppearance { get; set; } = LedAppearanceMode.Standard;
    public LedDotShape LedDotShape { get; set; } = LedDotShape.Circle;
    /// <summary>消灯中のLEDレンズの明るさ（0～1）。</summary>
    public double LedInactiveDotBrightness { get; set; } = 0.08;
    /// <summary>点灯中のLEDの周辺光強度（0～1）。</summary>
    public double LedGlowIntensity { get; set; } = 0.35;
}

public enum LedAppearanceMode
{
    Simple,
    Standard,
    Realistic
}

public enum LedDotShape
{
    Circle,
    RoundedSquare,
    Oval
}

public sealed class DeparturePhaseRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "運行フェーズ";
    public bool Enabled { get; set; } = true;
    public DeparturePhaseTarget Target { get; set; }
    public string Platform1 { get; set; } = "";
    public string Platform2 { get; set; } = "";
    public int RelativeStartSeconds { get; set; } = -30;
    public int RelativeEndSeconds { get; set; }
    public DeparturePhaseTimeBasis TimeBasis { get; set; }
    public string StatusText { get; set; } = "まもなく発車";
    public string TextColor { get; set; } = "";
    public string BackgroundColor { get; set; } = "";
    public bool Bold { get; set; }
    public TileAnimationType AnimationType { get; set; }
    public double AnimationIntervalSeconds { get; set; } = 1;
    public double? BlinkVisibleSeconds { get; set; }
    public double? BlinkHiddenSeconds { get; set; }
    public bool UseSceneOverride { get; set; }
    public bool HideDeparture { get; set; }
    public string SceneId { get; set; } = "";
    public int Priority { get; set; }
}

public enum DeparturePhaseTimeBasis
{
    Departure,
    Arrival
}

public enum DeparturePhaseTarget
{
    All,
    StoppingTrains,
    PassingTrains
}

public sealed class TrainStyleRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "表示スタイル";
    public bool Enabled { get; set; } = true;
    public string TrainType { get; set; } = "";
    public int MinimumDelayMinutes { get; set; }
    public string TextColor { get; set; } = "";
    public string BackgroundColor { get; set; } = "";
    public double FontSizeMultiplier { get; set; } = 1;
    public bool Bold { get; set; }
    public int Priority { get; set; }
}

public sealed class TrainTypeDisplayRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TrainType { get; set; } = "";
    public bool HideTrain { get; set; }
    public bool ShowTypeInDestination { get; set; }
    public bool HideType { get; set; }
    public bool HideTime { get; set; }
}

public sealed class BoardScene
{
    private List<BoardTile> _legacyTiles = [];

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "新しいシーン";
    public bool IsDepartureBoard { get; set; }
    public List<BoardFrame> Frames { get; set; } = [];
    /// <summary>通常ループへ一定間隔で割り込むフレーム。</summary>
    public List<BoardFrame> PeriodicFrames { get; set; } = [];

    // ソース互換用のプロキシ。新形式では先頭フレームを返し、旧JSONのTilesは
    // LegacyTilesを経由してProjectStore.Normalizeで先頭フレームへ移行する。
    [JsonIgnore]
    public List<BoardTile> Tiles
    {
        get => Frames.Count > 0 ? Frames[0].Tiles : _legacyTiles;
        set
        {
            _legacyTiles = value ?? [];
            if (Frames.Count > 0) Frames[0].Tiles = _legacyTiles;
        }
    }

    [JsonPropertyName("Tiles")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<BoardTile>? LegacyTiles
    {
        get => Frames.Count == 0 ? _legacyTiles : null;
        set => _legacyTiles = value ?? [];
    }
}

public sealed class BoardFrame
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "表示 1";
    public double DurationSeconds { get; set; } = 2;
    /// <summary>定期割込みフレームの表示間隔（秒）。通常フレームでは使用しない。</summary>
    public double PeriodicIntervalSeconds { get; set; } = 30;
    /// <summary>定期割込みが競合した場合の優先度。数値が大きいほど優先する。</summary>
    public int PeriodicPriority { get; set; }
    /// <summary>-1 は全行、0 以上はその行だけをこのフレームで差し替える。</summary>
    public int TargetRow { get; set; } = -1;
    /// <summary>行指定の割り込み中、対象行以降の通常表示を1行下へ送る。</summary>
    public bool ShiftRowsDownOnInterrupt { get; set; }
    /// <summary>割り込み対象行から何行分の通常表示を繰り下げるか。</summary>
    public int ShiftRowsDownCount { get; set; } = 1;
    public bool WaitForMarqueeCompletion { get; set; }
    public string RequiredPhaseRuleId { get; set; } = "";
    /// <summary>このフレーム終了を基準に同期させる行。-1 は同期なし。</summary>
    public int SyncTargetRow { get; set; } = -1;
    public string SyncTargetFrameId { get; set; } = "";
    public List<BoardTile> Tiles { get; set; } = [];
}

public sealed class BoardTile
{
    public int Row { get; set; }
    public int Column { get; set; }
    public int RowSpan { get; set; } = 1;
    public int ColumnSpan { get; set; } = 1;
    public int Layer { get; set; }
    public bool UseLedEffect { get; set; } = true;
    public string? ImagePath { get; set; }
    public string? ForegroundImagePath { get; set; }
    /// <summary>セルの現在の表示内容をキーに背景・前面画像を切り替える。</summary>
    public bool UseContentSpecificImages { get; set; }
    /// <summary>文字テンプレートと同じ表示項目・元の値をキーに切り替える背景画像。</summary>
    public Dictionary<string, string> ImagePathsByValue { get; set; } = [];
    /// <summary>文字テンプレートと同じ表示項目・元の値をキーに切り替える前面画像。</summary>
    public Dictionary<string, string> ForegroundImagePathsByValue { get; set; } = [];
    /// <summary>旧形式互換: セル内の全表示内容を結合したキーによる背景画像。</summary>
    public Dictionary<string, string> ImagePathsByContent { get; set; } = [];
    /// <summary>旧形式互換: セル内の全表示内容を結合したキーによる前面画像。</summary>
    public Dictionary<string, string> ForegroundImagePathsByContent { get; set; } = [];
    /// <summary>発時刻を0～9とコロンの前面画像で組み立てる。</summary>
    public bool UseTimeGlyphForegroundImages { get; set; }
    public bool BlankLeadingHourZeroInTimeGlyphImages { get; set; }
    public Dictionary<string, string> TimeGlyphForegroundImagePaths { get; set; } = [];
    /// <summary>数値の遅延時分を、固定桁の0～9とブランクの前面画像で組み立てる。</summary>
    public bool UseDelayGlyphForegroundImages { get; set; }
    public int DelayGlyphMaximumDigits { get; set; } = 2;
    public Dictionary<string, string> DelayGlyphForegroundImagePaths { get; set; } = [];
    /// <summary>遅延数字画像の前後にある前置文字・後置文字を置き換える画像。</summary>
    public string? DelayGlyphPrefixImagePath { get; set; }
    public string? DelayGlyphSuffixImagePath { get; set; }
    public string? Text { get; set; }
    public TileContentSource ContentSource { get; set; } = TileContentSource.StaticText;
    public int DepartureOffset { get; set; }
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public double FontSize { get; set; } = 28;
    public string TextColor { get; set; } = "#FFFFA000";
    public string BackgroundColor { get; set; } = "#FF000000";
    public TileTextAlignment TextAlignment { get; set; } = TileTextAlignment.Center;
    public TileAnimationType AnimationType { get; set; }
    public double AnimationIntervalSeconds { get; set; } = 2;
    public double? BlinkVisibleSeconds { get; set; }
    public double? BlinkHiddenSeconds { get; set; }
    public double ScrollSpeed { get; set; } = 60;
    /// <summary>フレームが切り替わっても共通時刻を基準にアニメーション位置を維持する。</summary>
    public bool ContinueAnimationAcrossFrames { get; set; }
    public string AnimationState1TextColor { get; set; } = "";
    public string AnimationState1BackgroundColor { get; set; } = "";
    public string? AnimationState1ForegroundImagePath { get; set; }
    public string AnimationState2TextColor { get; set; } = "";
    public string AnimationState2BackgroundColor { get; set; } = "";
    public string? AnimationState2ForegroundImagePath { get; set; }
    public string AlternateText { get; set; } = "";
    public string? AlternateImagePath { get; set; }
    public List<BoardTextRun> TextRuns { get; set; } = [];
}

public sealed record BlinkStatePresentation(
    string State1TextColor = "", string State1BackgroundColor = "", string? State1ForegroundImagePath = null,
    string State2TextColor = "", string State2BackgroundColor = "", string? State2ForegroundImagePath = null);

public sealed class BoardTextRun
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "文字 1";
    public string? Text { get; set; }
    public bool UseCustomText { get; set; }
    /// <summary>OuDiaの元の値ごとに保存する表示テンプレート。Textは旧形式の共通テンプレート兼既定値。</summary>
    public Dictionary<string, string> ValueTemplates { get; set; } = [];
    public Dictionary<string, BlinkStatePresentation> ValueBlinkPresentations { get; set; } = [];
    /// <summary>OuDiaの元の値ごとに保存する文字書式。別の種別・行先へ書式を漏らさない。</summary>
    public Dictionary<string, BoardTextPresentation> ValuePresentations { get; set; } = [];
    public bool BreakBefore { get; set; }
    public TileContentSource ContentSource { get; set; } = TileContentSource.StaticText;
    public int DepartureOffset { get; set; }
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public string FontFamily { get; set; } = "Yu Gothic UI";
    public double FontSize { get; set; } = 28;
    public string TextColor { get; set; } = "#FFFFA000";
    public bool Bold { get; set; }
    /// <summary>各文字の後に加える基本字間（px）。</summary>
    public double CharacterSpacing { get; set; }
    /// <summary>改行された文字列の行間へ加える縦方向の字間（px）。</summary>
    public double VerticalCharacterSpacing { get; set; }
    /// <summary>文字の基準線を上下へ移動する量（px）。正の値で上へ移動する。</summary>
    public double BaselineOffset { get; set; }
    /// <summary>旧版のカンマ区切り字間データを読み込むための互換項目。新規編集では範囲書式を使う。</summary>
    public string CharacterSpacingOverrides { get; set; } = "";
}

public sealed record BoardTextPresentation
{
    public bool BreakBefore { get; set; }
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public string FontFamily { get; set; } = "Yu Gothic UI";
    public double FontSize { get; set; } = 28;
    public string TextColor { get; set; } = "#FFFFA000";
    public bool Bold { get; set; }
    public double CharacterSpacing { get; set; }
    public double VerticalCharacterSpacing { get; set; }
    public double BaselineOffset { get; set; }
    public string CharacterSpacingOverrides { get; set; } = "";
}

public enum TileAnimationType
{
    None,
    Marquee,
    Blink,
    Alternate,
    BlinkDiscrete
}

public enum TileTextAlignment
{
    Left,
    Center,
    Right
}

public enum TileContentSource
{
    StaticText,
    DepartureTime,
    TrainType,
    Destination,
    Platform,
    TrainNumber,
    TrainName,
    Summary,
    CurrentTime,
    StationName,
    DelayStatus,
    DelayDuration,
    DelayOrDepartureTime,
    Notice,
    DeparturePhase,
    FormationCars,
    Remarks,
    PlatformLeftArrow,
    PlatformRightArrow,
    TrainNameNumber
}

public sealed class DisplayRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "表示ルール";
    public bool Enabled { get; set; } = true;
    public SceneTriggerType TriggerType { get; set; } = SceneTriggerType.TimeRange;
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public int RelativeStartSeconds { get; set; } = -60;
    public int RelativeEndSeconds { get; set; }
    public int DepartureOffset { get; set; }
    public int Priority { get; set; }
    public string SceneId { get; set; } = "";
}

public enum SceneTriggerType
{
    TimeRange,
    RelativeToDeparture
}

public sealed class Departure
{
    /// <summary>OuDia再読込時に手編集を引き継ぐための、読込元上の安定した識別子。</summary>
    public string SourceKey { get; set; } = "";
    public TimeSpan DepartureTime { get; set; }
    public TimeSpan? ArrivalTime { get; set; }
    public string TrainNumber { get; set; } = "";
    public string TrainName { get; set; } = "";
    public string TrainNameNumber { get; set; } = "";
    public string Destination { get; set; } = "";
    public string Platform { get; set; } = "";
    /// <summary>OuDia上で、この列車が発着する物理駅の内部インデックス。未設定は-1。</summary>
    public int PlatformStationIndex { get; set; } = -1;
    /// <summary>OuDia上の番線内部インデックス。未設定は-1。</summary>
    public int PlatformTrackIndex { get; set; } = -1;
    public string Type { get; set; } = "";
    public int DelayMinutes { get; set; }
    /// <summary>秒単位の遅延。旧DBSでは0のため、Normalize時にDelayMinutesから移行する。</summary>
    public int DelaySeconds { get; set; }
    [JsonIgnore]
    public int EffectiveDelaySeconds => Math.Max(0, DelaySeconds != 0 ? DelaySeconds : DelayMinutes * 60);
    public int FormationCars { get; set; }
    public string Remarks { get; set; } = "";
    public bool IsPassing { get; set; }
    public bool IsPassageTimeEstimated { get; set; }

    public override string ToString() =>
        $"{TileTime(DepartureTime)}{(IsPassageTimeEstimated ? "(推定)" : "")}  {(IsPassing ? "[通過] " : "")}{TrainNumber} {Type} {Destination} {Platform}".TrimEnd();

    private static string TileTime(TimeSpan time) => new TimeSpan(time.Ticks % TimeSpan.TicksPerDay).ToString(@"hh\:mm");
}
