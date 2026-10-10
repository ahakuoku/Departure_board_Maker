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
        project.Departures ??= [];
        project.TrainTypeDisplayRules ??= [];
        project.DeparturePhaseRules ??= [];
        foreach (var rule in project.DeparturePhaseRules)
            if (!Enum.IsDefined(rule.Target)) rule.Target = DeparturePhaseTarget.All;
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
        if (scene.Frames.Count == 0)
            scene.Frames.Add(new BoardFrame { Name = "表示 1", Tiles = scene.Tiles });
        foreach (var frame in scene.Frames)
        {
            frame.DurationSeconds = Math.Clamp(frame.DurationSeconds, 0.2, 3600);
            frame.TargetRow = Math.Max(-1, frame.TargetRow);
            frame.SyncTargetRow = Math.Max(-1, frame.SyncTargetRow);
            frame.RequiredPhaseRuleId ??= "";
            frame.SyncTargetFrameId ??= "";
            foreach (var tile in frame.Tiles) Normalize(tile);
        }
    }

    public static void Normalize(BoardTile tile)
    {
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

    public static int ApplyTextTemplateToAllMatchingCells(BoardProject project, BoardTextRun source)
    {
        var changed = 0;
        foreach (var tile in project.Scenes.SelectMany(scene => scene.Frames).SelectMany(frame => frame.Tiles))
        {
            Normalize(tile);
            foreach (var target in tile.TextRuns.Where(target =>
                         !ReferenceEquals(target, source) && target.ContentSource == source.ContentSource))
            {
                target.Text = source.Text;
                target.UseCustomText = source.UseCustomText;
                target.Name = source.Name;
                changed++;
            }
            SyncLegacyText(tile);
        }
        return changed;
    }

    public static BoardScene CloneScene(BoardScene scene)
    {
        Normalize(scene);
        var clone = JsonSerializer.Deserialize<BoardScene>(JsonSerializer.Serialize(scene, Options), Options)
            ?? throw new InvalidDataException("シーンを複製できませんでした。");
        Normalize(clone);
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Name += " のコピー";
        foreach (var frame in clone.Frames) frame.Id = Guid.NewGuid().ToString("N");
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
