using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class TileContentResolver
{
    public static string Resolve(BoardTile tile, IReadOnlyList<Departure> departures, TimeSpan currentTime)
    {
        if (tile.ContentSource == TileContentSource.StaticText)
            return tile.Prefix + (tile.Text ?? "") + tile.Suffix;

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
