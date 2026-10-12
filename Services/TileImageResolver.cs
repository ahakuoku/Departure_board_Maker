using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class TileImageResolver
{
    private const char KeySeparator = '\u001f';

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
        Resolve(tile.ImagePath, tile.ImagePathsByValue, tile.ImagePathsByContent, tile, project, currentTime);

    public static string? ResolveForegroundPath(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        var path = Resolve(tile.ForegroundImagePath, tile.ForegroundImagePathsByValue,
            tile.ForegroundImagePathsByContent, tile, project, currentTime);
        return HasVisibleReplacementContent(tile, project, currentTime) ? path : null;
    }

    public static string? ResolveBackgroundPath(
        BoardTile tile, BoardTextRun run, BoardProject project, TimeSpan currentTime) =>
        ResolveForRun(tile.ImagePath, tile.ImagePathsByValue, tile.ImagePathsByContent,
            tile, run, project, currentTime);

    public static string? ResolveForegroundPath(
        BoardTile tile, BoardTextRun run, BoardProject project, TimeSpan currentTime) =>
        string.IsNullOrEmpty(TileContentResolver.Resolve(run, project, currentTime))
            ? null
            : ResolveForRun(tile.ForegroundImagePath, tile.ForegroundImagePathsByValue,
                tile.ForegroundImagePathsByContent, tile, run, project, currentTime);

    /// <summary>
    /// 指定した文字列に直接割り当てられた前面画像を取得する。
    /// 戻り値は割り当て自体の有無を表し、空パスは「この値では画像を使わない」を表す。
    /// </summary>
    public static bool TryResolveMappedForegroundPath(BoardTile tile, BoardTextRun run,
        BoardProject project, TimeSpan currentTime, out string? path)
    {
        path = null;
        if (!tile.UseContentSpecificImages || tile.ForegroundImagePathsByValue is null ||
            !tile.ForegroundImagePathsByValue.TryGetValue(GetValueKey(run, project, currentTime),
                out var mapped))
            return false;
        // 前面画像は文字の代替なので、運行フェーズの非表示や空の備考などで
        // 解決後の本文が空になった場合は、割り当てがあっても画像を表示しない。
        path = string.IsNullOrEmpty(TileContentResolver.Resolve(run, project, currentTime))
            ? null
            : EmptyToNull(mapped);
        return true;
    }

    public static string GetValueKey(BoardTextRun run, BoardProject project, TimeSpan currentTime) =>
        GetValueKey(run.ContentSource, run.ContentSource == TileContentSource.StaticText
            ? TileContentResolver.Resolve(run, project, currentTime)
            : TileContentResolver.GetTemplateKey(run, project, currentTime));

    public static string GetValueKey(TileContentSource source, string value) =>
        $"{(int)source}{KeySeparator}{value}";

    private static string? Resolve(string? fallback, IReadOnlyDictionary<string, string>? valueMappings,
        IReadOnlyDictionary<string, string>? contentMappings,
        BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        if (!tile.UseContentSpecificImages) return EmptyToNull(fallback);
        if (valueMappings is not null)
        {
            foreach (var run in tile.TextRuns)
                if (valueMappings.TryGetValue(GetValueKey(run, project, currentTime), out var valueMapped))
                    return EmptyToNull(valueMapped);
        }
        return contentMappings is not null &&
               contentMappings.TryGetValue(GetContentKey(tile, project, currentTime), out var contentMapped)
            ? EmptyToNull(contentMapped) : EmptyToNull(fallback);
    }

    private static string? ResolveForRun(string? fallback, IReadOnlyDictionary<string, string>? valueMappings,
        IReadOnlyDictionary<string, string>? contentMappings, BoardTile tile, BoardTextRun run,
        BoardProject project, TimeSpan currentTime)
    {
        if (!tile.UseContentSpecificImages) return EmptyToNull(fallback);
        if (valueMappings is not null &&
            valueMappings.TryGetValue(GetValueKey(run, project, currentTime), out var valueMapped))
            return EmptyToNull(valueMapped);
        return contentMappings is not null &&
               contentMappings.TryGetValue(GetContentKey(tile, project, currentTime), out var contentMapped)
            ? EmptyToNull(contentMapped) : EmptyToNull(fallback);
    }

    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool HasVisibleReplacementContent(
        BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        ProjectStore.Normalize(tile);
        // 従来の固定画像だけのセルは維持する。列車情報などに結び付いた前面画像は、
        // 対応する文字列が1つも表示されないときだけ非表示にする。
        var dynamicRuns = tile.TextRuns
            .Where(run => run.ContentSource != TileContentSource.StaticText)
            .ToList();
        return dynamicRuns.Count == 0 ||
               dynamicRuns.Any(run => !string.IsNullOrEmpty(
                   TileContentResolver.Resolve(run, project, currentTime)));
    }
}
