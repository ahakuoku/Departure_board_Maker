using System.Windows.Media;
using System.Windows.Media.Animation;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public static class BlinkTimingService
{
    public static BoardTile ResolveTile(BoardTile tile, EffectiveTileStyle style) =>
        style.BlinkVisibleSeconds.HasValue || style.BlinkHiddenSeconds.HasValue
            ? new BoardTile
            {
                BlinkVisibleSeconds = style.BlinkVisibleSeconds ?? tile.BlinkVisibleSeconds,
                BlinkHiddenSeconds = style.BlinkHiddenSeconds ?? tile.BlinkHiddenSeconds
            }
            : tile;

    public static (double Visible, double Hidden) GetDurations(BoardTile tile, double interval) =>
        (Clamp(tile.BlinkVisibleSeconds ?? interval), Clamp(tile.BlinkHiddenSeconds ?? interval));

    private static double Clamp(double value) => double.IsFinite(value) ? Math.Clamp(value, 0.05, 3600) : 1;

    public static DoubleAnimationUsingKeyFrames CreateOpacity(BoardTile tile, double interval,
        bool discrete, double first = 1, double second = 0)
    {
        var (visible, hidden) = GetDurations(tile, interval);
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromSeconds(visible + hidden), RepeatBehavior = RepeatBehavior.Forever
        };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(first, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(discrete
            ? new DiscreteDoubleKeyFrame(second, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(visible)))
            : new LinearDoubleKeyFrame(second, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(visible))));
        animation.KeyFrames.Add(discrete
            ? new DiscreteDoubleKeyFrame(second, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(visible + hidden)))
            : new LinearDoubleKeyFrame(first, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(visible + hidden))));
        return animation;
    }

    public static ColorAnimationUsingKeyFrames CreateColor(BoardTile tile, double interval,
        bool discrete, Color first, Color second)
    {
        var (visible, hidden) = GetDurations(tile, interval);
        var animation = new ColorAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromSeconds(visible + hidden), RepeatBehavior = RepeatBehavior.Forever
        };
        animation.KeyFrames.Add(new DiscreteColorKeyFrame(first, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(discrete
            ? new DiscreteColorKeyFrame(second, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(visible)))
            : new LinearColorKeyFrame(second, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(visible))));
        animation.KeyFrames.Add(discrete
            ? new DiscreteColorKeyFrame(second, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(visible + hidden)))
            : new LinearColorKeyFrame(first, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(visible + hidden))));
        return animation;
    }

    public static bool HasCustomTiming(BoardTile tile) =>
        tile.BlinkVisibleSeconds.HasValue || tile.BlinkHiddenSeconds.HasValue;
}
