using System.IO;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class TimeGlyphImageService
{
    public static bool TryResolve(BoardTile tile, BoardProject project, TimeSpan currentTime,
        out BoardTextRun? timeRun, out IReadOnlyList<string> imagePaths)
    {
        timeRun = null;
        imagePaths = [];
        if (!tile.UseTimeGlyphForegroundImages || tile.TimeGlyphForegroundImagePaths.Count == 0)
            return false;

        foreach (var run in tile.TextRuns.Where(item => item.ContentSource == TileContentSource.DepartureTime))
        {
            var clock = TileContentResolver.GetTemplateKey(run, project, currentTime);
            // 前置・後置や独自テンプレートを使う場合は、その文字まで画像で消さない。
            if (clock.Length == 0 || !string.Equals(TileContentResolver.Resolve(run, project, currentTime), clock,
                    StringComparison.Ordinal))
                continue;
            var paths = new List<string>(clock.Length);
            var complete = true;
            foreach (var character in clock)
            {
                var key = character == '：' ? ":" : character.ToString();
                if (!tile.TimeGlyphForegroundImagePaths.TryGetValue(key, out var path) ||
                    string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    complete = false;
                    break;
                }
                paths.Add(path!);
            }
            if (!complete) continue;
            timeRun = run;
            imagePaths = paths;
            return true;
        }
        return false;
    }
}
