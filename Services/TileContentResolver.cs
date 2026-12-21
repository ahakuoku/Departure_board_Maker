using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public static class TileContentResolver
{
    public static string Resolve(BoardTextRun run, IReadOnlyList<Departure> departures, TimeSpan currentTime)
        => ResolveCore(run.ContentSource, run.Text, run.DepartureOffset, run.Prefix, run.Suffix,
            departures, currentTime, "", "", null, run.UseCustomText, run.ValueTemplates);

    public static string Resolve(BoardTextRun run, BoardProject project, TimeSpan currentTime,
        bool blankLeadingHourZero = false)
    {
        var presentation = ProjectStore.ResolveTextPresentation(run, project, currentTime);
        return ResolveCore(run.ContentSource, run.Text, run.DepartureOffset, presentation.Prefix, presentation.Suffix,
            project.Departures, currentTime, project.StationName, project.NoticeText, project, run.UseCustomText,
            run.ValueTemplates, blankLeadingHourZero);
    }

    public static string Resolve(BoardTile tile, IReadOnlyList<Departure> departures, TimeSpan currentTime)
        => ResolveCore(tile, departures, currentTime, "", "");

    public static string Resolve(BoardTile tile, BoardProject project, TimeSpan currentTime) =>
        ResolveCore(tile.ContentSource, tile.Text, tile.DepartureOffset, tile.Prefix, tile.Suffix,
            project.Departures, currentTime, project.StationName, project.NoticeText, project, false, null,
            tile.BlankLeadingHourZeroInTimeGlyphImages);

    private static string ResolveCore(BoardTile tile, IReadOnlyList<Departure> departures, TimeSpan currentTime,
        string stationName, string noticeText)
        => ResolveCore(tile.ContentSource, tile.Text, tile.DepartureOffset, tile.Prefix, tile.Suffix,
            departures, currentTime, stationName, noticeText, null, false, null, tile.BlankLeadingHourZeroInTimeGlyphImages);

    private static string ResolveCore(TileContentSource contentSource, string? text, int departureOffset,
        string prefix, string suffix, IReadOnlyList<Departure> departures, TimeSpan currentTime,
        string stationName, string noticeText, BoardProject? project, bool useCustomText,
        IReadOnlyDictionary<string, string>? valueTemplates, bool blankLeadingHourZero = false)
    {
        var projectValue = contentSource switch
        {
            TileContentSource.StaticText => text ?? "",
            TileContentSource.CurrentTime => currentTime.ToString(@"hh\:mm\:ss"),
            TileContentSource.StationName => stationName,
            TileContentSource.Notice => noticeText,
            _ => null
        };
        if (projectValue is not null)
        {
            // 動的項目の元本文が空なら、表示テンプレートや前後置文字だけを残さない。
            // StaticText は入力文字列自体が本文なので、文字が入力されていれば通常どおり表示する。
            if (projectValue.Length == 0) return "";
            var displayed = blankLeadingHourZero && contentSource == TileContentSource.CurrentTime
                ? BlankHourTens(projectValue) : projectValue;
            var projectBody = Customize(displayed, projectValue, contentSource, text, useCustomText, valueTemplates);
            return projectBody.Length == 0 ? "" : prefix + projectBody + suffix;
        }

        var departure = (project is null ? GetUpcoming(departures, currentTime) : GetUpcoming(project, currentTime))
            .ElementAtOrDefault(Math.Max(0, departureOffset));
        if (departure is null) return "";
        if (project is not null && DeparturePhaseEngine.GetActivePhase(project, departure, currentTime)?.HideDeparture == true)
            return "";
        var displayRule = project is null ? null : DepartureDisplayService.GetRule(project, departure);
        if (contentSource == TileContentSource.DepartureTime &&
            ((departure.IsPassing && project?.ShowPassingTrainTimes != true) || displayRule?.HideTime == true)) return "";
        if (contentSource == TileContentSource.TrainType &&
            (displayRule?.HideType == true || (departure.IsPassing && project?.HidePassingTrainType == true))) return "";
        var value = contentSource switch
        {
            TileContentSource.DepartureTime => FormatClock(departure.DepartureTime),
            TileContentSource.TrainType => departure.Type,
            TileContentSource.Destination => project is null
                ? departure.Destination : GetDisplayedDestination(project, departure),
            TileContentSource.Platform => departure.Platform,
            TileContentSource.PlatformLeftArrow when project is not null && DepartureDisplayService.MatchesPlatformList(departure.Platform, project.LeftArrowPlatforms) => "←",
            TileContentSource.PlatformRightArrow when project is not null && DepartureDisplayService.MatchesPlatformList(departure.Platform, project.RightArrowPlatforms) => "→",
            TileContentSource.TrainNumber => departure.TrainNumber,
            TileContentSource.TrainName => departure.TrainName,
            TileContentSource.TrainNameNumber => departure.TrainNameNumber,
            TileContentSource.FormationCars => departure.FormationCars > 0 ? departure.FormationCars.ToString() : "",
            TileContentSource.Remarks => departure.Remarks,
            TileContentSource.DelayStatus => IsDisplayDelay(project, departure)
                ? FormatDelayStatus(project, departure) : "定刻",
            TileContentSource.DelayDuration => !departure.IsPassing && IsDisplayDelay(project, departure)
                ? FormatDelayDuration(project, departure) : "",
            TileContentSource.DelayOrDepartureTime => IsDisplayDelay(project, departure)
                ? FormatDelayStatus(project, departure)
                : FormatClock(departure.DepartureTime),
            TileContentSource.DeparturePhase when project is not null => DeparturePhaseEngine.GetStatusText(project, departure, currentTime),
            TileContentSource.Summary => BuildSummary(project, departure, displayRule),
            _ => text ?? ""
        };
        // 元の列車情報が空の場合は、カスタムテンプレートが固定文字を持っていても
        // 前置文字・後置文字を含めて文字要素全体を表示しない。
        if (value.Length == 0) return "";
        var templateKey = GetDepartureTemplateKey(contentSource, departure, project, currentTime, value);
        var effectivePrefix = project?.HidePrefixForMajorDelay == true &&
                              IsDelayContentSource(contentSource) &&
                              IsMajorDisplayDelay(project, departure)
            ? ""
            : prefix;
        var effectiveSuffix = contentSource == TileContentSource.Platform && project?.ShowPlatformSuffix == false ? "" : suffix;
        if (blankLeadingHourZero && (contentSource == TileContentSource.DepartureTime ||
            contentSource == TileContentSource.DelayOrDepartureTime && !IsDisplayDelay(project, departure)))
            value = BlankHourTens(value);
        var departureBody = Customize(value, templateKey, contentSource, text, useCustomText, valueTemplates);
        return departureBody.Length == 0 ? "" : effectivePrefix + departureBody + effectiveSuffix;
    }

    private static string BlankHourTens(string clock) => clock.StartsWith('0') ? " " + clock[1..] : clock;

    private static string Customize(string value, string templateKey, TileContentSource source, string? text,
        bool useCustomText, IReadOnlyDictionary<string, string>? valueTemplates)
    {
        if (source == TileContentSource.StaticText) return value;
        string? template = null;
        if (valueTemplates is { Count: > 0 })
            valueTemplates.TryGetValue(templateKey, out template);
        else if (useCustomText)
            template = text ?? "";
        if (template is null) return value;
        return template.Contains("{value}", StringComparison.Ordinal)
            ? template.Replace("{value}", value, StringComparison.Ordinal)
            : template;
    }

    public static string GetTemplateKey(BoardTextRun run, BoardProject project, TimeSpan currentTime)
    {
        if (run.ContentSource == TileContentSource.StaticText) return "";
        var projectValue = run.ContentSource switch
        {
            TileContentSource.CurrentTime => currentTime.ToString(@"hh\:mm\:ss"),
            TileContentSource.StationName => project.StationName,
            TileContentSource.Notice => project.NoticeText,
            _ => null
        };
        if (projectValue is not null) return projectValue;
        var departure = GetUpcoming(project, currentTime).ElementAtOrDefault(Math.Max(0, run.DepartureOffset));
        return departure is null ? "" : GetDepartureTemplateKey(run.ContentSource, departure, project, currentTime, "");
    }

    public static IReadOnlyList<string> GetAllTemplateKeys(
        BoardTextRun run, BoardProject project, TimeSpan currentTime)
    {
        if (run.ContentSource == TileContentSource.StaticText)
            return [Resolve(run, project, currentTime)];
        var projectValue = run.ContentSource switch
        {
            TileContentSource.CurrentTime => currentTime.ToString(@"hh\:mm\:ss"),
            TileContentSource.StationName => project.StationName,
            TileContentSource.Notice => project.NoticeText,
            _ => null
        };
        if (projectValue is not null) return [projectValue];
        return DepartureDisplayService.GetVisibleDepartures(project)
            .Select(departure => GetDepartureTemplateKey(
                run.ContentSource, departure, project, currentTime, ""))
            .Where(value => !string.IsNullOrEmpty(value))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static string GetDepartureTemplateKey(TileContentSource source, Departure departure,
        BoardProject? project, TimeSpan currentTime, string resolvedValue) => source switch
    {
        TileContentSource.DepartureTime => FormatClock(departure.DepartureTime),
        TileContentSource.TrainType => departure.Type,
        TileContentSource.Destination => project is null
            ? departure.Destination : GetDisplayedDestination(project, departure),
        TileContentSource.Platform or TileContentSource.PlatformLeftArrow or TileContentSource.PlatformRightArrow => departure.Platform,
        TileContentSource.TrainNumber => departure.TrainNumber,
        TileContentSource.TrainName => departure.TrainName,
        TileContentSource.TrainNameNumber => departure.TrainNameNumber,
        TileContentSource.FormationCars => departure.FormationCars > 0 ? departure.FormationCars.ToString() : "",
        TileContentSource.Remarks => departure.Remarks,
        TileContentSource.DelayStatus => IsDisplayDelay(project, departure)
            ? FormatDelayStatus(project, departure) : "定刻",
        TileContentSource.DelayDuration => !departure.IsPassing && IsDisplayDelay(project, departure)
            ? FormatDelayDuration(project, departure) : "",
        TileContentSource.DelayOrDepartureTime => IsDisplayDelay(project, departure)
            ? FormatDelayStatus(project, departure)
            : FormatClock(departure.DepartureTime),
        TileContentSource.DeparturePhase when project is not null => DeparturePhaseEngine.GetStatusText(project, departure, currentTime),
        TileContentSource.Summary => BuildSummary(project, departure,
            project is null ? null : DepartureDisplayService.GetRule(project, departure)),
        _ => resolvedValue
    };

    public static string GetDisplayedDestination(BoardProject project, Departure departure)
    {
        if (departure.IsPassing && project.ShowPassingTextInDestination)
            return project.PassingDestinationText;
        return DepartureDisplayService.GetRule(project, departure)?.ShowTypeInDestination == true
            ? departure.Type
            : departure.Destination;
    }

    private static string BuildSummary(BoardProject? project, Departure departure, TrainTypeDisplayRule? rule)
    {
        var hideTime = rule?.HideTime == true || (departure.IsPassing && project?.ShowPassingTrainTimes != true);
        var hideType = rule?.HideType == true || (departure.IsPassing && project?.HidePassingTrainType == true);
        var destination = departure.IsPassing && project?.ShowPassingTextInDestination == true
            ? project.PassingDestinationText
            : rule?.ShowTypeInDestination == true ? departure.Type : departure.Destination;
        return string.Join("  ", new[]
        {
            hideTime ? "" : FormatClock(departure.DepartureTime),
            hideType ? "" : departure.Type,
            destination
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    public static IEnumerable<Departure> GetUpcoming(IEnumerable<Departure> departures, TimeSpan currentTime) =>
        departures.OrderBy(item => DeparturePhaseEngine.GetSortKey(item, currentTime, 0));

    public static IEnumerable<Departure> GetUpcoming(BoardProject project, TimeSpan currentTime)
    {
        var visible = DepartureDisplayService.GetVisibleDepartures(project);
        if (!project.UseServiceDayBoundary)
            return visible.OrderBy(item => DeparturePhaseEngine.GetSortKey(
                item, currentTime, project.DepartureRowAdvanceSeconds));
        return visible
            .Where(item => DeparturePhaseEngine.IsInCurrentServiceDay(item, currentTime,
                project.ServiceDayBoundary, project.DepartureRowAdvanceSeconds))
            .OrderBy(item => DeparturePhaseEngine.GetServiceDaySortKey(
                item, currentTime, project.ServiceDayBoundary));
    }

    public static string FormatDelayDuration(int delaySeconds)
    {
        var seconds = Math.Max(0, delaySeconds);
        var minutes = seconds / 60;
        var remainder = seconds % 60;
        if (minutes == 0) return $"{remainder}秒";
        return remainder == 0 ? $"{minutes}分" : $"{minutes}分{remainder}秒";
    }

    public static string FormatDelayDuration(BoardProject? project, Departure departure)
    {
        if (IsMajorDisplayDelay(project, departure)) return "大幅";
        if (project?.ShowDelayInWholeMinutes == true)
            return $"{departure.EffectiveDelaySeconds / 60}分";
        return FormatDelayDuration(departure.EffectiveDelaySeconds);
    }

    public static string FormatDelayStatus(BoardProject? project, Departure departure) =>
        IsMajorDisplayDelay(project, departure)
            ? "大幅遅れ"
            : $"約{FormatDelayDuration(project, departure)}遅れ";

    public static bool IsDisplayDelay(BoardProject? project, Departure departure)
    {
        var delaySeconds = departure.EffectiveDelaySeconds;
        return delaySeconds > 0 &&
               delaySeconds >= Math.Max(0, project?.DelayDisplayThresholdMinutes ?? 0) * 60;
    }

    public static bool IsMajorDisplayDelay(BoardProject? project, Departure departure) =>
        project?.UseMajorDelayDisplay == true &&
        departure.EffectiveDelaySeconds >= Math.Max(0, project.MajorDelayThresholdMinutes) * 60;

    public static bool IsDelayContentSource(TileContentSource source) => source is
        TileContentSource.DelayStatus or TileContentSource.DelayDuration or TileContentSource.DelayOrDepartureTime;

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
