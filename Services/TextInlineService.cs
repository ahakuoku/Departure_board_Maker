using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class TextInlineService
{
    private static readonly Regex MarkupPattern = new(
        @"\[(?<close>/)?(?<name>font|size|color|spacing|bold|blink)(?:=(?<value>[^\]\r\n]*))?\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Populate(TextBlock block, BoardTile tile, BoardProject project,
        TimeSpan currentTime, EffectiveTileStyle style,
        Func<BoardTextRun, FrameworkElement?>? replacementFactory = null)
    {
        ProjectStore.Normalize(tile);
        var values = new List<string>();
        block.Inlines.Clear();
        block.ClearValue(TextBlock.LineHeightProperty);
        block.LineStackingStrategy = LineStackingStrategy.MaxHeight;
        var hasVerticalSpacing = false;
        var lineHeight = 1d;
        foreach (var (run, runIndex) in tile.TextRuns.Select((run, index) => (run, index)))
        {
            var value = TileContentResolver.Resolve(run, project, currentTime);
            var presentation = ProjectStore.ResolveTextPresentation(run, project, currentTime);
            if (presentation.BreakBefore && block.Inlines.Count > 0)
            {
                block.Inlines.Add(new LineBreak());
                values.Add("\n");
            }
            values.Add(value);
            var effectiveSize = runIndex == 0
                ? Math.Max(6, presentation.FontSize * style.FontSize / Math.Max(6, tile.FontSize))
                : presentation.FontSize;
            var effectiveColor = runIndex == 0 && !string.Equals(style.TextColor, tile.TextColor, StringComparison.OrdinalIgnoreCase)
                ? style.TextColor
                : presentation.TextColor;
            var baseStyle = new InlineStyle(
                new FontFamily(presentation.FontFamily),
                effectiveSize,
                ToBrush(effectiveColor, Brushes.Orange),
                presentation.Bold || style.Bold ? FontWeights.Bold : FontWeights.Normal,
                presentation.CharacterSpacing,
                0);
            if (Math.Abs(presentation.VerticalCharacterSpacing) > 0.001) hasVerticalSpacing = true;
            lineHeight = Math.Max(lineHeight, effectiveSize + presentation.VerticalCharacterSpacing);
            if (replacementFactory?.Invoke(run) is { } replacement)
            {
                block.Inlines.Add(new InlineUIContainer(replacement)
                    { BaselineAlignment = BaselineAlignment.Center });
                continue;
            }
            AddMarkupText(block, value, baseStyle, presentation.CharacterSpacingOverrides);
        }
        if (hasVerticalSpacing)
        {
            block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            block.LineHeight = Math.Max(1, lineHeight);
        }
        var text = string.Concat(values);
        block.Tag = text;
        return text;
    }

    public static void PopulateLiteral(TextBlock block, string? text, string fontFamily, double fontSize,
        Brush foreground, FontWeight fontWeight, double characterSpacing = 0,
        double verticalCharacterSpacing = 0)
    {
        var value = text ?? "";
        block.Inlines.Clear();
        AddMarkupText(block, value,
            new InlineStyle(new FontFamily(fontFamily), Math.Max(1, fontSize), foreground, fontWeight,
                characterSpacing, 0), "");
        if (Math.Abs(verticalCharacterSpacing) > 0.001)
        {
            block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            block.LineHeight = Math.Max(1, fontSize + verticalCharacterSpacing);
        }
        else block.ClearValue(TextBlock.LineHeightProperty);
        block.Tag = value;
    }

    /// <summary>TextBlockの行ボックスではなく、実際に描画される字形のローカル座標を返す。</summary>
    public static Rect MeasureInkBounds(TextBlock block)
    {
        block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = Math.Max(1, Math.Ceiling(block.DesiredSize.Width));
        var height = Math.Max(1, Math.Ceiling(block.DesiredSize.Height));
        block.Width = width;
        block.Height = height;
        block.Arrange(new Rect(0, 0, width, height));
        block.UpdateLayout();
        var inkBounds = Rect.Empty;
        AccumulateDrawingBounds(block, block, ref inkBounds);
        return !inkBounds.IsEmpty && inkBounds.Width > 0 && inkBounds.Height > 0
            ? inkBounds
            : new Rect(0, 0, width, height);
    }

    public static DoubleAnimationUsingKeyFrames CreatePixelMarqueeAnimation(double from, double to,
        double pixelsPerSecond, bool repeat)
    {
        var start = Math.Ceiling(from);
        var end = Math.Floor(to);
        var steps = Math.Max(1, (int)Math.Ceiling(start - end));
        var speed = Math.Max(1, pixelsPerSecond);
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromSeconds(steps / speed),
            RepeatBehavior = repeat ? RepeatBehavior.Forever : new RepeatBehavior(1)
        };
        for (var step = 0; step <= steps; step++)
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(start - step,
                KeyTime.FromTimeSpan(TimeSpan.FromSeconds(step / speed))));
        return animation;
    }

    private static void AccumulateDrawingBounds(Visual visual, Visual root, ref Rect bounds)
    {
        var drawingBounds = VisualTreeHelper.GetDrawing(visual)?.Bounds ?? Rect.Empty;
        if (!drawingBounds.IsEmpty && drawingBounds.Width > 0 && drawingBounds.Height > 0)
        {
            var transformed = ReferenceEquals(visual, root)
                ? drawingBounds
                : visual.TransformToAncestor(root).TransformBounds(drawingBounds);
            if (bounds.IsEmpty) bounds = transformed;
            else bounds.Union(transformed);
        }
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(visual); index++)
            if (VisualTreeHelper.GetChild(visual, index) is Visual child)
                AccumulateDrawingBounds(child, root, ref bounds);
    }

    private static void AddMarkupText(TextBlock block, string value, InlineStyle baseStyle,
        string legacySpacingOverrides)
    {
        var overrides = legacySpacingOverrides.Replace('、', ',').Split(',', StringSplitOptions.None);
        var hasLegacyOverrides = !string.IsNullOrWhiteSpace(legacySpacingOverrides);
        var characterIndex = 0;
        foreach (var segment in ParseMarkup(value, baseStyle))
            AddSegment(block, segment.Text, segment.Style, overrides, hasLegacyOverrides, ref characterIndex);
    }

    private static IEnumerable<StyledSegment> ParseMarkup(string text, InlineStyle baseStyle)
    {
        var style = baseStyle;
        var stack = new Stack<(string Name, InlineStyle Previous)>();
        var position = 0;
        foreach (Match match in MarkupPattern.Matches(text))
        {
            if (match.Index > position)
                yield return new StyledSegment(text[position..match.Index], style);

            var name = match.Groups["name"].Value.ToLowerInvariant();
            if (match.Groups["close"].Success)
            {
                if (stack.TryPeek(out var entry) && entry.Name == name)
                    style = stack.Pop().Previous;
                else
                    yield return new StyledSegment(match.Value, style);
            }
            else if (TryApplyMarkup(style, name, match.Groups["value"].Value, out var changed))
            {
                stack.Push((name, style));
                style = changed;
            }
            else
            {
                yield return new StyledSegment(match.Value, style);
            }
            position = match.Index + match.Length;
        }
        if (position < text.Length) yield return new StyledSegment(text[position..], style);
    }

    private static bool TryApplyMarkup(InlineStyle current, string name, string value, out InlineStyle changed)
    {
        changed = current;
        switch (name)
        {
            case "font" when !string.IsNullOrWhiteSpace(value):
                changed = current with { FontFamily = new FontFamily(value.Trim()) };
                return true;
            case "size" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var size):
                changed = current with { FontSize = Math.Clamp(size, 1, 1000) };
                return true;
            case "color":
                try
                {
                    changed = current with { Foreground = BrushCacheService.Get(value.Trim(), current.Foreground) };
                    return true;
                }
                catch { return false; }
            case "spacing" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var spacing):
                changed = current with { CharacterSpacing = Math.Clamp(spacing, -100, 100) };
                return true;
            case "bold" when string.IsNullOrEmpty(value):
                changed = current with { FontWeight = FontWeights.Bold };
                return true;
            case "blink" when string.IsNullOrWhiteSpace(value):
                changed = current with { BlinkIntervalSeconds = 1 };
                return true;
            case "blink" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture,
                out var blinkInterval):
                changed = current with { BlinkIntervalSeconds = Math.Clamp(blinkInterval, 0.05, 3600) };
                return true;
            default:
                return false;
        }
    }

    private static void AddSegment(TextBlock block, string text, InlineStyle style, string[] legacyOverrides,
        bool hasLegacyOverrides, ref int characterIndex)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            if (lineIndex > 0) block.Inlines.Add(new LineBreak());
            AddLine(block, lines[lineIndex], style, legacyOverrides, hasLegacyOverrides, ref characterIndex);
        }
    }

    private static void AddLine(TextBlock block, string text, InlineStyle style, string[] legacyOverrides,
        bool hasLegacyOverrides, ref int characterIndex)
    {
        if (!hasLegacyOverrides && Math.Abs(style.CharacterSpacing) < 0.001 &&
            style.BlinkIntervalSeconds <= 0)
        {
            block.Inlines.Add(new Run(text)
            {
                Foreground = style.Foreground,
                FontFamily = style.FontFamily,
                FontSize = style.FontSize,
                FontWeight = style.FontWeight
            });
            return;
        }

        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            var spacing = style.CharacterSpacing;
            if (hasLegacyOverrides && characterIndex < legacyOverrides.Length &&
                double.TryParse(legacyOverrides[characterIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out var custom))
                spacing = Math.Clamp(custom, -100, 100);
            var character = new TextBlock
            {
                Text = enumerator.GetTextElement(),
                Foreground = style.Foreground,
                FontFamily = style.FontFamily,
                FontSize = style.FontSize,
                FontWeight = style.FontWeight,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, spacing, 0),
                TextWrapping = TextWrapping.NoWrap
            };
            if (style.BlinkIntervalSeconds > 0)
            {
                var interval = TimeSpan.FromSeconds(style.BlinkIntervalSeconds);
                var cycle = interval + interval;
                var blink = new DoubleAnimationUsingKeyFrames
                    { Duration = cycle, RepeatBehavior = RepeatBehavior.Forever };
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(interval)));
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(cycle)));
                character.BeginAnimation(UIElement.OpacityProperty, blink);
            }
            block.Inlines.Add(new InlineUIContainer(character) { BaselineAlignment = BaselineAlignment.Baseline });
            characterIndex++;
        }
    }

    private static Brush ToBrush(string value, Brush fallback)
        => BrushCacheService.Get(value, fallback);

    private sealed record InlineStyle(FontFamily FontFamily, double FontSize, Brush Foreground,
        FontWeight FontWeight, double CharacterSpacing, double BlinkIntervalSeconds);
    private sealed record StyledSegment(string Text, InlineStyle Style);
}
