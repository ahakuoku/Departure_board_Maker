using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

[Flags]
public enum DepartureMatchAttributes
{
    None = 0,
    TrainType = 1 << 0,
    Destination = 1 << 1,
    Platform = 1 << 2,
    TrainName = 1 << 3,
    StopOrPass = 1 << 4,
    Remarks = 1 << 5,
    FormationCars = 1 << 6
}

public enum DepartureMatchMode
{
    And,
    Or
}

public static class DepartureRemarksCopyService
{
    public static int CopyRemarks(IEnumerable<Departure> departures, Departure source, string remarks,
        DepartureMatchAttributes attributes, DepartureMatchMode mode) =>
        CopyToMatches(departures, source, attributes, mode, target => target.Remarks = remarks);

    public static int CopyFormationCars(IEnumerable<Departure> departures, Departure source, int formationCars,
        DepartureMatchAttributes attributes, DepartureMatchMode mode) =>
        CopyToMatches(departures, source, attributes, mode, target => target.FormationCars = formationCars);

    private static int CopyToMatches(IEnumerable<Departure> departures, Departure source,
        DepartureMatchAttributes attributes, DepartureMatchMode mode, Action<Departure> apply)
    {
        if (attributes == DepartureMatchAttributes.None) return 0;
        // 備考や編成両数を照合条件に使う場合も、更新前の値で対象を確定する。
        var targets = departures.Where(target => Matches(source, target, attributes, mode)).ToList();
        foreach (var target in targets) apply(target);
        return targets.Count;
    }

    public static bool Matches(Departure source, Departure target, DepartureMatchAttributes attributes,
        DepartureMatchMode mode)
    {
        var results = new List<bool>();
        Add(DepartureMatchAttributes.TrainType,
            EqualText(source.Type, target.Type));
        Add(DepartureMatchAttributes.Destination,
            EqualText(source.Destination, target.Destination));
        Add(DepartureMatchAttributes.Platform,
            EqualPlatform(source, target));
        Add(DepartureMatchAttributes.TrainName,
            EqualText(source.TrainName, target.TrainName));
        Add(DepartureMatchAttributes.StopOrPass,
            source.IsPassing == target.IsPassing);
        Add(DepartureMatchAttributes.Remarks,
            string.Equals(source.Remarks?.Trim() ?? "", target.Remarks?.Trim() ?? "", StringComparison.Ordinal));
        Add(DepartureMatchAttributes.FormationCars,
            source.FormationCars == target.FormationCars);
        return results.Count > 0 && (mode == DepartureMatchMode.And ? results.All(value => value) : results.Any(value => value));

        void Add(DepartureMatchAttributes attribute, bool result)
        {
            if (attributes.HasFlag(attribute)) results.Add(result);
        }
    }

    private static bool EqualText(string? left, string? right) =>
        string.Equals(left?.Trim() ?? "", right?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);

    private static bool EqualPlatform(Departure source, Departure target)
    {
        if (ReferenceEquals(source, target)) return true;
        if (IsManuallyEntered(source) || IsManuallyEntered(target))
            return EqualText(NormalizePlatform(source.Platform), NormalizePlatform(target.Platform));
        return source.PlatformStationIndex >= 0 && source.PlatformTrackIndex >= 0 &&
               target.PlatformStationIndex >= 0 && target.PlatformTrackIndex >= 0 &&
               source.PlatformStationIndex == target.PlatformStationIndex &&
               source.PlatformTrackIndex == target.PlatformTrackIndex;
    }

    private static bool IsManuallyEntered(Departure departure) =>
        string.IsNullOrWhiteSpace(departure.SourceKey);

    private static string NormalizePlatform(string? value) =>
        (value ?? "").Trim().Replace("番線", "", StringComparison.OrdinalIgnoreCase);
}
