using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public sealed record EffectiveTileStyle(string TextColor, string BackgroundColor, double FontSize, bool Bold,
    TileAnimationType? AnimationOverride = null, double AnimationIntervalSeconds = 1,
    double? BlinkVisibleSeconds = null, double? BlinkHiddenSeconds = null,
    string? AnimationPhaseId = null, Departure? AnimationDeparture = null);

public static class TileStyleResolver
{
    public static EffectiveTileStyle Resolve(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        var fallback = new EffectiveTileStyle(tile.TextColor, tile.BackgroundColor, Math.Max(6, tile.FontSize), false);
        var departure = GetDeparture(tile, project, currentTime);
        if (departure is null) return fallback;

        var rule = project.TrainStyleRules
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
        var phase = DeparturePhaseEngine.GetActivePhase(project, departure, currentTime);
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
        var source = run?.ContentSource ?? tile.ContentSource;
        if (!UsesDeparture(source)) return null;
        var offset = run?.DepartureOffset ?? tile.DepartureOffset;
        return TileContentResolver.GetUpcoming(project, currentTime)
            .ElementAtOrDefault(Math.Max(0, offset));
    }

    private static bool UsesDeparture(TileContentSource source) => source is
        TileContentSource.DepartureTime or TileContentSource.TrainType or TileContentSource.Destination or
        TileContentSource.Platform or TileContentSource.TrainNumber or TileContentSource.TrainName or TileContentSource.TrainNameNumber or
        TileContentSource.Summary or TileContentSource.DelayStatus or TileContentSource.DelayDuration or
        TileContentSource.DelayOrDepartureTime or TileContentSource.DeparturePhase or
        TileContentSource.FormationCars or TileContentSource.Remarks or TileContentSource.PlatformLeftArrow or
        TileContentSource.PlatformRightArrow;
}
