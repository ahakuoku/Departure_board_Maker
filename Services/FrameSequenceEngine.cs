using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public sealed record ActiveFrameSelection(BoardFrame Frame, int TargetRow);
public sealed record ActiveFrameTile(BoardFrame Frame, BoardTile Tile);

public static class FrameSequenceEngine
{
    public static BoardFrame? GetActiveFrame(BoardScene? scene, TimeSpan currentTime)
    {
        var selections = GetActiveFrameSelections(scene, null, currentTime);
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
    {
        if (scene is null) return [];
        ProjectStore.Normalize(scene);
        var eligible = scene.Frames.Where(frame => IsPhaseEligible(frame, project, currentTime)).ToList();
        if (eligible.Count == 0) return [];
        var groups = eligible.GroupBy(frame => frame.TargetRow).ToDictionary(group => group.Key, group => group.ToList());
        var now = NormalizeSeconds(currentTime.TotalSeconds);
        var selections = groups.ToDictionary(pair => pair.Key,
            pair => SelectFrom(pair.Value, 0, project, currentTime, now));

        // 同期元フレームの直近の終了時刻を、対象行の指定フレームの開始時刻にする。
        var syncs = new Dictionary<int, (double Time, string FrameId)>();
        foreach (var frames in groups.Values)
        foreach (var source in frames.Where(frame => frame.SyncTargetRow >= 0 && !string.IsNullOrWhiteSpace(frame.SyncTargetFrameId)))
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
                selections[targetRow] = SelectFrom(frames, start, project, currentTime, Math.Max(0, now - sync.Time));
        }

        return selections.OrderBy(pair => pair.Key).Select(pair => new ActiveFrameSelection(pair.Value, pair.Key)).ToList();
    }

    public static IReadOnlyList<ActiveFrameTile> GetActiveTiles(
        BoardScene? scene, BoardProject project, TimeSpan currentTime)
    {
        var selections = GetActiveFrameSelections(scene, project, currentTime);
        var overriddenRows = selections.Where(item => item.TargetRow >= 0).Select(item => item.TargetRow).ToHashSet();
        var result = new List<ActiveFrameTile>();
        foreach (var selection in selections)
        foreach (var tile in selection.Frame.Tiles)
        {
            if (selection.TargetRow >= 0)
            {
                if (tile.Row <= selection.TargetRow && selection.TargetRow < tile.Row + Math.Max(1, tile.RowSpan))
                    result.Add(new ActiveFrameTile(selection.Frame, tile));
            }
            else if (!Enumerable.Range(tile.Row, Math.Max(1, tile.RowSpan)).Any(overriddenRows.Contains))
            {
                result.Add(new ActiveFrameTile(selection.Frame, tile));
            }
        }
        return result;
    }

    public static string GetSelectionSignature(BoardScene? scene, BoardProject project, TimeSpan currentTime) =>
        string.Join("|", GetActiveFrameSelections(scene, project, currentTime)
            .Select(selection => $"{selection.TargetRow}:{selection.Frame.Id}"));

    private static bool IsPhaseEligible(BoardFrame frame, BoardProject? project, TimeSpan currentTime)
    {
        if (string.IsNullOrWhiteSpace(frame.RequiredPhaseRuleId)) return true;
        if (project is null) return false;
        return TileContentResolver.GetUpcoming(project, currentTime).Any(departure =>
            DeparturePhaseEngine.GetActivePhase(project, departure, currentTime)?.Id == frame.RequiredPhaseRuleId);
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
            var (widestLine, textHeight) = EstimateTextSize(tile, project, currentTime);
            var viewportWidth = project.ColumnWidths.Skip(Math.Max(0, tile.Column))
                .Take(Math.Max(1, tile.ColumnSpan)).DefaultIfEmpty(1).Sum();
            var viewportHeight = project.RowHeights.Skip(Math.Max(0, tile.Row))
                .Take(Math.Max(1, tile.RowSpan)).DefaultIfEmpty(1).Sum();
            var scale = Math.Min(1, Math.Max(1, viewportHeight - 2) / Math.Max(1, textHeight));
            // フォント固有のオーバーハングも切らないよう、測定値に少し余裕を持たせる。
            var scrollDuration = (viewportWidth + widestLine * scale * 1.12 + 12) / TileAnimationEngine.GetScrollSpeed(tile);
            duration = Math.Max(duration, scrollDuration);
        }
        return Math.Clamp(duration, 0.2, 3600);
    }

    private static (double Width, double Height) EstimateTextSize(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        var maxWidth = 0d;
        var lineWidth = 0d;
        var totalHeight = 0d;
        var lineHeight = 0d;
        var hasContent = false;
        void NewLine()
        {
            maxWidth = Math.Max(maxWidth, lineWidth);
            totalHeight += Math.Max(1, lineHeight);
            lineWidth = 0;
            lineHeight = 0;
        }
        foreach (var run in tile.TextRuns)
        {
            if (run.BreakBefore && hasContent) NewLine();
            var value = TileContentResolver.Resolve(run, project, currentTime)
                .Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            var spacingValues = run.CharacterSpacingOverrides.Replace('、', ',').Split(',', StringSplitOptions.None);
            var characterIndex = 0;
            foreach (var character in value)
            {
                hasContent = true;
                if (character == '\n') { NewLine(); continue; }
                var size = Math.Max(6, run.FontSize);
                var spacing = run.CharacterSpacing;
                if (characterIndex < spacingValues.Length && double.TryParse(spacingValues[characterIndex], out var custom))
                    spacing = Math.Clamp(custom, -100, 100);
                lineWidth += (character <= 0x7f ? size * 0.62 : size) + spacing;
                lineHeight = Math.Max(lineHeight, size * 1.35);
                characterIndex++;
            }
        }
        NewLine();
        return (Math.Max(1, maxWidth), Math.Max(1, totalHeight));
    }

    private static double NormalizeSeconds(double seconds) => PositiveModulo(seconds, TimeSpan.FromDays(1).TotalSeconds);
    private static double PositiveModulo(double value, double divisor) => divisor <= 0 ? 0 : ((value % divisor) + divisor) % divisor;
}
