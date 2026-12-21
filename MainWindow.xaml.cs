using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using System.Windows.Threading;
using DepartureBoardMaker.Models;
using DepartureBoardMaker.Services;
using Microsoft.Win32;

namespace DepartureBoardMaker;

public partial class MainWindow : Window
{
    private const double SmallCellSelectionThreshold = 12;
    private const double MinimumEditableCellScreenSize = 24;
    private const double GridSplitterScreenThickness = 6;
    private BoardProject _project = CreateStarterProject();
    private readonly SimulationClock _clock = new();
    private readonly SimulationClock _displayControlClock = new();
    private readonly DispatcherTimer _timer;
    private ExternalTrainControlServer? _externalTrainControlServer;
    private bool _externalTrainControlEnabled;
    private readonly List<BindingOption> _bindingOptions =
    [
        new(TileContentSource.StaticText, "固定文字"),
        new(TileContentSource.DepartureTime, "発時刻"),
        new(TileContentSource.TrainType, "列車種別"),
        new(TileContentSource.Destination, "行先"),
        new(TileContentSource.Platform, "番線"),
        new(TileContentSource.TrainNumber, "列車番号"),
        new(TileContentSource.TrainName, "列車名"),
        new(TileContentSource.TrainNameNumber, "号数（「号」なし）"),
        new(TileContentSource.Summary, "発時刻・種別・行先"),
        new(TileContentSource.CurrentTime, "現在時刻"),
        new(TileContentSource.StationName, "駅名"),
        new(TileContentSource.DelayStatus, "運行状況"),
        new(TileContentSource.DelayDuration, "遅延時分（遅延時のみ）"),
        new(TileContentSource.DelayOrDepartureTime, "遅延情報／定刻時は発時刻"),
        new(TileContentSource.Notice, "案内・運行情報"),
        new(TileContentSource.DeparturePhase, "運行フェーズ表示"),
        new(TileContentSource.FormationCars, "編成両数"),
        new(TileContentSource.Remarks, "列車備考"),
        new(TileContentSource.PlatformLeftArrow, "番線に応じた ←"),
        new(TileContentSource.PlatformRightArrow, "番線に応じた →")
    ];
    private readonly List<TriggerOption> _triggerOptions =
    [
        new(SceneTriggerType.TimeRange, "時刻範囲"),
        new(SceneTriggerType.RelativeToDeparture, "発車時刻からの秒数")
    ];
    private readonly List<SpeedOption> _speedOptions =
    [
        new(0.5, "0.5倍"), new(1, "1倍"), new(5, "5倍"), new(10, "10倍"), new(60, "60倍")
    ];
    private readonly List<AnimationOption> _animationOptions =
    [
        new(TileAnimationType.None, "なし"),
        new(TileAnimationType.Marquee, "横スクロール"),
        new(TileAnimationType.Blink, "点滅（フェード）"),
        new(TileAnimationType.BlinkDiscrete, "点滅（表示／非表示）")
    ];
    private readonly List<AnimationOption> _phaseAnimationOptions =
    [
        new(TileAnimationType.None, "なし"),
        new(TileAnimationType.Blink, "点滅（フェード）"),
        new(TileAnimationType.BlinkDiscrete, "点滅（表示／非表示）")
    ];
    private readonly List<PhaseTargetOption> _phaseTargetOptions =
    [
        new(DeparturePhaseTarget.All, "停車・通過の両方"),
        new(DeparturePhaseTarget.StoppingTrains, "停車列車のみ"),
        new(DeparturePhaseTarget.PassingTrains, "通過列車のみ")
    ];
    private readonly List<PhaseTimeBasisOption> _phaseTimeBasisOptions =
    [
        new(DeparturePhaseTimeBasis.Departure, "発時刻"),
        new(DeparturePhaseTimeBasis.Arrival, "到着時刻（未設定時は発時刻）")
    ];
    private readonly List<TextAlignmentOption> _textAlignmentOptions =
    [
        new(TileTextAlignment.Left, "左揃え"),
        new(TileTextAlignment.Center, "中央揃え"),
        new(TileTextAlignment.Right, "右揃え")
    ];
    private readonly List<LedAppearanceOption> _ledAppearanceOptions =
    [
        new(LedAppearanceMode.Simple, "シンプル"),
        new(LedAppearanceMode.Standard, "標準"),
        new(LedAppearanceMode.Realistic, "リアル")
    ];
    private readonly List<LedDotShapeOption> _ledDotShapeOptions =
    [
        new(LedDotShape.Circle, "丸"),
        new(LedDotShape.RoundedSquare, "角丸"),
        new(LedDotShape.Oval, "楕円")
    ];
    private readonly Dictionary<BoardTile, PreviewTileVisual> _previewTileVisuals = [];
    private readonly Dictionary<BoardTile, MainRenderedTileElements> _renderedPreviewTileElements = [];
    private OudiaDocument? _oudia;
    private string? _projectPath;
    private DisplayWindow? _displayWindow;
    private TimelineWindow? _timelineWindow;
    private readonly Stack<HistoryEntry> _undoHistory = [];
    private readonly Stack<HistoryEntry> _redoHistory = [];
    private bool _isEditing = true;
    private string? _lastPreviewSceneId;
    private string? _lastPreviewFrameId;
    private long _lastPreviewContentSecond = long.MinValue;
    private int _previewRenderGeneration;
    private double _zoom = 1;
    private Point? _pendingZoomAnchor;
    private bool _isPanning;
    private Point _panStart;
    private double _panStartHorizontal;
    private double _panStartVertical;
    private CellAddress? _selectionStart;
    private CellAddress? _selectionEnd;
    private TextBox? _markupTargetTextBox;
    private bool _editingPeriodicFrame;
    private bool _changingFrameSelection;
    private bool _loadingOudiaControls;
    private bool _simulationTimeInputDirty;
    private bool _updatingSimulationTimeText;
    private double[]? _rowDefinitionSizesBeforeDrag;
    private double[]? _columnDefinitionSizesBeforeDrag;

    public MainWindow()
    {
        InitializeComponent();
        // InitializeComponent中にTextChangedが発生するため、初期値は未編集として扱う。
        _simulationTimeInputDirty = false;
        ContentSourceCombo.ItemsSource = _bindingOptions;
        ContentSourceCombo.SelectedIndex = 0;
        FontFamilyBox.ItemsSource = Fonts.SystemFontFamilies.Select(font => font.Source).OrderBy(name => name).ToList();
        AnimationTypeCombo.ItemsSource = _animationOptions;
        AnimationTypeCombo.SelectedIndex = 0;
        PhaseAnimationCombo.ItemsSource = _phaseAnimationOptions;
        PhaseAnimationCombo.SelectedIndex = 0;
        PhaseTargetCombo.ItemsSource = _phaseTargetOptions;
        PhaseTargetCombo.SelectedIndex = 0;
        PhaseTimeBasisCombo.ItemsSource = _phaseTimeBasisOptions;
        PhaseTimeBasisCombo.SelectedIndex = 0;
        TextAlignmentCombo.ItemsSource = _textAlignmentOptions;
        TextAlignmentCombo.SelectedIndex = 1;
        LedAppearanceCombo.ItemsSource = _ledAppearanceOptions;
        LedAppearanceCombo.SelectedIndex = 1;
        LedDotShapeCombo.ItemsSource = _ledDotShapeOptions;
        LedDotShapeCombo.SelectedIndex = 0;
        RuleTriggerCombo.ItemsSource = _triggerOptions;
        RuleTriggerCombo.SelectedIndex = 0;
        SpeedCombo.ItemsSource = _speedOptions;
        SpeedCombo.DisplayMemberPath = nameof(SpeedOption.Label);
        SpeedCombo.SelectedItem = _speedOptions.First(option => option.Multiplier == 1);
        var monitors = MonitorService.GetMonitors();
        MonitorCombo.ItemsSource = monitors;
        MonitorCombo.SelectedItem = monitors.FirstOrDefault(item => item.IsPrimary) ?? monitors.FirstOrDefault();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) =>
        {
            _clock.Tick();
            _displayControlClock.Tick();
            UpdateClockDisplay();
            var activeScene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
            // 全画面表示が前面にある間は、背後の操作画面で同じ発車標を二重生成しない。
            // 操作画面へ戻れば保持している署名との差分から直ちに最新表示へ追従する。
            if (!_isEditing && (_displayWindow is null || IsActive))
            {
                var frameSignature = FrameSequenceEngine.GetSelectionSignature(activeScene, _project,
                    _clock.Current.TimeOfDay, _displayControlClock.Current.TimeOfDay);
                if (activeScene?.Id != _lastPreviewSceneId || frameSignature != _lastPreviewFrameId)
                {
                    if (activeScene?.Id == _lastPreviewSceneId)
                        RenderCurrentScenePreservingUnchangedTiles();
                    else
                        RenderCurrentScene();
                }
                else if (_clock.Current.Ticks / TimeSpan.TicksPerSecond != _lastPreviewContentSecond)
                    UpdatePreviewTileTexts();
            }
            // WPFのアニメーションは独立して進むため、時計Tickごとの全レイアウト検査は不要。
            _displayWindow?.UpdateDisplay(_project, activeScene, _clock.Current,
                _displayControlClock.Current.TimeOfDay, checkLayout: false);
        };
        _timer.Start();
        RefreshAll();
    }

    private Task<string> HandleExternalTrainRequestAsync(string requestLine) =>
        Dispatcher.InvokeAsync(() =>
        {
            var before = ProjectStore.Serialize(_project);
            var selectedSceneId = (SceneList.SelectedItem as BoardScene)?.Id;
            var result = ExternalTrainProtocol.Process(_project, requestLine, _clock);
            if (result.SimulationClockChanged)
            {
                _simulationTimeInputDirty = false;
                UpdateClockAndPreview();
            }
            if (!result.Changed) return result.Response;

            _undoHistory.Push(new HistoryEntry(before, selectedSceneId));
            _redoHistory.Clear();
            UpdateHistoryButtons();
            _project.Departures = _project.Departures.OrderBy(item => item.DepartureTime).ToList();
            DepartureList.ItemsSource = null;
            DepartureList.ItemsSource = _project.Departures;
            DepartureList.SelectedItem = result.Departure;
            RefreshPhaseOutput();
            RenderCurrentScene();
            var activeScene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
            _displayWindow?.UpdateDisplay(_project, activeScene, _clock.Current,
                _displayControlClock.Current.TimeOfDay);
            return result.Response;
        }).Task;

    private void RefreshAll(BoardScene? selectedScene = null)
    {
        ProjectStore.Normalize(_project);
        EnsureDimensions();
        UpdateClockDisplay();
        SceneList.ItemsSource = null;
        SceneList.ItemsSource = _project.Scenes;
        RuleSceneCombo.ItemsSource = null;
        RuleSceneCombo.ItemsSource = _project.Scenes;
        PhaseSceneCombo.ItemsSource = null;
        PhaseSceneCombo.ItemsSource = _project.Scenes;
        RuleList.ItemsSource = null;
        RuleList.ItemsSource = _project.Rules;
        StyleRuleList.ItemsSource = null;
        StyleRuleList.ItemsSource = _project.TrainStyleRules;
        PhaseRuleList.ItemsSource = null;
        PhaseRuleList.ItemsSource = _project.DeparturePhaseRules;
        TypeDisplayRuleList.ItemsSource = null;
        TypeDisplayRuleList.ItemsSource = _project.TrainTypeDisplayRules;
        DepartureList.ItemsSource = null;
        DepartureList.ItemsSource = _project.Departures;
        SceneList.SelectedItem = selectedScene ?? _project.Scenes.FirstOrDefault();
        RefreshFrameList();
        RuleList.SelectedItem = _project.Rules.FirstOrDefault();
        StyleRuleList.SelectedItem = _project.TrainStyleRules.FirstOrDefault();
        PhaseRuleList.SelectedItem = _project.DeparturePhaseRules.FirstOrDefault();
        TypeDisplayRuleList.SelectedItem = _project.TrainTypeDisplayRules.FirstOrDefault();
        DepartureList.SelectedItem = _project.Departures.FirstOrDefault();
        OudiaFilePathBox.Text = _project.OudiaFilePath;
        DepartureRowAdvanceSecondsBox.Text = _project.DepartureRowAdvanceSeconds.ToString(CultureInfo.InvariantCulture);
        ServiceDayBoundaryCheck.IsChecked = _project.UseServiceDayBoundary;
        ServiceDayBoundaryBox.Text = _project.ServiceDayBoundary.ToString(@"hh\:mm");
        DelayThresholdMinutesBox.Text = _project.DelayDisplayThresholdMinutes.ToString(CultureInfo.InvariantCulture);
        ShowDelayInWholeMinutesCheck.IsChecked = _project.ShowDelayInWholeMinutes;
        UseMajorDelayDisplayCheck.IsChecked = _project.UseMajorDelayDisplay;
        MajorDelayThresholdMinutesBox.Text = _project.MajorDelayThresholdMinutes.ToString(CultureInfo.InvariantCulture);
        HidePrefixForMajorDelayCheck.IsChecked = _project.HidePrefixForMajorDelay;
        StationNameBox.Text = _project.StationName;
        NoticeTextBox.Text = _project.NoticeText;
        IncludePassingTrainsCheck.IsChecked = _project.IncludePassingTrains;
        ShowPassingTrainTimesCheck.IsChecked = _project.ShowPassingTrainTimes;
        ShowPassingTextInDestinationCheck.IsChecked = _project.ShowPassingTextInDestination;
        PassingDestinationTextBox.Text = _project.PassingDestinationText;
        HidePassingTrainTypeCheck.IsChecked = _project.HidePassingTrainType;
        CollapseConsecutivePassingTrainsCheck.IsChecked = _project.CollapseConsecutivePassingTrains;
        OnlyShowConsecutivePassingTrainsCheck.IsChecked = _project.OnlyShowConsecutivePassingTrains;
        MinimumConsecutivePassingCountBox.Text = _project.MinimumConsecutivePassingCount.ToString(CultureInfo.InvariantCulture);
        FilterByPlatformsCheck.IsChecked = _project.FilterByPlatforms;
        PlatformFilter1Box.Text = _project.PlatformFilter1;
        PlatformFilter2Box.Text = _project.PlatformFilter2;
        ShowPlatformSuffixCheck.IsChecked = _project.ShowPlatformSuffix;
        LeftArrowPlatformsBox.Text = _project.LeftArrowPlatforms;
        RightArrowPlatformsBox.Text = _project.RightArrowPlatforms;
        var trainTypes = (_oudia?.TrainTypes ?? _project.Departures.Select(item => item.Type).Distinct().ToList()).ToList();
        TypeDisplayTrainTypeBox.ItemsSource = trainTypes;
        LedModeCheck.IsChecked = _project.LedModeEnabled;
        RelativePathsCheck.IsChecked = _project.UseRelativePaths;
        LedScaleBox.Text = _project.LedScale.ToString(CultureInfo.InvariantCulture);
        LedDotDiameterBox.Text = (_project.LedDotDiameter * 100).ToString("0", CultureInfo.InvariantCulture);
        LedAppearanceCombo.SelectedItem = _ledAppearanceOptions.First(option => option.Mode == _project.LedAppearance);
        LedDotShapeCombo.SelectedItem = _ledDotShapeOptions.First(option => option.Shape == _project.LedDotShape);
        LedInactiveBrightnessBox.Text = (_project.LedInactiveDotBrightness * 100).ToString("0", CultureInfo.InvariantCulture);
        LedGlowIntensityBox.Text = (_project.LedGlowIntensity * 100).ToString("0", CultureInfo.InvariantCulture);
        ExternalTrainControlEnabledCheck.IsChecked = _externalTrainControlEnabled;
        UpdateExternalTrainControlState();
        RenderCurrentScene();
        UpdateCellEditor();
        UpdateRuleEditor();
        UpdateStyleRuleEditor();
        UpdatePhaseRuleEditor();
    }

    private BoardScene? CurrentScene => _isEditing
        ? SceneList.SelectedItem as BoardScene ?? _project.Scenes.FirstOrDefault()
        : _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();

    private BoardFrame? CurrentFrame
    {
        get
        {
            var scene = CurrentScene;
            if (scene is null) return null;
            ProjectStore.Normalize(scene);
            return _isEditing
                ? (_editingPeriodicFrame
                    ? PeriodicFrameList.SelectedItem as BoardFrame
                    : FrameList.SelectedItem as BoardFrame ?? scene.Frames.FirstOrDefault())
                : FrameSequenceEngine.GetActiveFrame(scene, _project, _clock.Current.TimeOfDay,
                    _displayControlClock.Current.TimeOfDay);
        }
    }

    private void RenderCurrentScene() => RenderCurrentSceneCore(false);

    private void RenderCurrentScenePreservingUnchangedTiles() => RenderCurrentSceneCore(true);

    private void RenderCurrentSceneCore(bool preserveUnchangedTiles)
    {
        var scene = CurrentScene;
        var frame = CurrentFrame;
        ActiveSceneText.Text = scene is null ? "" : $"表示: {scene.Name}" + (frame is null ? "" : $" / {frame.Name}");
        Render(scene, preserveUnchangedTiles);
    }

private void Render(BoardScene? scene, bool preserveUnchangedTiles = false, HashSet<BoardTile>? refreshTiles = null)
    {
        var renderGeneration = ++_previewRenderGeneration;
        preserveUnchangedTiles &= !_isEditing;
        if (!preserveUnchangedTiles)
        {
            _previewTileVisuals.Clear();
            _renderedPreviewTileElements.Clear();
        }
        var frame = CurrentFrame;
        if (!_isEditing)
        {
            _lastPreviewSceneId = scene?.Id;
            _lastPreviewFrameId = FrameSequenceEngine.GetSelectionSignature(scene, _project,
                _clock.Current.TimeOfDay, _displayControlClock.Current.TimeOfDay);
            _lastPreviewContentSecond = _clock.Current.Ticks / TimeSpan.TicksPerSecond;
        }
        if (!preserveUnchangedTiles)
        {
            BoardGrid.Children.Clear();
            BoardGrid.RowDefinitions.Clear();
            BoardGrid.ColumnDefinitions.Clear();
        }
        EnsureDimensions();

        var minimumEditHeight = MinimumEditableCellScreenSize / Math.Max(0.01, BoardScaleTransform.ScaleY);
        var minimumEditWidth = MinimumEditableCellScreenSize / Math.Max(0.01, BoardScaleTransform.ScaleX);
        if (!preserveUnchangedTiles)
        {
            for (var row = 0; row < _project.Rows; row++)
            {
                var height = _isEditing ? Math.Max(_project.RowHeights[row], minimumEditHeight) : _project.RowHeights[row];
                BoardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height), MinHeight = 1 });
            }
            for (var column = 0; column < _project.Columns; column++)
            {
                var width = _isEditing ? Math.Max(_project.ColumnWidths[column], minimumEditWidth) : _project.ColumnWidths[column];
                BoardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width), MinWidth = 1 });
            }
        }

        if (_isEditing)
        {
            for (var row = 0; row < _project.Rows; row++)
            for (var column = 0; column < _project.Columns; column++)
            {
                var address = new CellAddress(row, column);
                var cell = new Border
                {
                    Tag = address,
                    Background = IsSelected(address) ? new SolidColorBrush(Color.FromArgb(80, 33, 150, 243)) : Brushes.Transparent,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(70, 70, 70)),
                    BorderThickness = new Thickness(1)
                };
                cell.MouseLeftButtonDown += Cell_MouseLeftButtonDown;
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                var expandedForEditing = _project.RowHeights[row] * BoardScaleTransform.ScaleY < MinimumEditableCellScreenSize ||
                                         _project.ColumnWidths[column] * BoardScaleTransform.ScaleX < MinimumEditableCellScreenSize;
                if (expandedForEditing) Panel.SetZIndex(cell, 20000);
                BoardGrid.Children.Add(cell);
            }
        }

        var tiles = (_isEditing
                ? frame?.Tiles.Select(tile => new ActiveFrameTile(frame, tile)) ?? []
                : FrameSequenceEngine.GetActiveTiles(scene, _project, _clock.Current.TimeOfDay,
                    _displayControlClock.Current.TimeOfDay))
            .Where(IsTileInBounds).OrderBy(item => item.Tile.Layer).ToList();
        if (preserveUnchangedTiles)
            ReuseEquivalentPreviewTiles(tiles, _clock.Current.TimeOfDay);
        var activeByTile = tiles.GroupBy(item => item.Tile)
            .ToDictionary(group => group.Key, group => group.First());
        var staleElements = new List<(BoardTile Tile, MainRenderedTileElements Rendered)>();
        foreach (var (tile, rendered) in _renderedPreviewTileElements.ToList())
        {
            if (refreshTiles?.Contains(tile) != true && activeByTile.TryGetValue(tile, out var active) &&
                active.LayoutRow == rendered.DisplayRow && ReferenceEquals(active.Frame, rendered.Frame))
                continue;
            if (preserveUnchangedTiles)
            {
                staleElements.Add((tile, rendered));
                continue;
            }
            BoardGrid.Children.Remove(rendered.Background);
            BoardGrid.Children.Remove(rendered.Foreground);
            _renderedPreviewTileElements.Remove(tile);
            _previewTileVisuals.Remove(tile);
        }

        if (preserveUnchangedTiles && scene is not null)
        {
            var pending = tiles.Where(item =>
                refreshTiles?.Contains(item.Tile) == true ||
                !_renderedPreviewTileElements.TryGetValue(item.Tile, out var rendered) ||
                rendered.DisplayRow != item.LayoutRow || !ReferenceEquals(rendered.Frame, item.Frame)).ToList();
            _lastPreviewContentSecond = long.MinValue;
            QueueIncrementalPreviewRender(pending, renderGeneration, scene, staleElements);
            return;
        }

        // 背景を全セル分先に描き、その後に文字・前面画像を描く。隣セルへはみ出す文字を背景で隠さない。
        var backgrounds = new Dictionary<BoardTile, Border>();
        foreach (var item in tiles)
        {
            var tile = item.Tile;
            if (_renderedPreviewTileElements.TryGetValue(tile, out var rendered))
            {
                backgrounds[tile] = rendered.Background;
                continue;
            }
            var background = CreateTileBackground(tile, item.LayoutRow);
            backgrounds[tile] = background;
            PlaceTile(background, tile, item.LayoutRow);
            Panel.SetZIndex(background, 10 + tile.Layer);
            BoardGrid.Children.Add(background);
        }
        foreach (var item in tiles)
        {
            var tile = item.Tile;
            if (_renderedPreviewTileElements.ContainsKey(tile)) continue;
            var visual = CreateTileVisual(tile, backgrounds[tile], item.Frame, item.LayoutRow);
            PlaceTile(visual, tile, item.LayoutRow);
            Panel.SetZIndex(visual, 10000 + tile.Layer);
            BoardGrid.Children.Add(visual);
            _renderedPreviewTileElements[tile] = new MainRenderedTileElements(
                backgrounds[tile], visual, item.Frame, item.LayoutRow);
        }

        if (_isEditing) AddGridSplitters();
    }

    private void QueueIncrementalPreviewRender(IReadOnlyList<ActiveFrameTile> pending,
        int renderGeneration, BoardScene scene,
        List<(BoardTile Tile, MainRenderedTileElements Rendered)> staleElements)
    {
        if (pending.Count == 0)
        {
            foreach (var stale in staleElements) RemovePreviewRenderedTile(stale.Tile, stale.Rendered);
            return;
        }
        var index = 0;
        var prepared = new List<(ActiveFrameTile Item, Border Background, Border Foreground,
            PreviewTileVisual? Visual)>();
        void DiscardPrepared()
        {
            prepared.Clear();
        }
        void RenderBatch()
        {
            if (renderGeneration != _previewRenderGeneration || _isEditing ||
                !ReferenceEquals(scene, CurrentScene))
            {
                DiscardPrepared();
                return;
            }
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            while (index < pending.Count)
            {
                var item = pending[index++];
                var tile = item.Tile;
                var background = CreateTileBackground(tile, item.LayoutRow);
                PlaceTile(background, tile, item.LayoutRow);
                Panel.SetZIndex(background, 10 + tile.Layer);
                _previewTileVisuals.TryGetValue(tile, out var previousTileVisual);
                var visual = CreateTileVisual(tile, background, item.Frame, item.LayoutRow);
                PlaceTile(visual, tile, item.LayoutRow);
                Panel.SetZIndex(visual, 10000 + tile.Layer);
                _previewTileVisuals.TryGetValue(tile, out var tileVisual);
                _previewTileVisuals.Remove(tile);
                if (previousTileVisual is not null) _previewTileVisuals[tile] = previousTileVisual;
                prepared.Add((item, background, visual, tileVisual));
                if (stopwatch.ElapsedMilliseconds >= 4) break;
            }
            if (index < pending.Count)
                Dispatcher.BeginInvoke(RenderBatch, DispatcherPriority.Background);
            else
            {
                foreach (var item in prepared) BoardGrid.Children.Add(item.Background);
                foreach (var item in prepared) BoardGrid.Children.Add(item.Foreground);
                foreach (var stale in staleElements)
                    RemovePreviewRenderedTile(stale.Tile, stale.Rendered);
                staleElements.Clear();
                foreach (var item in prepared)
                {
                    _renderedPreviewTileElements[item.Item.Tile] = new MainRenderedTileElements(
                        item.Background, item.Foreground, item.Item.Frame, item.Item.LayoutRow);
                    if (item.Visual is not null) _previewTileVisuals[item.Item.Tile] = item.Visual;
                }
                RemoveOrphanedPreviewElements();
                _lastPreviewContentSecond = long.MinValue;
            }
        }
        Dispatcher.BeginInvoke(RenderBatch, DispatcherPriority.Background);
    }

    private void RemovePreviewRenderedTile(BoardTile tile, MainRenderedTileElements rendered)
    {
        // 管理上のキーがフレーム切替中に差し替わっていても、旧要素そのものは
        // 必ず描画ツリーから外し、押し出し前の表示が残らないようにする。
        BoardGrid.Children.Remove(rendered.Background);
        BoardGrid.Children.Remove(rendered.Foreground);
        if (_renderedPreviewTileElements.TryGetValue(tile, out var current) &&
            ReferenceEquals(current, rendered))
        {
            _renderedPreviewTileElements.Remove(tile);
            _previewTileVisuals.Remove(tile);
        }
    }

    private void RemoveOrphanedPreviewElements()
    {
        var tracked = _renderedPreviewTileElements.Values
            .SelectMany(item => new UIElement[] { item.Background, item.Foreground })
            .ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var child in BoardGrid.Children.Cast<UIElement>()
                     .Where(child => !tracked.Contains(child)).ToList())
            BoardGrid.Children.Remove(child);
    }

    private void ReuseEquivalentPreviewTiles(IReadOnlyList<ActiveFrameTile> activeTiles,
        TimeSpan currentTime)
    {
        var activeTileSet = activeTiles.Select(item => item.Tile).ToHashSet();
        var candidates = _renderedPreviewTileElements
            .Where(pair => !activeTileSet.Contains(pair.Key) &&
                           _previewTileVisuals.TryGetValue(pair.Key, out var visual) &&
                           visual.AnimationType == TileAnimationType.None &&
                           !TextInlineService.HasAnimatedInline(visual.Text))
            .Select(pair => (Tile: pair.Key, pair.Value,
                Fingerprint: GetPreviewStaticVisualFingerprint(pair.Key, currentTime)))
            .ToList();
        var used = new HashSet<BoardTile>();
        foreach (var item in activeTiles)
        {
            if (_renderedPreviewTileElements.TryGetValue(item.Tile, out var existing) &&
                existing.DisplayRow == item.LayoutRow && ReferenceEquals(existing.Frame, item.Frame)) continue;
            var style = TileStyleResolver.Resolve(item.Tile, _project, currentTime);
            if (style.ScopedBlinks is not null ||
                (style.AnimationOverride ?? item.Tile.AnimationType) != TileAnimationType.None) continue;
            var fingerprint = GetPreviewStaticVisualFingerprint(item.Tile, currentTime);
            var match = candidates.FirstOrDefault(candidate => !used.Contains(candidate.Tile) &&
                candidate.Fingerprint == fingerprint &&
                IsSamePreviewRenderSlot(candidate.Tile, candidate.Value.DisplayRow,
                    item.Tile, item.LayoutRow));
            if (match.Tile is null || !_previewTileVisuals.Remove(match.Tile, out var visual)) continue;
            used.Add(match.Tile);
            _renderedPreviewTileElements.Remove(match.Tile);
            _renderedPreviewTileElements[item.Tile] = match.Value with
                { Frame = item.Frame, DisplayRow = item.LayoutRow };
            _previewTileVisuals[item.Tile] = visual with { Frame = item.Frame };
        }
    }

    private int GetPreviewStaticVisualFingerprint(BoardTile tile, TimeSpan currentTime)
    {
        var hash = new HashCode();
        hash.Add(tile.UseLedEffect);
        hash.Add(tile.TextAlignment);
        hash.Add(TileStyleResolver.Resolve(tile, _project, currentTime));
        hash.Add(TileImageResolver.ResolveBackgroundPath(tile, _project, currentTime));
        hash.Add(TileImageResolver.ResolveForegroundPath(tile, _project, currentTime));
        hash.Add(tile.UseTimeGlyphForegroundImages);
        hash.Add(tile.BlankLeadingHourZeroInTimeGlyphImages);
        hash.Add(tile.UseDelayGlyphForegroundImages);
        hash.Add(tile.DelayGlyphMaximumDigits);
        hash.Add(tile.DelayGlyphPrefixImagePath);
        hash.Add(tile.DelayGlyphSuffixImagePath);
        AddPreviewDictionaryToHash(ref hash, tile.TimeGlyphForegroundImagePaths);
        AddPreviewDictionaryToHash(ref hash, tile.DelayGlyphForegroundImagePaths);
        AddPreviewDictionaryToHash(ref hash, tile.ForegroundImagePathsByValue);
        AddPreviewDictionaryToHash(ref hash, tile.ForegroundImagePathsByContent);
        foreach (var run in tile.TextRuns)
        {
            hash.Add(run.BreakBefore);
            hash.Add(TileContentResolver.Resolve(run, _project, currentTime, tile.BlankLeadingHourZeroInTimeGlyphImages));
            hash.Add(ProjectStore.ResolveTextPresentation(run, _project, currentTime));
        }
        return hash.ToHashCode();
    }

    private static void AddPreviewDictionaryToHash(ref HashCode hash,
        IReadOnlyDictionary<string, string> values)
    {
        foreach (var pair in values.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            hash.Add(pair.Key);
            hash.Add(pair.Value);
        }
    }

    private static bool IsSamePreviewRenderSlot(BoardTile first, int firstDisplayRow,
        BoardTile second, int secondDisplayRow) =>
        firstDisplayRow == secondDisplayRow && first.Column == second.Column &&
        first.RowSpan == second.RowSpan && first.ColumnSpan == second.ColumnSpan &&
        first.Layer == second.Layer;

    private void PlaceTile(UIElement visual, BoardTile tile, int displayRow)
    {
        Grid.SetRow(visual, displayRow);
        Grid.SetColumn(visual, tile.Column);
        Grid.SetRowSpan(visual, Math.Min(tile.RowSpan, _project.Rows - displayRow));
        Grid.SetColumnSpan(visual, Math.Min(tile.ColumnSpan, _project.Columns - tile.Column));
    }

    private Border CreateTileBackground(BoardTile tile, int displayRow)
    {
        var style = TileStyleResolver.Resolve(tile, _project, _clock.Current.TimeOfDay);
        var border = new Border { Background = ToBrush(style.BackgroundColor, Brushes.Black), IsHitTestVisible = false };
        var imagePath = TileImageResolver.ResolveBackgroundPath(tile, _project, _clock.Current.TimeOfDay);
        if (CreateTileImage(imagePath, tile, displayRow) is { } image) border.Child = image;
        LedMaskService.ApplyCellMask(_project, tile, border, includeGlow: false);
        return border;
    }

    private Border CreateTileVisual(BoardTile tile, Border background, BoardFrame frame, int displayRow)
    {
        var selected = SelectedBounds is { } bounds && Intersects(tile, bounds);
        var style = TileStyleResolver.Resolve(tile, _project, _clock.Current.TimeOfDay);
        var border = new Border
        {
            Tag = new CellAddress(tile.Row, tile.Column),
            Background = Brushes.Transparent,
            BorderBrush = selected ? Brushes.DeepSkyBlue : (_isEditing ? Brushes.DimGray : Brushes.Black),
            BorderThickness = new Thickness(selected ? 3 : 1),
            ClipToBounds = _isEditing
        };
        border.MouseLeftButtonDown += Cell_MouseLeftButtonDown;
        var layers = new Grid
        {
            SnapsToDevicePixels = _project.LedModeEnabled && tile.UseLedEffect,
            UseLayoutRounding = _project.LedModeEnabled && tile.UseLedEffect
        };
        var animationType = style.AnimationOverride ?? tile.AnimationType;
        var normalForegroundImagePath = TileImageResolver.ResolveForegroundPath(
            tile, _project, _clock.Current.TimeOfDay);
        var blinkStates = style.BlinkPresentation!;
        var foregroundImagePath = BlinkStateAnimationService.GetPrimaryForegroundImagePath(blinkStates, animationType,
            normalForegroundImagePath);
        var primary = CreateContentLayer(tile, _clock.Current.TimeOfDay, null, foregroundImagePath, style,
            ensureTextBlock: !_isEditing,
            forceWholeForegroundReplacement: !string.Equals(foregroundImagePath,
                normalForegroundImagePath, StringComparison.OrdinalIgnoreCase), displayRow: displayRow,
            displayControlTime: _isEditing ? null : _displayControlClock.Current.TimeOfDay);
        if (LedMaskService.CreateInactiveDotLayer(_project, tile) is { } inactiveDots)
            layers.Children.Add(inactiveDots);
        layers.Children.Add(primary.Root);
        var secondaryForegrounds = new List<FrameworkElement>();
        var customBlinkStates = animationType is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete &&
                                BlinkStateAnimationService.HasCustomStates(blinkStates);
        if (customBlinkStates && ForegroundImageContentService.CreateStandaloneImage(
                blinkStates.State2ForegroundImagePath, _project, tile) is { } secondForeground)
        {
            secondForeground.Opacity = 0;
            primary.Root.Children.Add(secondForeground);
            secondaryForegrounds.Add(secondForeground);
        }
        var animationInterval = style.AnimationOverride is not null
            ? style.AnimationIntervalSeconds
            : TileAnimationEngine.GetIntervalSeconds(tile);
        var animationElapsed = TileAnimationEngine.GetElapsedSeconds(tile, frame, _project,
            _clock.Current.TimeOfDay, _displayControlClock.Current.TimeOfDay, style);
        border.ClipToBounds = _isEditing;
        var hasInlineAnimation = TextInlineService.HasAnimatedInline(primary.Text);
        Image? ledRaster = null;
        if (!_isEditing && animationType == TileAnimationType.None && !hasInlineAnimation &&
            primary.Text is not null)
        {
            ledRaster = LedDotRasterService.Create(_project, tile, primary.Text);
            if (ledRaster is not null)
            {
                primary.Root.Children.Remove(primary.Text);
                primary.Root.Children.Add(ledRaster);
            }
        }
        var usesMarquee = TileAnimationEngine.UsesMarquee(tile, animationType);
        if (!_isEditing && !usesMarquee)
        {
            if (ledRaster is not null)
                LedMaskService.SnapContentOrigin(_project, tile, ledRaster, primary.Root);
            else if (primary.Text is not null)
                LedMaskService.SnapContentOrigin(_project, tile, primary.Text, primary.Root);
            foreach (var foreground in secondaryForegrounds)
                LedMaskService.SnapContentOrigin(_project, tile, foreground, primary.Root);
        }
        // 交互表示は第二レイヤーも持つため、従来どおり親レイヤー側でまとめてマスクする。
        var preMaskAnimatedContent = animationType != TileAnimationType.Alternate &&
            (hasInlineAnimation || !_isEditing && animationType is
                TileAnimationType.Marquee or TileAnimationType.Blink or TileAnimationType.BlinkDiscrete);
        if (preMaskAnimatedContent)
        {
            if (primary.Text is not null)
                LedMaskService.ApplyAnimatedSourceMask(_project, tile, primary.Text);
            foreach (var foreground in primary.ForegroundVisuals)
                LedMaskService.ApplyAnimatedSourceMask(_project, tile, foreground);
            foreach (var foreground in secondaryForegrounds)
                LedMaskService.ApplyAnimatedSourceMask(_project, tile, foreground);
        }

        if (!_isEditing)
        {
            if (usesMarquee && (primary.Text is not null || primary.ForegroundVisuals.Count > 0))
                StartMarquee(border, primary.Root, primary.Text, primary.ForegroundVisuals,
                    TileAnimationEngine.GetScrollSpeed(tile), tile.TextAlignment, !frame.WaitForMarqueeCompletion,
                    TileAnimationEngine.GetFrameElapsedSeconds(tile, frame, _displayControlClock.Current.TimeOfDay));
            switch (animationType)
            {
                case TileAnimationType.Blink:
                    if (customBlinkStates)
                        BlinkStateAnimationService.Apply(tile, style, primary.Text, background,
                            primary.ForegroundVisuals, secondaryForegrounds, animationInterval, false, animationElapsed, _project);
                    else
                        StartBlink(primary.Root, animationInterval, animationElapsed, BlinkTimingService.ResolveTile(tile, style));
                    break;
                case TileAnimationType.BlinkDiscrete:
                    if (customBlinkStates)
                        BlinkStateAnimationService.Apply(tile, style, primary.Text, background,
                            primary.ForegroundVisuals, secondaryForegrounds, animationInterval, true, animationElapsed, _project);
                    else
                        StartDiscreteBlink(primary.Root, animationInterval, animationElapsed, BlinkTimingService.ResolveTile(tile, style));
                    break;
                case TileAnimationType.Alternate:
                    var alternate = CreateLegacyContentLayer(tile, tile.AlternateText, tile.AlternateImagePath,
                        style, displayRow);
                    layers.Children.Add(alternate.Root);
                    if (alternate.Text is not null)
                        LedMaskService.SnapContentOrigin(_project, tile, alternate.Text, alternate.Root);
                    StartAlternating(primary.Root, alternate.Root, animationInterval, animationElapsed);
                break;
            }
        }

        var cacheComposite = (_isEditing || animationType == TileAnimationType.None) && !hasInlineAnimation;
        LedMaskService.ApplyCellMask(_project, tile, layers, cacheComposite,
            applyMask: !preMaskAnimatedContent && ledRaster is null);

        border.Child = layers;
        if (!_isEditing && primary.Text is not null)
            _previewTileVisuals[tile] = new PreviewTileVisual(border, background, primary.Root, primary.Text,
                frame, animationType, animationInterval, frame.WaitForMarqueeCompletion, style,
                TileImageResolver.ResolveBackgroundPath(tile, _project, _clock.Current.TimeOfDay), foregroundImagePath,
                primary.ForegroundVisuals, ledRaster is not null);
        return border;
    }

    private ContentLayer CreateContentLayer(BoardTile tile, TimeSpan currentTime, string? imagePath, string? foregroundImagePath,
        EffectiveTileStyle style, bool ensureTextBlock = false,
        bool forceWholeForegroundReplacement = false, int? displayRow = null, TimeSpan? displayControlTime = null)
    {
        var root = new Grid
        {
            SnapsToDevicePixels = _project.LedModeEnabled && tile.UseLedEffect,
            UseLayoutRounding = _project.LedModeEnabled && tile.UseLedEffect
        };
        if (CreateTileImage(imagePath, tile, displayRow ?? tile.Row) is { } image) root.Children.Add(image);

        TimeGlyphImageService.TryResolve(tile, _project, currentTime, out var timeImageRun, out var timeImagePaths);
        DelayGlyphImageService.TryResolve(tile, _project, currentTime, out var delayImageContent);

        TextBlock? textBlock = null;
        if (ensureTextBlock || tile.TextRuns.Count > 0)
        {
            textBlock = new TextBlock
            {
                Foreground = ToBrush(style.TextColor, Brushes.Orange),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = ToHorizontalAlignment(tile.TextAlignment),
                TextAlignment = ToTextAlignment(tile.TextAlignment),
                TextWrapping = _isEditing ? TextWrapping.Wrap : TextWrapping.NoWrap,
                Margin = new Thickness(0),
                Padding = new Thickness(8, 6, 8, 8)
            };
            var foregroundReplacement = ForegroundImageContentService.CreateReplacementFactory(
                _project, tile, currentTime, foregroundImagePath, forceWholeForegroundReplacement);
            TextInlineService.Populate(textBlock, tile, _project, currentTime, style,
                run => foregroundReplacement(run) ??
                       (delayImageContent is not null && ReferenceEquals(run, delayImageContent.Run)
                           ? DelayGlyphImageService.CreatePanel(delayImageContent, tile, _project, style, currentTime)
                           : ReferenceEquals(run, timeImageRun)
                               ? CreateTimeGlyphPanel(tile, run, timeImagePaths, currentTime)
                               : null), displayControlTime);
            if (ForegroundImageContentService.ContainsOnlyForegroundImage(textBlock))
                textBlock.Padding = new Thickness(0);
            LedMaskService.ApplySourcePixelRasterization(_project, tile, textBlock);
            if (_isEditing)
                root.Children.Add(new Viewbox
                {
                    Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                    Margin = new Thickness(2), Child = textBlock
                });
            else
                root.Children.Add(textBlock);
        }
        return new ContentLayer(root, textBlock, []);
    }

    private ContentLayer CreateLegacyContentLayer(BoardTile tile, string? text, string? imagePath,
        EffectiveTileStyle style, int? displayRow = null)
    {
        var root = new Grid();
        if (CreateTileImage(imagePath, tile, displayRow ?? tile.Row) is { } image) root.Children.Add(image);
        var block = new TextBlock
        {
            Foreground = ToBrush(style.TextColor, Brushes.Orange), FontSize = style.FontSize,
            FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = ToHorizontalAlignment(tile.TextAlignment),
            TextAlignment = ToTextAlignment(tile.TextAlignment), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0), Padding = new Thickness(8, 6, 8, 8)
        };
        var defaultRun = tile.TextRuns.FirstOrDefault();
        TextInlineService.PopulateLiteral(block, text, defaultRun?.FontFamily ?? "Yu Gothic UI", style.FontSize,
            block.Foreground, block.FontWeight, defaultRun?.CharacterSpacing ?? 0,
            defaultRun?.VerticalCharacterSpacing ?? 0, defaultRun?.BaselineOffset ?? 0,
            _project.LedModeEnabled && tile.UseLedEffect);
        LedMaskService.ApplySourcePixelRasterization(_project, tile, block);
        root.Children.Add(block);
        return new ContentLayer(root, block, []);
    }

    private void PopulateRuns(TextBlock block, BoardTile tile, TimeSpan currentTime, EffectiveTileStyle style)
    {
        TimeGlyphImageService.TryResolve(tile, _project, currentTime, out var timeImageRun,
            out var timeImagePaths);
        DelayGlyphImageService.TryResolve(tile, _project, currentTime, out var delayImageContent);
        var animationType = style.AnimationOverride ?? tile.AnimationType;
        var normalForegroundPath = TileImageResolver.ResolveForegroundPath(tile, _project, currentTime);
        var foregroundPath = BlinkStateAnimationService.GetPrimaryForegroundImagePath(
            style.BlinkPresentation!, animationType, normalForegroundPath);
        var foregroundReplacement = ForegroundImageContentService.CreateReplacementFactory(
            _project, tile, currentTime, foregroundPath,
            !string.Equals(foregroundPath, normalForegroundPath, StringComparison.OrdinalIgnoreCase));
        TextInlineService.Populate(block, tile, _project, currentTime, style,
            run => foregroundReplacement(run) ??
                   (delayImageContent is not null && ReferenceEquals(run, delayImageContent.Run)
                       ? DelayGlyphImageService.CreatePanel(delayImageContent, tile, _project, style, currentTime)
                       : ReferenceEquals(run, timeImageRun)
                           ? CreateTimeGlyphPanel(tile, run, timeImagePaths, currentTime)
                           : null));
        block.Padding = ForegroundImageContentService.ContainsOnlyForegroundImage(block)
            ? new Thickness(0)
            : new Thickness(8, 6, 8, 8);
    }

    private Image? CreateTileImage(string? imagePath, BoardTile tile, int displayRow)
    {
        var width = _project.ColumnWidths.Skip(tile.Column).Take(tile.ColumnSpan).Sum();
        var height = _project.RowHeights.Skip(displayRow).Take(tile.RowSpan).Sum();
        var source = ImageAssetService.Load(imagePath, width, height);
        if (source is null) return null;
        var image = new Image { Source = source, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        return image;
    }

    private FrameworkElement? CreateTimeGlyphPanel(BoardTile tile, BoardTextRun run,
        IReadOnlyList<TimeGlyphImage> glyphs, TimeSpan currentTime) =>
        TimeGlyphImageService.CreatePanel(tile, run, glyphs, _project, currentTime);

    private static void StartMarquee(Border viewport, Grid root, TextBlock? text,
        IReadOnlyList<FrameworkElement> foregroundVisuals,
        double pixelsPerSecond, TileTextAlignment alignment, bool repeat = true, double elapsedSeconds = 0)
    {
        if (text is not null)
        {
            text.HorizontalAlignment = HorizontalAlignment.Left;
            text.VerticalAlignment = VerticalAlignment.Top;
            text.TextAlignment = TextAlignment.Left;
            text.TextWrapping = TextWrapping.NoWrap;
            text.Margin = new Thickness(0);
        }

        Canvas? canvas = null;
        if (text?.Parent is Canvas existingCanvas)
            canvas = existingCanvas;
        else if (text is not null)
        {
            if (text.Parent is Panel parent) parent.Children.Remove(text);
            if (text.Parent is Decorator decorator) decorator.Child = null;
            canvas = new Canvas { ClipToBounds = false };
            canvas.Children.Add(text);
            root.Children.Add(canvas);
        }

        var transform = text?.RenderTransform as TranslateTransform ?? new TranslateTransform();
        if (text is not null) text.RenderTransform = transform;

        void Configure()
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = 0;
            var inkBounds = Rect.Empty;
            if (text is not null)
            {
                text.Width = double.NaN;
                text.Height = double.NaN;
                inkBounds = TextInlineService.MeasureInkBounds(text);
            }
            var contentWidth = inkBounds.IsEmpty ? 0 : Math.Ceiling(inkBounds.Width);
            foreach (var visual in foregroundVisuals)
            {
                visual.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                contentWidth = Math.Max(contentWidth, Math.Ceiling(visual.DesiredSize.Width));
            }
            contentWidth = Math.Max(1, contentWidth);
            // 横方向だけをセル幅で切り、上下は指定フォントサイズのままはみ出しを許す。
            root.Clip = new RectangleGeometry(new Rect(0, -100000,
                Math.Max(1, viewport.ActualWidth), 200000 + Math.Max(1, viewport.ActualHeight)));
            if (text is not null && canvas is not null)
                Canvas.SetTop(text, Math.Round(viewport.ActualHeight / 2 - (inkBounds.Top + inkBounds.Height / 2)));

            if (contentWidth <= viewport.ActualWidth)
            {
                if (text is not null && canvas is not null)
                    Canvas.SetLeft(text, Math.Round(alignment switch
                    {
                        TileTextAlignment.Left => -inkBounds.Left,
                        TileTextAlignment.Right => viewport.ActualWidth - inkBounds.Right,
                        _ => (viewport.ActualWidth - inkBounds.Width) / 2 - inkBounds.Left
                    }));
                return;
            }

            if (text is not null && canvas is not null) Canvas.SetLeft(text, 0);
            var start = viewport.ActualWidth - (inkBounds.IsEmpty ? 0 : inkBounds.Left);
            var end = -(inkBounds.IsEmpty ? contentWidth : Math.Max(inkBounds.Right, contentWidth)) - 4;
            var animation = TextInlineService.CreatePixelMarqueeAnimation(
                start, end, pixelsPerSecond, repeat);
            var clock = (AnimationClock)animation.CreateClock(true);
            transform.ApplyAnimationClock(TranslateTransform.XProperty, clock);
            foreach (var visual in foregroundVisuals)
            {
                var visualTransform = visual.RenderTransform as TranslateTransform ?? new TranslateTransform();
                visual.RenderTransform = visualTransform;
                visualTransform.ApplyAnimationClock(TranslateTransform.XProperty, clock);
            }
            SeekAnimationClock(clock, elapsedSeconds,
                animation.Duration.HasTimeSpan ? animation.Duration.TimeSpan.TotalSeconds : 0, repeat);
        }

        if (viewport.IsLoaded) Configure();
        else viewport.Loaded += (_, _) => Configure();
    }

    private static double? ParseBlinkDuration(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? Math.Clamp(value, 0.05, 3600) : null;

    private static void StartBlink(UIElement content, double intervalSeconds, double elapsedSeconds = 0, BoardTile? tile = null)
    {
        if (tile is not null && BlinkTimingService.HasCustomTiming(tile))
        {
            var custom = BlinkTimingService.CreateOpacity(tile, intervalSeconds, false);
            var customClock = (AnimationClock)custom.CreateClock(true);
            content.ApplyAnimationClock(OpacityProperty, customClock);
            SeekAnimationClock(customClock, elapsedSeconds, custom.Duration.TimeSpan.TotalSeconds, true);
            return;
        }
        var animation = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(intervalSeconds / 2))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        var clock = (AnimationClock)animation.CreateClock(true);
        content.ApplyAnimationClock(OpacityProperty, clock);
        SeekAnimationClock(clock, elapsedSeconds, intervalSeconds, true);
    }

    private static void StartDiscreteBlink(UIElement content, double intervalSeconds, double elapsedSeconds = 0, BoardTile? tile = null)
    {
        if (tile is not null && BlinkTimingService.HasCustomTiming(tile))
        {
            var custom = BlinkTimingService.CreateOpacity(tile, intervalSeconds, true);
            var customClock = (AnimationClock)custom.CreateClock(true);
            content.ApplyAnimationClock(OpacityProperty, customClock);
            SeekAnimationClock(customClock, elapsedSeconds, custom.Duration.TimeSpan.TotalSeconds, true);
            return;
        }
        var cycle = TimeSpan.FromSeconds(intervalSeconds * 2);
        var switchTime = TimeSpan.FromSeconds(intervalSeconds);
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = cycle,
            RepeatBehavior = RepeatBehavior.Forever
        };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(switchTime)));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(cycle)));
        var clock = (AnimationClock)animation.CreateClock(true);
        content.ApplyAnimationClock(OpacityProperty, clock);
        SeekAnimationClock(clock, elapsedSeconds, cycle.TotalSeconds, true);
    }

    private void UpdatePreviewTileTexts()
    {
        _lastPreviewContentSecond = _clock.Current.Ticks / TimeSpan.TicksPerSecond;
        var now = _clock.Current.TimeOfDay;
        var refreshTiles = new HashSet<BoardTile>();
        foreach (var tile in _previewTileVisuals.Keys.ToList())
        {
            if (!_previewTileVisuals.TryGetValue(tile, out var visual)) continue;
            var text = string.Concat(tile.TextRuns.Select(run =>
                TileContentResolver.Resolve(run, _project, now, tile.BlankLeadingHourZeroInTimeGlyphImages)));
            var textChanged = !Equals(visual.Text.Tag, text);
            var style = TileStyleResolver.Resolve(tile, _project, now);
            var styleChanged = visual.Style != style;
            if (!Equals(visual.Style.ScopedBlinks, style.ScopedBlinks) ||
                (textChanged || styleChanged) && style.ScopedBlinks is not null)
            {
                refreshTiles.Add(tile);
                continue;
            }
            if ((textChanged || styleChanged) && visual.LedRasterized)
            {
                refreshTiles.Add(tile);
                continue;
            }
            if ((textChanged || styleChanged) &&
                (tile.UseTimeGlyphForegroundImages || tile.UseDelayGlyphForegroundImages))
            {
                refreshTiles.Add(tile);
                continue;
            }
            var backgroundImagePath = TileImageResolver.ResolveBackgroundPath(tile, _project, now);
            var animationType = style.AnimationOverride ?? tile.AnimationType;
            var foregroundImagePath = BlinkStateAnimationService.GetPrimaryForegroundImagePath(style.BlinkPresentation!,
                animationType, TileImageResolver.ResolveForegroundPath(tile, _project, now));
            if (!string.Equals(visual.BackgroundImagePath, backgroundImagePath, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(visual.ForegroundImagePath, foregroundImagePath, StringComparison.OrdinalIgnoreCase))
            {
                refreshTiles.Add(tile);
                continue;
            }
            var animationInterval = style.AnimationOverride is not null ? style.AnimationIntervalSeconds : TileAnimationEngine.GetIntervalSeconds(tile);
            if (visual.AnimationType != animationType || Math.Abs(visual.AnimationIntervalSeconds - animationInterval) > 0.001)
            {
                refreshTiles.Add(tile);
                continue;
            }
            if ((styleChanged || textChanged && BlinkStateAnimationService.HasCustomStates(style.BlinkPresentation!)) &&
                animationType is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete)
            {
                refreshTiles.Add(tile);
                continue;
            }
            if (styleChanged)
            {
                visual.Text.Foreground = ToBrush(style.TextColor, Brushes.Orange);
                visual.Text.FontSize = style.FontSize;
                visual.Text.FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
                visual.Background.Background = ToBrush(style.BackgroundColor, Brushes.Black);
            }
            if (textChanged || styleChanged)
            {
                PopulateRuns(visual.Text, tile, now, style);
                LedMaskService.ApplySourcePixelRasterization(_project, tile, visual.Text);
                if (!TileAnimationEngine.UsesMarquee(tile, animationType))
                    LedMaskService.SnapContentOrigin(_project, tile, visual.Text, visual.Root);
                _previewTileVisuals[tile] = visual with { Style = style };
            }
            if ((textChanged || styleChanged) && TileAnimationEngine.UsesMarquee(tile, animationType))
                StartMarquee(visual.Viewport, visual.Root, visual.Text, visual.ForegroundVisuals,
                    TileAnimationEngine.GetScrollSpeed(tile), tile.TextAlignment, !visual.WaitForMarqueeCompletion,
                    TileAnimationEngine.GetFrameElapsedSeconds(tile, visual.Frame, _displayControlClock.Current.TimeOfDay));
        }
        if (refreshTiles.Count > 0)
            Render(CurrentScene, preserveUnchangedTiles: true, refreshTiles: refreshTiles);
    }

    private static HorizontalAlignment ToHorizontalAlignment(TileTextAlignment alignment) => alignment switch
    {
        TileTextAlignment.Left => HorizontalAlignment.Left,
        TileTextAlignment.Right => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Center
    };

    private static TextAlignment ToTextAlignment(TileTextAlignment alignment) => alignment switch
    {
        TileTextAlignment.Left => TextAlignment.Left,
        TileTextAlignment.Right => TextAlignment.Right,
        _ => TextAlignment.Center
    };

    private static void StartAlternating(UIElement primary, UIElement alternate, double intervalSeconds,
        double elapsedSeconds = 0)
    {
        var cycle = TimeSpan.FromSeconds(intervalSeconds * 2);
        var switchTime = TimeSpan.FromSeconds(intervalSeconds);
        var primaryAnimation = new DoubleAnimationUsingKeyFrames
        {
            Duration = cycle,
            RepeatBehavior = RepeatBehavior.Forever
        };
        primaryAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        primaryAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(switchTime)));
        primaryAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(cycle)));

        var alternateAnimation = new DoubleAnimationUsingKeyFrames
        {
            Duration = cycle,
            RepeatBehavior = RepeatBehavior.Forever
        };
        alternateAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        alternateAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(switchTime)));
        alternateAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(cycle)));
        var primaryClock = (AnimationClock)primaryAnimation.CreateClock(true);
        var alternateClock = (AnimationClock)alternateAnimation.CreateClock(true);
        primary.ApplyAnimationClock(OpacityProperty, primaryClock);
        alternate.ApplyAnimationClock(OpacityProperty, alternateClock);
        SeekAnimationClock(primaryClock, elapsedSeconds, cycle.TotalSeconds, true);
        SeekAnimationClock(alternateClock, elapsedSeconds, cycle.TotalSeconds, true);
    }

    private static void SeekAnimationClock(AnimationClock clock, double elapsedSeconds,
        double durationSeconds, bool repeat)
    {
        if (elapsedSeconds <= 0 || durationSeconds <= 0 || clock.Controller is null) return;
        var offset = repeat
            ? ((elapsedSeconds % durationSeconds) + durationSeconds) % durationSeconds
            : Math.Min(elapsedSeconds, durationSeconds);
        clock.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(offset), TimeSeekOrigin.BeginTime);
    }

    private void AddGridSplitters()
    {
        for (var column = 0; column < _project.Columns - 1; column++)
        {
            var splitter = new GridSplitter
            {
                Width = GridSplitterScreenThickness / Math.Max(0.01, BoardScaleTransform.ScaleX),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeDirection = GridResizeDirection.Columns,
                ResizeBehavior = GridResizeBehavior.CurrentAndNext,
                ShowsPreview = false,
                UseLayoutRounding = false,
                SnapsToDevicePixels = false,
                Tag = "Column"
            };
            splitter.DragStarted += GridSplitter_DragStarted;
            splitter.DragCompleted += GridSplitter_DragCompleted;
            Grid.SetColumn(splitter, column);
            Grid.SetRowSpan(splitter, _project.Rows);
            Panel.SetZIndex(splitter, 1000);
            BoardGrid.Children.Add(splitter);
        }
        for (var row = 0; row < _project.Rows - 1; row++)
        {
            var splitter = new GridSplitter
            {
                Height = GridSplitterScreenThickness / Math.Max(0.01, BoardScaleTransform.ScaleY),
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeDirection = GridResizeDirection.Rows,
                ResizeBehavior = GridResizeBehavior.CurrentAndNext,
                ShowsPreview = false,
                UseLayoutRounding = false,
                SnapsToDevicePixels = false,
                Tag = "Row"
            };
            splitter.DragStarted += GridSplitter_DragStarted;
            splitter.DragCompleted += GridSplitter_DragCompleted;
            Grid.SetRow(splitter, row);
            Grid.SetColumnSpan(splitter, _project.Columns);
            Panel.SetZIndex(splitter, 1000);
            BoardGrid.Children.Add(splitter);
        }
    }

    private void GridSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        for (var row = 0; row < _project.Rows; row++)
            if (_rowDefinitionSizesBeforeDrag is null || row >= _rowDefinitionSizesBeforeDrag.Length ||
                Math.Abs(BoardGrid.RowDefinitions[row].ActualHeight - _rowDefinitionSizesBeforeDrag[row]) > 0.01)
            {
                var previousDisplaySize = _rowDefinitionSizesBeforeDrag?[row] ?? _project.RowHeights[row];
                var delta = BoardGrid.RowDefinitions[row].ActualHeight - previousDisplaySize;
                _project.RowHeights[row] = Math.Max(1, Math.Round(_project.RowHeights[row] + delta));
            }
        for (var column = 0; column < _project.Columns; column++)
            if (_columnDefinitionSizesBeforeDrag is null || column >= _columnDefinitionSizesBeforeDrag.Length ||
                Math.Abs(BoardGrid.ColumnDefinitions[column].ActualWidth - _columnDefinitionSizesBeforeDrag[column]) > 0.01)
            {
                var previousDisplaySize = _columnDefinitionSizesBeforeDrag?[column] ?? _project.ColumnWidths[column];
                var delta = BoardGrid.ColumnDefinitions[column].ActualWidth - previousDisplaySize;
                _project.ColumnWidths[column] = Math.Max(1, Math.Round(_project.ColumnWidths[column] + delta));
            }
        _rowDefinitionSizesBeforeDrag = null;
        _columnDefinitionSizesBeforeDrag = null;
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void GridSplitter_DragStarted(object sender, DragStartedEventArgs e)
    {
        CaptureHistory();
        BoardGrid.UpdateLayout();
        _rowDefinitionSizesBeforeDrag = BoardGrid.RowDefinitions.Select(definition => definition.ActualHeight).ToArray();
        _columnDefinitionSizesBeforeDrag = BoardGrid.ColumnDefinitions.Select(definition => definition.ActualWidth).ToArray();
    }

    private void Cell_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isEditing || sender is not FrameworkElement { Tag: CellAddress address }) return;
        SelectCell(address, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        e.Handled = true;
    }

    private void BoardGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isEditing || Keyboard.IsKeyDown(Key.Space)) return;
        var point = e.GetPosition(BoardGrid);
        var row = FindGridDefinitionIndex(point.Y,
            BoardGrid.RowDefinitions.Select(definition => definition.ActualHeight));
        var column = FindGridDefinitionIndex(point.X,
            BoardGrid.ColumnDefinitions.Select(definition => definition.ActualWidth));

        var splitter = FindVisualAncestor<GridSplitter>(e.OriginalSource as DependencyObject);
        if (splitter?.Tag as string == "Column") column = Grid.GetColumn(splitter);
        else if (splitter?.Tag as string == "Row") row = Grid.GetRow(splitter);
        if (row < 0 || column < 0 || row >= _project.Rows || column >= _project.Columns) return;

        var isSmallCell = BoardGrid.RowDefinitions[row].ActualHeight * BoardScaleTransform.ScaleY <= SmallCellSelectionThreshold ||
                          BoardGrid.ColumnDefinitions[column].ActualWidth * BoardScaleTransform.ScaleX <= SmallCellSelectionThreshold;
        if (!isSmallCell) return;
        SelectCell(new CellAddress(row, column), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        e.Handled = true;
    }

    private void SelectCellByAddress_Click(object sender, RoutedEventArgs e) => SelectCellFromAddressBoxes();

    private void CellAddressSelector_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        SelectCellFromAddressBoxes();
        e.Handled = true;
    }

    private void SelectCellFromAddressBoxes()
    {
        if (!_isEditing) return;
        if (!int.TryParse(CellRowSelectorBox.Text, out var row) || row < 1 || row > _project.Rows ||
            !int.TryParse(CellColumnSelectorBox.Text, out var column) || column < 1 || column > _project.Columns)
        {
            MessageBox.Show($"行は1～{_project.Rows}、列は1～{_project.Columns}で指定してください。",
                "セル指定", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SelectCell(new CellAddress(row - 1, column - 1), false);
    }

    private void SelectCell(CellAddress address, bool extendSelection)
    {
        if (FindTileContaining(CurrentFrame, address) is { } tile)
            address = new CellAddress(tile.Row, tile.Column);
        if (extendSelection && _selectionStart is not null)
            _selectionEnd = address;
        else
            _selectionStart = _selectionEnd = address;
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private static int FindGridDefinitionIndex(double position, IEnumerable<double> sizes)
    {
        if (position < 0) return -1;
        var offset = 0d;
        var index = 0;
        foreach (var size in sizes)
        {
            offset += size;
            if (position < offset || size <= 0 && Math.Abs(position - offset) < 0.001) return index;
            index++;
        }
        return -1;
    }

    private static T? FindVisualAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T match) return match;
            element = element switch
            {
                Visual => VisualTreeHelper.GetParent(element),
                ContentElement content => ContentOperations.GetParent(content) ??
                                          (content as FrameworkContentElement)?.Parent,
                _ => LogicalTreeHelper.GetParent(element)
            };
        }
        return null;
    }

    private void UpdateCellEditor()
    {
        CellEditorPanel.IsEnabled = _isEditing && _selectionStart is not null;
        if (_selectionStart is null)
        {
            SelectionText.Text = "セルを選択してください";
            return;
        }
        var bounds = SelectedBounds!.Value;
        CellRowSelectorBox.Text = (bounds.Row1 + 1).ToString(CultureInfo.InvariantCulture);
        CellColumnSelectorBox.Text = (bounds.Column1 + 1).ToString(CultureInfo.InvariantCulture);
        SelectionText.Text = bounds.Row1 == bounds.Row2 && bounds.Column1 == bounds.Column2
            ? $"{bounds.Row1 + 1}行 {bounds.Column1 + 1}列"
            : $"{bounds.Row1 + 1}行{bounds.Column1 + 1}列 ～ {bounds.Row2 + 1}行{bounds.Column2 + 1}列";
        var tile = FindTileContaining(CurrentFrame, _selectionStart.Value);
        if (tile is not null) ProjectStore.Normalize(tile);
        TextRunList.ItemsSource = null;
        TextRunList.ItemsSource = tile?.TextRuns;
        TextRunList.SelectedItem = tile?.TextRuns.FirstOrDefault();
        var selectedRun = tile?.TextRuns.FirstOrDefault();
        LoadTextRunEditor(selectedRun);
        LayerBox.Text = (tile?.Layer ?? 0).ToString();
        BackgroundColorBox.Text = tile?.BackgroundColor ?? "#FF000000";
        ContentSpecificImagesCheck.IsChecked = tile?.UseContentSpecificImages ?? false;
        LoadImageEditor(tile, selectedRun);
        TimeGlyphImagesCheck.IsChecked = tile?.UseTimeGlyphForegroundImages ?? false;
        BlankLeadingHourZeroCheck.IsChecked = tile?.BlankLeadingHourZeroInTimeGlyphImages ?? false;
        UpdateTimeGlyphImagesSummary(tile);
        DelayGlyphImagesCheck.IsChecked = tile?.UseDelayGlyphForegroundImages ?? false;
        DelayGlyphMaximumDigitsBox.Text = (tile?.DelayGlyphMaximumDigits ?? 2).ToString(CultureInfo.InvariantCulture);
        DelayGlyphPrefixImagePathBox.Text = DisplayAssetPath(tile?.DelayGlyphPrefixImagePath);
        DelayGlyphSuffixImagePathBox.Text = DisplayAssetPath(tile?.DelayGlyphSuffixImagePath);
        UpdateDelayGlyphImagesSummary(tile);
        CellLedEffectCheck.IsChecked = tile?.UseLedEffect ?? true;
        RowHeightBox.Text = _project.RowHeights[bounds.Row1].ToString("0.##", CultureInfo.InvariantCulture);
        ColumnWidthBox.Text = _project.ColumnWidths[bounds.Column1].ToString("0.##", CultureInfo.InvariantCulture);
        AnimationTypeCombo.SelectedItem = _animationOptions.FirstOrDefault(option => option.AnimationType == (tile?.AnimationType ?? TileAnimationType.None)) ?? _animationOptions[0];
        AnimationIntervalBox.Text = (tile?.AnimationIntervalSeconds ?? 2).ToString("0.##", CultureInfo.InvariantCulture);
        BlinkVisibleSecondsBox.Text = tile?.BlinkVisibleSeconds?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        BlinkHiddenSecondsBox.Text = tile?.BlinkHiddenSeconds?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        ScrollSpeedBox.Text = (tile?.ScrollSpeed ?? 60).ToString("0.##", CultureInfo.InvariantCulture);
        TextAlignmentCombo.SelectedItem = _textAlignmentOptions.First(option =>
            option.Alignment == (tile?.TextAlignment ?? TileTextAlignment.Center));
        ContinueAnimationAcrossFramesCheck.IsChecked = tile?.ContinueAnimationAcrossFrames ?? false;
        LoadBlinkPresentationEditor(tile, selectedRun);
    }

    private void ApplyCellProperties_Click(object sender, RoutedEventArgs e) =>
        ApplyCellProperties(TemplateApplyScope.None);

    private void ApplySameDisplayToAllCells_Click(object sender, RoutedEventArgs e) =>
        ApplyCellProperties(TemplateApplyScope.SameDisplayAllCells);

    private void ApplyCurrentCellToAllDisplays_Click(object sender, RoutedEventArgs e) =>
        ApplyCellProperties(TemplateApplyScope.CurrentCellAllDisplays);

    private void ApplyToAllFrames_Click(object sender, RoutedEventArgs e) =>
        ApplyCellProperties(TemplateApplyScope.CellAllFrames);

    private void ApplyCellProperties(TemplateApplyScope applyScope)
    {
        var frame = CurrentFrame;
        if (frame is null || SelectedBounds is not { } bounds) return;
        CaptureHistory();
        var address = new CellAddress(bounds.Row1, bounds.Column1);
        var tile = FindTileContaining(frame, address);
        if (tile is null)
        {
            tile = new BoardTile { Row = address.Row, Column = address.Column };
            frame.Tiles.Add(tile);
            ProjectStore.Normalize(tile);
        }
        ProjectStore.Normalize(tile);
        var run = TextRunList.SelectedItem as BoardTextRun ?? tile.TextRuns.First();
        var basePresentation = ProjectStore.CaptureTextPresentation(run);
        var previousContentSource = run.ContentSource;
        run.ContentSource = (ContentSourceCombo.SelectedItem as BindingOption)?.Source ?? TileContentSource.StaticText;
        if (run.ContentSource != previousContentSource)
        {
            run.ValueTemplates.Clear();
            run.ValuePresentations.Clear();
            run.ValueBlinkPresentations.Clear();
        }
        run.DepartureOffset = int.TryParse(DepartureOffsetBox.Text, out var offset) ? Math.Max(0, offset) : 0;
        run.ValueTemplates ??= [];
        var templateKey = TileContentResolver.GetTemplateKey(run, _project, _clock.Current.TimeOfDay);
        var useCustomText = UseCustomTextCheck.IsChecked == true;
        run.Text = StaticTextBox.Text;
        if (ProjectStore.UsesValueSpecificTemplate(run.ContentSource) &&
            !string.IsNullOrEmpty(templateKey))
        {
            if (useCustomText) run.ValueTemplates[templateKey] = StaticTextBox.Text;
            else run.ValueTemplates.Remove(templateKey);
            run.UseCustomText = run.ValueTemplates.Count > 0;
        }
        else
        {
            run.UseCustomText = useCustomText;
            if (run.ContentSource == TileContentSource.StationName)
                run.ValueTemplates.Clear();
        }
        run.BreakBefore = BreakBeforeCheck.IsChecked == true;
        run.Prefix = PrefixBox.Text;
        run.Suffix = SuffixBox.Text;
        run.FontFamily = string.IsNullOrWhiteSpace(FontFamilyBox.Text) ? "Yu Gothic UI" : FontFamilyBox.Text.Trim();
        run.FontSize = double.TryParse(FontSizeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fontSize) ? Math.Max(6, fontSize) : 28;
        run.TextColor = NormalizeColor(TextColorBox.Text, "#FFFFA000");
        run.Bold = TextRunBoldCheck.IsChecked == true;
        run.CharacterSpacing = double.TryParse(CharacterSpacingBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var spacing)
            ? Math.Clamp(spacing, -100, 100) : 0;
        run.VerticalCharacterSpacing = double.TryParse(VerticalCharacterSpacingBox.Text,
            NumberStyles.Float, CultureInfo.InvariantCulture, out var verticalSpacing)
            ? Math.Clamp(verticalSpacing, -100, 100) : 0;
        run.BaselineOffset = double.TryParse(BaselineOffsetBox.Text,
            NumberStyles.Float, CultureInfo.InvariantCulture, out var baselineOffset)
            ? Math.Clamp(baselineOffset, -1000, 1000) : 0;
        // 旧版のカンマ区切り指定は、選択範囲へ挿入する書式構文へ置き換える。
        run.CharacterSpacingOverrides = "";
        if (ProjectStore.UsesValueSpecificPresentation(run.ContentSource) &&
            !string.IsNullOrEmpty(templateKey))
        {
            run.ValuePresentations[templateKey] = ProjectStore.CaptureTextPresentation(run);
            // 動的な値の書式は値別マップへ保存し、セルの基本書式へ漏らさない。
            ProjectStore.ApplyTextPresentation(run, basePresentation);
        }
        else if (run.ContentSource == TileContentSource.StationName)
        {
            // 表示文字列のテンプレートは駅別にできるが、文字書式は全駅で共通にする。
            run.ValuePresentations.Clear();
        }
        if (!run.UseCustomText && run.ContentSource == TileContentSource.Notice)
        {
            _project.NoticeText = run.Text ?? "";
            NoticeTextBox.Text = _project.NoticeText;
        }
        run.Name = string.IsNullOrWhiteSpace(run.Text) ? _bindingOptions.First(option => option.Source == run.ContentSource).Label : run.Text;
        ProjectStore.SyncLegacyText(tile);
        tile.Layer = int.TryParse(LayerBox.Text, out var layer) ? layer : 0;
        tile.BackgroundColor = NormalizeColor(BackgroundColorBox.Text, "#FF000000");
        tile.UseTimeGlyphForegroundImages = TimeGlyphImagesCheck.IsChecked == true;
        tile.BlankLeadingHourZeroInTimeGlyphImages = BlankLeadingHourZeroCheck.IsChecked == true;
        tile.UseDelayGlyphForegroundImages = DelayGlyphImagesCheck.IsChecked == true;
        tile.DelayGlyphMaximumDigits = int.TryParse(DelayGlyphMaximumDigitsBox.Text, out var delayDigits)
            ? Math.Clamp(delayDigits, 1, 6)
            : 2;
        tile.DelayGlyphPrefixImagePath = string.IsNullOrWhiteSpace(DelayGlyphPrefixImagePathBox.Text)
            ? null
            : DelayGlyphPrefixImagePathBox.Text.Trim();
        tile.DelayGlyphSuffixImagePath = string.IsNullOrWhiteSpace(DelayGlyphSuffixImagePathBox.Text)
            ? null
            : DelayGlyphSuffixImagePathBox.Text.Trim();
        DelayGlyphMaximumDigitsBox.Text = tile.DelayGlyphMaximumDigits.ToString(CultureInfo.InvariantCulture);
        tile.UseContentSpecificImages = ContentSpecificImagesCheck.IsChecked == true;
        var isTemplateBatch = applyScope is TemplateApplyScope.SameDisplayAllCells or
            TemplateApplyScope.CurrentCellAllDisplays;
        if (isTemplateBatch &&
            (ApplyPartBackgroundImageCheck.IsChecked == true || ApplyPartForegroundImageCheck.IsChecked == true))
        {
            tile.UseContentSpecificImages = true;
            ContentSpecificImagesCheck.IsChecked = true;
        }
        if (tile.UseContentSpecificImages)
        {
            var imageValueKey = TileImageResolver.GetValueKey(run, _project, _clock.Current.TimeOfDay);
            tile.ImagePathsByValue[imageValueKey] = ImagePathBox.Text.Trim();
            tile.ForegroundImagePathsByValue[imageValueKey] = ForegroundImagePathBox.Text.Trim();
        }
        else
        {
            tile.ImagePath = string.IsNullOrWhiteSpace(ImagePathBox.Text) ? null : ImagePathBox.Text;
            tile.ForegroundImagePath = string.IsNullOrWhiteSpace(ForegroundImagePathBox.Text) ? null : ForegroundImagePathBox.Text;
        }
        if (isTemplateBatch)
        {
            var applyParts = GetSelectedTemplateApplyParts();
            var applyBackground = ApplyPartBackgroundImageCheck.IsChecked == true;
            var applyForeground = ApplyPartForegroundImageCheck.IsChecked == true;
            var backgroundPath = ImagePathBox.Text.Trim();
            var foregroundPath = ForegroundImagePathBox.Text.Trim();
            if (applyScope == TemplateApplyScope.SameDisplayAllCells)
            {
                ProjectStore.ApplyTextTemplateToAllMatchingCells(
                    _project, run, _clock.Current.TimeOfDay, applyParts, frame);
                ProjectStore.ApplyImagesToAllMatchingCells(_project, tile, run, _clock.Current.TimeOfDay,
                    backgroundPath, foregroundPath, applyBackground, applyForeground, frame);
            }
            else
            {
                ProjectStore.ApplyTextTemplateToAllValues(
                    _project, run, _clock.Current.TimeOfDay, applyParts);
                ProjectStore.ApplyImagesToAllValues(_project, tile, run, _clock.Current.TimeOfDay,
                    backgroundPath, foregroundPath, applyBackground, applyForeground);
                ContentSpecificImagesCheck.IsChecked = tile.UseContentSpecificImages;
            }
        }
        tile.UseLedEffect = CellLedEffectCheck.IsChecked == true;
        tile.AnimationType = (AnimationTypeCombo.SelectedItem as AnimationOption)?.AnimationType ?? TileAnimationType.None;
        tile.AnimationIntervalSeconds = double.TryParse(AnimationIntervalBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var interval) ? interval : 2;
        tile.BlinkVisibleSeconds = ParseBlinkDuration(BlinkVisibleSecondsBox.Text);
        tile.BlinkHiddenSeconds = ParseBlinkDuration(BlinkHiddenSecondsBox.Text);
        tile.ScrollSpeed = double.TryParse(ScrollSpeedBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var scrollSpeed) ? scrollSpeed : 60;
        tile.TextAlignment = (TextAlignmentCombo.SelectedItem as TextAlignmentOption)?.Alignment ?? TileTextAlignment.Center;
        tile.ContinueAnimationAcrossFrames = ContinueAnimationAcrossFramesCheck.IsChecked == true;
        SaveBlinkPresentationEditor(tile, run);
        if (isTemplateBatch && ApplyPartBlinkPresentationCheck.IsChecked == true &&
            GetEditedBlinkValue(run) is { Length: > 0 } blinkValue)
        {
            var states = ReadBlinkPresentationEditor();
            run.ValueBlinkPresentations[blinkValue] = states;
            if (applyScope == TemplateApplyScope.SameDisplayAllCells)
                ProjectStore.ApplyBlinkPresentationToMatchingCells(frame, run, blinkValue, states);
            else
                ProjectStore.ApplyBlinkPresentationToAllValues(_project, run, _clock.Current.TimeOfDay, states);
        }
        tile.AnimationIntervalSeconds = TileAnimationEngine.GetIntervalSeconds(tile);
        tile.ScrollSpeed = TileAnimationEngine.GetScrollSpeed(tile);
        if (applyScope == TemplateApplyScope.CellAllFrames && CurrentScene is { } scene)
            ProjectStore.ApplyTileToAllFrames(scene, frame, tile);
        if (double.TryParse(RowHeightBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var rowHeight))
        {
            var rows = tile.RowSpan > 1 ? [tile.Row] : Enumerable.Range(bounds.Row1, bounds.Row2 - bounds.Row1 + 1);
            foreach (var row in rows) _project.RowHeights[row] = Math.Max(1, Math.Round(rowHeight));
        }
        if (double.TryParse(ColumnWidthBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var columnWidth))
        {
            var columns = tile.ColumnSpan > 1 ? [tile.Column] : Enumerable.Range(bounds.Column1, bounds.Column2 - bounds.Column1 + 1);
            foreach (var column in columns) _project.ColumnWidths[column] = Math.Max(1, Math.Round(columnWidth));
        }
        TextRunList.Items.Refresh();
        LoadTextRunEditor(run);
        ProjectPathService.ResolvePaths(_project);
        LoadBlinkPresentationEditor(tile, run);
        RenderCurrentScene();
    }

    private TextTemplateApplyParts GetSelectedTemplateApplyParts()
    {
        var parts = TextTemplateApplyParts.None;
        if (ApplyPartTemplateCheck.IsChecked == true) parts |= TextTemplateApplyParts.Template;
        if (ApplyPartColorCheck.IsChecked == true) parts |= TextTemplateApplyParts.TextColor;
        if (ApplyPartFontCheck.IsChecked == true) parts |= TextTemplateApplyParts.FontFamily;
        if (ApplyPartSizeCheck.IsChecked == true) parts |= TextTemplateApplyParts.FontSize;
        if (ApplyPartBoldCheck.IsChecked == true) parts |= TextTemplateApplyParts.Bold;
        if (ApplyPartSpacingCheck.IsChecked == true) parts |= TextTemplateApplyParts.CharacterSpacing;
        if (ApplyPartVerticalSpacingCheck.IsChecked == true) parts |= TextTemplateApplyParts.VerticalCharacterSpacing;
        if (ApplyPartBaselineOffsetCheck.IsChecked == true) parts |= TextTemplateApplyParts.BaselineOffset;
        if (ApplyPartAffixesCheck.IsChecked == true) parts |= TextTemplateApplyParts.PrefixSuffix;
        if (ApplyPartBreakCheck.IsChecked == true) parts |= TextTemplateApplyParts.BreakBefore;
        return parts;
    }

    private void LoadTextRunEditor(BoardTextRun? run)
    {
        ContentSourceCombo.SelectedItem = _bindingOptions.First(option => option.Source == (run?.ContentSource ?? TileContentSource.StaticText));
        DepartureOffsetBox.Text = (run?.DepartureOffset ?? 0).ToString(CultureInfo.InvariantCulture);
        var templateKey = run is null ? "" : TileContentResolver.GetTemplateKey(run, _project, _clock.Current.TimeOfDay);
        var valueTemplate = "";
        var hasValueTemplate = run?.ValueTemplates?.TryGetValue(templateKey, out valueTemplate) == true;
        var hasTemplateMap = run?.ValueTemplates is { Count: > 0 };
        var presentation = run is null
            ? new BoardTextPresentation()
            : ProjectStore.ResolveTextPresentation(run, _project, _clock.Current.TimeOfDay);
        StaticTextBox.Text = run is { UseCustomText: false, ContentSource: TileContentSource.Notice }
            ? _project.NoticeText
            : hasValueTemplate ? valueTemplate ?? ""
            : hasTemplateMap && run?.ContentSource != TileContentSource.StaticText ? "{value}"
            : run?.Text ?? "";
        UseCustomTextCheck.IsChecked = hasTemplateMap ? hasValueTemplate : run?.UseCustomText ?? false;
        TemplateTextColorBox.Text = GetTemplateColor(StaticTextBox.Text, presentation.TextColor);
        TemplateValueText.Text = run is null || run.ContentSource == TileContentSource.StaticText
            ? "固定文字"
            : string.IsNullOrEmpty(templateKey)
                ? "現在参照できるOuDia値がありません"
                : $"現在のOuDia値: {templateKey}（この値専用のテンプレート）";
        BreakBeforeCheck.IsChecked = presentation.BreakBefore;
        PrefixBox.Text = presentation.Prefix;
        SuffixBox.Text = presentation.Suffix;
        FontFamilyBox.Text = presentation.FontFamily;
        FontSizeBox.Text = presentation.FontSize.ToString("0.##", CultureInfo.InvariantCulture);
        TextColorBox.Text = presentation.TextColor;
        TextRunBoldCheck.IsChecked = presentation.Bold;
        CharacterSpacingBox.Text = presentation.CharacterSpacing.ToString("0.##", CultureInfo.InvariantCulture);
        VerticalCharacterSpacingBox.Text = presentation.VerticalCharacterSpacing.ToString("0.##", CultureInfo.InvariantCulture);
        BaselineOffsetBox.Text = presentation.BaselineOffset.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void RelativePaths_Click(object sender, RoutedEventArgs e) =>
        _project.UseRelativePaths = RelativePathsCheck.IsChecked == true;

    private string DisplayAssetPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var absolute = Path.GetFullPath(path, _project.ProjectDirectory);
        return RelativePathsCheck.IsChecked != false
            ? Path.GetRelativePath(_project.ProjectDirectory, absolute) : absolute;
    }

    private void LoadImageEditor(BoardTile? tile, BoardTextRun? run)
    {
        if (tile is null || run is null)
        {
            ImageContentValueText.Text = "";
            ImagePathBox.Text = "";
            ForegroundImagePathBox.Text = "";
            return;
        }
        var key = run.ContentSource == TileContentSource.StaticText
            ? TileContentResolver.Resolve(run, _project, _clock.Current.TimeOfDay)
            : TileContentResolver.GetTemplateKey(run, _project, _clock.Current.TimeOfDay);
        ImageContentValueText.Text = $"現在の表示項目: {run.Name} / " +
                                     (string.IsNullOrWhiteSpace(key) ? "（空の表示）" : key);
        ImagePathBox.Text = DisplayAssetPath(TileImageResolver.ResolveBackgroundPath(
            tile, run, _project, _clock.Current.TimeOfDay));
        ForegroundImagePathBox.Text = DisplayAssetPath(TileImageResolver.ResolveForegroundPath(
            tile, run, _project, _clock.Current.TimeOfDay));
    }

    private void MarkupTextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox textBox) _markupTargetTextBox = textBox;
    }

    private void InsertFontMarkup_Click(object sender, RoutedEventArgs e) =>
        InsertMarkup("font", string.IsNullOrWhiteSpace(FontFamilyBox.Text) ? "Yu Gothic UI" : FontFamilyBox.Text.Trim());

    private void InsertSizeMarkup_Click(object sender, RoutedEventArgs e) =>
        InsertMarkup("size", double.TryParse(FontSizeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var size)
            ? Math.Clamp(size, 1, 1000).ToString("0.##", CultureInfo.InvariantCulture) : "28");

    private void InsertColorMarkup_Click(object sender, RoutedEventArgs e) =>
        InsertMarkup("color", NormalizeColor(
            ReferenceEquals(_markupTargetTextBox, StaticTextBox) ? TemplateTextColorBox.Text : TextColorBox.Text,
            "#FFFFA000"));

    private void ApplyTemplateTextColor_Click(object sender, RoutedEventArgs e)
    {
        var color = NormalizeColor(TemplateTextColorBox.Text, "#FFFFA000");
        var text = string.IsNullOrEmpty(StaticTextBox.Text) ? "{value}" : StaticTextBox.Text;
        const string closing = "[/color]";
        if (text.StartsWith("[color=", StringComparison.OrdinalIgnoreCase) &&
            text.EndsWith(closing, StringComparison.OrdinalIgnoreCase))
        {
            var openingEnd = text.IndexOf(']');
            if (openingEnd >= 0) text = text[(openingEnd + 1)..^closing.Length];
        }
        StaticTextBox.Text = $"[color={color}]{text}[/color]";
        UseCustomTextCheck.IsChecked = true;
        _markupTargetTextBox = StaticTextBox;
    }

    private void InsertSpacingMarkup_Click(object sender, RoutedEventArgs e) =>
        InsertMarkup("spacing", double.TryParse(CharacterSpacingBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var spacing)
            ? Math.Clamp(spacing, -100, 100).ToString("0.##", CultureInfo.InvariantCulture) : "0");

    private void InsertBaselineMarkup_Click(object sender, RoutedEventArgs e) =>
        InsertMarkup("baseline", double.TryParse(BaselineOffsetBox.Text, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var baselineOffset)
            ? Math.Clamp(baselineOffset, -1000, 1000).ToString("0.##", CultureInfo.InvariantCulture)
            : "0");

    private void InsertBlinkMarkup_Click(object sender, RoutedEventArgs e)
    {
        var interval = ParseBlinkDuration(AnimationIntervalBox.Text) ?? 1;
        var visible = ParseBlinkDuration(BlinkVisibleSecondsBox.Text) ?? interval;
        var hidden = ParseBlinkDuration(BlinkHiddenSecondsBox.Text) ?? interval;
        InsertMarkup("blink", $"{visible.ToString("0.###", CultureInfo.InvariantCulture)}/{hidden.ToString("0.###", CultureInfo.InvariantCulture)}");
    }

    private void InsertMarkup(string name, string value)
    {
        var target = _markupTargetTextBox ?? StaticTextBox;
        var safeValue = value.Replace("]", "", StringComparison.Ordinal);
        var opening = $"[{name}={safeValue}]";
        var closing = $"[/{name}]";
        var start = Math.Clamp(target.SelectionStart, 0, target.Text.Length);
        var length = Math.Clamp(target.SelectionLength, 0, target.Text.Length - start);
        var selected = target.Text.Substring(start, length);
        target.Text = target.Text[..start] + opening + selected + closing + target.Text[(start + length)..];
        target.Focus();
        target.Select(start + opening.Length, length);
    }

    private (BoardTextRun? Run, TileContentSource Source, int Offset, string? Value) _blinkEditorTarget;
    private BlinkStatePresentation? _loadedBlinkPresentation;

    private void LoadBlinkPresentationEditor(BoardTile? tile, BoardTextRun? run)
    {
        var source = run?.ContentSource ?? TileContentSource.StaticText;
        var value = run is not null && ProjectStore.UsesValueSpecificTemplate(source)
            ? TileContentResolver.GetTemplateKey(run, _project, _clock.Current.TimeOfDay) : null;
        _blinkEditorTarget = (run, source, run?.DepartureOffset ?? 0, value);
        var states = tile is null ? new BlinkStatePresentation() : BlinkStateAnimationService.GetCellPresentation(tile);
        var hasTemplate = false;
        if (!string.IsNullOrEmpty(value) && run!.ValueBlinkPresentations.TryGetValue(value, out var template) &&
            template is not null)
        {
            states = template;
            hasTemplate = true;
        }
        BlinkTemplateValueText.Text = value switch
        {
            null => "セル共通の設定",
            "" => "現在の値が空のため、状態別テンプレートを保存できません。",
            _ => $"編集する値  {value}" + (hasTemplate ? "" : "（セル共通の設定を使用中）")
        };
        AnimationState1TextColorBox.Text = states.State1TextColor;
        AnimationState1BackgroundColorBox.Text = states.State1BackgroundColor;
        AnimationState1ForegroundImagePathBox.Text = DisplayAssetPath(states.State1ForegroundImagePath);
        AnimationState2TextColorBox.Text = states.State2TextColor;
        AnimationState2BackgroundColorBox.Text = states.State2BackgroundColor;
        AnimationState2ForegroundImagePathBox.Text = DisplayAssetPath(states.State2ForegroundImagePath);
        _loadedBlinkPresentation = ReadBlinkPresentationEditor();
    }

    private BlinkStatePresentation ReadBlinkPresentationEditor() => new(
        NormalizeOptionalColor(AnimationState1TextColorBox.Text),
        NormalizeOptionalColor(AnimationState1BackgroundColorBox.Text),
        EmptyToNull(AnimationState1ForegroundImagePathBox.Text),
        NormalizeOptionalColor(AnimationState2TextColorBox.Text),
        NormalizeOptionalColor(AnimationState2BackgroundColorBox.Text),
        EmptyToNull(AnimationState2ForegroundImagePathBox.Text));

    private void SaveBlinkPresentationEditor(BoardTile tile, BoardTextRun run)
    {
        var states = ReadBlinkPresentationEditor();
        if (states == _loadedBlinkPresentation) return;
        if (ProjectStore.UsesValueSpecificTemplate(run.ContentSource))
        {
            if (GetEditedBlinkValue(run) is { Length: > 0 } value)
                run.ValueBlinkPresentations[value] = states;
            return;
        }
        if (_blinkEditorTarget.Value is not null) return;

        tile.AnimationState1TextColor = states.State1TextColor;
        tile.AnimationState1BackgroundColor = states.State1BackgroundColor;
        tile.AnimationState1ForegroundImagePath = states.State1ForegroundImagePath;
        tile.AnimationState2TextColor = states.State2TextColor;
        tile.AnimationState2BackgroundColor = states.State2BackgroundColor;
        tile.AnimationState2ForegroundImagePath = states.State2ForegroundImagePath;
    }

    private string? GetEditedBlinkValue(BoardTextRun run) =>
        ReferenceEquals(_blinkEditorTarget.Run, run) && _blinkEditorTarget.Source == run.ContentSource &&
        _blinkEditorTarget.Offset == run.DepartureOffset ? _blinkEditorTarget.Value : null;

    private void TextRunList_SelectionChanged(object sender, RoutedEventArgs e)
    {
        var run = TextRunList.SelectedItem as BoardTextRun;
        LoadTextRunEditor(run);
        var tile = _selectionStart is null ? null : FindTileContaining(CurrentFrame, _selectionStart.Value);
        LoadImageEditor(tile, run);
        LoadBlinkPresentationEditor(tile, run);
    }

    private void AddTextRun_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentFrame is not { } frame || SelectedBounds is not { } bounds) return;
        CaptureHistory();
        var tile = FindTileContaining(frame, new CellAddress(bounds.Row1, bounds.Column1));
        if (tile is null)
        {
            tile = new BoardTile { Row = bounds.Row1, Column = bounds.Column1 };
            frame.Tiles.Add(tile);
        }
        var run = new BoardTextRun { Name = $"文字 {tile.TextRuns.Count + 1}" };
        tile.TextRuns.Add(run);
        TextRunList.ItemsSource = null;
        TextRunList.ItemsSource = tile.TextRuns;
        TextRunList.SelectedItem = run;
        RenderCurrentScene();
    }

    private void DeleteTextRun_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentFrame is not { } frame || _selectionStart is null || TextRunList.SelectedItem is not BoardTextRun run) return;
        var tile = FindTileContaining(frame, _selectionStart.Value);
        if (tile is null) return;
        if (tile.TextRuns.Count <= 1) return;
        CaptureHistory();
        tile.TextRuns.Remove(run);
        if (tile.TextRuns.Count > 0) ProjectStore.SyncLegacyText(tile);
        TextRunList.ItemsSource = null;
        TextRunList.ItemsSource = tile.TextRuns;
        TextRunList.SelectedItem = tile.TextRuns.FirstOrDefault();
        RenderCurrentScene();
    }

    private void MoveTextRunUp_Click(object sender, RoutedEventArgs e) => MoveSelectedTextRun(-1);
    private void MoveTextRunDown_Click(object sender, RoutedEventArgs e) => MoveSelectedTextRun(1);

    private void MoveSelectedTextRun(int direction)
    {
        if (CurrentFrame is not { } frame || _selectionStart is null || TextRunList.SelectedItem is not BoardTextRun run) return;
        var tile = FindTileContaining(frame, _selectionStart.Value);
        if (tile is null) return;
        var index = tile.TextRuns.IndexOf(run);
        var target = index + direction;
        if (target < 0 || target >= tile.TextRuns.Count) return;
        CaptureHistory();
        tile.TextRuns.RemoveAt(index);
        tile.TextRuns.Insert(target, run);
        ProjectStore.SyncLegacyText(tile);
        TextRunList.Items.Refresh();
        TextRunList.SelectedItem = run;
        RenderCurrentScene();
    }

    private void BrowseImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "画像 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg|すべてのファイル (*.*)|*.*" };
        if (dialog.ShowDialog() == true) ImagePathBox.Text = DisplayAssetPath(dialog.FileName);
    }

    private void ClearImage_Click(object sender, RoutedEventArgs e) => ImagePathBox.Text = "";

    private void BrowseForegroundImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "画像 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg|すべてのファイル (*.*)|*.*" };
        if (dialog.ShowDialog() == true) ForegroundImagePathBox.Text = DisplayAssetPath(dialog.FileName);
    }

    private void ClearForegroundImage_Click(object sender, RoutedEventArgs e) => ForegroundImagePathBox.Text = "";

    private void BrowseAnimationStateForeground_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "画像 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg|すべてのファイル (*.*)|*.*"
        };
        if (dialog.ShowDialog() != true) return;
        if ((sender as FrameworkElement)?.Tag as string == "2")
            AnimationState2ForegroundImagePathBox.Text = DisplayAssetPath(dialog.FileName);
        else
            AnimationState1ForegroundImagePathBox.Text = DisplayAssetPath(dialog.FileName);
    }

    private void ClearAnimationStateForeground_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag as string == "2")
            AnimationState2ForegroundImagePathBox.Text = "";
        else
            AnimationState1ForegroundImagePathBox.Text = "";
    }

    private void BrowseTimeGlyphImages_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentFrame is not { } frame || SelectedBounds is not { } bounds) return;
        var dialog = new OpenFileDialog
        {
            Title = "0～9 とコロンの画像を選択（ファイル名: 0～9、colon）",
            Filter = "画像 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg|すべてのファイル (*.*)|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;
        var recognized = dialog.FileNames
            .Select(path => (Key: GetTimeGlyphKey(path), Path: path))
            .Where(item => item.Key is not null)
            .ToList();
        if (recognized.Count == 0)
        {
            MessageBox.Show("ファイル名を 0～9 または colon（コロン）にしてください。",
                "時刻の前面画像", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CaptureHistory();
        var tile = FindTileContaining(frame, new CellAddress(bounds.Row1, bounds.Column1));
        if (tile is null)
        {
            tile = new BoardTile { Row = bounds.Row1, Column = bounds.Column1 };
            frame.Tiles.Add(tile);
            ProjectStore.Normalize(tile);
        }
        foreach (var item in recognized) tile.TimeGlyphForegroundImagePaths[item.Key!] = item.Path;
        tile.UseTimeGlyphForegroundImages = true;
        TimeGlyphImagesCheck.IsChecked = true;
        UpdateTimeGlyphImagesSummary(tile);
        RenderCurrentScene();
    }

    private void ClearTimeGlyphImages_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentFrame is not { } frame || _selectionStart is null) return;
        var tile = FindTileContaining(frame, _selectionStart.Value);
        if (tile is null) return;
        CaptureHistory();
        tile.TimeGlyphForegroundImagePaths.Clear();
        tile.UseTimeGlyphForegroundImages = false;
        TimeGlyphImagesCheck.IsChecked = false;
        UpdateTimeGlyphImagesSummary(tile);
        RenderCurrentScene();
    }

    private static string? GetTimeGlyphKey(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).Trim();
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) return name;
        return name.ToLowerInvariant() switch
        {
            "colon" or "colon-half" or "colon_full" or "colon-full" or "colonfull" or "コロン" => ":",
            _ => null
        };
    }

    private void UpdateTimeGlyphImagesSummary(BoardTile? tile)
    {
        if (tile?.TimeGlyphForegroundImagePaths is not { Count: > 0 } paths)
        {
            TimeGlyphImagesSummary.Text = "未設定（0～9 と colon の各ファイルをまとめて選択）";
            return;
        }
        var keys = "0123456789:".Where(character => paths.ContainsKey(character.ToString())).ToArray();
        var missing = "0123456789:".Where(character => !paths.ContainsKey(character.ToString())).ToArray();
        TimeGlyphImagesSummary.Text = $"設定済み: {string.Join(", ", keys)}" +
                                      (missing.Length == 0 ? "" : $" / 未設定: {string.Join(", ", missing)}");
    }

    private void BrowseDelayGlyphImages_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentFrame is not { } frame || SelectedBounds is not { } bounds) return;
        var dialog = new OpenFileDialog
        {
            Title = "0～9 とブランクの画像を選択（ファイル名: 0～9、blank）",
            Filter = "画像 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg|すべてのファイル (*.*)|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;
        var recognized = dialog.FileNames
            .Select(path => (Key: GetDelayGlyphKey(path), Path: path))
            .Where(item => item.Key is not null)
            .ToList();
        if (recognized.Count == 0)
        {
            MessageBox.Show("ファイル名を 0～9 または blank（ブランク）にしてください。",
                "遅延時分の前面画像", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CaptureHistory();
        var tile = FindTileContaining(frame, new CellAddress(bounds.Row1, bounds.Column1));
        if (tile is null)
        {
            tile = new BoardTile { Row = bounds.Row1, Column = bounds.Column1 };
            frame.Tiles.Add(tile);
            ProjectStore.Normalize(tile);
        }
        foreach (var item in recognized) tile.DelayGlyphForegroundImagePaths[item.Key!] = item.Path;
        tile.UseDelayGlyphForegroundImages = true;
        DelayGlyphImagesCheck.IsChecked = true;
        UpdateDelayGlyphImagesSummary(tile);
        RenderCurrentScene();
    }

    private void ClearDelayGlyphImages_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentFrame is not { } frame || _selectionStart is null) return;
        var tile = FindTileContaining(frame, _selectionStart.Value);
        if (tile is null) return;
        CaptureHistory();
        tile.DelayGlyphForegroundImagePaths.Clear();
        tile.UseDelayGlyphForegroundImages = false;
        DelayGlyphImagesCheck.IsChecked = false;
        UpdateDelayGlyphImagesSummary(tile);
        RenderCurrentScene();
    }

    private void BrowseDelayDecorationImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = (sender as FrameworkElement)?.Tag as string == "suffix"
                ? "後置文字の代用画像を選択"
                : "前置文字の代用画像を選択",
            Filter = "画像 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.svg|すべてのファイル (*.*)|*.*"
        };
        if (dialog.ShowDialog() != true) return;
        if ((sender as FrameworkElement)?.Tag as string == "suffix")
            DelayGlyphSuffixImagePathBox.Text = DisplayAssetPath(dialog.FileName);
        else
            DelayGlyphPrefixImagePathBox.Text = DisplayAssetPath(dialog.FileName);
    }

    private void ClearDelayDecorationImage_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag as string == "suffix")
            DelayGlyphSuffixImagePathBox.Text = "";
        else
            DelayGlyphPrefixImagePathBox.Text = "";
    }

    private static string? GetDelayGlyphKey(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).Trim();
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) return name;
        return name.ToLowerInvariant() switch
        {
            "blank" or "space" or "blank-glyph" or "blank_glyph" or "ブランク" or "空白" =>
                DelayGlyphImageService.BlankKey,
            _ => null
        };
    }

    private void UpdateDelayGlyphImagesSummary(BoardTile? tile)
    {
        if (tile?.DelayGlyphForegroundImagePaths is not { Count: > 0 } paths)
        {
            DelayGlyphImagesSummary.Text = "未設定（0～9 と blank の各ファイルをまとめて選択）";
            return;
        }
        var expected = "0123456789".Select(character => character.ToString())
            .Append(DelayGlyphImageService.BlankKey).ToArray();
        var configured = expected.Where(paths.ContainsKey).Select(DelayGlyphLabel).ToArray();
        var missing = expected.Where(key => !paths.ContainsKey(key)).Select(DelayGlyphLabel).ToArray();
        DelayGlyphImagesSummary.Text = $"設定済み: {string.Join(", ", configured)}" +
                                       (missing.Length == 0 ? "" : $" / 未設定: {string.Join(", ", missing)}");
    }

    private static string DelayGlyphLabel(string key) =>
        key == DelayGlyphImageService.BlankKey ? "ブランク" : key;

    private void MergeCells_Click(object sender, RoutedEventArgs e)
    {
        var frame = CurrentFrame;
        if (frame is null || SelectedBounds is not { } bounds) return;
        CaptureHistory();
        var anchor = BoardLayoutService.Merge(frame, bounds.Row1, bounds.Column1, bounds.Row2, bounds.Column2, out var error);
        if (anchor is null)
        {
            if (error.Length > 0) MessageBox.Show(error, "セル結合", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _selectionStart = new CellAddress(bounds.Row1, bounds.Column1);
        _selectionEnd = new CellAddress(bounds.Row2, bounds.Column2);
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void UnmergeCell_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentFrame is not { } frame || _selectionStart is null) return;
        var tile = FindTileContaining(frame, _selectionStart.Value);
        if (tile is null) return;
        CaptureHistory();
        BoardLayoutService.Unmerge(frame, _selectionStart.Value.Row, _selectionStart.Value.Column);
        _selectionStart = _selectionEnd = new CellAddress(tile.Row, tile.Column);
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void AddRow_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        _project.Rows++;
        _project.RowHeights.Add(96);
        RenderCurrentScene();
    }

    private void RemoveRow_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedBounds is not { } bounds) return;
        CaptureHistory();
        BoardLayoutService.RemoveRow(_project, bounds.Row1);
        ClearSelectionAndRender();
    }

    private void AddColumn_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        _project.Columns++;
        _project.ColumnWidths.Add(180);
        RenderCurrentScene();
    }

    private void RemoveColumn_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedBounds is not { } bounds) return;
        CaptureHistory();
        BoardLayoutService.RemoveColumn(_project, bounds.Column1);
        ClearSelectionAndRender();
    }

    private void InsertRowAbove_Click(object sender, RoutedEventArgs e) => InsertSelectedRow(false);
    private void InsertRowBelow_Click(object sender, RoutedEventArgs e) => InsertSelectedRow(true);
    private void InsertColumnLeft_Click(object sender, RoutedEventArgs e) => InsertSelectedColumn(false);
    private void InsertColumnRight_Click(object sender, RoutedEventArgs e) => InsertSelectedColumn(true);

    private void InsertSelectedRow(bool after)
    {
        if (SelectedBounds is not { } bounds) return;
        CaptureHistory();
        var index = after ? bounds.Row2 + 1 : bounds.Row1;
        BoardLayoutService.InsertRow(_project, index);
        _selectionStart = _selectionEnd = new CellAddress(index, bounds.Column1);
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void InsertSelectedColumn(bool after)
    {
        if (SelectedBounds is not { } bounds) return;
        CaptureHistory();
        var index = after ? bounds.Column2 + 1 : bounds.Column1;
        BoardLayoutService.InsertColumn(_project, index);
        _selectionStart = _selectionEnd = new CellAddress(bounds.Row1, index);
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void ToggleEditMode_Click(object sender, RoutedEventArgs e)
    {
        _isEditing = !_isEditing;
        _lastPreviewSceneId = null;
        _lastPreviewFrameId = null;
        EditModeButton.Content = _isEditing ? "プレビューへ" : "編集へ戻る";
        CellEditorPanel.IsEnabled = _isEditing && _selectionStart is not null;
        RenderCurrentScene();
    }

    private void ToggleDisplayWindow_Click(object sender, RoutedEventArgs e)
    {
        if (_displayWindow is not null)
        {
            _displayWindow.Close();
            return;
        }
        if (MonitorCombo.SelectedItem is not MonitorDescriptor monitor)
        {
            MessageBox.Show("表示先の画面が見つかりません。", "全画面表示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var scene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
        var window = new DisplayWindow();
        _displayWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_displayWindow, window)) _displayWindow = null;
            DisplayWindowButton.Content = "全画面表示を開く";
        };
        window.UpdateDisplay(_project, scene, _clock.Current, _displayControlClock.Current.TimeOfDay);
        window.ShowOnMonitor(monitor);
        DisplayWindowButton.Content = "全画面表示を閉じる";
    }

    private void OpenTimeline_Click(object sender, RoutedEventArgs e)
    {
        if (_timelineWindow is not null)
        {
            _timelineWindow.Activate();
            return;
        }
        var window = new TimelineWindow(_project, CaptureHistory, () =>
        {
            var selectedId = (SceneList.SelectedItem as BoardScene)?.Id;
            RefreshAll(_project.Scenes.FirstOrDefault(scene => scene.Id == selectedId));
        }) { Owner = this };
        _timelineWindow = window;
        window.Closed += (_, _) => { if (ReferenceEquals(_timelineWindow, window)) _timelineWindow = null; };
        window.Show();
    }

    private void ZoomSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsInitialized) return;
        var anchor = _pendingZoomAnchor ?? new Point(BoardScrollViewer.ViewportWidth / 2, BoardScrollViewer.ViewportHeight / 2);
        _pendingZoomAnchor = null;
        ApplyZoom(e.NewValue / 100, anchor);
    }

    private void ApplyZoom(double newZoom, Point viewportAnchor)
    {
        newZoom = Math.Clamp(newZoom, 0.25, 4);
        var oldEffectiveZoom = _zoom * GetLedEditorMultiplier();
        var logicalX = (BoardScrollViewer.HorizontalOffset + viewportAnchor.X) / oldEffectiveZoom;
        var logicalY = (BoardScrollViewer.VerticalOffset + viewportAnchor.Y) / oldEffectiveZoom;
        _zoom = newZoom;
        var effectiveZoom = newZoom * GetLedEditorMultiplier();
        BoardScaleTransform.ScaleX = effectiveZoom;
        BoardScaleTransform.ScaleY = effectiveZoom;
        ZoomText.Text = $"{newZoom * 100:0}%";
        if (_isEditing) RenderCurrentScene();
        BoardGrid.UpdateLayout();
        Dispatcher.BeginInvoke(() =>
        {
            BoardScrollViewer.ScrollToHorizontalOffset(logicalX * effectiveZoom - viewportAnchor.X);
            BoardScrollViewer.ScrollToVerticalOffset(logicalY * effectiveZoom - viewportAnchor.Y);
        }, DispatcherPriority.Loaded);
    }

    private void BoardScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        _pendingZoomAnchor = e.GetPosition(BoardScrollViewer);
        var next = Math.Clamp(ZoomSlider.Value * (e.Delta > 0 ? 1.1 : 1 / 1.1), ZoomSlider.Minimum, ZoomSlider.Maximum);
        ZoomSlider.Value = next;
        e.Handled = true;
    }

    private void BoardScrollViewer_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var shouldPan = e.ChangedButton == MouseButton.Middle ||
                        (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space));
        if (!shouldPan) return;
        _isPanning = true;
        _panStart = e.GetPosition(BoardScrollViewer);
        _panStartHorizontal = BoardScrollViewer.HorizontalOffset;
        _panStartVertical = BoardScrollViewer.VerticalOffset;
        BoardScrollViewer.Cursor = Cursors.ScrollAll;
        BoardScrollViewer.CaptureMouse();
        e.Handled = true;
    }

    private void BoardScrollViewer_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning) return;
        var point = e.GetPosition(BoardScrollViewer);
        BoardScrollViewer.ScrollToHorizontalOffset(_panStartHorizontal - (point.X - _panStart.X));
        BoardScrollViewer.ScrollToVerticalOffset(_panStartVertical - (point.Y - _panStart.Y));
        e.Handled = true;
    }

    private void BoardScrollViewer_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning) return;
        _isPanning = false;
        BoardScrollViewer.ReleaseMouseCapture();
        BoardScrollViewer.Cursor = Cursors.Arrow;
        e.Handled = true;
    }

    private void FitBoard_Click(object sender, RoutedEventArgs e)
    {
        BoardGrid.UpdateLayout();
        if (BoardGrid.ActualWidth <= 0 || BoardGrid.ActualHeight <= 0) return;
        var led = GetLedEditorMultiplier();
        var horizontal = Math.Max(0.25, (BoardScrollViewer.ViewportWidth - 24) / (BoardGrid.ActualWidth * led + 48));
        var vertical = Math.Max(0.25, (BoardScrollViewer.ViewportHeight - 24) / (BoardGrid.ActualHeight * led + 48));
        var fit = Math.Clamp(Math.Min(horizontal, vertical), 0.25, 4);
        _pendingZoomAnchor = new Point(BoardScrollViewer.ViewportWidth / 2, BoardScrollViewer.ViewportHeight / 2);
        ZoomSlider.Value = fit * 100;
        BoardScrollViewer.ScrollToHome();
    }

    private double GetLedEditorMultiplier() => _project.LedModeEnabled ? _project.LedScale : 1;

    private void LedSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        _project.LedModeEnabled = LedModeCheck.IsChecked == true;
        ApplyZoom(_zoom, new Point(BoardScrollViewer.ViewportWidth / 2, BoardScrollViewer.ViewportHeight / 2));
        RenderCurrentScene();
    }

    private void ApplyLedSettings_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        _project.LedModeEnabled = LedModeCheck.IsChecked == true;
        _project.LedScale = int.TryParse(LedScaleBox.Text, out var scale) ? Math.Clamp(scale, 2, 16) : 4;
        _project.LedDotDiameter = double.TryParse(LedDotDiameterBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var diameter)
            ? Math.Clamp(diameter / 100, 0.1, 1) : 0.72;
        _project.LedAppearance = (LedAppearanceCombo.SelectedItem as LedAppearanceOption)?.Mode
                                 ?? LedAppearanceMode.Standard;
        _project.LedDotShape = (LedDotShapeCombo.SelectedItem as LedDotShapeOption)?.Shape
                               ?? LedDotShape.Circle;
        _project.LedInactiveDotBrightness = double.TryParse(LedInactiveBrightnessBox.Text,
            NumberStyles.Float, CultureInfo.InvariantCulture, out var inactiveBrightness)
            ? Math.Clamp(inactiveBrightness / 100, 0, 0.4)
            : 0.08;
        _project.LedGlowIntensity = double.TryParse(LedGlowIntensityBox.Text,
            NumberStyles.Float, CultureInfo.InvariantCulture, out var glowIntensity)
            ? Math.Clamp(glowIntensity / 100, 0, 1)
            : 0.35;
        LedScaleBox.Text = _project.LedScale.ToString(CultureInfo.InvariantCulture);
        LedDotDiameterBox.Text = (_project.LedDotDiameter * 100).ToString("0", CultureInfo.InvariantCulture);
        LedInactiveBrightnessBox.Text = (_project.LedInactiveDotBrightness * 100).ToString("0", CultureInfo.InvariantCulture);
        LedGlowIntensityBox.Text = (_project.LedGlowIntensity * 100).ToString("0", CultureInfo.InvariantCulture);
        ApplyZoom(_zoom, new Point(BoardScrollViewer.ViewportWidth / 2, BoardScrollViewer.ViewportHeight / 2));
        RenderCurrentScene();
        var activeScene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
        _displayWindow?.UpdateDisplay(_project, activeScene, _clock.Current,
            _displayControlClock.Current.TimeOfDay);
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        _project = CreateStarterProject();
        _undoHistory.Clear();
        _redoHistory.Clear();
        UpdateHistoryButtons();
        _projectPath = null;
        _oudia = null;
        ClearOudiaControls();
        _selectionStart = _selectionEnd = null;
        RefreshAll();
    }

    private async void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "発車標プロジェクト (*.dbs)|*.dbs|JSON (*.json)|*.json" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            _project = await ProjectStore.LoadAsync(dialog.FileName);
            _undoHistory.Clear();
            _redoHistory.Clear();
            UpdateHistoryButtons();
            _projectPath = dialog.FileName;
            _selectionStart = _selectionEnd = null;
            RefreshAll();
            if (File.Exists(_project.OudiaFilePath))
                await LoadOudiaAsync(_project.OudiaFilePath, restoreSavedSelection: true, showErrors: true);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "読み込みエラー", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void SaveProject_Click(object sender, RoutedEventArgs e) => await SaveProjectAsync(saveAs: false);

    private async void SaveProjectAs_Click(object sender, RoutedEventArgs e) => await SaveProjectAsync(saveAs: true);

    private async Task<bool> SaveProjectAsync(bool saveAs)
    {
        var path = saveAs ? null : _projectPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            var dialog = new SaveFileDialog
            {
                Title = "発車標プロジェクトに名前を付けて保存",
                Filter = "発車標プロジェクト (*.dbs)|*.dbs",
                DefaultExt = ".dbs",
                AddExtension = true,
                FileName = string.IsNullOrWhiteSpace(_projectPath) ? "board.dbs" : Path.GetFileName(_projectPath)
            };
            if (dialog.ShowDialog() != true) return false;
            path = dialog.FileName;
        }
        try
        {
            _project.UseRelativePaths = RelativePathsCheck.IsChecked == true;
            await ProjectStore.SaveAsync(path, _project);
            _projectPath = path;
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "保存エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private async void ImportOudia_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "OuDiaSecondV2 ファイルを選択", Filter = "OuDiaSecond V2 (*.oud2)|*.oud2" };
        if (dialog.ShowDialog() != true) return;
        await LoadOudiaAsync(dialog.FileName, restoreSavedSelection: false, showErrors: true);
    }

    private async void ReloadOudia_Click(object sender, RoutedEventArgs e)
    {
        var path = _project.OudiaFilePath;
        if (!File.Exists(path))
        {
            MessageBox.Show("このdbsファイルに保存されたOuDiaファイルが見つかりません。", "OuDia再読込", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await LoadOudiaAsync(path, restoreSavedSelection: true, showErrors: true);
    }

    private void UnlinkOudia_Click(object sender, RoutedEventArgs e)
    {
        if (_oudia is null && string.IsNullOrWhiteSpace(_project.OudiaFilePath)) return;
        CaptureHistory();
        _oudia = null;
        _project.OudiaFilePath = "";
        _project.OudiaDiagramName = "";
        _project.OudiaStationName = "";
        _project.OudiaDirection = "下り";
        ClearOudiaControls();
        ImportSummary.Text = "OuDiaファイルとの紐付けを解除しました（読み込み済みの列車情報は保持しています）。";
        RenderCurrentScene();
    }

    private async Task LoadOudiaAsync(string path, bool restoreSavedSelection, bool showErrors)
    {
        try
        {
            _oudia = await new OudiaSecondV2Importer().ImportAsync(path);
            _project.OudiaFilePath = Path.GetFullPath(path);
            OudiaFilePathBox.Text = _project.OudiaFilePath;
            _loadingOudiaControls = true;
            StyleTrainTypeBox.ItemsSource = _oudia.TrainTypes;
            DiagramCombo.ItemsSource = _oudia.Diagrams.Select(item => item.Name).ToList();
            StationCombo.ItemsSource = _oudia.Stations.Select(item => item.Name).ToList();
            DirectionCombo.ItemsSource = new[] { "下り", "上り" };
            DiagramCombo.SelectedItem = restoreSavedSelection ? _project.OudiaDiagramName : null;
            StationCombo.SelectedItem = restoreSavedSelection ? _project.OudiaStationName : null;
            DirectionCombo.SelectedItem = restoreSavedSelection ? _project.OudiaDirection : null;
            if (DiagramCombo.SelectedIndex < 0) DiagramCombo.SelectedIndex = 0;
            if (StationCombo.SelectedIndex < 0) StationCombo.SelectedIndex = 0;
            if (DirectionCombo.SelectedIndex < 0) DirectionCombo.SelectedIndex = 0;
            _loadingOudiaControls = false;
            ApplyOudiaSelection();
        }
        catch (Exception ex)
        {
            _loadingOudiaControls = false;
            if (showErrors) MessageBox.Show(ex.Message, "読み込みエラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OudiaSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingOudiaControls) ApplyOudiaSelection();
    }

    private void ApplyOudiaSelection()
    {
        if (_oudia is null || DiagramCombo.SelectedItem is not string diagram ||
            StationCombo.SelectedIndex < 0 || DirectionCombo.SelectedItem is not string directionLabel) return;
        _project.OudiaDiagramName = diagram;
        _project.OudiaStationName = StationCombo.SelectedItem as string ?? "";
        _project.OudiaDirection = directionLabel;
        var connectedStationIndices = _oudia.GetConnectedStationIndices(StationCombo.SelectedIndex);
        var platformChoices = connectedStationIndices.SelectMany(index => _oudia.Stations[index].Tracks)
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct().ToList();
        PlatformFilter1Box.ItemsSource = platformChoices;
        PlatformFilter2Box.ItemsSource = platformChoices;
        PhasePlatform1Box.ItemsSource = platformChoices;
        PhasePlatform2Box.ItemsSource = platformChoices;
        var direction = directionLabel == "上り" ? "Nobori" : "Kudari";
        var previous = _project.Departures.ToList();
        // 通過列車もプロジェクト内には保持し、表示の有無だけを設定で切り替える。
        // これにより、非表示へ切り替えても手入力した編成両数・備考が失われない。
        // 番線指定時は方向選択を使わず、同じ実駅に接続された分岐側も含めて全方面から取得する。
        var imported = (_project.FilterByPlatforms
            ? _oudia.GetDeparturesAllDirections(diagram, StationCombo.SelectedIndex, includePassing: true)
            : _oudia.GetDepartures(diagram, StationCombo.SelectedIndex, direction, includePassing: true)).ToList();
        OudiaDepartureEdits.Restore(imported, previous);
        _project.Departures = imported;
        _project.StationName = StationCombo.SelectedItem as string ?? _project.StationName;
        var board = _project.Scenes.FirstOrDefault(scene => scene.IsDepartureBoard);
        if (board is null)
        {
            board = new BoardScene { Name = "時刻表表示", IsDepartureBoard = true };
            _project.Scenes.Add(board);
        }
        if (board.Tiles.Count == 0) CreateDepartureBoardTemplate(board);
        if (_project.Rules.All(rule => rule.SceneId != board.Id))
            _project.Rules.Add(new DisplayRule
            {
                Name = "OuDia時刻表",
                Start = new TimeOnly(0, 0),
                End = new TimeOnly(0, 0),
                SceneId = board.Id,
                Priority = 1
            });
        var visibleCount = DepartureDisplayService.GetVisibleDepartures(_project).Count();
        var directionSummary = _project.FilterByPlatforms ? "全方面（番線指定）" : directionLabel;
        ImportSummary.Text = $"{_oudia.RouteName} / {diagram} / {StationCombo.SelectedItem} / {directionSummary} / 表示{visibleCount}本（取得{_project.Departures.Count}本）";
        DepartureList.ItemsSource = null;
        DepartureList.ItemsSource = _project.Departures;
        StationNameBox.Text = _project.StationName;
        _selectionStart = _selectionEnd = null;
        RefreshAll(board);
    }

    private void ApplyDepartureDisplaySettings_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        _project.IncludePassingTrains = IncludePassingTrainsCheck.IsChecked == true;
        _project.ShowPassingTrainTimes = ShowPassingTrainTimesCheck.IsChecked == true;
        _project.ShowPassingTextInDestination = ShowPassingTextInDestinationCheck.IsChecked == true;
        _project.PassingDestinationText = PassingDestinationTextBox.Text;
        _project.HidePassingTrainType = HidePassingTrainTypeCheck.IsChecked == true;
        _project.CollapseConsecutivePassingTrains = CollapseConsecutivePassingTrainsCheck.IsChecked == true;
        _project.OnlyShowConsecutivePassingTrains = OnlyShowConsecutivePassingTrainsCheck.IsChecked == true;
        _project.MinimumConsecutivePassingCount = int.TryParse(MinimumConsecutivePassingCountBox.Text, out var minimumPassingCount)
            ? Math.Clamp(minimumPassingCount, 2, 99) : 2;
        MinimumConsecutivePassingCountBox.Text = _project.MinimumConsecutivePassingCount.ToString(CultureInfo.InvariantCulture);
        _project.FilterByPlatforms = FilterByPlatformsCheck.IsChecked == true;
        _project.PlatformFilter1 = PlatformFilter1Box.Text.Trim();
        _project.PlatformFilter2 = PlatformFilter2Box.Text.Trim();
        _project.ShowPlatformSuffix = ShowPlatformSuffixCheck.IsChecked == true;
        _project.LeftArrowPlatforms = LeftArrowPlatformsBox.Text.Trim();
        _project.RightArrowPlatforms = RightArrowPlatformsBox.Text.Trim();
        ApplyOudiaSelection();
        RefreshPhaseOutput();
    }

    private void DepartureList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var departure = DepartureList.SelectedItem as Departure;
        DepartureTimeBox.Text = departure is null ? "" : departure.DepartureTime.ToString(@"hh\:mm\:ss");
        ArrivalTimeBox.Text = departure?.ArrivalTime?.ToString(@"hh\:mm\:ss") ?? "";
        DepartureTrainNumberBox.Text = departure?.TrainNumber ?? "";
        DepartureTypeBox.Text = departure?.Type ?? "";
        DepartureDestinationBox.Text = departure?.Destination ?? "";
        DeparturePlatformBox.Text = departure?.Platform ?? "";
        DepartureTrainNameBox.Text = departure?.TrainName ?? "";
        DepartureTrainNameNumberBox.Text = departure?.TrainNameNumber ?? "";
        FormationCarsBox.Text = (departure?.FormationCars ?? 0).ToString(CultureInfo.InvariantCulture);
        DepartureDelayBox.Text = (departure?.EffectiveDelaySeconds ?? 0).ToString(CultureInfo.InvariantCulture);
        DepartureRemarksBox.Text = departure?.Remarks ?? "";
        DepartureIsPassingCheck.IsChecked = departure?.IsPassing ?? false;
    }

    private void ExternalTrainControlEnabledCheck_Click(object sender, RoutedEventArgs e)
    {
        var enabled = ExternalTrainControlEnabledCheck.IsChecked == true;
        if (_externalTrainControlEnabled == enabled) return;
        _externalTrainControlEnabled = enabled;
        UpdateExternalTrainControlState();
    }

    private void UpdateExternalTrainControlState()
    {
        if (_externalTrainControlEnabled)
        {
            if (_externalTrainControlServer is null)
            {
                _externalTrainControlServer = new ExternalTrainControlServer(HandleExternalTrainRequestAsync);
                _externalTrainControlServer.Start();
            }
            ExternalTrainControlStatusText.Text =
                @"待受中: \\.\pipe\DepartureBoardMaker.TrainControl.v1（同一ユーザーのみ）";
            ExternalTrainControlStatusText.Foreground = Brushes.LightGreen;
        }
        else
        {
            _externalTrainControlServer?.Dispose();
            _externalTrainControlServer = null;
            ExternalTrainControlStatusText.Text = "外部連携は無効です。";
            ExternalTrainControlStatusText.Foreground = Brushes.Gray;
        }
    }

    private void ApplyDepartureDetails_Click(object sender, RoutedEventArgs e)
    {
        if (DepartureList.SelectedItem is not Departure departure) return;
        if (!TryParseClock(DepartureTimeBox.Text, out var departureTime) ||
            (!string.IsNullOrWhiteSpace(ArrivalTimeBox.Text) && !TryParseClock(ArrivalTimeBox.Text, out _)))
        {
            MessageBox.Show("発時刻と着時刻は HH:mm または HH:mm:ss で入力してください。", "列車編集",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CaptureHistory();
        departure.DepartureTime = departureTime;
        departure.ArrivalTime = string.IsNullOrWhiteSpace(ArrivalTimeBox.Text)
            ? null : TryParseClock(ArrivalTimeBox.Text, out var arrivalTime) ? arrivalTime : null;
        departure.TrainNumber = DepartureTrainNumberBox.Text.Trim();
        departure.Type = DepartureTypeBox.Text.Trim();
        departure.Destination = DepartureDestinationBox.Text.Trim();
        departure.Platform = DeparturePlatformBox.Text.Trim();
        departure.TrainName = DepartureTrainNameBox.Text.Trim();
        departure.TrainNameNumber = DepartureTrainNameNumberBox.Text.Trim();
        departure.FormationCars = int.TryParse(FormationCarsBox.Text, out var cars) ? Math.Clamp(cars, 0, 99) : 0;
        departure.DelaySeconds = int.TryParse(DepartureDelayBox.Text, out var delay) ? Math.Clamp(delay, 0, 86400) : 0;
        departure.DelayMinutes = departure.DelaySeconds / 60;
        departure.Remarks = DepartureRemarksBox.Text;
        departure.IsPassing = DepartureIsPassingCheck.IsChecked == true;
        _project.Departures = _project.Departures.OrderBy(item => item.DepartureTime).ToList();
        DepartureList.ItemsSource = null;
        DepartureList.ItemsSource = _project.Departures;
        DepartureList.SelectedItem = departure;
        RefreshPhaseOutput();
    }

    private void CopyRemarksToMatchingDepartures_Click(object sender, RoutedEventArgs e)
    {
        if (DepartureList.SelectedItem is not Departure source) return;
        var attributes = DepartureMatchAttributes.None;
        if (RemarksMatchTypeCheck.IsChecked == true) attributes |= DepartureMatchAttributes.TrainType;
        if (RemarksMatchDestinationCheck.IsChecked == true) attributes |= DepartureMatchAttributes.Destination;
        if (RemarksMatchPlatformCheck.IsChecked == true) attributes |= DepartureMatchAttributes.Platform;
        if (RemarksMatchTrainNameCheck.IsChecked == true) attributes |= DepartureMatchAttributes.TrainName;
        if (RemarksMatchPassCheck.IsChecked == true) attributes |= DepartureMatchAttributes.StopOrPass;
        if (RemarksMatchRemarksCheck.IsChecked == true) attributes |= DepartureMatchAttributes.Remarks;
        if (RemarksMatchFormationCheck.IsChecked == true) attributes |= DepartureMatchAttributes.FormationCars;
        if (attributes == DepartureMatchAttributes.None)
        {
            MessageBox.Show("一致条件に使用する属性を1つ以上選択してください。", "列車備考のコピー",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CaptureHistory();
        var mode = RemarksMatchOrRadio.IsChecked == true ? DepartureMatchMode.Or : DepartureMatchMode.And;
        var count = DepartureRemarksCopyService.CopyRemarks(_project.Departures, source,
            DepartureRemarksBox.Text, attributes, mode);
        DepartureList.Items.Refresh();
        DepartureList.SelectedItem = source;
        RefreshPhaseOutput();
        MessageBox.Show($"選択列車を含む{count}本の列車へ備考をコピーしました。", "列車備考のコピー",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void CopyFormationCarsToMatchingDepartures_Click(object sender, RoutedEventArgs e)
    {
        if (DepartureList.SelectedItem is not Departure source) return;

        const string title = "編成両数のコピー";
        var attributes = DepartureMatchAttributes.None;
        foreach (var check in FormationMatchAttributesPanel.Children.OfType<CheckBox>())
            if (check.IsChecked == true && check.Tag is DepartureMatchAttributes attribute)
                attributes |= attribute;

        if (attributes == DepartureMatchAttributes.None)
        {
            MessageBox.Show("一致条件に使用する属性を1つ以上選択してください。", title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!int.TryParse(FormationCarsBox.Text, out var cars) || cars is < 0 or > 99)
        {
            MessageBox.Show("編成両数は0～99の整数で入力してください（0は未設定）。", title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CaptureHistory();
        var mode = FormationMatchOrRadio.IsChecked == true ? DepartureMatchMode.Or : DepartureMatchMode.And;
        var count = DepartureRemarksCopyService.CopyFormationCars(_project.Departures, source, cars,
            attributes, mode);
        DepartureList.Items.Refresh();
        DepartureList.SelectedItem = source;
        RefreshPhaseOutput();
        MessageBox.Show($"選択列車を含む{count}本の列車へ編成両数をコピーしました。", title,
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void TypeDisplayRuleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var rule = TypeDisplayRuleList.SelectedItem as TrainTypeDisplayRule;
        TypeDisplayTrainTypeBox.Text = rule?.TrainType ?? "";
        TypeDisplayHideTrainCheck.IsChecked = rule?.HideTrain ?? false;
        TypeDisplayInDestinationCheck.IsChecked = rule?.ShowTypeInDestination ?? false;
        TypeDisplayHideTypeCheck.IsChecked = rule?.HideType ?? false;
        TypeDisplayHideTimeCheck.IsChecked = rule?.HideTime ?? false;
    }

    private void AddTypeDisplayRule_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        var rule = new TrainTypeDisplayRule { TrainType = "列車種別" };
        _project.TrainTypeDisplayRules.Add(rule);
        TypeDisplayRuleList.Items.Refresh();
        TypeDisplayRuleList.SelectedItem = rule;
    }

    private void DeleteTypeDisplayRule_Click(object sender, RoutedEventArgs e)
    {
        if (TypeDisplayRuleList.SelectedItem is not TrainTypeDisplayRule rule) return;
        CaptureHistory();
        _project.TrainTypeDisplayRules.Remove(rule);
        TypeDisplayRuleList.Items.Refresh();
        TypeDisplayRuleList.SelectedItem = _project.TrainTypeDisplayRules.FirstOrDefault();
        RefreshPhaseOutput();
    }

    private void ApplyTypeDisplayRule_Click(object sender, RoutedEventArgs e)
    {
        if (TypeDisplayRuleList.SelectedItem is not TrainTypeDisplayRule rule || string.IsNullOrWhiteSpace(TypeDisplayTrainTypeBox.Text)) return;
        CaptureHistory();
        rule.TrainType = TypeDisplayTrainTypeBox.Text.Trim();
        rule.HideTrain = TypeDisplayHideTrainCheck.IsChecked == true;
        rule.ShowTypeInDestination = TypeDisplayInDestinationCheck.IsChecked == true;
        rule.HideType = TypeDisplayHideTypeCheck.IsChecked == true;
        rule.HideTime = TypeDisplayHideTimeCheck.IsChecked == true;
        TypeDisplayRuleList.Items.Refresh();
        RefreshPhaseOutput();
    }

    private void AddScene_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        var scene = new BoardScene { Name = $"シーン {_project.Scenes.Count + 1}" };
        ProjectStore.Normalize(scene);
        _project.Scenes.Add(scene);
        _selectionStart = _selectionEnd = null;
        RefreshAll(scene);
    }

    private void DuplicateScene_Click(object sender, RoutedEventArgs e)
    {
        if (SceneList.SelectedItem is not BoardScene source) return;
        CaptureHistory();
        var clone = ProjectStore.CloneScene(source);
        clone.IsDepartureBoard = false;
        var index = _project.Scenes.IndexOf(source);
        _project.Scenes.Insert(index + 1, clone);
        _selectionStart = _selectionEnd = null;
        RefreshAll(clone);
    }

    private void DeleteScene_Click(object sender, RoutedEventArgs e)
    {
        if (SceneList.SelectedItem is not BoardScene scene) return;
        if (_project.Scenes.Count <= 1)
        {
            MessageBox.Show("最後のシーンは削除できません。", "シーン削除", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CaptureHistory();
        var index = _project.Scenes.IndexOf(scene);
        _project.Scenes.Remove(scene);
        _project.Rules.RemoveAll(rule => rule.SceneId == scene.Id);
        foreach (var phase in _project.DeparturePhaseRules.Where(phase => phase.SceneId == scene.Id))
        {
            phase.UseSceneOverride = false;
            phase.SceneId = "";
        }
        _selectionStart = _selectionEnd = null;
        RefreshAll(_project.Scenes[Math.Min(index, _project.Scenes.Count - 1)]);
    }

    private void MoveSceneUp_Click(object sender, RoutedEventArgs e) => MoveSelectedScene(-1);

    private void MoveSceneDown_Click(object sender, RoutedEventArgs e) => MoveSelectedScene(1);

    private void MoveSelectedScene(int direction)
    {
        if (SceneList.SelectedItem is not BoardScene scene) return;
        var index = _project.Scenes.IndexOf(scene);
        var target = index + direction;
        if (target < 0 || target >= _project.Scenes.Count) return;
        CaptureHistory();
        _project.Scenes.RemoveAt(index);
        _project.Scenes.Insert(target, scene);
        RefreshAll(scene);
    }

    private void RenameScene_Click(object sender, RoutedEventArgs e)
    {
        if (SceneList.SelectedItem is not BoardScene scene || string.IsNullOrWhiteSpace(SceneNameBox.Text)) return;
        CaptureHistory();
        scene.Name = SceneNameBox.Text.Trim();
        SceneList.Items.Refresh();
        RuleSceneCombo.Items.Refresh();
        RenderCurrentScene();
    }

    private void SceneList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SceneNameBox.Text = (SceneList.SelectedItem as BoardScene)?.Name ?? "";
        RefreshFrameList();
        _selectionStart = _selectionEnd = null;
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void RefreshFrameList(BoardFrame? selected = null, bool periodic = false)
    {
        if (SceneList.SelectedItem is not BoardScene scene)
        {
            FrameList.ItemsSource = null;
            PeriodicFrameList.ItemsSource = null;
            FrameNameBox.Text = "";
            return;
        }
        ProjectStore.Normalize(scene);
        _changingFrameSelection = true;
        FrameList.ItemsSource = null;
        FrameList.ItemsSource = scene.Frames;
        PeriodicFrameList.ItemsSource = null;
        PeriodicFrameList.ItemsSource = scene.PeriodicFrames;
        var rowOptions = Enumerable.Range(0, _project.Rows).Select(row => new FrameRowOption(row, $"{row + 1}行目"))
            .Prepend(new FrameRowOption(-1, "全行")).ToList();
        FrameTargetRowCombo.ItemsSource = rowOptions;
        PeriodicFrameTargetRowCombo.ItemsSource = rowOptions;
        FrameSyncRowCombo.ItemsSource = rowOptions.Select(option => option.Row < 0
            ? new FrameRowOption(-1, "同期しない") : option).ToList();
        FramePhaseCombo.ItemsSource = _project.DeparturePhaseRules
            .Select(rule => new FramePhaseOption(rule.Id, rule.Name)).Prepend(new FramePhaseOption("", "常時表示")).ToList();
        FrameSyncTargetCombo.ItemsSource = scene.Frames;
        _editingPeriodicFrame = periodic && selected is not null;
        if (_editingPeriodicFrame) PeriodicFrameList.SelectedItem = selected;
        else FrameList.SelectedItem = selected ?? scene.Frames.FirstOrDefault();
        _changingFrameSelection = false;
        if (_editingPeriodicFrame) UpdatePeriodicFrameEditor();
        else UpdateNormalFrameEditor();
    }

    private void FrameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingFrameSelection || FrameList.SelectedItem is not BoardFrame) return;
        _changingFrameSelection = true;
        PeriodicFrameList.SelectedItem = null;
        _changingFrameSelection = false;
        _editingPeriodicFrame = false;
        UpdateNormalFrameEditor();
        _selectionStart = _selectionEnd = null;
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void UpdateNormalFrameEditor()
    {
        var frame = FrameList.SelectedItem as BoardFrame;
        FrameNameBox.Text = frame?.Name ?? "";
        FrameDurationBox.Text = (frame?.DurationSeconds ?? 2).ToString("0.##", CultureInfo.InvariantCulture);
        FrameTargetRowCombo.SelectedItem = (FrameTargetRowCombo.ItemsSource as IEnumerable<FrameRowOption>)?
            .FirstOrDefault(option => option.Row == (frame?.TargetRow ?? -1));
        FrameShiftRowsDownCheck.IsChecked = frame?.ShiftRowsDownOnInterrupt ?? false;
        FrameShiftRowsDownCountBox.Text = (frame?.ShiftRowsDownCount ?? 1)
            .ToString(CultureInfo.InvariantCulture);
        FrameWaitMarqueeCheck.IsChecked = frame?.WaitForMarqueeCompletion ?? false;
        FramePhaseCombo.SelectedItem = (FramePhaseCombo.ItemsSource as IEnumerable<FramePhaseOption>)?
            .FirstOrDefault(option => option.Id == (frame?.RequiredPhaseRuleId ?? ""));
        FrameSyncRowCombo.SelectedItem = (FrameSyncRowCombo.ItemsSource as IEnumerable<FrameRowOption>)?
            .FirstOrDefault(option => option.Row == (frame?.SyncTargetRow ?? -1));
        FrameSyncTargetCombo.SelectedItem = CurrentScene?.Frames.FirstOrDefault(item => item.Id == frame?.SyncTargetFrameId);
    }

    private void PeriodicFrameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingFrameSelection || PeriodicFrameList.SelectedItem is not BoardFrame) return;
        _changingFrameSelection = true;
        FrameList.SelectedItem = null;
        _changingFrameSelection = false;
        _editingPeriodicFrame = true;
        UpdatePeriodicFrameEditor();
        _selectionStart = _selectionEnd = null;
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void UpdatePeriodicFrameEditor()
    {
        var frame = PeriodicFrameList.SelectedItem as BoardFrame;
        PeriodicFrameNameBox.Text = frame?.Name ?? "";
        PeriodicFrameIntervalBox.Text = (frame?.PeriodicIntervalSeconds ?? 30).ToString("0.##", CultureInfo.InvariantCulture);
        PeriodicFrameDurationBox.Text = (frame?.DurationSeconds ?? 2).ToString("0.##", CultureInfo.InvariantCulture);
        PeriodicFramePriorityBox.Text = (frame?.PeriodicPriority ?? 0).ToString(CultureInfo.InvariantCulture);
        PeriodicFrameTargetRowCombo.SelectedItem = (PeriodicFrameTargetRowCombo.ItemsSource as IEnumerable<FrameRowOption>)?
            .FirstOrDefault(option => option.Row == (frame?.TargetRow ?? -1));
        PeriodicFrameShiftRowsDownCheck.IsChecked = frame?.ShiftRowsDownOnInterrupt ?? false;
        PeriodicFrameShiftRowsDownCountBox.Text = (frame?.ShiftRowsDownCount ?? 1)
            .ToString(CultureInfo.InvariantCulture);
        PeriodicFrameWaitMarqueeCheck.IsChecked = frame?.WaitForMarqueeCompletion ?? false;
    }

    private void AddFrame_Click(object sender, RoutedEventArgs e)
    {
        if (SceneList.SelectedItem is not BoardScene scene) return;
        CaptureHistory();
        var frame = new BoardFrame { Name = $"表示 {scene.Frames.Count + 1}" };
        scene.Frames.Add(frame);
        RefreshFrameList(frame);
    }

    private void AddPeriodicFrame_Click(object sender, RoutedEventArgs e)
    {
        if (SceneList.SelectedItem is not BoardScene scene) return;
        CaptureHistory();
        var frame = new BoardFrame
        {
            Name = $"定期割込み {scene.PeriodicFrames.Count + 1}", PeriodicIntervalSeconds = 30,
            WaitForMarqueeCompletion = true
        };
        scene.PeriodicFrames.Add(frame);
        RefreshFrameList(frame, periodic: true);
    }

    private void DuplicatePeriodicFrame_Click(object sender, RoutedEventArgs e)
    {
        if (SceneList.SelectedItem is not BoardScene scene || PeriodicFrameList.SelectedItem is not BoardFrame source) return;
        CaptureHistory();
        var clone = ProjectStore.CloneFrame(source);
        var index = scene.PeriodicFrames.IndexOf(source);
        scene.PeriodicFrames.Insert(index + 1, clone);
        RefreshFrameList(clone, periodic: true);
    }

    private void DeletePeriodicFrame_Click(object sender, RoutedEventArgs e)
    {
        if (SceneList.SelectedItem is not BoardScene scene || PeriodicFrameList.SelectedItem is not BoardFrame frame) return;
        CaptureHistory();
        var index = scene.PeriodicFrames.IndexOf(frame);
        scene.PeriodicFrames.Remove(frame);
        if (scene.PeriodicFrames.Count > 0)
            RefreshFrameList(scene.PeriodicFrames[Math.Min(index, scene.PeriodicFrames.Count - 1)], periodic: true);
        else
            RefreshFrameList(scene.Frames.FirstOrDefault());
    }

    private void ApplyPeriodicFrame_Click(object sender, RoutedEventArgs e)
    {
        if (PeriodicFrameList.SelectedItem is not BoardFrame frame) return;
        CaptureHistory();
        frame.Name = string.IsNullOrWhiteSpace(PeriodicFrameNameBox.Text) ? frame.Name : PeriodicFrameNameBox.Text.Trim();
        frame.DurationSeconds = double.TryParse(PeriodicFrameDurationBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var duration)
            ? Math.Clamp(duration, 0.2, 3600) : 2;
        frame.PeriodicIntervalSeconds = double.TryParse(PeriodicFrameIntervalBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var interval)
            ? Math.Clamp(interval, frame.DurationSeconds, 86400) : 30;
        frame.PeriodicPriority = int.TryParse(PeriodicFramePriorityBox.Text, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var priority) ? Math.Clamp(priority, -10000, 10000) : 0;
        frame.TargetRow = (PeriodicFrameTargetRowCombo.SelectedItem as FrameRowOption)?.Row ?? -1;
        frame.ShiftRowsDownOnInterrupt = frame.TargetRow >= 0 &&
                                         PeriodicFrameShiftRowsDownCheck.IsChecked == true;
        frame.ShiftRowsDownCount = int.TryParse(PeriodicFrameShiftRowsDownCountBox.Text,
            NumberStyles.Integer, CultureInfo.InvariantCulture, out var shiftCount)
            ? Math.Clamp(shiftCount, 1, Math.Max(1, _project.Rows)) : 1;
        frame.WaitForMarqueeCompletion = PeriodicFrameWaitMarqueeCheck.IsChecked == true;
        PeriodicFrameIntervalBox.Text = frame.PeriodicIntervalSeconds.ToString("0.##", CultureInfo.InvariantCulture);
        PeriodicFrameList.Items.Refresh();
        RenderCurrentScene();
    }

    private void DuplicateFrame_Click(object sender, RoutedEventArgs e)
    {
        if (SceneList.SelectedItem is not BoardScene scene || FrameList.SelectedItem is not BoardFrame source) return;
        CaptureHistory();
        var clone = ProjectStore.CloneFrame(source);
        var index = scene.Frames.IndexOf(source);
        scene.Frames.Insert(index + 1, clone);
        RefreshFrameList(clone);
    }

    private void DeleteFrame_Click(object sender, RoutedEventArgs e)
    {
        if (SceneList.SelectedItem is not BoardScene scene || FrameList.SelectedItem is not BoardFrame frame) return;
        if (scene.Frames.Count <= 1)
        {
            MessageBox.Show("最後のフレームは削除できません。", "フレーム削除", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CaptureHistory();
        var index = scene.Frames.IndexOf(frame);
        scene.Frames.Remove(frame);
        RefreshFrameList(scene.Frames[Math.Min(index, scene.Frames.Count - 1)]);
    }

    private void MoveFrameUp_Click(object sender, RoutedEventArgs e) => MoveSelectedFrame(-1);
    private void MoveFrameDown_Click(object sender, RoutedEventArgs e) => MoveSelectedFrame(1);

    private void MoveSelectedFrame(int direction)
    {
        if (SceneList.SelectedItem is not BoardScene scene || FrameList.SelectedItem is not BoardFrame frame) return;
        var index = scene.Frames.IndexOf(frame);
        var target = index + direction;
        if (target < 0 || target >= scene.Frames.Count) return;
        CaptureHistory();
        scene.Frames.RemoveAt(index);
        scene.Frames.Insert(target, frame);
        RefreshFrameList(frame);
    }

    private void ApplyFrame_Click(object sender, RoutedEventArgs e)
    {
        if (FrameList.SelectedItem is not BoardFrame frame) return;
        CaptureHistory();
        frame.Name = string.IsNullOrWhiteSpace(FrameNameBox.Text) ? frame.Name : FrameNameBox.Text.Trim();
        frame.DurationSeconds = double.TryParse(FrameDurationBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? Math.Clamp(seconds, 0.2, 3600) : 2;
        frame.TargetRow = (FrameTargetRowCombo.SelectedItem as FrameRowOption)?.Row ?? -1;
        frame.ShiftRowsDownOnInterrupt = frame.TargetRow >= 0 && FrameShiftRowsDownCheck.IsChecked == true;
        frame.ShiftRowsDownCount = int.TryParse(FrameShiftRowsDownCountBox.Text,
            NumberStyles.Integer, CultureInfo.InvariantCulture, out var shiftCount)
            ? Math.Clamp(shiftCount, 1, Math.Max(1, _project.Rows)) : 1;
        frame.WaitForMarqueeCompletion = FrameWaitMarqueeCheck.IsChecked == true;
        frame.RequiredPhaseRuleId = (FramePhaseCombo.SelectedItem as FramePhaseOption)?.Id ?? "";
        frame.SyncTargetRow = (FrameSyncRowCombo.SelectedItem as FrameRowOption)?.Row ?? -1;
        frame.SyncTargetFrameId = frame.SyncTargetRow >= 0
            ? (FrameSyncTargetCombo.SelectedItem as BoardFrame)?.Id ?? "" : "";
        FrameList.Items.Refresh();
        RenderCurrentScene();
    }

    private void ToggleClock_Click(object sender, RoutedEventArgs e)
    {
        _clock.Toggle();
        UpdateClockDisplay();
    }

    private void StepBack_Click(object sender, RoutedEventArgs e)
    {
        _simulationTimeInputDirty = false;
        _clock.Step(TimeSpan.FromMinutes(-1));
        UpdateClockAndPreview();
    }

    private void StepForward_Click(object sender, RoutedEventArgs e)
    {
        _simulationTimeInputDirty = false;
        _clock.Step(TimeSpan.FromMinutes(1));
        UpdateClockAndPreview();
    }

    private void SetSimulationTime_Click(object sender, RoutedEventArgs e)
        => ApplySimulationTimeInput();

    private void SimulationTimeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_updatingSimulationTimeText) _simulationTimeInputDirty = true;
    }

    private void SimulationTimeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ApplySimulationTimeInput();
        e.Handled = true;
    }

    private bool ApplySimulationTimeInput()
    {
        if (!TryParseClock(SimulationTimeBox.Text, out var time))
        {
            MessageBox.Show("時刻を HH:mm または HH:mm:ss で入力してください。", "シミュレーション時刻", MessageBoxButton.OK, MessageBoxImage.Information);
            SimulationTimeBox.Focus();
            SimulationTimeBox.SelectAll();
            return false;
        }
        _simulationTimeInputDirty = false;
        _clock.SetTime(time);
        UpdateClockAndPreview();
        return true;
    }

    private void UseSystemTime_Click(object sender, RoutedEventArgs e)
    {
        _simulationTimeInputDirty = false;
        _clock.UseSystemTime();
        UpdateClockAndPreview();
    }

    private void SpeedCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SpeedCombo.SelectedItem is not SpeedOption option) return;
        _clock.SetSpeed(option.Multiplier);
        UpdateClockDisplay();
    }

    private void ApplySpeed_Click(object sender, RoutedEventArgs e) => ApplySpeedInput();

    private void SpeedCombo_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ApplySpeedInput();
        e.Handled = true;
    }

    private bool ApplySpeedInput()
    {
        var value = SpeedCombo.Text.Trim();
        if (value.EndsWith("倍", StringComparison.Ordinal)) value = value[..^1].Trim();
        value = value.TrimStart('×', 'x', 'X').Trim();
        if ((!double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var multiplier) &&
             !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out multiplier)) ||
            multiplier <= 0 || double.IsNaN(multiplier) || double.IsInfinity(multiplier))
        {
            MessageBox.Show("倍率は 0 より大きい数値で入力してください。例: 2.5",
                "シミュレーション倍率", MessageBoxButton.OK, MessageBoxImage.Information);
            SpeedCombo.Focus();
            return false;
        }

        _clock.SetSpeed(multiplier);
        SpeedCombo.Text = $"{multiplier.ToString("G15", CultureInfo.CurrentCulture)}倍";
        UpdateClockDisplay();
        return true;
    }

    private void UpdateClockAndPreview()
    {
        UpdateClockDisplay();
        if (!_isEditing) RenderCurrentScene();
        var scene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
        _displayWindow?.UpdateDisplay(_project, scene, _clock.Current,
            _displayControlClock.Current.TimeOfDay);
    }

    private void UpdateClockDisplay()
    {
        ClockText.Text = $"{_clock.Current:HH:mm:ss}  ×{_clock.SpeedMultiplier.ToString("G15", CultureInfo.CurrentCulture)}";
        DisplayControlClockText.Text = $"表示制御 {_displayControlClock.Current:HH:mm:ss}";
        if (!SimulationTimeBox.IsKeyboardFocusWithin && !_simulationTimeInputDirty)
        {
            _updatingSimulationTimeText = true;
            SimulationTimeBox.Text = _clock.Current.ToString("HH:mm:ss");
            _updatingSimulationTimeText = false;
        }
        ClockToggleButton.Content = _clock.IsRunning ? "一時停止" : "再生";
    }

    private void PhaseRuleList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePhaseRuleEditor();

    private void UpdatePhaseRuleEditor()
    {
        var rule = PhaseRuleList.SelectedItem as DeparturePhaseRule;
        PhaseRuleEditorPanel.IsEnabled = rule is not null;
        if (rule is null) return;
        PhaseEnabledCheck.IsChecked = rule.Enabled;
        PhaseNameBox.Text = rule.Name;
        PhaseTargetCombo.SelectedItem = _phaseTargetOptions.First(option => option.Target == rule.Target);
        PhaseTimeBasisCombo.SelectedItem = _phaseTimeBasisOptions.First(option => option.Basis == rule.TimeBasis);
        PhasePlatform1Box.Text = rule.Platform1;
        PhasePlatform2Box.Text = rule.Platform2;
        PhaseStartBox.Text = rule.RelativeStartSeconds.ToString(CultureInfo.InvariantCulture);
        PhaseEndBox.Text = rule.RelativeEndSeconds.ToString(CultureInfo.InvariantCulture);
        PhaseStatusTextBox.Text = rule.StatusText;
        PhaseTextColorBox.Text = rule.TextColor;
        PhaseBackgroundColorBox.Text = rule.BackgroundColor;
        PhaseBoldCheck.IsChecked = rule.Bold;
        PhaseAnimationCombo.SelectedItem = _phaseAnimationOptions.First(option => option.AnimationType == rule.AnimationType);
        PhaseAnimationIntervalBox.Text = rule.AnimationIntervalSeconds.ToString("0.##", CultureInfo.InvariantCulture);
        PhaseBlinkVisibleSecondsBox.Text = rule.BlinkVisibleSeconds?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        PhaseBlinkHiddenSecondsBox.Text = rule.BlinkHiddenSeconds?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        PhaseSceneOverrideCheck.IsChecked = rule.UseSceneOverride;
        PhaseHideDepartureCheck.IsChecked = rule.HideDeparture;
        PhaseSceneCombo.SelectedItem = _project.Scenes.FirstOrDefault(scene => scene.Id == rule.SceneId);
        PhasePriorityBox.Text = rule.Priority.ToString(CultureInfo.InvariantCulture);
    }

    private void ApplyRowAdvanceSeconds_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        _project.DepartureRowAdvanceSeconds = int.TryParse(DepartureRowAdvanceSecondsBox.Text, out var seconds)
            ? Math.Clamp(seconds, 0, 600) : 5;
        DepartureRowAdvanceSecondsBox.Text = _project.DepartureRowAdvanceSeconds.ToString(CultureInfo.InvariantCulture);
        RefreshPhaseOutput();
    }

    private void AddPhaseRule_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        var rule = new DeparturePhaseRule { Name = $"運行フェーズ {_project.DeparturePhaseRules.Count + 1}" };
        _project.DeparturePhaseRules.Add(rule);
        PhaseRuleList.Items.Refresh();
        PhaseRuleList.SelectedItem = rule;
    }

    private void DeletePhaseRule_Click(object sender, RoutedEventArgs e)
    {
        if (PhaseRuleList.SelectedItem is not DeparturePhaseRule rule) return;
        CaptureHistory();
        _project.DeparturePhaseRules.Remove(rule);
        PhaseRuleList.Items.Refresh();
        PhaseRuleList.SelectedItem = _project.DeparturePhaseRules.FirstOrDefault();
        UpdatePhaseRuleEditor();
        RefreshPhaseOutput();
    }

    private void AddDefaultPhases_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        foreach (var phase in CreateDefaultPhaseRules())
            if (_project.DeparturePhaseRules.All(item => item.Name != phase.Name))
                _project.DeparturePhaseRules.Add(phase);
        PhaseRuleList.Items.Refresh();
        PhaseRuleList.SelectedItem = _project.DeparturePhaseRules.FirstOrDefault();
        RefreshPhaseOutput();
    }

    private void ApplyPhaseRule_Click(object sender, RoutedEventArgs e)
    {
        if (PhaseRuleList.SelectedItem is not DeparturePhaseRule rule) return;
        CaptureHistory();
        rule.Enabled = PhaseEnabledCheck.IsChecked == true;
        rule.Name = string.IsNullOrWhiteSpace(PhaseNameBox.Text) ? "運行フェーズ" : PhaseNameBox.Text.Trim();
        rule.Target = (PhaseTargetCombo.SelectedItem as PhaseTargetOption)?.Target ?? DeparturePhaseTarget.All;
        rule.TimeBasis = (PhaseTimeBasisCombo.SelectedItem as PhaseTimeBasisOption)?.Basis ??
                         DeparturePhaseTimeBasis.Departure;
        rule.Platform1 = PhasePlatform1Box.Text.Trim();
        rule.Platform2 = PhasePlatform2Box.Text.Trim();
        rule.RelativeStartSeconds = int.TryParse(PhaseStartBox.Text, out var start) ? start : -30;
        rule.RelativeEndSeconds = int.TryParse(PhaseEndBox.Text, out var end) ? end : 0;
        if (rule.RelativeStartSeconds > rule.RelativeEndSeconds)
            (rule.RelativeStartSeconds, rule.RelativeEndSeconds) = (rule.RelativeEndSeconds, rule.RelativeStartSeconds);
        rule.StatusText = PhaseStatusTextBox.Text;
        rule.TextColor = NormalizeOptionalColor(PhaseTextColorBox.Text);
        rule.BackgroundColor = NormalizeOptionalColor(PhaseBackgroundColorBox.Text);
        rule.Bold = PhaseBoldCheck.IsChecked == true;
        rule.AnimationType = (PhaseAnimationCombo.SelectedItem as AnimationOption)?.AnimationType ?? TileAnimationType.None;
        rule.AnimationIntervalSeconds = double.TryParse(PhaseAnimationIntervalBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var interval)
            ? Math.Clamp(interval, 0.2, 3600) : 1;
        rule.BlinkVisibleSeconds = ParseBlinkDuration(PhaseBlinkVisibleSecondsBox.Text);
        rule.BlinkHiddenSeconds = ParseBlinkDuration(PhaseBlinkHiddenSecondsBox.Text);
        rule.UseSceneOverride = PhaseSceneOverrideCheck.IsChecked == true;
        rule.HideDeparture = PhaseHideDepartureCheck.IsChecked == true;
        rule.SceneId = (PhaseSceneCombo.SelectedItem as BoardScene)?.Id ?? "";
        rule.Priority = int.TryParse(PhasePriorityBox.Text, out var priority) ? priority : 0;
        PhaseRuleList.Items.Refresh();
        RefreshPhaseOutput();
    }

    private void RefreshPhaseOutput()
    {
        _lastPreviewSceneId = null;
        RenderCurrentScene();
        var activeScene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
        _displayWindow?.UpdateDisplay(_project, activeScene, _clock.Current,
            _displayControlClock.Current.TimeOfDay);
    }

    private void StyleRuleList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateStyleRuleEditor();

    private void UpdateStyleRuleEditor()
    {
        var rule = StyleRuleList.SelectedItem as TrainStyleRule;
        StyleRuleEditorPanel.IsEnabled = rule is not null;
        if (rule is null) return;
        StyleEnabledCheck.IsChecked = rule.Enabled;
        StyleNameBox.Text = rule.Name;
        StyleTrainTypeBox.Text = rule.TrainType;
        StyleMinimumDelayBox.Text = rule.MinimumDelayMinutes.ToString(CultureInfo.InvariantCulture);
        StyleTextColorBox.Text = rule.TextColor;
        StyleBackgroundColorBox.Text = rule.BackgroundColor;
        StyleFontMultiplierBox.Text = rule.FontSizeMultiplier.ToString("0.##", CultureInfo.InvariantCulture);
        StyleBoldCheck.IsChecked = rule.Bold;
        StylePriorityBox.Text = rule.Priority.ToString(CultureInfo.InvariantCulture);
    }

    private void AddStyleRule_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        var rule = new TrainStyleRule { Name = $"表示スタイル {_project.TrainStyleRules.Count + 1}" };
        _project.TrainStyleRules.Add(rule);
        StyleRuleList.Items.Refresh();
        StyleRuleList.SelectedItem = rule;
    }

    private void DeleteStyleRule_Click(object sender, RoutedEventArgs e)
    {
        if (StyleRuleList.SelectedItem is not TrainStyleRule rule) return;
        CaptureHistory();
        _project.TrainStyleRules.Remove(rule);
        StyleRuleList.Items.Refresh();
        StyleRuleList.SelectedItem = _project.TrainStyleRules.FirstOrDefault();
        UpdateStyleRuleEditor();
        RenderCurrentScene();
    }

    private void AddDefaultStyles_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        foreach (var style in CreateDefaultStyleRules())
            if (_project.TrainStyleRules.All(item => item.Name != style.Name))
                _project.TrainStyleRules.Add(style);
        StyleRuleList.Items.Refresh();
        StyleRuleList.SelectedItem = _project.TrainStyleRules.FirstOrDefault();
        RenderCurrentScene();
    }

    private void ApplyStyleRule_Click(object sender, RoutedEventArgs e)
    {
        if (StyleRuleList.SelectedItem is not TrainStyleRule rule) return;
        CaptureHistory();
        rule.Enabled = StyleEnabledCheck.IsChecked == true;
        rule.Name = string.IsNullOrWhiteSpace(StyleNameBox.Text) ? "表示スタイル" : StyleNameBox.Text.Trim();
        rule.TrainType = StyleTrainTypeBox.Text.Trim();
        rule.MinimumDelayMinutes = int.TryParse(StyleMinimumDelayBox.Text, out var delay) ? Math.Max(0, delay) : 0;
        rule.TextColor = NormalizeOptionalColor(StyleTextColorBox.Text);
        rule.BackgroundColor = NormalizeOptionalColor(StyleBackgroundColorBox.Text);
        rule.FontSizeMultiplier = double.TryParse(StyleFontMultiplierBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var multiplier)
            ? Math.Clamp(multiplier, 0.25, 4) : 1;
        rule.Bold = StyleBoldCheck.IsChecked == true;
        rule.Priority = int.TryParse(StylePriorityBox.Text, out var priority) ? priority : 0;
        StyleRuleList.Items.Refresh();
        RenderCurrentScene();
        var activeScene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
        _displayWindow?.UpdateDisplay(_project, activeScene, _clock.Current,
            _displayControlClock.Current.TimeOfDay);
    }

    private void RuleList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateRuleEditor();

    private void UpdateRuleEditor()
    {
        var rule = RuleList.SelectedItem as DisplayRule;
        RuleEditorPanel.IsEnabled = rule is not null;
        if (rule is null) return;
        RuleEnabledCheck.IsChecked = rule.Enabled;
        RuleNameBox.Text = rule.Name;
        RuleSceneCombo.SelectedItem = _project.Scenes.FirstOrDefault(scene => scene.Id == rule.SceneId);
        RuleTriggerCombo.SelectedItem = _triggerOptions.First(option => option.TriggerType == rule.TriggerType);
        RuleStartTimeBox.Text = rule.Start.ToString("HH:mm:ss");
        RuleEndTimeBox.Text = rule.End.ToString("HH:mm:ss");
        RuleRelativeStartBox.Text = rule.RelativeStartSeconds.ToString(CultureInfo.InvariantCulture);
        RuleRelativeEndBox.Text = rule.RelativeEndSeconds.ToString(CultureInfo.InvariantCulture);
        RuleDepartureOffsetBox.Text = rule.DepartureOffset.ToString(CultureInfo.InvariantCulture);
        RulePriorityBox.Text = rule.Priority.ToString(CultureInfo.InvariantCulture);
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        var scene = SceneList.SelectedItem as BoardScene ?? _project.Scenes.FirstOrDefault();
        if (scene is null) return;
        CaptureHistory();
        var rule = new DisplayRule
        {
            Name = $"表示ルール {_project.Rules.Count + 1}",
            Start = new TimeOnly(0, 0),
            End = new TimeOnly(0, 0),
            SceneId = scene.Id
        };
        _project.Rules.Add(rule);
        RuleList.Items.Refresh();
        RuleList.SelectedItem = rule;
    }

    private void DeleteRule_Click(object sender, RoutedEventArgs e)
    {
        if (RuleList.SelectedItem is not DisplayRule rule) return;
        CaptureHistory();
        _project.Rules.Remove(rule);
        RuleList.Items.Refresh();
        RuleList.SelectedItem = _project.Rules.FirstOrDefault();
        UpdateRuleEditor();
        UpdateClockAndPreview();
    }

    private void ApplyRule_Click(object sender, RoutedEventArgs e)
    {
        if (RuleList.SelectedItem is not DisplayRule rule || RuleSceneCombo.SelectedItem is not BoardScene scene ||
            RuleTriggerCombo.SelectedItem is not TriggerOption trigger) return;
        if (!TryParseClock(RuleStartTimeBox.Text, out var start) || !TryParseClock(RuleEndTimeBox.Text, out var end))
        {
            MessageBox.Show("開始・終了時刻を HH:mm または HH:mm:ss で入力してください。", "表示ルール", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CaptureHistory();
        rule.Enabled = RuleEnabledCheck.IsChecked == true;
        rule.Name = string.IsNullOrWhiteSpace(RuleNameBox.Text) ? "表示ルール" : RuleNameBox.Text.Trim();
        rule.SceneId = scene.Id;
        rule.TriggerType = trigger.TriggerType;
        rule.Start = TimeOnly.FromTimeSpan(start);
        rule.End = TimeOnly.FromTimeSpan(end);
        rule.RelativeStartSeconds = int.TryParse(RuleRelativeStartBox.Text, out var relativeStart) ? relativeStart : -60;
        rule.RelativeEndSeconds = int.TryParse(RuleRelativeEndBox.Text, out var relativeEnd) ? relativeEnd : 0;
        if (rule.RelativeStartSeconds > rule.RelativeEndSeconds)
            (rule.RelativeStartSeconds, rule.RelativeEndSeconds) = (rule.RelativeEndSeconds, rule.RelativeStartSeconds);
        rule.DepartureOffset = int.TryParse(RuleDepartureOffsetBox.Text, out var departureOffset) ? Math.Max(0, departureOffset) : 0;
        rule.Priority = int.TryParse(RulePriorityBox.Text, out var priority) ? priority : 0;
        RuleList.Items.Refresh();
        UpdateClockAndPreview();
    }

    private static bool TryParseClock(string value, out TimeSpan time)
    {
        var formats = new[] { @"h\:mm", @"hh\:mm", @"h\:mm\:ss", @"hh\:mm\:ss" };
        if (TimeSpan.TryParseExact(value.Trim(), formats, CultureInfo.InvariantCulture, out time) && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1))
            return true;
        time = default;
        return false;
    }

    private void ApplyBoardInfo_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        _project.StationName = string.IsNullOrWhiteSpace(StationNameBox.Text) ? "駅名未設定" : StationNameBox.Text.Trim();
        _project.NoticeText = NoticeTextBox.Text.Trim();
        RenderCurrentScene();
        var activeScene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
        _displayWindow?.UpdateDisplay(_project, activeScene, _clock.Current,
            _displayControlClock.Current.TimeOfDay);
    }

    private void ApplyDelay_Click(object sender, RoutedEventArgs e)
    {
        var offset = int.TryParse(DelayDepartureOffsetBox.Text, out var parsedOffset) ? Math.Max(0, parsedOffset) : 0;
        var seconds = int.TryParse(DelayMinutesBox.Text, out var parsedSeconds) ? Math.Clamp(parsedSeconds, 0, 86400) : 0;
        var departure = TileContentResolver.GetUpcoming(_project, _clock.Current.TimeOfDay).ElementAtOrDefault(offset);
        if (departure is null)
        {
            MessageBox.Show("対象となる列車がありません。", "遅延設定", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CaptureHistory();
        departure.DelaySeconds = seconds;
        departure.DelayMinutes = seconds / 60;
        DelayMinutesBox.Text = seconds.ToString(CultureInfo.InvariantCulture);
        RenderCurrentScene();
        var activeScene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
        _displayWindow?.UpdateDisplay(_project, activeScene, _clock.Current,
            _displayControlClock.Current.TimeOfDay);
    }

    private void ApplyServiceDayBoundary_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseClock(ServiceDayBoundaryBox.Text, out var boundary))
        {
            MessageBox.Show("日付境界は HH:mm または HH:mm:ss で入力してください。", "日付境界",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CaptureHistory();
        _project.UseServiceDayBoundary = ServiceDayBoundaryCheck.IsChecked == true;
        _project.ServiceDayBoundary = new TimeSpan(boundary.Ticks % TimeSpan.TicksPerDay);
        ServiceDayBoundaryBox.Text = _project.ServiceDayBoundary.ToString(@"hh\:mm");
        RefreshPhaseOutput();
    }

    private void ApplyDelayThreshold_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        _project.DelayDisplayThresholdMinutes = int.TryParse(DelayThresholdMinutesBox.Text, out var minutes)
            ? Math.Clamp(minutes, 0, 1440) : 0;
        _project.ShowDelayInWholeMinutes = ShowDelayInWholeMinutesCheck.IsChecked == true;
        _project.UseMajorDelayDisplay = UseMajorDelayDisplayCheck.IsChecked == true;
        _project.MajorDelayThresholdMinutes = int.TryParse(MajorDelayThresholdMinutesBox.Text, out var majorMinutes)
            ? Math.Clamp(majorMinutes, 0, 1440) : 30;
        _project.HidePrefixForMajorDelay = HidePrefixForMajorDelayCheck.IsChecked == true;
        DelayThresholdMinutesBox.Text = _project.DelayDisplayThresholdMinutes.ToString(CultureInfo.InvariantCulture);
        MajorDelayThresholdMinutesBox.Text = _project.MajorDelayThresholdMinutes.ToString(CultureInfo.InvariantCulture);
        RefreshPhaseOutput();
    }

    private void CreateStandardTemplate_Click(object sender, RoutedEventArgs e)
    {
        CaptureHistory();
        foreach (var item in _project.Scenes) item.IsDepartureBoard = false;
        var scene = new BoardScene { Name = "標準発車標", IsDepartureBoard = true };
        _project.Scenes.Add(scene);
        CreateDepartureBoardTemplate(scene);
        var priority = _project.Rules.Count == 0 ? 1 : _project.Rules.Max(rule => rule.Priority) + 1;
        _project.Rules.Add(new DisplayRule
        {
            Name = "標準発車標",
            Start = new TimeOnly(0, 0),
            End = new TimeOnly(0, 0),
            SceneId = scene.Id,
            Priority = priority
        });
        _selectionStart = _selectionEnd = null;
        RefreshAll(scene);
    }

    private void CreateDepartureBoardTemplate(BoardScene scene)
    {
        if (_project.DeparturePhaseRules.Count == 0)
            _project.DeparturePhaseRules.AddRange(CreateDefaultPhaseRules());
        while (_project.Rows < 6) { _project.Rows++; _project.RowHeights.Add(76); }
        while (_project.Columns < 5) { _project.Columns++; _project.ColumnWidths.Add(150); }
        var heights = new[] { 72d, 40d, 76d, 76d, 76d, 58d };
        var widths = new[] { 105d, 140d, 300d, 100d, 155d };
        for (var index = 0; index < heights.Length; index++) _project.RowHeights[index] = heights[index];
        for (var index = 0; index < widths.Length; index++) _project.ColumnWidths[index] = widths[index];
        scene.Tiles.Clear();
        scene.Tiles.Add(new BoardTile
        {
            Row = 0, Column = 0, ColumnSpan = 4, ContentSource = TileContentSource.StationName,
            Suffix = " 発車案内", FontSize = 34, TextColor = "#FFFFFFFF", BackgroundColor = "#FF102030"
        });
        scene.Tiles.Add(new BoardTile
        {
            Row = 0, Column = 4, ContentSource = TileContentSource.CurrentTime,
            FontSize = 28, TextColor = "#FF70FF70", BackgroundColor = "#FF102030"
        });
        var headers = new[] { "時刻", "種別", "行先", "番線", "運行状況" };
        for (var column = 0; column < headers.Length; column++)
            scene.Tiles.Add(new BoardTile
            {
                Row = 1, Column = column, Text = headers[column], FontSize = 18,
                TextColor = "#FFFFFFFF", BackgroundColor = "#FF303840"
            });
        for (var departureIndex = 0; departureIndex < 3; departureIndex++)
        {
            var row = departureIndex + 2;
            scene.Tiles.Add(new BoardTile { Row = row, Column = 0, ContentSource = TileContentSource.DepartureTime, DepartureOffset = departureIndex, FontSize = 28 });
            scene.Tiles.Add(new BoardTile { Row = row, Column = 1, ContentSource = TileContentSource.TrainType, DepartureOffset = departureIndex, FontSize = 23 });
            scene.Tiles.Add(new BoardTile { Row = row, Column = 2, ContentSource = TileContentSource.Destination, DepartureOffset = departureIndex, FontSize = 28 });
            scene.Tiles.Add(new BoardTile { Row = row, Column = 3, ContentSource = TileContentSource.Platform, DepartureOffset = departureIndex, Suffix = "番線", FontSize = 22 });
            scene.Tiles.Add(new BoardTile
            {
                Row = row, Column = 4, ContentSource = TileContentSource.DeparturePhase, DepartureOffset = departureIndex,
                FontSize = 20, TextColor = "#FF70FF70"
            });
        }
        scene.Tiles.Add(new BoardTile
        {
            Row = 5, Column = 0, ColumnSpan = 5, ContentSource = TileContentSource.Notice,
            FontSize = 22, TextColor = "#FFFFFF00", AnimationType = TileAnimationType.Marquee, ScrollSpeed = 55
        });
    }

    private static BoardProject CreateStarterProject()
    {
        var normal = new BoardScene
        {
            Name = "通常表示",
            Tiles =
            [
                new() { Row = 0, Column = 0, Text = "次の列車", ColumnSpan = 2 },
                new() { Row = 1, Column = 0, Text = "10:15  急行  新宿", ColumnSpan = 2 },
                new() { Row = 2, Column = 0, Text = "2番線", ColumnSpan = 2 }
            ]
        };
        return new BoardProject
        {
            Scenes = [normal],
            Rules = [new() { Name = "通常表示", Start = new TimeOnly(0, 0), End = new TimeOnly(0, 0), SceneId = normal.Id }],
            TrainStyleRules = CreateDefaultStyleRules(),
            DeparturePhaseRules = CreateDefaultPhaseRules()
        };
    }

    private void EnsureDimensions()
    {
        _project.Rows = Math.Max(1, _project.Rows);
        _project.Columns = Math.Max(1, _project.Columns);
        while (_project.RowHeights.Count < _project.Rows) _project.RowHeights.Add(96);
        while (_project.ColumnWidths.Count < _project.Columns) _project.ColumnWidths.Add(180);
        if (_project.RowHeights.Count > _project.Rows) _project.RowHeights.RemoveRange(_project.Rows, _project.RowHeights.Count - _project.Rows);
        if (_project.ColumnWidths.Count > _project.Columns) _project.ColumnWidths.RemoveRange(_project.Columns, _project.ColumnWidths.Count - _project.Columns);
    }

    private void ClearSelectionAndRender()
    {
        _selectionStart = _selectionEnd = null;
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void ClearOudiaControls()
    {
        OudiaFilePathBox.Text = _project.OudiaFilePath;
        StyleTrainTypeBox.ItemsSource = null;
        DiagramCombo.ItemsSource = null;
        StationCombo.ItemsSource = null;
        DirectionCombo.ItemsSource = null;
        PlatformFilter1Box.ItemsSource = null;
        PlatformFilter2Box.ItemsSource = null;
        PhasePlatform1Box.ItemsSource = null;
        PhasePlatform2Box.ItemsSource = null;
        ImportSummary.Text = "";
    }

    private BoardTile? FindTileContaining(BoardFrame? frame, CellAddress address) => frame?.Tiles
        .Where(tile => address.Row >= tile.Row && address.Row < tile.Row + tile.RowSpan &&
                       address.Column >= tile.Column && address.Column < tile.Column + tile.ColumnSpan)
        .OrderByDescending(tile => tile.Layer).FirstOrDefault();

    private SelectionBounds? SelectedBounds => _selectionStart is null || _selectionEnd is null ? null : new SelectionBounds(
        Math.Min(_selectionStart.Value.Row, _selectionEnd.Value.Row),
        Math.Min(_selectionStart.Value.Column, _selectionEnd.Value.Column),
        Math.Max(_selectionStart.Value.Row, _selectionEnd.Value.Row),
        Math.Max(_selectionStart.Value.Column, _selectionEnd.Value.Column));

    private bool IsSelected(CellAddress address) => SelectedBounds is { } bounds &&
        address.Row >= bounds.Row1 && address.Row <= bounds.Row2 &&
        address.Column >= bounds.Column1 && address.Column <= bounds.Column2;

    private bool IsTileInBounds(ActiveFrameTile item) =>
        item.LayoutRow >= 0 && item.LayoutRow < _project.Rows &&
        item.Tile.Column >= 0 && item.Tile.Column < _project.Columns;

    private static bool Intersects(BoardTile tile, SelectionBounds bounds) =>
        tile.Row <= bounds.Row2 && tile.Row + tile.RowSpan - 1 >= bounds.Row1 &&
        tile.Column <= bounds.Column2 && tile.Column + tile.ColumnSpan - 1 >= bounds.Column1;

    private static Brush ToBrush(string value, Brush fallback)
        => BrushCacheService.Get(value, fallback);

    private static string NormalizeColor(string value, string fallback)
    {
        try { return ((SolidColorBrush)new BrushConverter().ConvertFromString(value)!).Color.ToString(); }
        catch { return fallback; }
    }

    private static string GetTemplateColor(string template, string fallback)
    {
        const string marker = "[color=";
        if (!template.StartsWith(marker, StringComparison.OrdinalIgnoreCase)) return fallback;
        var end = template.IndexOf(']', marker.Length);
        return end > marker.Length
            ? NormalizeColor(template[marker.Length..end], fallback)
            : fallback;
    }

    private static string NormalizeOptionalColor(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        try { return ((SolidColorBrush)new BrushConverter().ConvertFromString(value)!).Color.ToString(); }
        catch { return ""; }
    }

    private static string? EmptyToNull(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<TrainStyleRule> CreateDefaultStyleRules() =>
    [
        new() { Name = "遅延列車", MinimumDelayMinutes = 1, TextColor = "#FFFF4040", Bold = true, Priority = 100 },
        new() { Name = "特急", TrainType = "特急", TextColor = "#FFFF4040", Bold = true, Priority = 40 },
        new() { Name = "急行", TrainType = "急行", TextColor = "#FFFFA000", Bold = true, Priority = 30 },
        new() { Name = "快速", TrainType = "快速", TextColor = "#FF40C0FF", Bold = true, Priority = 20 },
        new() { Name = "普通", TrainType = "普通", TextColor = "#FFFFFFFF", Priority = 10 }
    ];

    private static List<DeparturePhaseRule> CreateDefaultPhaseRules() =>
    [
        new()
        {
            Name = "発車案内", RelativeStartSeconds = -120, RelativeEndSeconds = -31,
            StatusText = "発車まで{minutes}分", TextColor = "#FFFFFF00", Priority = 10
        },
        new()
        {
            Name = "まもなく発車", RelativeStartSeconds = -30, RelativeEndSeconds = 0,
            StatusText = "まもなく発車", TextColor = "#FFFF4040", Bold = true,
            AnimationType = TileAnimationType.BlinkDiscrete, AnimationIntervalSeconds = 0.8, Priority = 20
        },
        new()
        {
            Name = "発車済み", RelativeStartSeconds = 0, RelativeEndSeconds = 5,
            StatusText = "発車しました", TextColor = "#FFAAAAAA", Bold = true, Priority = 30
        }
    ];

    private void CaptureHistory()
    {
        _undoHistory.Push(new HistoryEntry(ProjectStore.Serialize(_project), (SceneList.SelectedItem as BoardScene)?.Id));
        _redoHistory.Clear();
        UpdateHistoryButtons();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_undoHistory.Count == 0) return;
        _redoHistory.Push(new HistoryEntry(ProjectStore.Serialize(_project), (SceneList.SelectedItem as BoardScene)?.Id));
        RestoreHistory(_undoHistory.Pop());
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        if (_redoHistory.Count == 0) return;
        _undoHistory.Push(new HistoryEntry(ProjectStore.Serialize(_project), (SceneList.SelectedItem as BoardScene)?.Id));
        RestoreHistory(_redoHistory.Pop());
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (e.Key == Key.S)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) SaveProjectAs_Click(sender, e);
            else SaveProject_Click(sender, e);
            e.Handled = true;
            return;
        }
        if (Keyboard.FocusedElement is TextBoxBase) return;
        if (e.Key == Key.Z && _undoHistory.Count > 0)
        {
            Undo_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Y && _redoHistory.Count > 0)
        {
            Redo_Click(sender, e);
            e.Handled = true;
        }
    }

    private void RestoreHistory(HistoryEntry entry)
    {
        _timelineWindow?.Close();
        var directory = _project.ProjectDirectory;
        _project = ProjectStore.Deserialize(entry.ProjectJson);
        _project.ProjectDirectory = directory;
        _selectionStart = _selectionEnd = null;
        RefreshAll(_project.Scenes.FirstOrDefault(scene => scene.Id == entry.SelectedSceneId));
        UpdateHistoryButtons();
        var activeScene = _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault();
        _displayWindow?.UpdateDisplay(_project, activeScene, _clock.Current,
            _displayControlClock.Current.TimeOfDay);
    }

    private void UpdateHistoryButtons()
    {
        UndoButton.IsEnabled = _undoHistory.Count > 0;
        RedoButton.IsEnabled = _redoHistory.Count > 0;
    }

    private readonly record struct CellAddress(int Row, int Column);
    private readonly record struct SelectionBounds(int Row1, int Column1, int Row2, int Column2);
    private sealed record ContentLayer(Grid Root, TextBlock? Text, IReadOnlyList<FrameworkElement> ForegroundVisuals);
    private sealed record PreviewTileVisual(Border Viewport, Border Background, Grid Root, TextBlock Text,
        BoardFrame Frame, TileAnimationType AnimationType, double AnimationIntervalSeconds, bool WaitForMarqueeCompletion,
        EffectiveTileStyle Style, string? BackgroundImagePath, string? ForegroundImagePath,
        IReadOnlyList<FrameworkElement> ForegroundVisuals, bool LedRasterized);
    private sealed record MainRenderedTileElements(Border Background, Border Foreground,
        BoardFrame Frame, int DisplayRow);
    private enum TemplateApplyScope { None, SameDisplayAllCells, CurrentCellAllDisplays, CellAllFrames }
    private sealed record FrameRowOption(int Row, string Label);
    private sealed record FramePhaseOption(string Id, string Label);
    private sealed record BindingOption(TileContentSource Source, string Label);
    private sealed record TriggerOption(SceneTriggerType TriggerType, string Label);
    private sealed record SpeedOption(double Multiplier, string Label);
    private sealed record AnimationOption(TileAnimationType AnimationType, string Label);
    private sealed record PhaseTargetOption(DeparturePhaseTarget Target, string Label);
    private sealed record PhaseTimeBasisOption(DeparturePhaseTimeBasis Basis, string Label);
    private sealed record TextAlignmentOption(TileTextAlignment Alignment, string Label);
    private sealed record LedAppearanceOption(LedAppearanceMode Mode, string Label);
    private sealed record LedDotShapeOption(LedDotShape Shape, string Label);
    private sealed record HistoryEntry(string ProjectJson, string? SelectedSceneId);

    protected override void OnClosed(EventArgs e)
    {
        _externalTrainControlServer?.Dispose();
        _timelineWindow?.Close();
        _displayWindow?.Close();
        base.OnClosed(e);
    }
}
