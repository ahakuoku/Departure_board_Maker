using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

public static class TileAnimationEngine
{
    public static double GetElapsedSeconds(BoardTile tile, BoardFrame frame, BoardProject project,
        TimeSpan simulationTime, TimeSpan displayControlTime, EffectiveTileStyle? style = null) =>
        DeparturePhaseAnimationService.GetElapsedSeconds(tile, project, simulationTime, displayControlTime) ??
        (style is not null &&
         (style.AnimationOverride ?? tile.AnimationType) is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete &&
         style.BlinkPresentation is { } states && BlinkStateAnimationService.HasCustomStates(states)
            ? displayControlTime.TotalSeconds
            : GetFrameElapsedSeconds(tile, frame, displayControlTime));

    public static double GetFrameElapsedSeconds(BoardTile tile, BoardFrame frame, TimeSpan displayControlTime) =>
        tile.ContinueAnimationAcrossFrames ? displayControlTime.TotalSeconds :
            FrameSequenceEngine.GetFrameAnimationElapsedSeconds(frame, displayControlTime);

    public static bool UsesMarquee(BoardTile tile, TileAnimationType effectiveAnimation) =>
        effectiveAnimation == TileAnimationType.Marquee ||
        tile.AnimationType == TileAnimationType.Marquee &&
        effectiveAnimation is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete;

    public static double GetIntervalSeconds(BoardTile tile) => Math.Clamp(tile.AnimationIntervalSeconds, 0.2, 3600);

    public static double GetScrollSpeed(BoardTile tile) => Math.Clamp(tile.ScrollSpeed, 5, 2000);

    public static bool IsAlternateFrame(BoardTile tile, TimeSpan elapsed)
    {
        var interval = GetIntervalSeconds(tile);
        var cycle = interval * 2;
        var position = elapsed.TotalSeconds % cycle;
        if (position < 0) position += cycle;
        return position >= interval;
    }

    public static bool IsDiscreteBlinkVisible(BoardTile tile, TimeSpan elapsed) => !IsAlternateFrame(tile, elapsed);
}
