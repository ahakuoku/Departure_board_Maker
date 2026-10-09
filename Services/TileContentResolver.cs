using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class TileContentResolver
{
    public static string Resolve(BoardTile tile, IReadOnlyList<Departure> departures, TimeSpan currentTime)
        => ResolveCore(tile, departures, currentTime, "", "");

    public static string Resolve(BoardTile tile, BoardProject project, TimeSpan currentTime)
        => ResolveCore(tile, project.Departures, currentTime, project.StationName, project.NoticeText);

    private static string ResolveCore(BoardTile tile, IReadOnlyList<Departure> departures, TimeSpan currentTime,
        string stationName, string noticeText)
    {
        var projectValue = tile.ContentSource switch
        {
            TileContentSource.StaticText => tile.Text ?? "",
            TileContentSource.CurrentTime => currentTime.ToString(@"hh\:mm\:ss"),
            TileContentSource.StationName => stationName,
            TileContentSource.Notice => noticeText,
            _ => null
        };
        if (projectValue is not null) return tile.Prefix + projectValue + tile.Suffix;

        var departure = GetUpcoming(departures, currentTime).ElementAtOrDefault(Math.Max(0, tile.DepartureOffset));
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
            TileContentSource.Summary => $"{FormatClock(departure.DepartureTime)}  {departure.Type}  {departure.Destination}",
            _ => tile.Text ?? ""
        };
        return tile.Prefix + value + tile.Suffix;
    }

    public static IEnumerable<Departure> GetUpcoming(IEnumerable<Departure> departures, TimeSpan currentTime) =>
        departures.OrderBy(item => WaitUntil(item.DepartureTime, currentTime));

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
