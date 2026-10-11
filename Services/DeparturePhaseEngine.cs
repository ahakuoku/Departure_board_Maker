using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class DeparturePhaseEngine
{
    public static TimeSpan GetEffectiveDepartureTime(Departure departure) =>
        Normalize(departure.DepartureTime + TimeSpan.FromSeconds(departure.EffectiveDelaySeconds));

    public static TimeSpan GetEffectiveEventTime(Departure departure, DeparturePhaseTimeBasis basis) =>
        Normalize((basis == DeparturePhaseTimeBasis.Arrival
                ? departure.ArrivalTime ?? departure.DepartureTime
                : departure.DepartureTime) +
            TimeSpan.FromSeconds(departure.EffectiveDelaySeconds));

    public static double GetRelativeSeconds(Departure departure, TimeSpan currentTime,
        DeparturePhaseTimeBasis basis = DeparturePhaseTimeBasis.Departure)
    {
        var delta = Normalize(currentTime) - GetEffectiveEventTime(departure, basis);
        if (delta > TimeSpan.FromHours(12)) delta -= TimeSpan.FromDays(1);
        if (delta <= -TimeSpan.FromHours(12)) delta += TimeSpan.FromDays(1);
        return delta.TotalSeconds;
    }

    public static DeparturePhaseRule? GetActivePhase(BoardProject project, Departure departure, TimeSpan currentTime)
    {
        return project.DeparturePhaseRules
            .Select((rule, index) => (rule, index))
            .Where(pair =>
            {
                var relative = GetRelativeSeconds(departure, currentTime, pair.rule.TimeBasis);
                return pair.rule.Enabled && MatchesTarget(pair.rule, departure) &&
                       relative >= Math.Min(pair.rule.RelativeStartSeconds, pair.rule.RelativeEndSeconds) &&
                       relative <= Math.Max(pair.rule.RelativeStartSeconds, pair.rule.RelativeEndSeconds);
            })
            .OrderByDescending(pair => pair.rule.Priority)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.rule)
            .FirstOrDefault();
    }

    public static bool MatchesTarget(DeparturePhaseRule rule, Departure departure)
    {
        var typeMatches = rule.Target switch
        {
            DeparturePhaseTarget.StoppingTrains => !departure.IsPassing,
            DeparturePhaseTarget.PassingTrains => departure.IsPassing,
            _ => true
        };
        return typeMatches && DepartureDisplayService.MatchesAnyPlatform(
            departure.Platform, rule.Platform1, rule.Platform2, emptyMatchesAll: true);
    }

    public static string GetStatusText(BoardProject project, Departure departure, TimeSpan currentTime)
    {
        var phase = GetActivePhase(project, departure, currentTime);
        if (phase is null) return TileContentResolver.IsDisplayDelay(project, departure)
            ? $"約{TileContentResolver.FormatDelayDuration(departure.EffectiveDelaySeconds)}遅れ" : "定刻";
        var relative = GetRelativeSeconds(departure, currentTime, phase.TimeBasis);
        var seconds = (int)Math.Ceiling(Math.Abs(relative));
        var minutes = (int)Math.Ceiling(seconds / 60d);
        return phase.StatusText
            .Replace("{seconds}", seconds.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{minutes}", minutes.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public static BoardScene? GetSceneOverride(BoardProject project, TimeSpan currentTime)
    {
        var departure = TileContentResolver.GetUpcoming(project, currentTime).FirstOrDefault();
        if (departure is null) return null;
        var phase = GetActivePhase(project, departure, currentTime);
        return phase is { UseSceneOverride: true }
            ? project.Scenes.FirstOrDefault(scene => scene.Id == phase.SceneId)
            : null;
    }

    public static double GetSortKey(Departure departure, TimeSpan currentTime, int holdSeconds)
    {
        var relative = GetRelativeSeconds(departure, currentTime);
        var secondsUntil = -relative;
        return relative <= Math.Max(0, holdSeconds) ? secondsUntil : secondsUntil + TimeSpan.FromDays(1).TotalSeconds;
    }

    public static bool IsInCurrentServiceDay(Departure departure, TimeSpan currentTime,
        TimeSpan boundary, int holdSeconds)
    {
        var current = GetServiceDayPosition(currentTime, boundary);
        var departureTime = GetEffectiveServiceDayPosition(departure, boundary);
        return departureTime >= current - Math.Max(0, holdSeconds);
    }

    public static double GetServiceDaySortKey(Departure departure, TimeSpan currentTime,
        TimeSpan boundary) => GetEffectiveServiceDayPosition(departure, boundary) -
                              GetServiceDayPosition(currentTime, boundary);

    private static double GetEffectiveServiceDayPosition(Departure departure, TimeSpan boundary) =>
        GetServiceDayPosition(departure.DepartureTime, boundary) + departure.EffectiveDelaySeconds;

    private static double GetServiceDayPosition(TimeSpan value, TimeSpan boundary)
    {
        var time = Normalize(value);
        var split = Normalize(boundary);
        return (time < split ? time + TimeSpan.FromDays(1) : time).TotalSeconds;
    }

    private static TimeSpan Normalize(TimeSpan value)
    {
        var ticks = value.Ticks % TimeSpan.TicksPerDay;
        if (ticks < 0) ticks += TimeSpan.TicksPerDay;
        return new TimeSpan(ticks);
    }
}
