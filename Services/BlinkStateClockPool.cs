using System.Windows.Media;
using System.Windows.Media.Animation;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

/// <summary>表示フレームを差し替えても、状態別表示を同じWPFアニメーション時計へ接続する。</summary>
internal sealed class BlinkStateClockPool
{
    private readonly Dictionary<Timing, Cycle> _cycles = [];

    public Cycle GetCycle(BoardTile tile, double interval, bool discrete, double elapsedSeconds,
        object? phaseSession)
    {
        var timing = new Timing(interval, discrete, tile.BlinkVisibleSeconds, tile.BlinkHiddenSeconds, phaseSession);
        if (_cycles.TryGetValue(timing, out var cycle)) return cycle;
        if (_cycles.Count >= 128)
            _cycles.Remove(_cycles.Keys.First());
        cycle = new Cycle(tile, interval, discrete, elapsedSeconds);
        _cycles.Add(timing, cycle);
        return cycle;
    }

    private sealed record Timing(double Interval, bool Discrete, double? Visible, double? Hidden, object? PhaseSession);

    internal sealed class Cycle(BoardTile tile, double interval, bool discrete, double elapsedSeconds)
    {
        private AnimationClock? _reference;
        private readonly Dictionary<(double First, double Second), AnimationClock> _opacity = [];
        private readonly Dictionary<(Color First, Color Second), AnimationClock> _colors = [];
        private readonly double _interval = discrete || BlinkTimingService.HasCustomTiming(tile) ? interval : interval / 2;

        public AnimationClock Opacity(double first, double second)
        {
            var key = (first, second);
            if (!_opacity.TryGetValue(key, out var clock))
                _opacity[key] = clock = Create(BlinkTimingService.CreateOpacity(tile, _interval, discrete, first, second));
            return clock;
        }

        public AnimationClock Color(Color first, Color second)
        {
            var key = (first, second);
            if (!_colors.TryGetValue(key, out var clock))
            {
                if (_colors.Count >= 64) _colors.Remove(_colors.Keys.First());
                _colors[key] = clock = Create(BlinkTimingService.CreateColor(tile, _interval, discrete, first, second));
            }
            return clock;
        }

        private AnimationClock Create(AnimationTimeline animation)
        {
            var length = animation.Duration.TimeSpan.TotalSeconds;
            var elapsed = _reference?.CurrentTime?.TotalSeconds ?? elapsedSeconds;
            var phase = ((elapsed % length) + length) % length;
            var clock = (AnimationClock)animation.CreateClock(true);
            clock.Controller!.SeekAlignedToLastTick(TimeSpan.FromSeconds(phase), TimeSeekOrigin.BeginTime);
            _reference ??= clock;
            return clock;
        }
    }
}
