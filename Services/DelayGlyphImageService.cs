using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public sealed record DelayGlyphImageContent(
    BoardTextRun Run,
    string Prefix,
    string Suffix,
    IReadOnlyList<string> ImagePaths,
    string? PrefixImagePath,
    string? SuffixImagePath);

public static class DelayGlyphImageService
{
    public const string BlankKey = "blank";

    public static bool TryResolve(BoardTile tile, BoardProject project, TimeSpan currentTime,
        out DelayGlyphImageContent? content)
    {
        content = null;
        if (!tile.UseDelayGlyphForegroundImages || tile.DelayGlyphForegroundImagePaths.Count == 0)
            return false;

        foreach (var run in tile.TextRuns.Where(item => TileContentResolver.IsDelayContentSource(item.ContentSource)))
        {
            var departure = TileContentResolver.GetUpcoming(project, currentTime)
                .ElementAtOrDefault(Math.Max(0, run.DepartureOffset));
            if (departure is null || departure.IsPassing ||
                DeparturePhaseEngine.GetActivePhase(project, departure, currentTime)?.HideDeparture == true ||
                !TileContentResolver.IsDisplayDelay(project, departure) ||
                TileContentResolver.IsMajorDisplayDelay(project, departure))
                continue;

            var maximumDigits = Math.Clamp(tile.DelayGlyphMaximumDigits, 1, 6);
            var digits = (departure.EffectiveDelaySeconds / 60).ToString(CultureInfo.InvariantCulture);
            if (digits.Length > maximumDigits) continue;

            var paths = new List<string>(maximumDigits);
            var slots = digits.PadLeft(maximumDigits, ' ');
            var complete = true;
            foreach (var slot in slots)
            {
                var key = slot == ' ' ? BlankKey : slot.ToString();
                if (!tile.DelayGlyphForegroundImagePaths.TryGetValue(key, out var path) ||
                    string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    complete = false;
                    break;
                }
                paths.Add(path);
            }
            if (!complete) continue;

            var presentation = ProjectStore.ResolveTextPresentation(run, project, currentTime);
            content = new DelayGlyphImageContent(run, presentation.Prefix, presentation.Suffix, paths,
                ResolveDecorationImage(presentation.Prefix, tile.DelayGlyphPrefixImagePath),
                ResolveDecorationImage(presentation.Suffix, tile.DelayGlyphSuffixImagePath));
            return true;
        }
        return false;
    }

    public static FrameworkElement CreatePanel(DelayGlyphImageContent content, BoardTile tile,
        BoardProject project, EffectiveTileStyle style, TimeSpan currentTime)
    {
        var run = content.Run;
        var presentation = ProjectStore.ResolveTextPresentation(run, project, currentTime);
        var runIndex = tile.TextRuns.IndexOf(run);
        var effectiveSize = runIndex == 0
            ? Math.Max(6, presentation.FontSize * style.FontSize / Math.Max(6, tile.FontSize))
            : presentation.FontSize;
        var effectiveColor = runIndex == 0 &&
                             !string.Equals(style.TextColor, tile.TextColor, StringComparison.OrdinalIgnoreCase)
            ? style.TextColor
            : presentation.TextColor;
        var foreground = BrushCacheService.Get(effectiveColor, Brushes.Orange);
        var fontWeight = presentation.Bold || style.Bold ? FontWeights.Bold : FontWeights.Normal;
        var height = Math.Max(1, effectiveSize * 1.2);
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        AddDecoration(panel, content.Prefix, content.PrefixImagePath, presentation, effectiveSize,
            height, foreground, fontWeight, project.LedModeEnabled && tile.UseLedEffect);
        foreach (var path in content.ImagePaths)
        {
            var source = project.LedModeEnabled && tile.UseLedEffect
                ? ImageAssetService.LoadLedForeground(path, 0, height)
                : ImageAssetService.Load(path, 0, height, preserveAspect: true);
            if (source is null) continue;
            var image = new Image { Source = source, Height = height, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            panel.Children.Add(image);
        }
        AddDecoration(panel, content.Suffix, content.SuffixImagePath, presentation, effectiveSize,
            height, foreground, fontWeight, project.LedModeEnabled && tile.UseLedEffect);
        return panel;
    }

    private static string? ResolveDecorationImage(string text, string? path) =>
        !string.IsNullOrEmpty(text) && !string.IsNullOrWhiteSpace(path) && File.Exists(path)
            ? path
            : null;

    private static void AddDecoration(Panel panel, string text, string? imagePath,
        BoardTextPresentation presentation, double fontSize, double imageHeight,
        Brush foreground, FontWeight fontWeight, bool snapToLogicalPixels)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (imagePath is not null &&
            (snapToLogicalPixels ? ImageAssetService.LoadLedForeground(imagePath, 0, imageHeight) :
                ImageAssetService.Load(imagePath, 0, imageHeight, preserveAspect: true)) is { } source)
        {
            var image = new Image { Source = source, Height = imageHeight, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            panel.Children.Add(image);
            return;
        }
        AddLiteral(panel, text, presentation, fontSize, foreground, fontWeight, snapToLogicalPixels);
    }

    private static void AddLiteral(Panel panel, string text, BoardTextPresentation presentation,
        double fontSize, Brush foreground, FontWeight fontWeight, bool snapToLogicalPixels)
    {
        if (string.IsNullOrEmpty(text)) return;
        var block = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        TextInlineService.PopulateLiteral(block, text, presentation.FontFamily, fontSize,
            foreground, fontWeight, presentation.CharacterSpacing,
            presentation.VerticalCharacterSpacing, presentation.BaselineOffset, snapToLogicalPixels);
        panel.Children.Add(block);
    }
}
