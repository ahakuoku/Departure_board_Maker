using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class SceneRuleEngine
{
    public static BoardScene? GetActiveScene(BoardProject project, TimeSpan currentTime)
    {
        if (DeparturePhaseEngine.GetSceneOverride(project, currentTime) is { } phaseScene) return phaseScene;
        var rule = project.Rules
            .Select((item, index) => (item, index))
            .Where(pair => pair.item.Enabled && IsMatch(pair.item, project.Departures, currentTime))
            .OrderByDescending(pair => pair.item.Priority)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.item)
            .FirstOrDefault();
        return rule is null ? null : project.Scenes.FirstOrDefault(scene => scene.Id == rule.SceneId);
    }

    public static bool IsMatch(DisplayRule rule, IReadOnlyList<Departure> departures, TimeSpan currentTime) =>
        rule.TriggerType switch
        {
            SceneTriggerType.TimeRange => IsWithin(currentTime, rule.Start, rule.End),
            SceneTriggerType.RelativeToDeparture => IsRelativeMatch(rule, departures, currentTime),
            _ => false
        };

    private static bool IsRelativeMatch(DisplayRule rule, IReadOnlyList<Departure> departures, TimeSpan currentTime)
    {
        if (departures.Count == 0) return false;
        var deltas = departures.Select(item => SignedDeltaSeconds(currentTime, DeparturePhaseEngine.GetEffectiveDepartureTime(item)));
        IEnumerable<double> ordered = rule.RelativeEndSeconds <= 0
            ? deltas.Where(delta => delta <= 0).OrderByDescending(delta => delta)
            : rule.RelativeStartSeconds >= 0
                ? deltas.Where(delta => delta >= 0).OrderBy(delta => delta)
                : deltas.OrderBy(Math.Abs);
        var candidates = ordered.ToList();
        var offset = Math.Max(0, rule.DepartureOffset);
        if (offset >= candidates.Count) return false;
        var selected = candidates[offset];
        return selected >= rule.RelativeStartSeconds && selected <= rule.RelativeEndSeconds;
    }

    private static double SignedDeltaSeconds(TimeSpan currentTime, TimeSpan departureTime)
    {
        var day = TimeSpan.FromDays(1);
        var halfDay = TimeSpan.FromHours(12);
        var departure = new TimeSpan(departureTime.Ticks % day.Ticks);
        var delta = currentTime - departure;
        if (delta > halfDay) delta -= day;
        if (delta <= -halfDay) delta += day;
        return delta.TotalSeconds;
    }

    private static bool IsWithin(TimeSpan current, TimeOnly start, TimeOnly end)
    {
        if (start == end) return true;
        return start < end
            ? current >= start.ToTimeSpan() && current < end.ToTimeSpan()
            : current >= start.ToTimeSpan() || current < end.ToTimeSpan();
    }
}
