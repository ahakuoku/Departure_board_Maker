using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class FrameSequenceEngine
{
    public static BoardFrame? GetActiveFrame(BoardScene? scene, TimeSpan currentTime)
    {
        if (scene is null) return null;
        ProjectStore.Normalize(scene);
        if (scene.Frames.Count == 1) return scene.Frames[0];
        var durations = scene.Frames.Select(frame => Math.Clamp(frame.DurationSeconds, 0.2, 3600)).ToArray();
        var cycle = durations.Sum();
        var position = ((currentTime.TotalSeconds % cycle) + cycle) % cycle;
        for (var index = 0; index < scene.Frames.Count; index++)
        {
            if (position < durations[index]) return scene.Frames[index];
            position -= durations[index];
        }
        return scene.Frames[^1];
    }

    public static int GetActiveFrameIndex(BoardScene? scene, TimeSpan currentTime)
    {
        var frame = GetActiveFrame(scene, currentTime);
        return frame is null || scene is null ? -1 : scene.Frames.IndexOf(frame);
    }
}
