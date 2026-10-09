using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public sealed class SimulationClock
{
    private DateTime _lastRealTick;

    public SimulationClock(DateTime? initial = null, DateTime? realNowUtc = null)
    {
        Current = initial ?? DateTime.Now;
        _lastRealTick = realNowUtc ?? DateTime.UtcNow;
    }

    public DateTime Current { get; private set; }
    public bool IsRunning { get; private set; } = true;
    public double SpeedMultiplier { get; private set; } = 1;
    public event EventHandler? Changed;

    public void Tick() => Tick(DateTime.UtcNow);

    public void Tick(DateTime realNowUtc)
    {
        var elapsed = realNowUtc - _lastRealTick;
        _lastRealTick = realNowUtc;
        if (!IsRunning || elapsed < TimeSpan.Zero) return;
        Current = Current.AddTicks((long)(elapsed.Ticks * SpeedMultiplier));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Set(DateTime time)
    {
        Current = time;
        _lastRealTick = DateTime.UtcNow;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetTime(TimeSpan timeOfDay) => Set(Current.Date + timeOfDay);

    public void Step(TimeSpan amount)
    {
        Current = Current.Add(amount);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void UseSystemTime() => Set(DateTime.Now);

    public void SetSpeed(double multiplier, DateTime? realNowUtc = null)
    {
        if (multiplier <= 0 || double.IsNaN(multiplier) || double.IsInfinity(multiplier))
            throw new ArgumentOutOfRangeException(nameof(multiplier));
        Tick(realNowUtc ?? DateTime.UtcNow);
        SpeedMultiplier = multiplier;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Toggle()
    {
        IsRunning = !IsRunning;
        _lastRealTick = DateTime.UtcNow;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public BoardScene? GetActiveScene(BoardProject project) => SceneRuleEngine.GetActiveScene(project, Current.TimeOfDay);
}
