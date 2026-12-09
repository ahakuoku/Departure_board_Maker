using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

/// <summary>
/// 前面画像をセル全面の装飾ではなく、解決済み文字列の代替コンテンツとして生成する。
/// </summary>
public static class ForegroundImageContentService
{
    public static bool ContainsOnlyForegroundImage(TextBlock block)
    {
        var hasImage = false;
        foreach (var inline in block.Inlines)
        {
            if (inline is Run run && !string.IsNullOrEmpty(run.Text)) return false;
            if (inline is LineBreak) continue;
            if (inline is not InlineUIContainer container) return false;
            if (container.Child is Image or TimeGlyphImageService.TimeGlyphPanel)
            {
                hasImage = true;
                continue;
            }
            if (container.Child is Border { Width: 0, Height: 0 }) continue;
            return false;
        }
        return hasImage;
    }

    public static Func<BoardTextRun, FrameworkElement?> CreateReplacementFactory(
        BoardProject project, BoardTile tile, TimeSpan currentTime,
        string? effectiveForegroundPath, bool forceWholeContent = false)
    {
        var mapped = new Dictionary<BoardTextRun, string?>();
        var hasMappedValue = false;
        if (!forceWholeContent)
        {
            foreach (var run in tile.TextRuns)
            {
                if (!TileImageResolver.TryResolveMappedForegroundPath(tile, run, project, currentTime,
                        out var path))
                    continue;
                hasMappedValue = true;
                mapped[run] = path;
            }
        }

        var wholePath = !hasMappedValue ? effectiveForegroundPath : null;
        var wholeImage = string.IsNullOrWhiteSpace(wholePath)
            ? null
            : CreateImage(wholePath, project, tile, false);
        var firstRun = tile.TextRuns.FirstOrDefault();
        return run =>
        {
            if (hasMappedValue)
                return mapped.TryGetValue(run, out var path) && !string.IsNullOrWhiteSpace(path)
                    ? CreateImage(path, project, tile, false)
                    : null;
            if (wholeImage is null) return null;
            // セル全体に設定された従来の前面画像は、文字列全体の代替として一度だけ置く。
            // 後続runも空要素へ置換し、画像と元文字列が重ならないようにする。
            return ReferenceEquals(run, firstRun)
                ? wholeImage
                : new Border { Width = 0, Height = 0 };
        };
    }

    public static Image? CreateStandaloneImage(string? path, BoardProject project, BoardTile tile) =>
        string.IsNullOrWhiteSpace(path) ? null : CreateImage(path, project, tile, true);

    private static Image? CreateImage(string path, BoardProject project, BoardTile tile,
        bool alignInCell)
    {
        var source = project.LedModeEnabled && tile.UseLedEffect
            ? ImageAssetService.LoadLedForeground(path, 0, 0)
            : ImageAssetService.Load(path, 0, 0, preserveAspect: true);
        if (source is null) return null;
        var width = source.Width;
        var height = source.Height;
        if (project.LedModeEnabled && tile.UseLedEffect && source is BitmapSource bitmap)
        {
            // LEDモードでは画像の1pxも文字のラスタ1pxと同じ論理単位にする。
            width = bitmap.PixelWidth;
            height = bitmap.PixelHeight;
        }
        var image = new Image
        {
            Source = source,
            Width = Math.Max(1, Math.Ceiling(width)),
            Height = Math.Max(1, Math.Ceiling(height)),
            Stretch = Stretch.Fill,
            HorizontalAlignment = alignInCell ? tile.TextAlignment switch
            {
                TileTextAlignment.Left => HorizontalAlignment.Left,
                TileTextAlignment.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Center
            } : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = project.LedModeEnabled && tile.UseLedEffect,
            UseLayoutRounding = project.LedModeEnabled && tile.UseLedEffect
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(image, EdgeMode.Aliased);
        return image;
    }
}
