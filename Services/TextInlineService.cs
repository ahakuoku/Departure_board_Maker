using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public static class TextInlineService
{
    private static readonly Regex MarkupPattern = new(
        @"\[(?<close>/)?(?<name>font|size|color|spacing|baseline|bold|blink)(?:=(?<value>[^\]\r\n]*))?\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Populate(TextBlock block, BoardTile tile, BoardProject project,
        TimeSpan currentTime, EffectiveTileStyle style,
        Func<BoardTextRun, FrameworkElement?>? replacementFactory = null,
        TimeSpan? displayControlTime = null)
    {
        ProjectStore.Normalize(tile);
        var values = new List<string>();
        var contentSignature = new List<string>();
        block.Inlines.Clear();
        block.ClearValue(TextBlock.LineHeightProperty);
        block.LineStackingStrategy = LineStackingStrategy.MaxHeight;
        var hasVerticalSpacing = false;
        var lineHeight = 1d;
        foreach (var (run, runIndex) in tile.TextRuns.Select((run, index) => (run, index)))
        {
            var value = TileContentResolver.Resolve(run, project, currentTime, tile.BlankLeadingHourZeroInTimeGlyphImages);
            contentSignature.Add(value);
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
            var scopedBlink = displayControlTime.HasValue
                ? style.ScopedBlinks?.Runs.FirstOrDefault(item => item.Index == runIndex) : null;
            if (scopedBlink is not null && !string.IsNullOrWhiteSpace(scopedBlink.Phase.TextColor))
                effectiveColor = scopedBlink.Phase.TextColor;
            var baseStyle = new InlineStyle(
                new FontFamily(presentation.FontFamily),
                effectiveSize,
                ToBrush(effectiveColor, Brushes.Orange),
                presentation.Bold || style.Bold ? FontWeights.Bold : FontWeights.Normal,
                presentation.CharacterSpacing,
                presentation.BaselineOffset,
                0);
            if (Math.Abs(presentation.VerticalCharacterSpacing) > 0.001) hasVerticalSpacing = true;
            lineHeight = Math.Max(lineHeight, effectiveSize + presentation.VerticalCharacterSpacing);
            var previous = block.Inlines.LastInline;
            if (replacementFactory?.Invoke(run) is { } replacement)
            {
                block.Inlines.Add(new InlineUIContainer(replacement)
                    { BaselineAlignment = BaselineAlignment.Center });
            }
            else
                AddMarkupText(block, value, baseStyle, presentation.CharacterSpacingOverrides,
                    currentTime.TotalSeconds, project.LedModeEnabled && tile.UseLedEffect);

            if (scopedBlink is not null)
                BlinkStateAnimationService.ApplyScoped(tile, project, scopedBlink,
                    previous is null ? block.Inlines.FirstInline : previous.NextInline, displayControlTime!.Value);
        }
        TrimTrailingSpacing(block);
        if (hasVerticalSpacing)
        {
            block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            block.LineHeight = Math.Max(1, lineHeight);
        }
        var text = string.Concat(values);
        // 定期更新側も改行を除いた解決済み文字列を比較する。ここに表示用改行を含めると、
        // BreakBeforeを使うセルが毎回「変更あり」になり、部分点滅が開始直後へ戻り続ける。
        block.Tag = string.Concat(contentSignature);
        return text;
    }

    public static void PopulateLiteral(TextBlock block, string? text, string fontFamily, double fontSize,
        Brush foreground, FontWeight fontWeight, double characterSpacing = 0,
        double verticalCharacterSpacing = 0, double baselineOffset = 0,
        bool snapToLogicalPixels = false)
    {
        var value = text ?? "";
        block.Inlines.Clear();
        AddMarkupText(block, value,
            new InlineStyle(new FontFamily(fontFamily), Math.Max(1, fontSize), foreground, fontWeight,
                characterSpacing, baselineOffset, 0), "", 0, snapToLogicalPixels);
        TrimTrailingSpacing(block);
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

    public static PixelStepDoubleAnimation CreatePixelMarqueeAnimation(double from, double to,
        double pixelsPerSecond, bool repeat)
    {
        var start = Math.Ceiling(from);
        var end = Math.Floor(to);
        var steps = Math.Max(1, (int)Math.Ceiling(start - end));
        var speed = Math.Max(1, pixelsPerSecond);
        return new PixelStepDoubleAnimation
        {
            From = start,
            To = end,
            Duration = TimeSpan.FromSeconds(steps / speed),
            RepeatBehavior = repeat ? RepeatBehavior.Forever : new RepeatBehavior(1)
        };
    }

    public static bool HasAnimatedInline(TextBlock? block) => block?.Inlines.Any(inline =>
        inline.Foreground is { HasAnimatedProperties: true } ||
        inline is InlineUIContainer { Child: UIElement { HasAnimatedProperties: true } } ||
        inline is InlineUIContainer { Child: TextBlock { Foreground.HasAnimatedProperties: true } }) == true;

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
        string legacySpacingOverrides, double animationElapsedSeconds, bool snapToLogicalPixels)
    {
        var overrides = legacySpacingOverrides.Replace('、', ',').Split(',', StringSplitOptions.None);
        var hasLegacyOverrides = !string.IsNullOrWhiteSpace(legacySpacingOverrides);
        var characterIndex = 0;
        foreach (var segment in ParseMarkup(value, baseStyle))
            AddSegment(block, segment.Text, segment.Style, overrides, hasLegacyOverrides,
                animationElapsedSeconds, snapToLogicalPixels, ref characterIndex);
    }

    private static void TrimTrailingSpacing(TextBlock block)
    {
        // 字間は文字と文字の間だけに置く。行末の余白を中央揃えの幅に含めない。
        InlineUIContainer? lastCharacter = null;
        foreach (var inline in block.Inlines)
        {
            if (inline is LineBreak && lastCharacter?.Child is TextBlock previous)
                previous.Margin = new Thickness(0);
            lastCharacter = inline as InlineUIContainer;
        }
        if (lastCharacter?.Child is TextBlock last) last.Margin = new Thickness(0);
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
            case "baseline" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture,
                out var baselineOffset):
                changed = current with { BaselineOffset = Math.Clamp(baselineOffset, -1000, 1000) };
                return true;
            case "bold" when string.IsNullOrEmpty(value):
                changed = current with { FontWeight = FontWeights.Bold };
                return true;
            case "blink" when string.IsNullOrWhiteSpace(value):
                changed = current with { BlinkIntervalSeconds = 1 };
                return true;
            case "blink" when value.Split('/') is { Length: 2 } times &&
                              double.TryParse(times[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var visible) &&
                              double.TryParse(times[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var hidden) &&
                              double.IsFinite(visible) && double.IsFinite(hidden):
                changed = current with
                {
                    BlinkIntervalSeconds = Math.Clamp(visible, 0.05, 3600),
                    BlinkHiddenSeconds = Math.Clamp(hidden, 0.05, 3600)
                };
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
        bool hasLegacyOverrides, double animationElapsedSeconds, bool snapToLogicalPixels,
        ref int characterIndex)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            if (lineIndex > 0) block.Inlines.Add(new LineBreak());
            AddLine(block, lines[lineIndex], style, legacyOverrides, hasLegacyOverrides,
                animationElapsedSeconds, snapToLogicalPixels, ref characterIndex);
        }
    }

    private static void AddLine(TextBlock block, string text, InlineStyle style, string[] legacyOverrides,
        bool hasLegacyOverrides, double animationElapsedSeconds, bool snapToLogicalPixels,
        ref int characterIndex)
    {
        if (!hasLegacyOverrides && Math.Abs(style.CharacterSpacing) < 0.001 &&
            Math.Abs(style.BaselineOffset) < 0.001 &&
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
            if (snapToLogicalPixels)
                spacing = Math.Round(spacing, MidpointRounding.AwayFromZero);
            var baselineOffset = snapToLogicalPixels
                ? Math.Round(style.BaselineOffset, MidpointRounding.AwayFromZero)
                : style.BaselineOffset;
            var character = new TextBlock
            {
                Text = enumerator.GetTextElement(),
                Foreground = style.Foreground,
                FontFamily = style.FontFamily,
                FontSize = style.FontSize,
                FontWeight = style.FontWeight,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, spacing, 0),
                TextWrapping = TextWrapping.NoWrap,
                SnapsToDevicePixels = snapToLogicalPixels,
                UseLayoutRounding = snapToLogicalPixels
            };
            // 単独TextBlockで空白が末尾扱いになる場合も、本来の送り幅を保持する。
            var metrics = new FormattedText(character.Text, CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface(style.FontFamily, FontStyles.Normal, style.FontWeight, FontStretches.Normal),
                style.FontSize, style.Foreground, 1);
            character.Width = Math.Max(0, metrics.WidthIncludingTrailingWhitespace);
            if (snapToLogicalPixels)
            {
                TextOptions.SetTextRenderingMode(character, TextRenderingMode.Aliased);
                TextOptions.SetTextFormattingMode(character, TextFormattingMode.Display);
                character.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                // 文字ごとの小数幅を累積させない。各字形の送り幅を拡大前の整数pxで
                // 確定することで、後続文字とLEDドットの位相を常に一致させる。
                character.Width = Math.Max(1, Math.Round(metrics.WidthIncludingTrailingWhitespace,
                    MidpointRounding.AwayFromZero));
            }
            else character.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (Math.Abs(baselineOffset) > 0.001)
                character.RenderTransform = new TranslateTransform(0, -baselineOffset);
            if (style.BlinkIntervalSeconds > 0)
            {
                var interval = TimeSpan.FromSeconds(style.BlinkIntervalSeconds);
                var cycle = interval + TimeSpan.FromSeconds(style.BlinkHiddenSeconds ?? style.BlinkIntervalSeconds);
                var blink = new DoubleAnimationUsingKeyFrames
                    { Duration = cycle, RepeatBehavior = RepeatBehavior.Forever };
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(interval)));
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(cycle)));
                var clock = (AnimationClock)blink.CreateClock(true);
                character.ApplyAnimationClock(UIElement.OpacityProperty, clock);
                if (clock.Controller is not null)
                {
                    var phase = ((animationElapsedSeconds % cycle.TotalSeconds) + cycle.TotalSeconds) %
                                cycle.TotalSeconds;
                    clock.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(phase),
                        TimeSeekOrigin.BeginTime);
                }
            }
            block.Inlines.Add(new InlineUIContainer(character) { BaselineAlignment = BaselineAlignment.Baseline });
            characterIndex++;
        }
    }

    private static Brush ToBrush(string value, Brush fallback)
        => BrushCacheService.Get(value, fallback);

    private sealed record InlineStyle(FontFamily FontFamily, double FontSize, Brush Foreground,
        FontWeight FontWeight, double CharacterSpacing, double BaselineOffset, double BlinkIntervalSeconds,
        double? BlinkHiddenSeconds = null);
    private sealed record StyledSegment(string Text, InlineStyle Style);
}

/// <summary>
/// 経過時間から位置を直接求め、拡大前の整数pxへ丸めるスクロール。
/// 1pxごとの大量のキーフレームを保持しないため、長文でも描画負荷が距離に比例しない。
/// </summary>
public sealed class PixelStepDoubleAnimation : DoubleAnimationBase
{
    public static readonly DependencyProperty FromProperty = DependencyProperty.Register(
        nameof(From), typeof(double), typeof(PixelStepDoubleAnimation), new PropertyMetadata(0d));
    public static readonly DependencyProperty ToProperty = DependencyProperty.Register(
        nameof(To), typeof(double), typeof(PixelStepDoubleAnimation), new PropertyMetadata(0d));

    public double From
    {
        get => (double)GetValue(FromProperty);
        set => SetValue(FromProperty, value);
    }

    public double To
    {
        get => (double)GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }

    protected override double GetCurrentValueCore(double defaultOriginValue,
        double defaultDestinationValue, AnimationClock animationClock)
    {
        var progress = animationClock.CurrentProgress ?? 0;
        var value = From + (To - From) * progress;
        return To < From ? Math.Ceiling(value) : Math.Floor(value);
    }

    protected override Freezable CreateInstanceCore() => new PixelStepDoubleAnimation();
}
