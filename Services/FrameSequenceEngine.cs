using DepartureBoardMaker.Models;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading;

namespace DepartureBoardMaker.Services;

public sealed record ActiveFrameSelection(BoardFrame Frame, int TargetRow);
public sealed record ActiveFrameTile(BoardFrame Frame, BoardTile Tile, int DisplayRow = -1)
{
    public int LayoutRow => DisplayRow >= 0 ? DisplayRow : Tile.Row;
}

public static class FrameSequenceEngine
{
    private static readonly ConditionalWeakTable<BoardTile, MarqueeMeasureCache> MarqueeMeasureCaches = new();
    private static readonly ConditionalWeakTable<BoardFrame, PeriodicRuntimeState> PeriodicRuntimeStates = new();
    private static readonly ConditionalWeakTable<BoardScene, PeriodicSceneRuntimeState> PeriodicSceneRuntimeStates = new();
    private static readonly ConditionalWeakTable<BoardFrame, PhaseRuntimeState> PhaseRuntimeStates = new();
    public static BoardFrame? GetActiveFrame(BoardScene? scene, TimeSpan currentTime)
        => GetActiveFrame(scene, null, currentTime);

    public static BoardFrame? GetActiveFrame(BoardScene? scene, BoardProject? project, TimeSpan currentTime)
        => GetActiveFrame(scene, project, currentTime, currentTime);

    public static BoardFrame? GetActiveFrame(BoardScene? scene, BoardProject? project,
        TimeSpan simulationTime, TimeSpan displayControlTime)
    {
        var selections = GetActiveFrameSelections(scene, project, simulationTime, displayControlTime);
        return selections.FirstOrDefault(selection => selection.TargetRow < 0)?.Frame
               ?? selections.FirstOrDefault()?.Frame;
    }

    public static int GetActiveFrameIndex(BoardScene? scene, TimeSpan currentTime)
    {
        var frame = GetActiveFrame(scene, currentTime);
        return frame is null || scene is null ? -1 : scene.Frames.IndexOf(frame);
    }

    public static IReadOnlyList<ActiveFrameSelection> GetActiveFrameSelections(
        BoardScene? scene, BoardProject? project, TimeSpan currentTime)
        => GetActiveFrameSelections(scene, project, currentTime, currentTime);

    public static IReadOnlyList<ActiveFrameSelection> GetActiveFrameSelections(
        BoardScene? scene, BoardProject? project, TimeSpan simulationTime, TimeSpan displayControlTime)
    {
        if (scene is null) return [];
        if (project is not null) DeparturePhaseAnimationService.Update(project, simulationTime);
        ProjectStore.Normalize(scene);
        var now = NormalizeSeconds(displayControlTime.TotalSeconds);
        var normalFrames = scene.Frames.Where(frame => string.IsNullOrWhiteSpace(frame.RequiredPhaseRuleId)).ToList();
        var phaseFrames = scene.Frames.Where(frame => !string.IsNullOrWhiteSpace(frame.RequiredPhaseRuleId) &&
                                                      IsPhaseEligible(frame, project, simulationTime)).ToList();
        var selections = GetNormalFrameSelections(normalFrames, project, simulationTime, now);

        if (phaseFrames.Count > 0)
        {
            // 運行フェーズ専用フレームは通常ループと定期割込みの双方より優先する。
            CancelPeriodicSelection(scene, now);
            foreach (var group in phaseFrames.GroupBy(frame => frame.TargetRow))
            {
                if (group.Key < 0) selections.Clear();
                var frames = group.ToList();
                selections[group.Key] = SelectFrom(frames, 0, project, simulationTime, now);
            }
        }
        else if (project is null || DeparturePhaseEngine.GetSceneOverride(project, simulationTime) is null)
        {
            var periodic = GetLockedPeriodicSelection(scene, project, simulationTime, now);
            if (periodic is null)
            {
                var candidates = new List<PeriodicSelection>();
                foreach (var group in scene.PeriodicFrames
                             .Select((frame, index) => new IndexedPeriodicFrame(frame, index))
                             .GroupBy(item => item.Frame.TargetRow))
                {
                    var forced = SelectPeriodicFrame(group.ToList(), project, simulationTime, now);
                    if (forced is null) continue;
                    candidates.Add(new PeriodicSelection(forced.Frame, group.Key, forced.Index));
                }

                // 同時に開始可能な場合だけ優先度で1件を決める。開始後は別の割込みへ乗り換えない。
                periodic = candidates
                    .OrderByDescending(item => item.Frame.PeriodicPriority)
                    .ThenBy(item => item.Index)
                    .FirstOrDefault();
                if (periodic is not null)
                {
                    foreach (var other in scene.PeriodicFrames.Where(frame =>
                                 !ReferenceEquals(frame, periodic.Frame)))
                        SuppressPeriodicFrame(other, now);
                    RegisterPeriodicSelection(scene, periodic, project, simulationTime, now);
                }
            }

            if (periodic is not null)
            {
                if (periodic.TargetRow < 0) selections.Clear();
                selections[periodic.TargetRow] = periodic.Frame;
            }

            // 対象外の行は通常のフレーム周期で進める。この切替で再描画されても、
            // 割込み側のアニメーションは GetFrameAnimationElapsedSeconds で開始からの経過位置へ復帰する。
        }
        else
        {
            CancelPeriodicSelection(scene, now);
        }

        UpdatePhaseAnimationStates(scene, project, simulationTime, now);

        return selections.OrderBy(pair => pair.Key).Select(pair => new ActiveFrameSelection(pair.Value, pair.Key)).ToList();
    }

    private static IndexedPeriodicFrame? SelectPeriodicFrame(IReadOnlyList<IndexedPeriodicFrame> frames,
        BoardProject? project, TimeSpan currentTime, double now)
    {
        var availableFrames = frames.Where(item => IsPeriodicFrameAvailable(item.Frame, project, currentTime)).ToList();
        foreach (var unavailable in frames.Where(item => availableFrames.All(candidate =>
                     !ReferenceEquals(candidate.Frame, item.Frame))))
            SuppressPeriodicFrame(unavailable.Frame, now);
        if (availableFrames.Count == 0) return null;

        var scheduled = new List<IndexedPeriodicFrame>();
        foreach (var intervalGroup in availableFrames.GroupBy(item => new PeriodicRotationKey(
                     item.Frame.PeriodicPriority, NormalizeInterval(item.Frame.PeriodicIntervalSeconds))))
        {
            var ordered = intervalGroup.OrderBy(item => item.Index).ToList();
            var interval = Math.Max(0.2, ordered[0].Frame.PeriodicIntervalSeconds);
            var cycle = (long)Math.Floor(now / interval);
            var rotationIndex = (int)PositiveModulo(cycle, ordered.Count);
            scheduled.Add(ordered[rotationIndex]);
        }

        // スクロール完了待ちなどで次周期にまたがるフレームは、
        // 次のローテーションへ移る前に表示を完了させる。
        foreach (var item in availableFrames)
            if (IsPeriodicCurrentlyActive(item.Frame, project, currentTime, now) &&
                scheduled.All(candidate => !ReferenceEquals(candidate.Frame, item.Frame)))
                scheduled.Add(item);

        IndexedPeriodicFrame? selected = null;
        var orderedCandidates = scheduled
            .OrderByDescending(item => item.Frame.PeriodicPriority)
            .ThenByDescending(item => IsPeriodicCurrentlyActive(item.Frame, project, currentTime, now))
            .ThenBy(item => item.Index).ToList();
        for (var candidateIndex = 0; candidateIndex < orderedCandidates.Count; candidateIndex++)
        {
            var candidate = orderedCandidates[candidateIndex];
            if (!IsPeriodicActive(candidate.Frame, project, currentTime, now)) continue;
            selected = candidate;
            break;
        }

        if (selected is null) return null;
        foreach (var candidate in scheduled.Where(item => !ReferenceEquals(item.Frame, selected.Frame)))
            SuppressPeriodicFrame(candidate.Frame, now);
        return selected;
    }

    private static PeriodicSelection? GetLockedPeriodicSelection(BoardScene scene, BoardProject? project,
        TimeSpan currentTime, double now)
    {
        var sceneState = PeriodicSceneRuntimeStates.GetOrCreateValue(scene);
        lock (sceneState)
        {
            var active = sceneState.ActiveFrame;
            if (active is null) return null;

            var elapsed = PositiveModulo(now - sceneState.StartSeconds, TimeSpan.FromDays(1).TotalSeconds);
            var duration = GetDuration(active, project, currentTime);
            var remainsActive = scene.PeriodicFrames.Contains(active) &&
                                IsPeriodicFrameAvailable(active, project, currentTime) &&
                                IsPeriodicCurrentlyActive(active, project, currentTime, now);
            if (remainsActive)
            {
                // 表示中に到来した別の割込みは、優先度に関係なくその周期を処理済みにする。
                foreach (var other in scene.PeriodicFrames.Where(frame => !ReferenceEquals(frame, active)))
                    SuppressPeriodicFrame(other, now);
                var index = scene.PeriodicFrames.IndexOf(active);
                return new PeriodicSelection(active, active.TargetRow, index);
            }

            // 呼出し間隔が空いて終了をまたいだ場合も、表示中に開始時刻を迎えた割込みを繰り越さない。
            var activeSpan = Math.Min(elapsed, duration);
            foreach (var other in scene.PeriodicFrames.Where(frame => !ReferenceEquals(frame, active)))
                if (WasCurrentTriggerDuringSelection(other, now, elapsed, activeSpan))
                    SuppressPeriodicFrame(other, now);

            sceneState.ActiveFrame = null;
            sceneState.StartSeconds = 0;
            return null;
        }
    }

    private static bool WasCurrentTriggerDuringSelection(BoardFrame frame, double now,
        double elapsedSinceSelection, double activeSpan)
    {
        var interval = Math.Max(0.2, frame.PeriodicIntervalSeconds);
        var triggerAge = PositiveModulo(now, interval);
        var triggerOffset = elapsedSinceSelection - triggerAge;
        return triggerOffset >= 0 && triggerOffset < activeSpan;
    }

    private static void RegisterPeriodicSelection(BoardScene scene, PeriodicSelection selection,
        BoardProject? project, TimeSpan currentTime, double now)
    {
        var sceneState = PeriodicSceneRuntimeStates.GetOrCreateValue(scene);
        lock (sceneState)
        {
            sceneState.ActiveFrame = selection.Frame;
            sceneState.StartSeconds = now;
        }
    }

    private static void CancelPeriodicSelection(BoardScene scene, double now)
    {
        foreach (var frame in scene.PeriodicFrames)
            SuppressPeriodicFrame(frame, now);
        var sceneState = PeriodicSceneRuntimeStates.GetOrCreateValue(scene);
        lock (sceneState)
        {
            sceneState.ActiveFrame = null;
            sceneState.StartSeconds = 0;
        }
    }

    private static bool IsPeriodicFrameAvailable(BoardFrame frame, BoardProject? project,
        TimeSpan currentTime)
    {
        var visibleTiles = (frame.TargetRow < 0
            ? frame.Tiles
            : frame.Tiles.Where(tile =>
                tile.Row <= frame.TargetRow && frame.TargetRow < tile.Row + Math.Max(1, tile.RowSpan))).ToList();
        return visibleTiles.Any(tile => HasResolvedContent(tile, project, currentTime));
    }

    private static bool HasResolvedContent(BoardTile tile, BoardProject? project, TimeSpan currentTime)
    {
        var blinkStates = project is null ? BlinkStateAnimationService.GetCellPresentation(tile) :
            BlinkStateAnimationService.ResolvePresentation(tile, project, currentTime);
        if (!string.IsNullOrWhiteSpace(tile.AlternateText) || !string.IsNullOrWhiteSpace(tile.AlternateImagePath) ||
            !string.IsNullOrWhiteSpace(blinkStates.State1ForegroundImagePath) ||
            !string.IsNullOrWhiteSpace(blinkStates.State2ForegroundImagePath))
            return true;

        if (project is null)
        {
            if (!string.IsNullOrWhiteSpace(tile.ImagePath) || !string.IsNullOrWhiteSpace(tile.ForegroundImagePath))
                return true;
            return tile.TextRuns.Any(run => run.ContentSource == TileContentSource.StaticText &&
                                            !string.IsNullOrWhiteSpace(run.Text)) ||
                   tile.TextRuns.Count == 0 && tile.ContentSource == TileContentSource.StaticText &&
                   !string.IsNullOrWhiteSpace(tile.Text);
        }

        if (!string.IsNullOrWhiteSpace(TileImageResolver.ResolveBackgroundPath(tile, project, currentTime)) ||
            !string.IsNullOrWhiteSpace(TileImageResolver.ResolveForegroundPath(tile, project, currentTime)))
            return true;
        if (tile.TextRuns.Count == 0)
            return !string.IsNullOrWhiteSpace(TileContentResolver.Resolve(tile, project, currentTime));
        return tile.TextRuns.Any(run =>
            !string.IsNullOrWhiteSpace(TileContentResolver.Resolve(run, project, currentTime)));
    }

    private static long NormalizeInterval(double interval) =>
        (long)Math.Round(Math.Max(0.2, interval) * 1000, MidpointRounding.AwayFromZero);

    private static bool IsPeriodicCurrentlyActive(BoardFrame frame, BoardProject? project,
        TimeSpan currentTime, double now)
    {
        var state = PeriodicRuntimeStates.GetOrCreateValue(frame);
        lock (state)
        {
            if (!state.IsActive) return false;
            var elapsed = PositiveModulo(now - state.StartSeconds, TimeSpan.FromDays(1).TotalSeconds);
            if (elapsed < GetDuration(frame, project, currentTime)) return true;
            state.IsActive = false;
            return false;
        }
    }

    private static void SuppressPeriodicFrame(BoardFrame frame, double now)
    {
        var interval = Math.Max(0.2, frame.PeriodicIntervalSeconds);
        var cycle = (long)Math.Floor(now / interval);
        var state = PeriodicRuntimeStates.GetOrCreateValue(frame);
        lock (state)
        {
            state.IsActive = false;
            state.LastHandledCycle = cycle;
            state.SuppressedCycle = cycle;
        }
    }

    public static IReadOnlyList<ActiveFrameTile> GetActiveTiles(
        BoardScene? scene, BoardProject project, TimeSpan currentTime)
        => GetActiveTiles(scene, project, currentTime, currentTime);

    public static IReadOnlyList<ActiveFrameTile> GetActiveTiles(
        BoardScene? scene, BoardProject project, TimeSpan simulationTime, TimeSpan displayControlTime)
    {
        var selections = GetActiveFrameSelections(scene, project, simulationTime, displayControlTime);
        if (scene is null) return [];
        var shiftSelection = selections
            .Where(item => item.TargetRow >= 0 && item.Frame.ShiftRowsDownOnInterrupt &&
                           IsInterruptFrame(scene, item.Frame))
            .OrderBy(item => item.TargetRow)
            .FirstOrDefault();
        var overriddenRows = selections.Where(item => item.TargetRow >= 0)
            .Select(item => item.TargetRow).ToHashSet();
        var lastShiftedDisplayRow = -1;
        if (shiftSelection is not null)
        {
            var shiftCount = Math.Clamp(shiftSelection.Frame.ShiftRowsDownCount, 1,
                Math.Max(1, project.Rows));
            lastShiftedDisplayRow = Math.Min(project.Rows - 1,
                shiftSelection.TargetRow + shiftCount);
            for (var row = shiftSelection.TargetRow; row <= lastShiftedDisplayRow; row++)
                overriddenRows.Add(row);
        }
        var result = new List<ActiveFrameTile>();
        foreach (var selection in selections)
        foreach (var tile in selection.Frame.Tiles)
        {
            if (selection.TargetRow >= 0)
            {
                if (shiftSelection is not null && selection.TargetRow > shiftSelection.TargetRow &&
                    selection.TargetRow <= lastShiftedDisplayRow)
                    continue;
                if (tile.Row <= selection.TargetRow && selection.TargetRow < tile.Row + Math.Max(1, tile.RowSpan))
                    result.Add(new ActiveFrameTile(selection.Frame, tile, tile.Row));
            }
            else if (!Enumerable.Range(tile.Row, Math.Max(1, tile.RowSpan)).Any(overriddenRows.Contains))
            {
                result.Add(new ActiveFrameTile(selection.Frame, tile, tile.Row));
            }
        }

        if (shiftSelection is not null && shiftSelection.TargetRow + 1 < project.Rows)
        {
            var now = NormalizeSeconds(displayControlTime.TotalSeconds);
            var normalFrames = scene.Frames
                .Where(frame => string.IsNullOrWhiteSpace(frame.RequiredPhaseRuleId)).ToList();
            var normalSelections = GetNormalFrameSelections(normalFrames, project, simulationTime, now);
            var shiftedTiles = new HashSet<BoardTile>(ReferenceEqualityComparer.Instance);
            for (var sourceRow = shiftSelection.TargetRow;
                 sourceRow < lastShiftedDisplayRow; sourceRow++)
            {
                if (!normalSelections.TryGetValue(sourceRow, out var sourceFrame) &&
                    !normalSelections.TryGetValue(-1, out sourceFrame))
                    continue;
                foreach (var tile in sourceFrame.Tiles.Where(tile =>
                             tile.Row >= shiftSelection.TargetRow &&
                             tile.Row <= sourceRow && sourceRow < tile.Row + Math.Max(1, tile.RowSpan)))
                {
                    if (!shiftedTiles.Add(tile)) continue;
                    var displayRow = tile.Row + 1;
                    if (displayRow < project.Rows)
                        result.Add(new ActiveFrameTile(sourceFrame, tile, displayRow));
                }
            }
        }
        return result;
    }

    private static Dictionary<int, BoardFrame> GetNormalFrameSelections(
        IReadOnlyList<BoardFrame> normalFrames, BoardProject? project,
        TimeSpan currentTime, double now)
    {
        var groups = normalFrames.GroupBy(frame => frame.TargetRow)
            .ToDictionary(group => group.Key, group => group.ToList());
        var selections = groups.ToDictionary(pair => pair.Key,
            pair => SelectFrom(pair.Value, 0, project, currentTime, now));

        // 同期元フレームの直近の終了時刻を、対象行の指定フレームの開始時刻にする。
        var syncs = new Dictionary<int, (double Time, string FrameId)>();
        foreach (var frames in groups.Values)
        foreach (var source in frames.Where(frame => frame.SyncTargetRow >= 0 &&
                                                     !string.IsNullOrWhiteSpace(frame.SyncTargetFrameId)))
        {
            var cycle = frames.Sum(frame => GetDuration(frame, project, currentTime));
            if (cycle <= 0) continue;
            var endOffset = 0d;
            foreach (var frame in frames)
            {
                endOffset += GetDuration(frame, project, currentTime);
                if (ReferenceEquals(frame, source)) break;
            }
            var latestEnd = now - PositiveModulo(now - endOffset, cycle);
            if (!syncs.TryGetValue(source.SyncTargetRow, out var old) || latestEnd > old.Time)
                syncs[source.SyncTargetRow] = (latestEnd, source.SyncTargetFrameId);
        }

        foreach (var (targetRow, sync) in syncs)
        {
            if (!groups.TryGetValue(targetRow, out var frames)) continue;
            var start = frames.FindIndex(frame => frame.Id == sync.FrameId);
            if (start >= 0)
                selections[targetRow] = SelectFrom(frames, start, project, currentTime,
                    Math.Max(0, now - sync.Time));
        }
        return selections;
    }

    private static bool IsInterruptFrame(BoardScene scene, BoardFrame frame) =>
        !string.IsNullOrWhiteSpace(frame.RequiredPhaseRuleId) ||
        scene.PeriodicFrames.Any(item => ReferenceEquals(item, frame));

    public static string GetSelectionSignature(BoardScene? scene, BoardProject project, TimeSpan currentTime) =>
        GetSelectionSignature(scene, project, currentTime, currentTime);

    public static string GetSelectionSignature(BoardScene? scene, BoardProject project,
        TimeSpan simulationTime, TimeSpan displayControlTime) =>
        string.Join("|", GetActiveFrameSelections(scene, project, simulationTime, displayControlTime)
            .Select(selection => $"{selection.TargetRow}:{selection.Frame.Id}"));

    public static double GetFrameAnimationElapsedSeconds(BoardFrame frame, TimeSpan currentTime)
    {
        var now = NormalizeSeconds(currentTime.TotalSeconds);
        if (PeriodicRuntimeStates.TryGetValue(frame, out var periodicState))
        {
            lock (periodicState)
            {
                if (periodicState.IsActive)
                    return PositiveModulo(now - periodicState.StartSeconds, TimeSpan.FromDays(1).TotalSeconds);
            }
        }
        if (PhaseRuntimeStates.TryGetValue(frame, out var phaseState))
        {
            lock (phaseState)
            {
                if (phaseState.IsActive)
                    return PositiveModulo(now - phaseState.StartSeconds, TimeSpan.FromDays(1).TotalSeconds);
            }
        }
        return 0;
    }

    private static void UpdatePhaseAnimationStates(BoardScene scene, BoardProject? project,
        TimeSpan currentTime, double now)
    {
        // 同じ運行フェーズに属する表示フレームは、選択中の1枚だけでなく全フレームで
        // アニメーション開始時刻を共有する。フレームが切り替わっても位相を継続できる。
        var activeRuleIds = scene.Frames
            .Where(frame => !string.IsNullOrWhiteSpace(frame.RequiredPhaseRuleId) &&
                            IsPhaseEligible(frame, project, currentTime))
            .Select(frame => frame.RequiredPhaseRuleId)
            .ToHashSet(StringComparer.Ordinal);
        var phaseFrames = scene.Frames
            .Concat(project?.Scenes.SelectMany(item => item.Frames) ?? [])
            .Where(frame => !string.IsNullOrWhiteSpace(frame.RequiredPhaseRuleId))
            .Distinct();
        foreach (var frame in phaseFrames)
        {
            var state = PhaseRuntimeStates.GetOrCreateValue(frame);
            lock (state)
            {
                if (!activeRuleIds.Contains(frame.RequiredPhaseRuleId))
                {
                    state.IsActive = false;
                    continue;
                }
                if (state.IsActive) continue;
                state.IsActive = true;
                state.StartSeconds = now;
            }
        }
    }

    private static bool IsPhaseEligible(BoardFrame frame, BoardProject? project, TimeSpan currentTime)
    {
        if (string.IsNullOrWhiteSpace(frame.RequiredPhaseRuleId)) return true;
        if (project is null) return false;
        return TileContentResolver.GetUpcoming(project, currentTime).Any(departure =>
            DeparturePhaseEngine.GetActivePhase(project, departure, currentTime)?.Id == frame.RequiredPhaseRuleId);
    }

    private static bool IsPeriodicActive(BoardFrame frame, BoardProject? project, TimeSpan currentTime, double now)
    {
        var duration = GetDuration(frame, project, currentTime);
        var interval = Math.Max(0.2, frame.PeriodicIntervalSeconds);
        var cycle = (long)Math.Floor(now / interval);
        var state = PeriodicRuntimeStates.GetOrCreateValue(frame);
        lock (state)
        {
            if (state.IsActive)
            {
                var elapsed = PositiveModulo(now - state.StartSeconds, TimeSpan.FromDays(1).TotalSeconds);
                if (elapsed < duration)
                {
                    // 表示中に次の周期へ入った場合、その周期からの二重起動は抑止する。
                    state.LastHandledCycle = cycle;
                    return true;
                }
                state.IsActive = false;
                // 前回の表示が終了しただけで、新しい周期まで処理済みにしない。
            }

            if (state.LastHandledCycle == cycle) return false;
            // 時計上の割込み窓に入ったことを初めて観測した時点から、表示時間を丸ごと確保する。
            var triggerWindow = Math.Min(interval, Math.Max(0.5, frame.DurationSeconds));
            if (PositiveModulo(now, interval) >= triggerWindow) return false;
            state.IsActive = true;
            state.StartSeconds = now;
            state.LastHandledCycle = cycle;
            state.SuppressedCycle = long.MinValue;
            return true;
        }
    }

    private static BoardFrame SelectFrom(IReadOnlyList<BoardFrame> frames, int start, BoardProject? project,
        TimeSpan currentTime, double elapsed)
    {
        var durations = Enumerable.Range(0, frames.Count)
            .Select(offset => GetDuration(frames[(start + offset) % frames.Count], project, currentTime)).ToArray();
        var position = PositiveModulo(elapsed, durations.Sum());
        for (var offset = 0; offset < frames.Count; offset++)
        {
            if (position < durations[offset]) return frames[(start + offset) % frames.Count];
            position -= durations[offset];
        }
        return frames[start];
    }

    public static double GetDuration(BoardFrame frame, BoardProject? project, TimeSpan currentTime)
    {
        var duration = Math.Clamp(frame.DurationSeconds, 0.2, 3600);
        if (!frame.WaitForMarqueeCompletion || project is null) return duration;
        foreach (var tile in frame.Tiles.Where(tile => tile.AnimationType == TileAnimationType.Marquee))
        {
            ProjectStore.Normalize(tile);
            var viewportWidth = project.ColumnWidths.Skip(Math.Max(0, tile.Column))
                .Take(Math.Max(1, tile.ColumnSpan)).DefaultIfEmpty(1).Sum();
            var inkBounds = MeasureMarqueeInkBounds(tile, project, currentTime, viewportWidth);
            // StartMarquee/CreatePixelMarqueeAnimationと同じ始点・終点・整数pxステップから算出する。
            var start = Math.Ceiling(viewportWidth - inkBounds.Left);
            var end = Math.Floor(-inkBounds.Right - 4);
            var steps = Math.Max(1, Math.Ceiling(start - end));
            // タイマー検出からレイアウト／アニメーション開始までの遅延分も確保する。
            var scrollDuration = steps / TileAnimationEngine.GetScrollSpeed(tile) + 0.35;
            duration = Math.Max(duration, scrollDuration);
        }
        return Math.Clamp(duration, 0.2, 3600);
    }

    private static Rect MeasureMarqueeInkBounds(BoardTile tile, BoardProject project, TimeSpan currentTime,
        double viewportWidth)
    {
        var style = TileStyleResolver.Resolve(tile, project, currentTime);
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            return EstimateMarqueeInkBounds(tile, project, currentTime, style);
        var hash = new HashCode();
        hash.Add(viewportWidth);
        hash.Add(style);
        hash.Add(project.LedModeEnabled);
        hash.Add(tile.UseLedEffect);
        foreach (var run in tile.TextRuns)
        {
            hash.Add(TileContentResolver.Resolve(run, project, currentTime));
            hash.Add(ProjectStore.ResolveTextPresentation(run, project, currentTime));
        }

        var signature = hash.ToHashCode();
        var cache = MarqueeMeasureCaches.GetOrCreateValue(tile);
        lock (cache)
        {
            if (cache.HasValue && cache.Signature == signature) return cache.Bounds;
            var block = new TextBlock
            {
                Foreground = Brushes.Orange,
                TextWrapping = TextWrapping.NoWrap,
                Padding = new Thickness(8, 6, 8, 8)
            };
            TextInlineService.Populate(block, tile, project, currentTime, style);
            LedMaskService.ApplySourcePixelRasterization(project, tile, block);
            cache.Bounds = TextInlineService.MeasureInkBounds(block);
            cache.Signature = signature;
            cache.HasValue = true;
            return cache.Bounds;
        }
    }

    private static Rect EstimateMarqueeInkBounds(BoardTile tile, BoardProject project, TimeSpan currentTime,
        EffectiveTileStyle style)
    {
        var widest = 1d;
        var current = 0d;
        foreach (var (run, index) in tile.TextRuns.Select((run, index) => (run, index)))
        {
            var presentation = ProjectStore.ResolveTextPresentation(run, project, currentTime);
            var size = index == 0
                ? Math.Max(6, presentation.FontSize * style.FontSize / Math.Max(6, tile.FontSize))
                : Math.Max(6, presentation.FontSize);
            var value = TileContentResolver.Resolve(run, project, currentTime);
            foreach (var character in value)
            {
                if (character == '\n' || character == '\r')
                {
                    widest = Math.Max(widest, current);
                    current = 0;
                }
                else
                {
                    // マークアップ記号も含めて数える保守的なフォールバック。UIスレッドでは実字形測定を使う。
                    current += size * 1.5 + Math.Max(0, presentation.CharacterSpacing);
                }
            }
        }
        return new Rect(0, 0, Math.Max(widest, current), 1);
    }

    private static double NormalizeSeconds(double seconds) => PositiveModulo(seconds, TimeSpan.FromDays(1).TotalSeconds);
    private static double PositiveModulo(double value, double divisor) => divisor <= 0 ? 0 : ((value % divisor) + divisor) % divisor;

    private sealed class MarqueeMeasureCache
    {
        public bool HasValue { get; set; }
        public int Signature { get; set; }
        public Rect Bounds { get; set; }
    }

    private sealed class PeriodicRuntimeState
    {
        public bool IsActive { get; set; }
        public double StartSeconds { get; set; }
        public long LastHandledCycle { get; set; } = long.MinValue;
        public long SuppressedCycle { get; set; } = long.MinValue;
    }

    private sealed class PeriodicSceneRuntimeState
    {
        public BoardFrame? ActiveFrame { get; set; }
        public double StartSeconds { get; set; }
    }

    private sealed class PhaseRuntimeState
    {
        public bool IsActive { get; set; }
        public double StartSeconds { get; set; }
    }

    private sealed record IndexedPeriodicFrame(BoardFrame Frame, int Index);
    private sealed record PeriodicSelection(BoardFrame Frame, int TargetRow, int Index);
    private sealed record PeriodicRotationKey(int Priority, long IntervalMilliseconds);
}
