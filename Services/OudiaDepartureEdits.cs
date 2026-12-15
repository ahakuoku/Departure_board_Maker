using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public static class OudiaDepartureEdits
{
    public static void Restore(IReadOnlyList<Departure> imported, IReadOnlyList<Departure> previous)
    {
        var savedByKey = previous.Where(train => !string.IsNullOrWhiteSpace(train.SourceKey))
            .ToLookup(train => train.SourceKey, StringComparer.Ordinal);
        var matches = imported.Select(train => (Train: train, Saved: savedByKey[train.SourceKey].FirstOrDefault()))
            .ToList();
        // 旧版は時刻が同じ無番号列車間で、種別・行先・番線までコピーしていた。
        // 保存値が別列車の原ダイヤと一致する場合に限り、複製された表示項目を原ダイヤへ戻す。
        var originals = matches.Where(pair => pair.Saved is not null &&
            DisplayIdentity(pair.Train) == DisplayIdentity(pair.Saved))
            .Select(pair => (Identity: DisplayIdentity(pair.Train), Track: TrackIdentity(pair.Train)))
            .ToLookup(pair => pair.Identity, pair => pair.Track);
        foreach (var (train, saved) in matches)
        {
            if (saved is null) continue;
            var repair = string.IsNullOrWhiteSpace(train.TrainNumber) &&
                         string.IsNullOrWhiteSpace(saved.TrainNumber) &&
                         train.DepartureTime == saved.DepartureTime && train.ArrivalTime == saved.ArrivalTime &&
                         DisplayIdentity(train) != DisplayIdentity(saved) &&
                         train.PlatformStationIndex >= 0 && train.PlatformTrackIndex >= 0 &&
                         originals[DisplayIdentity(saved)].Any(track => track.Station == train.PlatformStationIndex &&
                             track.Track >= 0 && track.Track != train.PlatformTrackIndex);
            if (!repair)
            {
                train.DepartureTime = saved.DepartureTime;
                train.ArrivalTime = saved.ArrivalTime;
                train.TrainNumber = saved.TrainNumber;
                train.TrainName = saved.TrainName;
                train.TrainNameNumber = saved.TrainNameNumber;
                train.Destination = saved.Destination;
                train.Platform = saved.Platform;
                train.Type = saved.Type;
                train.IsPassing = saved.IsPassing;
            }
            train.DelaySeconds = saved.EffectiveDelaySeconds;
            train.DelayMinutes = train.DelaySeconds / 60;
            train.FormationCars = saved.FormationCars;
            train.Remarks = saved.Remarks;
        }
    }

    private static (int Station, int Track) TrackIdentity(Departure train) =>
        (train.PlatformStationIndex, train.PlatformTrackIndex);

    private static (TimeSpan Departure, TimeSpan? Arrival, string Number, string Name, string NameNumber,
        string Destination, string Platform, string Type, bool IsPassing) DisplayIdentity(Departure train) =>
        (train.DepartureTime, train.ArrivalTime, train.TrainNumber, train.TrainName, train.TrainNameNumber,
            train.Destination, train.Platform, train.Type, train.IsPassing);
}
