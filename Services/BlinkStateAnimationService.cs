using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public static class BlinkStateAnimationService
{
    private static readonly ConditionalWeakTable<BoardProject, BlinkStateClockPool> StateClocks = new();

    internal static void ApplyScoped(BoardTile tile, BoardProject project, PhaseBlinkRun target,
        Inline? first, TimeSpan displayControlTime)
    {
        var phase = target.Phase;
        var interval = Math.Clamp(phase.AnimationIntervalSeconds, 0.2, 3600);
        var discrete = phase.AnimationType == TileAnimationType.BlinkDiscrete;
        var timing = BlinkTimingService.ResolveTile(tile, new EffectiveTileStyle("", "", 0, false,
            BlinkVisibleSeconds: phase.BlinkVisibleSeconds, BlinkHiddenSeconds: phase.BlinkHiddenSeconds));
        var elapsed = DeparturePhaseAnimationService.GetElapsedSeconds(project, target.Departure, phase, displayControlTime);
        var animation = BlinkTimingService.CreateOpacity(timing,
            discrete || BlinkTimingService.HasCustomTiming(timing) ? interval : interval / 2, discrete);
        var clock = (AnimationClock)animation.CreateClock(true);
        for (var inline = first; inline is not null; inline = inline.NextInline)
        {
            switch (inline)
            {
                case Run run:
                    var runBrush = run.Foreground.CloneCurrentValue();
                    runBrush.ApplyAnimationClock(Brush.OpacityProperty, clock);
                    run.Foreground = runBrush;
                    break;
                case InlineUIContainer { Child: TextBlock text }:
                    var textBrush = text.Foreground.CloneCurrentValue();
                    textBrush.ApplyAnimationClock(Brush.OpacityProperty, clock);
                    text.Foreground = textBrush;
                    break;
                case InlineUIContainer { Child: UIElement element }:
                    element.ApplyAnimationClock(UIElement.OpacityProperty, clock);
                    break;
            }
        }
        Seek(clock, elapsed, animation.Duration.TimeSpan.TotalSeconds);
    }

    public static BlinkStatePresentation GetCellPresentation(BoardTile tile) => new(
        tile.AnimationState1TextColor, tile.AnimationState1BackgroundColor, tile.AnimationState1ForegroundImagePath,
        tile.AnimationState2TextColor, tile.AnimationState2BackgroundColor, tile.AnimationState2ForegroundImagePath);

    public static BlinkStatePresentation ResolvePresentation(BoardTile tile, BoardProject project, TimeSpan currentTime)
    {
        if (TileStyleResolver.IsPlatformArrowTile(tile) &&
            tile.TextRuns.All(run => TileContentResolver.Resolve(run, project, currentTime).Length == 0))
            return new BlinkStatePresentation();

        foreach (var run in tile.TextRuns)
        {
            if (!ProjectStore.UsesValueSpecificTemplate(run.ContentSource) ||
                run.ValueBlinkPresentations is not { Count: > 0 } presentations)
                continue;
            var key = TileContentResolver.GetTemplateKey(run, project, currentTime);
            if (key.Length > 0 && presentations.TryGetValue(key, out var presentation) &&
                presentation is not null)
                return presentation;
        }
        return GetCellPresentation(tile);
    }

    public static bool HasCustomStates(BlinkStatePresentation states) =>
        !string.IsNullOrWhiteSpace(states.State1TextColor) ||
        !string.IsNullOrWhiteSpace(states.State1BackgroundColor) ||
        !string.IsNullOrWhiteSpace(states.State1ForegroundImagePath) ||
        !string.IsNullOrWhiteSpace(states.State2TextColor) ||
        !string.IsNullOrWhiteSpace(states.State2BackgroundColor) ||
        !string.IsNullOrWhiteSpace(states.State2ForegroundImagePath);

    public static bool HasCustomStates(BoardTile tile) => HasCustomStates(GetCellPresentation(tile));

    public static string? GetPrimaryForegroundImagePath(BlinkStatePresentation states, TileAnimationType animationType,
        string? normalPath) => animationType is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete &&
                              !string.IsNullOrWhiteSpace(states.State1ForegroundImagePath)
        ? states.State1ForegroundImagePath
        : normalPath;

    public static string? GetPrimaryForegroundImagePath(BoardTile tile, TileAnimationType animationType, string? normalPath) =>
        GetPrimaryForegroundImagePath(GetCellPresentation(tile), animationType, normalPath);

    public static void Apply(BoardTile tile, EffectiveTileStyle style, TextBlock? text,
        Border background, IReadOnlyList<FrameworkElement> primaryForegrounds,
        IReadOnlyList<FrameworkElement> secondaryForegrounds, double intervalSeconds,
        bool discrete, double elapsedSeconds, BoardProject? project = null)
    {
        var states = style.BlinkPresentation ?? GetCellPresentation(tile);
        var interval = Math.Clamp(intervalSeconds, 0.2, 3600);
        var timingTile = BlinkTimingService.ResolveTile(tile, style);
        var cycle = project is null
            ? new BlinkStateClockPool.Cycle(timingTile, interval, discrete, elapsedSeconds)
            : StateClocks.GetOrCreateValue(project).GetCycle(timingTile, interval, discrete, elapsedSeconds,
                DeparturePhaseAnimationService.GetSession(project, style));
        if (text is not null)
        {
            if (!string.IsNullOrWhiteSpace(states.State1TextColor) ||
                !string.IsNullOrWhiteSpace(states.State2TextColor))
            {
                var first = ParseColor(states.State1TextColor, ParseColor(style.TextColor, Colors.Orange));
                var second = ParseColor(states.State2TextColor, Colors.Transparent);
                var brush = new SolidColorBrush(first);
                ApplySharedTextBrush(text, brush);
                ApplyColor(brush, cycle.Color(first, second), first);
                // 前面画像は文字runの代替としてTextBlock内に置かれる。文字色だけを
                // アニメーションする場合でも、2状態画像は従来どおり相互に切り替える。
                if (!string.IsNullOrWhiteSpace(states.State1ForegroundImagePath) ||
                    !string.IsNullOrWhiteSpace(states.State2ForegroundImagePath))
                    foreach (var image in GetInlineImages(text))
                        ApplyOpacity(image, cycle.Opacity(1, 0), 1);
            }
            else
            {
                ApplyOpacity(text, cycle.Opacity(1, 0), 1);
            }
        }

        if (!string.IsNullOrWhiteSpace(states.State1BackgroundColor) ||
            !string.IsNullOrWhiteSpace(states.State2BackgroundColor))
        {
            var fallback = ParseColor(style.BackgroundColor, Colors.Black);
            var first = ParseColor(states.State1BackgroundColor, fallback);
            var second = ParseColor(states.State2BackgroundColor, fallback);
            var brush = new SolidColorBrush(first);
            background.Background = brush;
            ApplyColor(brush, cycle.Color(first, second), first);
        }

        foreach (var foreground in primaryForegrounds)
            ApplyOpacity(foreground, cycle.Opacity(1, 0), 1);
        foreach (var foreground in secondaryForegrounds)
            ApplyOpacity(foreground, cycle.Opacity(0, 1), 0);
    }

    private static void ApplyColor(SolidColorBrush brush, AnimationClock clock, Color initial)
    {
        // 新しい描画要素の初回合成にも、時計が示す状態を渡す。
        brush.Color = (Color)clock.GetCurrentValue(initial, initial);
        brush.ApplyAnimationClock(SolidColorBrush.ColorProperty, clock);
    }

    private static void ApplyOpacity(UIElement element, AnimationClock clock, double initial)
    {
        element.Opacity = (double)clock.GetCurrentValue(initial, initial);
        element.ApplyAnimationClock(UIElement.OpacityProperty, clock);
    }

    private static void ApplySharedTextBrush(TextBlock block, Brush brush)
    {
        block.Foreground = brush;
        foreach (var inline in block.Inlines) ApplySharedTextBrush(inline, brush);
    }

    private static IEnumerable<UIElement> GetInlineImages(TextBlock block) => block.Inlines
        .OfType<InlineUIContainer>()
        .Select(inline => inline.Child)
        .OfType<Image>();

    private static void ApplySharedTextBrush(Inline inline, Brush brush)
    {
        inline.Foreground = brush;
        if (inline is Span span)
            foreach (var nestedInline in span.Inlines) ApplySharedTextBrush(nestedInline, brush);
        if (inline is InlineUIContainer { Child: TextBlock childBlock }) childBlock.Foreground = brush;
    }


    private static void Seek(AnimationClock clock, double elapsed, double cycleSeconds)
    {
        if (elapsed <= 0 || cycleSeconds <= 0 || clock.Controller is null) return;
        var phase = ((elapsed % cycleSeconds) + cycleSeconds) % cycleSeconds;
        clock.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(phase), TimeSeekOrigin.BeginTime);
    }

    private static Color ParseColor(string value, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        try { return ((SolidColorBrush)new BrushConverter().ConvertFromString(value)!).Color; }
        catch { return fallback; }
    }
}
