using System.Globalization;
using System.Text.Json;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public sealed record ExternalTrainProtocolResult(string Response, bool Changed = false,
    Departure? Departure = null, bool SimulationClockChanged = false);

/// <summary>外部ソフト向け列車編集プロトコル v1 の検証・適用処理。</summary>
public static class ExternalTrainProtocol
{
    public const string ProtocolName = "departure-board.train-control/1";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    private static readonly HashSet<string> EditableFields = new(StringComparer.Ordinal)
    {
        "sourceKey", "departureTime", "arrivalTime", "trainNumber", "trainName", "trainNameNumber",
        "destination", "platform", "platformStationIndex", "platformTrackIndex", "trainType",
        "delaySeconds", "delayMinutes", "formationCars", "remarks", "isPassing",
        "isPassageTimeEstimated"
    };

    public static ExternalTrainProtocolResult Process(BoardProject project, string requestLine,
        SimulationClock? simulationClock = null)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(requestLine); }
        catch (JsonException exception)
        {
            return Error(null, "INVALID_JSON", exception.Message);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return Error(null, "INVALID_REQUEST", "要求はJSONオブジェクトで送信してください。");
            var root = document.RootElement;
            var requestId = GetOptionalString(root, "requestId");
            var protocol = GetOptionalString(root, "protocol");
            if (!string.Equals(protocol, ProtocolName, StringComparison.Ordinal))
                return Error(requestId, "UNSUPPORTED_PROTOCOL", $"protocol は {ProtocolName} を指定してください。");
            var command = GetOptionalString(root, "command");
            if (command == "ping")
                return Success(requestId, command, new { serverTime = DateTimeOffset.Now.ToString("O") });
            if (command == "describe")
                return Success(requestId, command, new
                {
                    pipeName = ExternalTrainControlServer.PipeName,
                    commands = new[] { "ping", "describe", "getSimulationTime", "setSimulationTime", "getTrain", "updateTrain" },
                    selectorModes = new[] { "trainNumber", "composite" },
                    editableFields = EditableFields.OrderBy(value => value).ToArray()
                });
            if (command == "getSimulationTime")
            {
                if (simulationClock is null)
                    return Error(requestId, "CAPABILITY_UNAVAILABLE", "シミュレーション時計を利用できません。");
                return Success(requestId, command, ToClockDto(simulationClock));
            }
            if (command == "setSimulationTime")
            {
                if (simulationClock is null)
                    return Error(requestId, "CAPABILITY_UNAVAILABLE", "シミュレーション時計を利用できません。");
                var simulationTimeText = GetOptionalString(root, "simulationTime");
                if (!TryParseTime(simulationTimeText, out var simulationTime))
                    return Error(requestId, "INVALID_SIMULATION_TIME",
                        "simulationTime は HH:mm または HH:mm:ss で指定してください。");
                simulationClock.SetTime(simulationTime);
                return Success(requestId, command, ToClockDto(simulationClock), simulationClockChanged: true);
            }
            if (command is not ("getTrain" or "updateTrain"))
                return Error(requestId, "INVALID_COMMAND",
                    "command は ping、describe、getSimulationTime、setSimulationTime、getTrain、updateTrain のいずれかです。");
            if (!root.TryGetProperty("selector", out var selector) || selector.ValueKind != JsonValueKind.Object)
                return Error(requestId, "INVALID_SELECTOR", "selector オブジェクトが必要です。");

            var matches = Match(project.Departures, selector, out var selectorError);
            if (selectorError is not null) return Error(requestId, "INVALID_SELECTOR", selectorError);
            if (matches.Count == 0) return Error(requestId, "NOT_FOUND", "条件に一致する列車がありません。", 0);
            if (matches.Count > 1)
                return Error(requestId, "AMBIGUOUS_MATCH",
                    "条件に複数の列車が一致しました。列車番号または複合条件をより具体的にしてください。", matches.Count);
            var departure = matches[0];
            if (command == "getTrain")
                return Success(requestId, command, new { matched = 1, train = ToDto(departure) }, departure: departure);

            if (!root.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Object)
                return Error(requestId, "INVALID_CHANGES", "changes オブジェクトが必要です。");
            if (!changes.EnumerateObject().Any())
                return Error(requestId, "INVALID_CHANGES", "changes に更新項目を1つ以上指定してください。");
            var patchResult = TryApplyChanges(departure, changes);
            if (patchResult is not null) return Error(requestId, "INVALID_CHANGES", patchResult);
            return Success(requestId, command, new { matched = 1, updated = 1, train = ToDto(departure) },
                changed: true, departure: departure);
        }
    }

    private static List<Departure> Match(IEnumerable<Departure> departures, JsonElement selector,
        out string? error)
    {
        error = null;
        var mode = GetOptionalString(selector, "mode");
        if (mode == "trainNumber")
        {
            var number = GetOptionalString(selector, "trainNumber")?.Trim();
            if (string.IsNullOrWhiteSpace(number))
            {
                error = "trainNumber モードでは trainNumber が必要です。";
                return [];
            }
            return departures.Where(item => string.Equals(item.TrainNumber.Trim(), number,
                StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (mode == "composite")
        {
            var timeText = GetOptionalString(selector, "departureTime");
            var type = GetOptionalString(selector, "trainType");
            var destination = GetOptionalString(selector, "destination");
            if (!TryParseTime(timeText, out var time) || type is null || destination is null)
            {
                error = "composite モードでは departureTime、trainType、destination が必要です。";
                return [];
            }
            return departures.Where(item => item.DepartureTime == time &&
                string.Equals(item.Type.Trim(), type.Trim(), StringComparison.Ordinal) &&
                string.Equals(item.Destination.Trim(), destination.Trim(), StringComparison.Ordinal)).ToList();
        }
        error = "selector.mode は trainNumber または composite を指定してください。";
        return [];
    }

    private static string? TryApplyChanges(Departure departure, JsonElement changes)
    {
        foreach (var property in changes.EnumerateObject())
            if (!EditableFields.Contains(property.Name))
                return $"未対応の更新項目です: {property.Name}";

        var sourceKey = departure.SourceKey;
        var departureTime = departure.DepartureTime;
        var arrivalTime = departure.ArrivalTime;
        var trainNumber = departure.TrainNumber;
        var trainName = departure.TrainName;
        var trainNameNumber = departure.TrainNameNumber;
        var destination = departure.Destination;
        var platform = departure.Platform;
        var platformStationIndex = departure.PlatformStationIndex;
        var platformTrackIndex = departure.PlatformTrackIndex;
        var trainType = departure.Type;
        var delaySeconds = departure.EffectiveDelaySeconds;
        var formationCars = departure.FormationCars;
        var remarks = departure.Remarks;
        var isPassing = departure.IsPassing;
        var isPassageTimeEstimated = departure.IsPassageTimeEstimated;

        if (changes.TryGetProperty("sourceKey", out var value) && !TryReadString(value, out sourceKey))
            return "sourceKey は文字列です。";
        if (changes.TryGetProperty("departureTime", out value) &&
            (!TryReadString(value, out var departureTimeText) || !TryParseTime(departureTimeText, out departureTime)))
            return "departureTime は HH:mm または HH:mm:ss で指定してください。";
        if (changes.TryGetProperty("arrivalTime", out value))
        {
            if (value.ValueKind == JsonValueKind.Null) arrivalTime = null;
            else if (!TryReadString(value, out var arrivalTimeText) || !TryParseTime(arrivalTimeText, out var parsedArrival))
                return "arrivalTime は null、HH:mm、HH:mm:ss のいずれかです。";
            else arrivalTime = parsedArrival;
        }
        if (changes.TryGetProperty("trainNumber", out value) && !TryReadString(value, out trainNumber))
            return "trainNumber は文字列です。";
        if (changes.TryGetProperty("trainName", out value) && !TryReadString(value, out trainName))
            return "trainName は文字列です。";
        if (changes.TryGetProperty("trainNameNumber", out value) && !TryReadString(value, out trainNameNumber))
            return "trainNameNumber は文字列です。";
        if (changes.TryGetProperty("destination", out value) && !TryReadString(value, out destination))
            return "destination は文字列です。";
        if (changes.TryGetProperty("platform", out value) && !TryReadString(value, out platform))
            return "platform は文字列です。";
        if (changes.TryGetProperty("platformStationIndex", out value) &&
            (!value.TryGetInt32(out platformStationIndex) || platformStationIndex < -1))
            return "platformStationIndex は -1 以上の整数です。";
        if (changes.TryGetProperty("platformTrackIndex", out value) &&
            (!value.TryGetInt32(out platformTrackIndex) || platformTrackIndex < -1))
            return "platformTrackIndex は -1 以上の整数です。";
        if (changes.TryGetProperty("trainType", out value) && !TryReadString(value, out trainType))
            return "trainType は文字列です。";
        var hasDelaySeconds = changes.TryGetProperty("delaySeconds", out var delaySecondsValue);
        var hasDelayMinutes = changes.TryGetProperty("delayMinutes", out var delayMinutesValue);
        if (hasDelaySeconds && (!delaySecondsValue.TryGetInt32(out delaySeconds) || delaySeconds is < 0 or > 86400))
            return "delaySeconds は 0～86400 の整数です。";
        if (hasDelayMinutes)
        {
            if (!delayMinutesValue.TryGetInt32(out var delayMinutes) || delayMinutes is < 0 or > 1440)
                return "delayMinutes は 0～1440 の整数です。";
            if (hasDelaySeconds && delaySeconds / 60 != delayMinutes)
                return "delaySeconds と delayMinutes を同時指定する場合は同じ遅延を表す値にしてください。";
            if (!hasDelaySeconds) delaySeconds = delayMinutes * 60;
        }
        if (changes.TryGetProperty("formationCars", out value) &&
            (!value.TryGetInt32(out formationCars) || formationCars is < 0 or > 99))
            return "formationCars は 0～99 の整数です。";
        if (changes.TryGetProperty("remarks", out value) && !TryReadString(value, out remarks))
            return "remarks は文字列です。";
        if (changes.TryGetProperty("isPassing", out value) && !TryReadBoolean(value, out isPassing))
            return "isPassing は真偽値です。";
        if (changes.TryGetProperty("isPassageTimeEstimated", out value) &&
            !TryReadBoolean(value, out isPassageTimeEstimated))
            return "isPassageTimeEstimated は真偽値です。";

        departure.SourceKey = sourceKey;
        departure.DepartureTime = departureTime;
        departure.ArrivalTime = arrivalTime;
        departure.TrainNumber = trainNumber;
        departure.TrainName = trainName;
        departure.TrainNameNumber = trainNameNumber;
        departure.Destination = destination;
        departure.Platform = platform;
        departure.PlatformStationIndex = platformStationIndex;
        departure.PlatformTrackIndex = platformTrackIndex;
        departure.Type = trainType;
        departure.DelaySeconds = delaySeconds;
        departure.DelayMinutes = delaySeconds / 60;
        departure.FormationCars = formationCars;
        departure.Remarks = remarks;
        departure.IsPassing = isPassing;
        departure.IsPassageTimeEstimated = isPassageTimeEstimated;
        return null;
    }

    private static object ToDto(Departure departure) => new
    {
        departure.SourceKey,
        departureTime = FormatTime(departure.DepartureTime),
        arrivalTime = departure.ArrivalTime is { } arrival ? FormatTime(arrival) : null,
        departure.TrainNumber,
        departure.TrainName,
        departure.TrainNameNumber,
        departure.Destination,
        departure.Platform,
        departure.PlatformStationIndex,
        departure.PlatformTrackIndex,
        trainType = departure.Type,
        delaySeconds = departure.EffectiveDelaySeconds,
        delayMinutes = departure.EffectiveDelaySeconds / 60,
        departure.FormationCars,
        departure.Remarks,
        departure.IsPassing,
        departure.IsPassageTimeEstimated
    };

    private static object ToClockDto(SimulationClock clock) => new
    {
        simulationTime = FormatTime(clock.Current.TimeOfDay),
        clock.IsRunning,
        clock.SpeedMultiplier
    };

    private static bool TryParseTime(string? value, out TimeSpan time)
    {
        var formats = new[] { @"h\:mm", @"hh\:mm", @"h\:mm\:ss", @"hh\:mm\:ss" };
        return TimeSpan.TryParseExact(value?.Trim(), formats, CultureInfo.InvariantCulture, out time) &&
               time >= TimeSpan.Zero && time < TimeSpan.FromDays(1);
    }

    private static string FormatTime(TimeSpan time) => time.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
    private static string? GetOptionalString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
    private static bool TryReadString(JsonElement value, out string result)
    {
        result = value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
        return value.ValueKind == JsonValueKind.String;
    }
    private static bool TryReadBoolean(JsonElement value, out bool result)
    {
        result = value.ValueKind == JsonValueKind.True;
        return value.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }

    private static ExternalTrainProtocolResult Success(string? requestId, string? command, object payload,
        bool changed = false, Departure? departure = null, bool simulationClockChanged = false) =>
        new(JsonSerializer.Serialize(new { protocol = ProtocolName, requestId, ok = true, command, data = payload },
            JsonOptions), changed, departure, simulationClockChanged);

    private static ExternalTrainProtocolResult Error(string? requestId, string code, string message,
        int? matched = null) =>
        new(JsonSerializer.Serialize(new
            { protocol = ProtocolName, requestId, ok = false, error = new { code, message, matched } }, JsonOptions));
}
