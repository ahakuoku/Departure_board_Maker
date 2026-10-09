using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public sealed class SimulationClock
{
    public DateTime Current { get; private set; } = DateTime.Now;
    public bool IsRunning { get; private set; } = true;
    public event EventHandler? Changed;
    public void Tick() { if (IsRunning) { Current = DateTime.Now; Changed?.Invoke(this, EventArgs.Empty); } }
    public void Set(DateTime time) { Current = time; Changed?.Invoke(this, EventArgs.Empty); }
    public void Toggle() => IsRunning = !IsRunning;
    public BoardScene? GetActiveScene(BoardProject project) => project.Rules
        .Where(rule => IsWithin(Current.TimeOfDay, rule.Start, rule.End))
        .Select(rule => project.Scenes.FirstOrDefault(scene => scene.Id == rule.SceneId))
        .FirstOrDefault(scene => scene is not null);
    private static bool IsWithin(TimeSpan current, TimeOnly start, TimeOnly end) =>
        start <= end ? current >= start.ToTimeSpan() && current < end.ToTimeSpan()
                     : current >= start.ToTimeSpan() || current < end.ToTimeSpan();
}
