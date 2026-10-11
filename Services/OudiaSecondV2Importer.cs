using System.Globalization;
using System.IO;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

/// <summary>OuDiaSecond V2 の .oud2 ファイルを発車標用の列車一覧へ変換します。</summary>
public sealed class OudiaSecondV2Importer
{
    public async Task<OudiaDocument> ImportAsync(string filePath)
    {
        if (!string.Equals(Path.GetExtension(filePath), ".oud2", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("OuDiaSecond V2 の .oud2 ファイルを選択してください。");

        var root = Parse(await File.ReadAllLinesAsync(filePath));
        var fileType = root.Get("FileType");
        if (!fileType.StartsWith("OuDiaSecond.", StringComparison.Ordinal))
            throw new InvalidDataException($"対応していないファイル形式です: {fileType}");

        var rosen = root.Children.FirstOrDefault(node => node.Name == "Rosen")
            ?? throw new InvalidDataException("Rosen セクションがありません。");
        var stations = rosen.Children.Where(node => node.Name == "Eki").Select(ParseStation).ToList();
        var types = rosen.Children.Where(node => node.Name == "Ressyasyubetsu")
            .Select(node => node.Get("Ryakusyou", node.Get("Syubetsumei", "列車"))).ToList();
        var diagrams = rosen.Children.Where(node => node.Name == "Dia")
            .Select(node => ParseDiagram(node, stations.Count)).ToList();

        if (stations.Count == 0 || diagrams.Count == 0)
            throw new InvalidDataException("駅またはダイヤが見つかりません。");
        return new OudiaDocument(fileType, rosen.Get("Rosenmei"), stations, types, diagrams);
    }

    private static OudiaStation ParseStation(Node node)
    {
        var tracks = node.Children.FirstOrDefault(child => child.Name == "EkiTrack2Cont")?.Children
            .Where(child => child.Name == "EkiTrack2")
            .Select(child => child.Get("TrackRyakusyou", child.Get("TrackName")))
            .ToList() ?? [];
        return new OudiaStation(node.Get("Ekimei"), tracks,
            ParseOptionalInt(node.Get("BrunchCoreEkiIndex")),
            ParseOptionalInt(node.Get("LoopOriginEkiIndex")));
    }

    private static OudiaDiagram ParseDiagram(Node node, int stationCount)
    {
        var trains = new List<OudiaTrain>();
        foreach (var directionNode in node.Children.Where(child => child.Name is "Kudari" or "Nobori"))
        foreach (var trainNode in directionNode.Children.Where(child => child.Name == "Ressya"))
        {
            var cells = trainNode.Get("EkiJikoku").Split(',', StringSplitOptions.None)
                .Select(ParseStationTime).ToList();
            while (cells.Count < stationCount) cells.Add(OudiaStationTime.Empty);
            if (cells.Count > stationCount) cells.RemoveRange(stationCount, cells.Count - stationCount);
            // OuDiaSecondのEkiJikokuは列車の進行方向順で保存される。
            // NoboriはRosen内のEki配列と逆順なので、以降の処理で常に物理駅Indexを使えるよう戻す。
            if (directionNode.Name == "Nobori") cells.Reverse();
            trains.Add(new OudiaTrain(directionNode.Name, trainNode.Get("Ressyabangou"),
                trainNode.Get("Ressyamei"), trainNode.Get("Gousuu"), ParseInt(trainNode.Get("Syubetsu")), cells));
        }
        return new OudiaDiagram(node.Get("DiaName", "名称なしダイヤ"), trains);
    }

    private static OudiaStationTime ParseStationTime(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return OudiaStationTime.Empty;
        var semicolon = value.IndexOf(';');
        var dollar = value.IndexOf('$');
        var handlingEnd = semicolon >= 0 ? semicolon : dollar >= 0 ? dollar : value.Length;
        var handling = ParseInt(value[..handlingEnd]);
        var timePart = semicolon >= 0
            ? value[(semicolon + 1)..(dollar >= 0 ? dollar : value.Length)]
            : "";
        var track = dollar >= 0 ? ParseInt(value[(dollar + 1)..]) : 0;
        var slash = timePart.IndexOf('/');
        var arrival = slash >= 0 ? ParseTime(timePart[..slash]) : null;
        var departure = ParseTime(slash >= 0 ? timePart[(slash + 1)..] : timePart);
        return new OudiaStationTime(handling, arrival, departure, track);
    }

    private static TimeSpan? ParseTime(string value)
    {
        if (value.Length is < 3 or > 6 || !value.All(char.IsDigit)) return null;
        var hasSeconds = value.Length >= 5;
        var hourLength = value.Length - (hasSeconds ? 4 : 2);
        if (!int.TryParse(value[..hourLength], CultureInfo.InvariantCulture, out var hours) ||
            !int.TryParse(value.Substring(hourLength, 2), CultureInfo.InvariantCulture, out var minutes)) return null;
        var seconds = hasSeconds && int.TryParse(value[^2..], CultureInfo.InvariantCulture, out var parsedSeconds) ? parsedSeconds : 0;
        return minutes < 60 && seconds < 60
            ? TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds) : null;
    }

    private static int ParseInt(string value) => int.TryParse(value, out var result) ? result : 0;

    private static int? ParseOptionalInt(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : null;

    private static Node Parse(IEnumerable<string> lines)
    {
        var root = new Node("Root");
        var stack = new Stack<Node>();
        stack.Push(root);
        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd('\r');
            if (line == ".") { if (stack.Count > 1) stack.Pop(); continue; }
            if (line.EndsWith('.') && !line.Contains('='))
            {
                var child = new Node(line[..^1]);
                stack.Peek().Children.Add(child);
                stack.Push(child);
                continue;
            }
            var separator = line.IndexOf('=');
            if (separator >= 0) stack.Peek().Properties[line[..separator]] = line[(separator + 1)..];
        }
        return root;
    }

    private sealed class Node(string name)
    {
        public string Name { get; } = name;
        public Dictionary<string, string> Properties { get; } = new(StringComparer.Ordinal);
        public List<Node> Children { get; } = [];
        public string Get(string name, string fallback = "") => Properties.GetValueOrDefault(name, fallback);
    }
}

public sealed record OudiaDocument(string FileType, string RouteName, IReadOnlyList<OudiaStation> Stations,
    IReadOnlyList<string> TrainTypes, IReadOnlyList<OudiaDiagram> Diagrams)
{
    public IReadOnlyList<Departure> GetDepartures(string diagramName, int stationIndex, string direction, bool includePassing = false)
        => GetDeparturesCore(diagramName, stationIndex, train => train.Direction == direction, includePassing);

    /// <summary>選択駅を発車する列車を、下り・上りの区別なく取得します。</summary>
    public IReadOnlyList<Departure> GetDeparturesAllDirections(string diagramName, int stationIndex, bool includePassing = false)
        => GetDeparturesCore(diagramName, stationIndex, _ => true, includePassing);

    /// <summary>
    /// 分岐駅・環状線設定で同一駅扱いになっている駅Indexを、間接接続を含めて返します。
    /// </summary>
    public IReadOnlyList<int> GetConnectedStationIndices(int stationIndex)
    {
        if (stationIndex < 0 || stationIndex >= Stations.Count) return [];
        var connected = new HashSet<int> { stationIndex };
        var pending = new Queue<int>();
        pending.Enqueue(stationIndex);

        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            for (var index = 0; index < Stations.Count; index++)
            {
                if (connected.Contains(index)) continue;
                var station = Stations[index];
                var linksToCurrent = station.BranchCoreStationIndex == current || station.LoopOriginStationIndex == current;
                var currentStation = Stations[current];
                var currentLinksToStation = currentStation.BranchCoreStationIndex == index ||
                    currentStation.LoopOriginStationIndex == index;
                if (!linksToCurrent && !currentLinksToStation) continue;
                connected.Add(index);
                pending.Enqueue(index);
            }
        }

        return connected.OrderBy(index => index).ToList();
    }

    private IReadOnlyList<Departure> GetDeparturesCore(string diagramName, int stationIndex,
        Func<OudiaTrain, bool> directionFilter, bool includePassing)
    {
        if (stationIndex < 0 || stationIndex >= Stations.Count) return [];
        var diagram = Diagrams.FirstOrDefault(item => item.Name == diagramName) ?? Diagrams[0];
        var connectedStationIndices = GetConnectedStationIndices(stationIndex);
        return diagram.Trains.Where(directionFilter)
            .Select(train => ToDeparture(train, connectedStationIndices, includePassing, diagram.Name)).Where(item => item is not null)
            .Cast<Departure>().OrderBy(item => item.DepartureTime).ToList();
    }

    private Departure? ToDeparture(OudiaTrain train, IReadOnlyList<int> stationIndices, bool includePassing, string diagramName)
    {
        var stationVisits = stationIndices
            .Where(index => index >= 0 && index < train.StationTimes.Count)
            .Select(index => (Index: index, Time: train.StationTimes[index]))
            .Where(item => item.Time.Handling is 1 or 2)
            .ToList();
        if (stationVisits.Count == 0) return null;

        // A-B-C/B-D のような分岐では、Bへの着時刻とBからの発時刻が別の駅Indexに
        // 分かれて保存される。接続駅群を一つの実駅として扱い、列車を一行に統合する。
        var isPassing = stationVisits.All(item => item.Time.Handling == 2);
        if (isPassing && !includePassing) return null;
        var isPassageTimeEstimated = false;
        var departureVisit = OrderInTravelDirection(stationVisits, train.Direction)
            .FirstOrDefault(item => item.Time.Departure is not null);
        var eventTime = departureVisit.Time?.Departure;
        if (isPassing && eventTime is null)
        {
            departureVisit = OrderInTravelDirection(stationVisits, train.Direction)
                .FirstOrDefault(item => item.Time.Arrival is not null);
            eventTime = departureVisit.Time?.Arrival;
        }
        if (isPassing && eventTime is null)
        {
            var estimate = EstimatePassageTime(train, stationIndices);
            if (estimate is not null)
            {
                departureVisit = stationVisits.First(item => item.Index == estimate.Value.StationIndex);
                eventTime = estimate.Value.Time;
                isPassageTimeEstimated = true;
            }
        }
        if (eventTime is null) return null;

        var arrivalVisit = OrderAgainstTravelDirection(stationVisits, train.Direction)
            .FirstOrDefault(item => item.Time.Arrival is not null);
        var arrivalTime = arrivalVisit.Time?.Arrival;
        var activeIndices = train.StationTimes.Select((time, index) => (time, index))
            .Where(item => item.time.Handling != 0).Select(item => item.index).ToList();
        var fallbackStationIndex = departureVisit.Index;
        var destinationIndex = train.Direction == "Nobori"
            ? activeIndices.DefaultIfEmpty(fallbackStationIndex).Min()
            : activeIndices.DefaultIfEmpty(fallbackStationIndex).Max();
        var type = train.TypeIndex >= 0 && train.TypeIndex < TrainTypes.Count ? TrainTypes[train.TypeIndex] : "列車";
        var stationTime = departureVisit.Time!;
        var tracks = Stations[departureVisit.Index].Tracks;
        var platform = stationTime.TrackIndex >= 0 && stationTime.TrackIndex < tracks.Count && tracks[stationTime.TrackIndex].Length > 0
            ? tracks[stationTime.TrackIndex] : (stationTime.TrackIndex + 1).ToString(CultureInfo.InvariantCulture);
        return new Departure { SourceKey = string.Join("|", diagramName, train.Direction, train.Number,
                train.Name, train.NameNumber, train.TypeIndex, eventTime.Value.Ticks,
                string.Join(",", stationIndices)), DepartureTime = eventTime.Value, ArrivalTime = arrivalTime,
            TrainNumber = train.Number, TrainName = train.Name, TrainNameNumber = train.NameNumber,
            Destination = Stations[destinationIndex].Name,
            Platform = platform, PlatformStationIndex = departureVisit.Index,
            PlatformTrackIndex = stationTime.TrackIndex, Type = type, IsPassing = isPassing,
            IsPassageTimeEstimated = isPassageTimeEstimated };
    }

    private static (int StationIndex, TimeSpan Time)? EstimatePassageTime(
        OudiaTrain train, IReadOnlyList<int> stationIndices)
    {
        var estimates = stationIndices
            .Where(index => index >= 0 && index < train.StationTimes.Count &&
                            train.StationTimes[index].Handling == 2)
            .Select(index => EstimatePassageTimeAt(train, index))
            .Where(estimate => estimate is not null)
            .Select(estimate => estimate!.Value)
            .OrderBy(estimate => estimate.AnchorDistance)
            .ToList();
        return estimates.Count == 0 ? null : (estimates[0].StationIndex, estimates[0].Time);
    }

    private static (int StationIndex, TimeSpan Time, int AnchorDistance)? EstimatePassageTimeAt(
        OudiaTrain train, int stationIndex)
    {
        var isNobori = train.Direction == "Nobori";
        var previous = train.StationTimes.Select((time, index) => (Time: time, Index: index))
            .Where(item => item.Time.Handling is 1 or 2 &&
                           (isNobori ? item.Index > stationIndex : item.Index < stationIndex))
            .Select(item => (item.Index, Value: item.Time.Departure ?? item.Time.Arrival))
            .Where(item => item.Value is not null)
            .OrderBy(item => Math.Abs(item.Index - stationIndex))
            .FirstOrDefault();
        var next = train.StationTimes.Select((time, index) => (Time: time, Index: index))
            .Where(item => item.Time.Handling is 1 or 2 &&
                           (isNobori ? item.Index < stationIndex : item.Index > stationIndex))
            .Select(item => (item.Index, Value: item.Time.Arrival ?? item.Time.Departure))
            .Where(item => item.Value is not null)
            .OrderBy(item => Math.Abs(item.Index - stationIndex))
            .FirstOrDefault();

        var previousDistance = previous.Value is null ? 0 : Math.Abs(previous.Index - stationIndex);
        var nextDistance = next.Value is null ? 0 : Math.Abs(next.Index - stationIndex);
        TimeSpan estimate;
        if (previous.Value is not null && next.Value is not null)
        {
            var start = previous.Value.Value;
            var end = next.Value.Value;
            while (end < start) end += TimeSpan.FromDays(1);
            var ratio = previousDistance / (double)(previousDistance + nextDistance);
            estimate = start + TimeSpan.FromTicks((long)((end - start).Ticks * ratio));
        }
        else if (previous.Value is not null)
        {
            estimate = previous.Value.Value + TimeSpan.FromMinutes(Math.Max(1, previousDistance));
        }
        else if (next.Value is not null)
        {
            estimate = next.Value.Value - TimeSpan.FromMinutes(Math.Max(1, nextDistance));
            while (estimate < TimeSpan.Zero) estimate += TimeSpan.FromDays(1);
        }
        else
        {
            return null;
        }

        return (stationIndex, estimate, previousDistance + nextDistance);
    }

    private static IEnumerable<(int Index, OudiaStationTime Time)> OrderInTravelDirection(
        IEnumerable<(int Index, OudiaStationTime Time)> visits, string direction) =>
        direction == "Nobori" ? visits.OrderBy(item => item.Index) : visits.OrderByDescending(item => item.Index);

    private static IEnumerable<(int Index, OudiaStationTime Time)> OrderAgainstTravelDirection(
        IEnumerable<(int Index, OudiaStationTime Time)> visits, string direction) =>
        direction == "Nobori" ? visits.OrderByDescending(item => item.Index) : visits.OrderBy(item => item.Index);
}

public sealed record OudiaStation(string Name, IReadOnlyList<string> Tracks,
    int? BranchCoreStationIndex, int? LoopOriginStationIndex);
public sealed record OudiaDiagram(string Name, IReadOnlyList<OudiaTrain> Trains);
public sealed record OudiaTrain(string Direction, string Number, string Name, string NameNumber, int TypeIndex, IReadOnlyList<OudiaStationTime> StationTimes);
public sealed record OudiaStationTime(int Handling, TimeSpan? Arrival, TimeSpan? Departure, int TrackIndex)
{
    public static OudiaStationTime Empty { get; } = new(0, null, null, 0);
}
