using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public sealed record EffectiveTileStyle(string TextColor, string BackgroundColor, double FontSize, bool Bold,
    TileAnimationType? AnimationOverride = null, double AnimationIntervalSeconds = 1,
    double? BlinkVisibleSeconds = null, double? BlinkHiddenSeconds = null,
    string? AnimationPhaseId = null, Departure? AnimationDeparture = null,
    ScopedPhaseBlinks? ScopedBlinks = null, BlinkStatePresentation? BlinkPresentation = null);

public sealed record PhaseBlinkRun(int Index, Departure Departure, DeparturePhaseRule Phase);

public sealed class ScopedPhaseBlinks(IReadOnlyList<PhaseBlinkRun> runs) : IEquatable<ScopedPhaseBlinks>
{
    public IReadOnlyList<PhaseBlinkRun> Runs { get; } = runs;

    public bool Equals(ScopedPhaseBlinks? other) => other is not null && Runs.SequenceEqual(other.Runs);
    public override bool Equals(object? obj) => obj is ScopedPhaseBlinks other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var run in Runs) hash.Add(run);
        return hash.ToHashCode();
    }
}

public static class TileStyleResolver
{
    public static EffectiveTileStyle Resolve(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        var fallback = new EffectiveTileStyle(tile.TextColor, tile.BackgroundColor, Math.Max(6, tile.FontSize), false);
        var departure = GetDeparture(tile, project, currentTime);
        var rule = departure is null ? null : project.TrainStyleRules
            .Select((item, index) => (item, index))
            .Where(pair => pair.item.Enabled && Matches(pair.item, departure))
            .OrderByDescending(pair => pair.item.Priority)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.item)
            .FirstOrDefault();
        var styled = rule is null ? fallback : new EffectiveTileStyle(
            string.IsNullOrWhiteSpace(rule.TextColor) ? fallback.TextColor : rule.TextColor,
            string.IsNullOrWhiteSpace(rule.BackgroundColor) ? fallback.BackgroundColor : rule.BackgroundColor,
            Math.Max(6, fallback.FontSize * Math.Clamp(rule.FontSizeMultiplier, 0.25, 4)),
            rule.Bold);
        styled = styled with { BlinkPresentation = BlinkStateAnimationService.ResolvePresentation(tile, project, currentTime) };
        var phase = departure is null ? null : DeparturePhaseEngine.GetActivePhase(project, departure, currentTime);
        // 接近表示だけを指定したフェーズでは、番線矢印のセル固有の点滅を継続する。
        if (phase?.AnimationType == TileAnimationType.None && IsPlatformArrowTile(tile))
            return ApplyPhase(styled, phase, departure) with { AnimationOverride = null };
        var firstBlinkRun = tile.TextRuns.FirstOrDefault(run => UsesPhaseBlink(run.ContentSource));
        if (firstBlinkRun is null)
            return phase?.AnimationType is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete
                ? styled : ApplyPhase(styled, phase, departure);
        if (tile.TextRuns.Any(run => !UsesPhaseBlink(run.ContentSource) ||
                                    run.DepartureOffset != firstBlinkRun.DepartureOffset))
        {
            // 同じセルに案内文や別列車があるとき、運行フェーズの点滅は項目単位で適用する。
            var upcoming = TileContentResolver.GetUpcoming(project, currentTime).ToList();
            var scoped = new List<PhaseBlinkRun>();
            for (var index = 0; index < tile.TextRuns.Count; index++)
            {
                var run = tile.TextRuns[index];
                if (!UsesPhaseBlink(run.ContentSource)) continue;
                var target = upcoming.ElementAtOrDefault(Math.Max(0, run.DepartureOffset));
                if (target is not null && DeparturePhaseEngine.GetActivePhase(project, target, currentTime) is
                    { AnimationType: TileAnimationType.Blink or TileAnimationType.BlinkDiscrete } blink)
                    scoped.Add(new PhaseBlinkRun(index, target, blink));
            }
            if (scoped.Count > 0 || phase?.AnimationType is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete)
                return styled with { ScopedBlinks = scoped.Count > 0 ? new ScopedPhaseBlinks(scoped) : null };
        }
        return ApplyPhase(styled, phase, departure);
    }

    private static EffectiveTileStyle ApplyPhase(EffectiveTileStyle styled, DeparturePhaseRule? phase,
        Departure? departure)
    {
        if (phase is null) return styled;
        return styled with
        {
            TextColor = string.IsNullOrWhiteSpace(phase.TextColor) ? styled.TextColor : phase.TextColor,
            BackgroundColor = string.IsNullOrWhiteSpace(phase.BackgroundColor) ? styled.BackgroundColor : phase.BackgroundColor,
            Bold = styled.Bold || phase.Bold,
            AnimationOverride = phase.AnimationType,
            AnimationIntervalSeconds = Math.Clamp(phase.AnimationIntervalSeconds, 0.2, 3600),
            BlinkVisibleSeconds = phase.BlinkVisibleSeconds,
            BlinkHiddenSeconds = phase.BlinkHiddenSeconds,
            AnimationPhaseId = phase.Id,
            AnimationDeparture = departure
        };
    }

    public static bool Matches(TrainStyleRule rule, Departure departure) =>
        (string.IsNullOrWhiteSpace(rule.TrainType) || string.Equals(rule.TrainType.Trim(), departure.Type, StringComparison.OrdinalIgnoreCase)) &&
        departure.EffectiveDelaySeconds >= Math.Max(0, rule.MinimumDelayMinutes) * 60;

    internal static Departure? GetDeparture(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        ProjectStore.Normalize(tile);
        var run = tile.TextRuns.FirstOrDefault(item => UsesDeparture(item.ContentSource));
        if (run is null) return null;
        return TileContentResolver.GetUpcoming(project, currentTime)
            .ElementAtOrDefault(Math.Max(0, run.DepartureOffset));
    }

    private static bool UsesDeparture(TileContentSource source) => source is
        TileContentSource.DepartureTime or TileContentSource.TrainType or TileContentSource.Destination or
        TileContentSource.Platform or TileContentSource.TrainNumber or TileContentSource.TrainName or TileContentSource.TrainNameNumber or
        TileContentSource.Summary or TileContentSource.DelayStatus or TileContentSource.DelayDuration or
        TileContentSource.DelayOrDepartureTime or TileContentSource.DeparturePhase or
        TileContentSource.FormationCars or TileContentSource.Remarks or TileContentSource.PlatformLeftArrow or
        TileContentSource.PlatformRightArrow;

    internal static bool IsPlatformArrowTile(BoardTile tile) => tile.TextRuns.Count > 0 &&
        tile.TextRuns.All(run => run.ContentSource is TileContentSource.PlatformLeftArrow or TileContentSource.PlatformRightArrow);

    private static bool UsesPhaseBlink(TileContentSource source) =>
        source != TileContentSource.Remarks && UsesDeparture(source);
}
