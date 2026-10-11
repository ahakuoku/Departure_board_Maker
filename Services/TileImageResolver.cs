using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class TileImageResolver
{
    public static string GetContentKey(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        ProjectStore.Normalize(tile);
        return string.Join("\u001f", tile.TextRuns.Select(run =>
        {
            var value = run.ContentSource == TileContentSource.StaticText
                ? TileContentResolver.Resolve(run, project, currentTime)
                : TileContentResolver.GetTemplateKey(run, project, currentTime);
            return $"{(int)run.ContentSource}:{run.DepartureOffset}:{value}";
        }));
    }

    public static string GetDisplayLabel(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        ProjectStore.Normalize(tile);
        var label = string.Concat(tile.TextRuns.Select(run => TileContentResolver.Resolve(run, project, currentTime)));
        return string.IsNullOrWhiteSpace(label) ? "（空の表示）" : label;
    }

    public static string? ResolveBackgroundPath(BoardTile tile, BoardProject project, TimeSpan currentTime) =>
        Resolve(tile.ImagePath, tile.ImagePathsByContent, tile, project, currentTime);

    public static string? ResolveForegroundPath(BoardTile tile, BoardProject project, TimeSpan currentTime) =>
        Resolve(tile.ForegroundImagePath, tile.ForegroundImagePathsByContent, tile, project, currentTime);

    private static string? Resolve(string? fallback, IReadOnlyDictionary<string, string>? mappings,
        BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        if (!tile.UseContentSpecificImages || mappings is null) return EmptyToNull(fallback);
        return mappings.TryGetValue(GetContentKey(tile, project, currentTime), out var mapped)
            ? EmptyToNull(mapped)
            : EmptyToNull(fallback);
    }

    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
