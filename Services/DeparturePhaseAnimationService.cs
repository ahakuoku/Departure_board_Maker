using System.Runtime.CompilerServices;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

/// <summary>表示フレームから独立した、列車・運行フェーズごとの表示制御時計。</summary>
public static class DeparturePhaseAnimationService
{
    private static readonly ConditionalWeakTable<BoardProject, Dictionary<Departure, PhaseClock>> Clocks = new();

    // 一度表示した列車だけを追跡する。全列車を毎Tick走査しない。
    public static void Update(BoardProject project, TimeSpan simulationTime)
    {
        if (!Clocks.TryGetValue(project, out var clocks)) return;
        lock (clocks)
        {
            foreach (var (departure, clock) in clocks.ToList())
                if (!ReferenceEquals(DeparturePhaseEngine.GetActivePhase(project, departure, simulationTime), clock.Phase))
                    clocks.Remove(departure);
        }
    }

    public static double? GetElapsedSeconds(BoardTile tile, BoardProject project,
        TimeSpan simulationTime, TimeSpan displayControlTime)
    {
        var departure = TileStyleResolver.GetDeparture(tile, project, simulationTime);
        if (departure is null) return null;
        var phase = DeparturePhaseEngine.GetActivePhase(project, departure, simulationTime);
        if (phase is null || phase.AnimationType is not (TileAnimationType.Blink or TileAnimationType.BlinkDiscrete))
            return null;
        return GetElapsedSeconds(project, departure, phase, displayControlTime);
    }

    internal static double GetElapsedSeconds(BoardProject project, Departure departure,
        DeparturePhaseRule phase, TimeSpan displayControlTime)
    {
        var clocks = Clocks.GetOrCreateValue(project);
        lock (clocks)
        {
            if (!clocks.TryGetValue(departure, out var clock) || !ReferenceEquals(clock.Phase, phase))
            {
                clock = new PhaseClock(phase, displayControlTime.TotalSeconds);
                clocks[departure] = clock;
            }
            // 表示制御時計は日付を含まないTimeSpanでも渡されるので、深夜の折り返しに対応する。
            var daySeconds = TimeSpan.FromDays(1).TotalSeconds;
            var elapsed = (displayControlTime.TotalSeconds - clock.StartSeconds) % daySeconds;
            return elapsed < 0 ? elapsed + daySeconds : elapsed;
        }
    }

    internal static object? GetSession(BoardProject project, EffectiveTileStyle style)
    {
        if (style.AnimationOverride is not (TileAnimationType.Blink or TileAnimationType.BlinkDiscrete) ||
            style.AnimationDeparture is not { } departure || !Clocks.TryGetValue(project, out var clocks))
            return null;
        lock (clocks)
            return clocks.TryGetValue(departure, out var clock) ? clock : null;
    }

    private sealed class PhaseClock(DeparturePhaseRule phase, double startSeconds)
    {
        public DeparturePhaseRule Phase { get; } = phase;
        public double StartSeconds { get; } = startSeconds;
    }
}
