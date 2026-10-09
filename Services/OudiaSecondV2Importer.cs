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
        return new OudiaStation(node.Get("Ekimei"), tracks);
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
            trains.Add(new OudiaTrain(directionNode.Name, trainNode.Get("Ressyabangou"),
                trainNode.Get("Ressyamei"), ParseInt(trainNode.Get("Syubetsu")), cells));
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
    public IReadOnlyList<Departure> GetDepartures(string diagramName, int stationIndex, string direction)
    {
        if (stationIndex < 0 || stationIndex >= Stations.Count) return [];
        var diagram = Diagrams.FirstOrDefault(item => item.Name == diagramName) ?? Diagrams[0];
        return diagram.Trains.Where(train => train.Direction == direction && stationIndex < train.StationTimes.Count)
            .Select(train => ToDeparture(train, stationIndex)).Where(item => item is not null)
            .Cast<Departure>().OrderBy(item => item.DepartureTime).ToList();
    }

    private Departure? ToDeparture(OudiaTrain train, int stationIndex)
    {
        var stationTime = train.StationTimes[stationIndex];
        if (stationTime.Handling != 1 || stationTime.Departure is null) return null;
        var activeIndices = train.StationTimes.Select((time, index) => (time, index))
            .Where(item => item.time.Handling != 0).Select(item => item.index).ToList();
        var destinationIndex = train.Direction == "Nobori"
            ? activeIndices.DefaultIfEmpty(stationIndex).Min()
            : activeIndices.DefaultIfEmpty(stationIndex).Max();
        var type = train.TypeIndex >= 0 && train.TypeIndex < TrainTypes.Count ? TrainTypes[train.TypeIndex] : "列車";
        var tracks = Stations[stationIndex].Tracks;
        var platform = stationTime.TrackIndex >= 0 && stationTime.TrackIndex < tracks.Count && tracks[stationTime.TrackIndex].Length > 0
            ? tracks[stationTime.TrackIndex] : (stationTime.TrackIndex + 1).ToString(CultureInfo.InvariantCulture);
        return new Departure { DepartureTime = stationTime.Departure.Value, ArrivalTime = stationTime.Arrival,
            TrainNumber = train.Number, TrainName = train.Name, Destination = Stations[destinationIndex].Name,
            Platform = platform, Type = type };
    }
}

public sealed record OudiaStation(string Name, IReadOnlyList<string> Tracks);
public sealed record OudiaDiagram(string Name, IReadOnlyList<OudiaTrain> Trains);
public sealed record OudiaTrain(string Direction, string Number, string Name, int TypeIndex, IReadOnlyList<OudiaStationTime> StationTimes);
public sealed record OudiaStationTime(int Handling, TimeSpan? Arrival, TimeSpan? Departure, int TrackIndex)
{
    public static OudiaStationTime Empty { get; } = new(0, null, null, 0);
}
