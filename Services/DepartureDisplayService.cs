using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class DepartureDisplayService
{
    public static IEnumerable<Departure> GetVisibleDepartures(BoardProject project)
    {
        var departures = project.Departures
            .Where(departure => project.IncludePassingTrains || !departure.IsPassing)
            .Where(departure => GetRule(project, departure)?.HideTrain != true)
            .Where(departure => !project.FilterByPlatforms || MatchesPlatformFilter(project, departure.Platform))
            .OrderBy(departure => departure.DepartureTime)
            .ToList();

        if (!project.IncludePassingTrains ||
            (!project.CollapseConsecutivePassingTrains && !project.OnlyShowConsecutivePassingTrains))
            return departures;

        var result = new List<Departure>();
        for (var index = 0; index < departures.Count;)
        {
            if (!departures[index].IsPassing)
            {
                result.Add(departures[index++]);
                continue;
            }

            var runStart = index;
            while (index < departures.Count && departures[index].IsPassing) index++;
            var runLength = index - runStart;
            if (project.OnlyShowConsecutivePassingTrains &&
                runLength < Math.Clamp(project.MinimumConsecutivePassingCount, 2, 99))
                continue;

            if (project.CollapseConsecutivePassingTrains)
                result.Add(departures[runStart]);
            else
                result.AddRange(departures.GetRange(runStart, runLength));
        }

        return result;
    }

    public static TrainTypeDisplayRule? GetRule(BoardProject project, Departure departure) =>
        project.TrainTypeDisplayRules.LastOrDefault(rule =>
            !string.IsNullOrWhiteSpace(rule.TrainType) &&
            string.Equals(rule.TrainType.Trim(), departure.Type, StringComparison.OrdinalIgnoreCase));

    public static bool MatchesPlatformFilter(BoardProject project, string platform) =>
        MatchesAnyPlatform(platform, project.PlatformFilter1, project.PlatformFilter2);

    public static bool MatchesAnyPlatform(string platform, string platform1, string platform2, bool emptyMatchesAll = false)
    {
        if (emptyMatchesAll && string.IsNullOrWhiteSpace(platform1) && string.IsNullOrWhiteSpace(platform2)) return true;
        return Matches(platform, platform1) || Matches(platform, platform2);
    }

    public static bool MatchesPlatformList(string platform, string configuredPlatforms) => configuredPlatforms
        .Split([',', '、', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(candidate => Matches(platform, candidate));

    private static bool Matches(string actual, string expected) =>
        !string.IsNullOrWhiteSpace(expected) &&
        string.Equals(NormalizePlatform(actual), NormalizePlatform(expected), StringComparison.OrdinalIgnoreCase);

    private static string NormalizePlatform(string value) => value.Trim().Replace("番線", "", StringComparison.Ordinal);
}
