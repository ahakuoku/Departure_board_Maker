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

    public static string Resolve(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        var projectValue = tile.ContentSource switch
        {
            TileContentSource.StaticText => tile.Text ?? "",
            TileContentSource.CurrentTime => currentTime.ToString(@"hh\:mm\:ss"),
            TileContentSource.StationName => project.StationName,
            TileContentSource.Notice => project.NoticeText,
            _ => null
        };
        if (projectValue is not null) return tile.Prefix + projectValue + tile.Suffix;

        var departure = GetUpcoming(project, currentTime).ElementAtOrDefault(Math.Max(0, tile.DepartureOffset));
        if (departure is null) return "";
        var value = tile.ContentSource switch
        {
            TileContentSource.DepartureTime => FormatClock(departure.DepartureTime),
            TileContentSource.TrainType => departure.Type,
            TileContentSource.Destination => departure.Destination,
            TileContentSource.Platform => departure.Platform,
            TileContentSource.TrainNumber => departure.TrainNumber,
            TileContentSource.TrainName => departure.TrainName,
            TileContentSource.DelayStatus => departure.DelayMinutes > 0 ? $"約{departure.DelayMinutes}分遅れ" : "定刻",
            TileContentSource.DeparturePhase => DeparturePhaseEngine.GetStatusText(project, departure, currentTime),
            TileContentSource.Summary => $"{FormatClock(departure.DepartureTime)}  {departure.Type}  {departure.Destination}",
            _ => tile.Text ?? ""
        };
        return tile.Prefix + value + tile.Suffix;
    }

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
        var value = contentSource switch
        {
            TileContentSource.DepartureTime => FormatClock(departure.DepartureTime),
            TileContentSource.TrainType => departure.Type,
            TileContentSource.Destination => departure.Destination,
            TileContentSource.Platform => departure.Platform,
            TileContentSource.TrainNumber => departure.TrainNumber,
            TileContentSource.TrainName => departure.TrainName,
            TileContentSource.DelayStatus => departure.DelayMinutes > 0 ? $"約{departure.DelayMinutes}分遅れ" : "定刻",
            TileContentSource.DeparturePhase when project is not null => DeparturePhaseEngine.GetStatusText(project, departure, currentTime),
            TileContentSource.Summary => $"{FormatClock(departure.DepartureTime)}  {departure.Type}  {departure.Destination}",
            _ => text ?? ""
        };
        return prefix + Customize(value, contentSource, text, useCustomText) + suffix;
    }

    private static string Customize(string value, TileContentSource source, string? text, bool useCustomText)
    {
        if (source == TileContentSource.StaticText || !useCustomText) return value;
        var template = text ?? "";
        return template.Contains("{value}", StringComparison.Ordinal)
            ? template.Replace("{value}", value, StringComparison.Ordinal)
            : template;
    }

    public static IEnumerable<Departure> GetUpcoming(IEnumerable<Departure> departures, TimeSpan currentTime) =>
        departures.OrderBy(item => DeparturePhaseEngine.GetSortKey(item, currentTime, 0));

    public static IEnumerable<Departure> GetUpcoming(BoardProject project, TimeSpan currentTime) =>
        project.Departures.OrderBy(item => DeparturePhaseEngine.GetSortKey(item, currentTime, project.DepartureRowAdvanceSeconds));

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
