using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public sealed record EffectiveTileStyle(string TextColor, string BackgroundColor, double FontSize, bool Bold,
    TileAnimationType? AnimationOverride = null, double AnimationIntervalSeconds = 1);

public static class TileStyleResolver
{
    public static EffectiveTileStyle Resolve(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        var fallback = new EffectiveTileStyle(tile.TextColor, tile.BackgroundColor, Math.Max(6, tile.FontSize), false);
        if (!UsesDeparture(tile.ContentSource)) return fallback;
        var departure = TileContentResolver.GetUpcoming(project, currentTime)
            .ElementAtOrDefault(Math.Max(0, tile.DepartureOffset));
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
            AnimationIntervalSeconds = Math.Clamp(phase.AnimationIntervalSeconds, 0.2, 3600)
        };
    }

    public static bool Matches(TrainStyleRule rule, Departure departure) =>
        (string.IsNullOrWhiteSpace(rule.TrainType) || string.Equals(rule.TrainType.Trim(), departure.Type, StringComparison.OrdinalIgnoreCase)) &&
        departure.DelayMinutes >= Math.Max(0, rule.MinimumDelayMinutes);

    public static string ResolveRunTextColor(BoardTextRun run, BoardProject project, TimeSpan currentTime,
        string fallback)
    {
        if (run.ContentSource != TileContentSource.TrainType) return fallback;
        var departure = TileContentResolver.GetUpcoming(project, currentTime)
            .ElementAtOrDefault(Math.Max(0, run.DepartureOffset));
        if (departure is null) return fallback;
        var phase = DeparturePhaseEngine.GetActivePhase(project, departure, currentTime);
        if (!string.IsNullOrWhiteSpace(phase?.TextColor)) return phase.TextColor;
        var typeColor = DepartureDisplayService.GetRule(project, departure)?.TextColor;
        return string.IsNullOrWhiteSpace(typeColor) ? fallback : typeColor;
    }

    private static bool UsesDeparture(TileContentSource source) => source is
        TileContentSource.DepartureTime or TileContentSource.TrainType or TileContentSource.Destination or
        TileContentSource.Platform or TileContentSource.TrainNumber or TileContentSource.TrainName or TileContentSource.TrainNameNumber or
        TileContentSource.Summary or TileContentSource.DelayStatus or TileContentSource.DeparturePhase or
        TileContentSource.FormationCars or TileContentSource.Remarks or TileContentSource.PlatformLeftArrow or
        TileContentSource.PlatformRightArrow;
}
