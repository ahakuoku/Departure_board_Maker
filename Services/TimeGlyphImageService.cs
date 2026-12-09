using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public sealed record TimeGlyphImage(string Path, bool IsBlank);

public static class TimeGlyphImageService
{
    public static bool TryResolve(BoardTile tile, BoardProject project, TimeSpan currentTime,
        out BoardTextRun? timeRun, out IReadOnlyList<TimeGlyphImage> imagePaths)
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
            var paths = new List<TimeGlyphImage>(clock.Length);
            var complete = true;
            for (var index = 0; index < clock.Length; index++)
            {
                var character = clock[index];
                var key = character == '：' ? ":" : character.ToString();
                if (!tile.TimeGlyphForegroundImagePaths.TryGetValue(key, out var path) ||
                    string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    complete = false;
                    break;
                }
                paths.Add(new TimeGlyphImage(path,
                    index == 0 && character == '0' && tile.BlankLeadingHourZeroInTimeGlyphImages));
            }
            if (!complete) continue;
            timeRun = run;
            imagePaths = paths;
            return true;
        }
        return false;
    }

    public static FrameworkElement? CreatePanel(BoardTile tile, BoardTextRun run,
        IReadOnlyList<TimeGlyphImage> glyphs, BoardProject project, TimeSpan currentTime)
    {
        var led = project.LedModeEnabled && tile.UseLedEffect;
        var textHeight = Math.Max(1, ProjectStore.ResolveTextPresentation(run, project, currentTime).FontSize * 1.2);
        var panel = new TimeGlyphPanel { Orientation = Orientation.Horizontal };
        foreach (var glyph in glyphs)
        {
            var source = led ? ImageAssetService.LoadLedForeground(glyph.Path, 0, 0) :
                ImageAssetService.Load(glyph.Path, 0, textHeight, preserveAspect: true);
            if (source is null) return null;

            // LED表示では原画像の1pxを1ドットに対応させ、桁の境界を論理整数座標に置く。
            var width = led && source is BitmapSource bitmap ? bitmap.PixelWidth : source.Width * textHeight / source.Height;
            var height = led && source is BitmapSource raster ? raster.PixelHeight : textHeight;
            FrameworkElement element;
            if (glyph.IsBlank)
                element = new Border();
            else
            {
                var image = new Image { Source = source, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                element = image;
            }
            element.Width = width;
            element.Height = height;
            element.VerticalAlignment = VerticalAlignment.Center;
            element.Margin = new Thickness(panel.Children.Count == 0 ? 0 : 1, 0, 0, 0);
            panel.Children.Add(element);
        }

        if (led)
        {
            var height = panel.Children.Cast<FrameworkElement>().Max(child => child.Height);
            foreach (FrameworkElement child in panel.Children)
            {
                // 高さの異なるコロンなども、半ドットずれず中央付近に配置する。
                child.VerticalAlignment = VerticalAlignment.Top;
                child.Margin = new Thickness(child.Margin.Left, Math.Floor((height - child.Height) / 2), 0, 0);
            }
        }
        return panel;
    }

    internal sealed class TimeGlyphPanel : StackPanel { }
}
