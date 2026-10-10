using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class TileContentResolver
{
    public static string Resolve(BoardTextRun run, IReadOnlyList<Departure> departures, TimeSpan currentTime)
        => ResolveCore(run.ContentSource, run.Text, run.DepartureOffset, run.Prefix, run.Suffix,
            departures, currentTime, "", "", null, run.UseCustomText);

    public static string Resolve(BoardTextRun run, BoardProject project, TimeSpan currentTime)
        => ResolveCore(run.ContentSource, run.Text, run.DepartureOffset, run.Prefix, run.Suffix,
            project.Departures, currentTime, project.StationName, project.NoticeText, project, run.UseCustomText);

    public static string Resolve(BoardTile tile, IReadOnlyList<Departure> departures, TimeSpan currentTime)
        => ResolveCore(tile, departures, currentTime, "", "");

    public static string Resolve(BoardTile tile, BoardProject project, TimeSpan currentTime) =>
        ResolveCore(tile.ContentSource, tile.Text, tile.DepartureOffset, tile.Prefix, tile.Suffix,
            project.Departures, currentTime, project.StationName, project.NoticeText, project, false);

    private static string ResolveCore(BoardTile tile, IReadOnlyList<Departure> departures, TimeSpan currentTime,
        string stationName, string noticeText)
        => ResolveCore(tile.ContentSource, tile.Text, tile.DepartureOffset, tile.Prefix, tile.Suffix,
            departures, currentTime, stationName, noticeText, null, false);

    private static string ResolveCore(TileContentSource contentSource, string? text, int departureOffset,
        string prefix, string suffix, IReadOnlyList<Departure> departures, TimeSpan currentTime,
        string stationName, string noticeText, BoardProject? project, bool useCustomText)
    {
        var projectValue = contentSource switch
        {
            TileContentSource.StaticText => text ?? "",
            TileContentSource.CurrentTime => currentTime.ToString(@"hh\:mm\:ss"),
            TileContentSource.StationName => stationName,
            TileContentSource.Notice => noticeText,
            _ => null
        };
        if (projectValue is not null)
            return prefix + Customize(projectValue, contentSource, text, useCustomText) + suffix;

        var departure = (project is null ? GetUpcoming(departures, currentTime) : GetUpcoming(project, currentTime))
            .ElementAtOrDefault(Math.Max(0, departureOffset));
        if (departure is null) return "";
        if (project is not null && DeparturePhaseEngine.GetActivePhase(project, departure, currentTime)?.HideDeparture == true)
            return "";
        var displayRule = project is null ? null : DepartureDisplayService.GetRule(project, departure);
        if (contentSource == TileContentSource.DepartureTime &&
            ((departure.IsPassing && project?.ShowPassingTrainTimes != true) || displayRule?.HideTime == true)) return "";
        if (contentSource == TileContentSource.TrainType &&
            (displayRule?.HideType == true || (departure.IsPassing && project?.HidePassingTrainType == true))) return "";
        var value = contentSource switch
        {
            TileContentSource.DepartureTime => FormatClock(departure.DepartureTime),
            TileContentSource.TrainType => departure.Type,
            TileContentSource.Destination when departure.IsPassing && project?.ShowPassingTextInDestination == true =>
                project.PassingDestinationText,
            TileContentSource.Destination when displayRule?.ShowTypeInDestination == true => departure.Type,
            TileContentSource.Destination => departure.Destination,
            TileContentSource.Platform => departure.Platform,
            TileContentSource.PlatformLeftArrow when project is not null && DepartureDisplayService.MatchesPlatformList(departure.Platform, project.LeftArrowPlatforms) => "←",
            TileContentSource.PlatformRightArrow when project is not null && DepartureDisplayService.MatchesPlatformList(departure.Platform, project.RightArrowPlatforms) => "→",
            TileContentSource.TrainNumber => departure.TrainNumber,
            TileContentSource.TrainName => departure.TrainName,
            TileContentSource.TrainNameNumber => departure.TrainNameNumber,
            TileContentSource.FormationCars => departure.FormationCars > 0 ? departure.FormationCars.ToString() : "",
            TileContentSource.Remarks => departure.Remarks,
            TileContentSource.DelayStatus => departure.DelayMinutes > 0 ? $"約{departure.DelayMinutes}分遅れ" : "定刻",
            TileContentSource.DeparturePhase when project is not null => DeparturePhaseEngine.GetStatusText(project, departure, currentTime),
            TileContentSource.Summary => BuildSummary(project, departure, displayRule),
            _ => text ?? ""
        };
        if (value.Length == 0 && !useCustomText) return "";
        var effectiveSuffix = contentSource == TileContentSource.Platform && project?.ShowPlatformSuffix == false ? "" : suffix;
        return prefix + Customize(value, contentSource, text, useCustomText) + effectiveSuffix;
    }

    private static string Customize(string value, TileContentSource source, string? text, bool useCustomText)
    {
        if (source == TileContentSource.StaticText || !useCustomText) return value;
        var template = text ?? "";
        return template.Contains("{value}", StringComparison.Ordinal)
            ? template.Replace("{value}", value, StringComparison.Ordinal)
            : template;
    }

    private static string BuildSummary(BoardProject? project, Departure departure, TrainTypeDisplayRule? rule)
    {
        var hideTime = rule?.HideTime == true || (departure.IsPassing && project?.ShowPassingTrainTimes != true);
        var hideType = rule?.HideType == true || (departure.IsPassing && project?.HidePassingTrainType == true);
        var destination = departure.IsPassing && project?.ShowPassingTextInDestination == true
            ? project.PassingDestinationText
            : rule?.ShowTypeInDestination == true ? departure.Type : departure.Destination;
        return string.Join("  ", new[]
        {
            hideTime ? "" : FormatClock(departure.DepartureTime),
            hideType ? "" : departure.Type,
            destination
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    public static IEnumerable<Departure> GetUpcoming(IEnumerable<Departure> departures, TimeSpan currentTime) =>
        departures.OrderBy(item => DeparturePhaseEngine.GetSortKey(item, currentTime, 0));

    public static IEnumerable<Departure> GetUpcoming(BoardProject project, TimeSpan currentTime) =>
        DepartureDisplayService.GetVisibleDepartures(project)
            .OrderBy(item => DeparturePhaseEngine.GetSortKey(item, currentTime, project.DepartureRowAdvanceSeconds));

    public static string FormatClock(TimeSpan value)
    {
        var normalized = new TimeSpan(value.Ticks % TimeSpan.TicksPerDay);
        return normalized.ToString(@"hh\:mm");
    }

    public static TimeSpan WaitUntil(TimeSpan departure, TimeSpan currentTime)
    {
        var normalized = new TimeSpan(departure.Ticks % TimeSpan.TicksPerDay);
        return normalized >= currentTime ? normalized - currentTime : normalized + TimeSpan.FromDays(1) - currentTime;
    }
}
