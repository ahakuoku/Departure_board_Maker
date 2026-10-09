using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class TileAnimationEngine
{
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
