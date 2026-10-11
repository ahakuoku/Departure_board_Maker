using System.Text.Json;
using System.IO;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class ProjectStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static string Serialize(BoardProject project)
    {
        Normalize(project);
        return JsonSerializer.Serialize(project, Options);
    }

    public static BoardProject Deserialize(string json)
    {
        var project = JsonSerializer.Deserialize<BoardProject>(json, Options)
            ?? throw new InvalidDataException("プロジェクトを読み込めませんでした。");
        Normalize(project);
        return project;
    }

    public static void Normalize(BoardProject project)
    {
        project.OudiaFilePath ??= "";
        project.OudiaDiagramName ??= "";
        project.OudiaStationName ??= "";
        project.OudiaDirection = project.OudiaDirection is "上り" or "下り" ? project.OudiaDirection : "下り";
        project.Departures ??= [];
        project.TrainTypeDisplayRules ??= [];
        project.DeparturePhaseRules ??= [];
        foreach (var rule in project.DeparturePhaseRules)
        {
            if (!Enum.IsDefined(rule.Target)) rule.Target = DeparturePhaseTarget.All;
            rule.Platform1 ??= "";
            rule.Platform2 ??= "";
        }
        foreach (var rule in project.TrainTypeDisplayRules)
            rule.TextColor ??= "";
        foreach (var departure in project.Departures) departure.SourceKey ??= "";
        project.PassingDestinationText ??= "通過";
        project.MinimumConsecutivePassingCount = Math.Clamp(project.MinimumConsecutivePassingCount, 2, 99);
        project.LedScale = Math.Clamp(project.LedScale, 2, 16);
        project.LedDotDiameter = Math.Clamp(project.LedDotDiameter, 0.1, 1);
        for (var index = 0; index < project.RowHeights.Count; index++)
            project.RowHeights[index] = Math.Max(1, Math.Round(project.RowHeights[index], MidpointRounding.AwayFromZero));
        for (var index = 0; index < project.ColumnWidths.Count; index++)
            project.ColumnWidths[index] = Math.Max(1, Math.Round(project.ColumnWidths[index], MidpointRounding.AwayFromZero));
        foreach (var scene in project.Scenes) Normalize(scene);
    }

    public static void Normalize(BoardScene scene)
    {
        scene.PeriodicFrames ??= [];
        if (scene.Frames.Count == 0)
            scene.Frames.Add(new BoardFrame { Name = "表示 1", Tiles = scene.Tiles });
        foreach (var frame in scene.Frames)
            NormalizeFrame(frame);
        foreach (var frame in scene.PeriodicFrames)
            NormalizeFrame(frame, periodic: true);
    }

    private static void NormalizeFrame(BoardFrame frame, bool periodic = false)
    {
        frame.DurationSeconds = Math.Clamp(frame.DurationSeconds, 0.2, 3600);
        frame.PeriodicIntervalSeconds = Math.Clamp(frame.PeriodicIntervalSeconds, frame.DurationSeconds, 86400);
        frame.TargetRow = Math.Max(-1, frame.TargetRow);
        frame.SyncTargetRow = periodic ? -1 : Math.Max(-1, frame.SyncTargetRow);
        frame.RequiredPhaseRuleId = periodic ? "" : frame.RequiredPhaseRuleId ?? "";
        frame.SyncTargetFrameId = periodic ? "" : frame.SyncTargetFrameId ?? "";
        foreach (var tile in frame.Tiles) Normalize(tile);
    }

    public static void Normalize(BoardTile tile)
    {
        tile.ImagePathsByContent ??= [];
        tile.ForegroundImagePathsByContent ??= [];
        if (tile.TextRuns.Count == 0)
        {
            tile.TextRuns.Add(new BoardTextRun
            {
                Name = "文字 1", Text = tile.Text, ContentSource = tile.ContentSource,
                DepartureOffset = tile.DepartureOffset, Prefix = tile.Prefix, Suffix = tile.Suffix,
                FontSize = tile.FontSize, TextColor = tile.TextColor
            });
        }
        foreach (var run in tile.TextRuns)
        {
            run.ValueTemplates ??= [];
            run.FontSize = Math.Max(6, run.FontSize);
            if (string.IsNullOrWhiteSpace(run.FontFamily)) run.FontFamily = "Yu Gothic UI";
            run.CharacterSpacing = Math.Clamp(run.CharacterSpacing, -100, 100);
            run.CharacterSpacingOverrides ??= "";
        }
        SyncLegacyText(tile);
    }

    public static void SyncLegacyText(BoardTile tile)
    {
        if (tile.TextRuns.FirstOrDefault() is not { } run) return;
        tile.Text = run.Text;
        tile.ContentSource = run.ContentSource;
        tile.DepartureOffset = run.DepartureOffset;
        tile.Prefix = run.Prefix;
        tile.Suffix = run.Suffix;
        tile.FontSize = run.FontSize;
        tile.TextColor = run.TextColor;
    }

    public static int ApplyTextTemplateToAllMatchingCells(BoardProject project, BoardTextRun source,
        TimeSpan? currentTime = null)
    {
        var changed = 0;
        source.ValueTemplates ??= [];
        var effectiveTime = currentTime ?? TimeSpan.Zero;
        var isDepartureSource = UsesDeparture(source.ContentSource);
        var upcoming = isDepartureSource
            ? TileContentResolver.GetUpcoming(project, effectiveTime).ToList()
            : [];
        var sourceDeparture = upcoming.ElementAtOrDefault(Math.Max(0, source.DepartureOffset));
        var sourceKey = TileContentResolver.GetTemplateKey(source, project, effectiveTime);
        var sourceHasMappedTemplate = source.ValueTemplates.TryGetValue(sourceKey, out var mappedTemplate);
        var sourceUsesTemplate = source.ValueTemplates.Count > 0 ? sourceHasMappedTemplate : source.UseCustomText;
        var sourceTemplate = sourceHasMappedTemplate ? mappedTemplate ?? "" : source.Text ?? "";
        foreach (var tile in project.Scenes.SelectMany(scene => scene.Frames.Concat(scene.PeriodicFrames)).SelectMany(frame => frame.Tiles))
        {
            Normalize(tile);
            foreach (var target in tile.TextRuns.Where(target =>
                         !ReferenceEquals(target, source) && target.ContentSource == source.ContentSource &&
                         MatchesTemplateDestination(project, source, target, upcoming, sourceDeparture)))
            {
                var targetKey = TileContentResolver.GetTemplateKey(target, project, effectiveTime);
                if (isDepartureSource && !string.IsNullOrEmpty(targetKey))
                {
                    if (sourceUsesTemplate) target.ValueTemplates[targetKey] = sourceTemplate;
                    else target.ValueTemplates.Remove(targetKey);
                    target.UseCustomText = target.ValueTemplates.Count > 0;
                }
                else
                {
                    target.Text = source.Text;
                    target.UseCustomText = source.UseCustomText;
                }
                target.Name = source.Name;
                changed++;
            }
            SyncLegacyText(tile);
        }
        return changed;
    }

    private static bool MatchesTemplateDestination(BoardProject project, BoardTextRun source, BoardTextRun target,
        IReadOnlyList<Departure> upcoming, Departure? sourceDeparture)
    {
        if (!UsesDeparture(source.ContentSource)) return true;
        if (sourceDeparture is null) return target.DepartureOffset == source.DepartureOffset;
        var targetDeparture = upcoming.ElementAtOrDefault(Math.Max(0, target.DepartureOffset));
        return targetDeparture is not null && string.Equals(
            TileContentResolver.GetDisplayedDestination(project, targetDeparture),
            TileContentResolver.GetDisplayedDestination(project, sourceDeparture), StringComparison.Ordinal);
    }

    private static bool UsesDeparture(TileContentSource source) => source is
        TileContentSource.DepartureTime or TileContentSource.TrainType or TileContentSource.Destination or
        TileContentSource.Platform or TileContentSource.TrainNumber or TileContentSource.TrainName or
        TileContentSource.TrainNameNumber or TileContentSource.Summary or TileContentSource.DelayStatus or
        TileContentSource.DeparturePhase or TileContentSource.FormationCars or TileContentSource.Remarks or
        TileContentSource.PlatformLeftArrow or TileContentSource.PlatformRightArrow;

    public static BoardScene CloneScene(BoardScene scene)
    {
        Normalize(scene);
        var clone = JsonSerializer.Deserialize<BoardScene>(JsonSerializer.Serialize(scene, Options), Options)
            ?? throw new InvalidDataException("シーンを複製できませんでした。");
        Normalize(clone);
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Name += " のコピー";
        foreach (var frame in clone.Frames) frame.Id = Guid.NewGuid().ToString("N");
        foreach (var frame in clone.PeriodicFrames) frame.Id = Guid.NewGuid().ToString("N");
        return clone;
    }

    public static BoardFrame CloneFrame(BoardFrame frame)
    {
        var clone = JsonSerializer.Deserialize<BoardFrame>(JsonSerializer.Serialize(frame, Options), Options)
            ?? throw new InvalidDataException("フレームを複製できませんでした。");
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Name += " のコピー";
        foreach (var tile in clone.Tiles) Normalize(tile);
        return clone;
    }
    public static async Task SaveAsync(string path, BoardProject project) =>
        await File.WriteAllTextAsync(path, Serialize(project));
    public static async Task<BoardProject> LoadAsync(string path) =>
        Deserialize(await File.ReadAllTextAsync(path));
}
