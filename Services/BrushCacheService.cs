using System.Collections.Concurrent;
using System.Windows.Media;

namespace DepartureBoardSimulator.Services;

/// <summary>同じ色のFreezableを再利用し、定期更新時の割り当てと描画負荷を抑える。</summary>
public static class BrushCacheService
{
    private static readonly ConcurrentDictionary<string, Brush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Brush Get(string value, Brush fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        try
        {
            return Cache.GetOrAdd(value, static text =>
            {
                var brush = (Brush)new BrushConverter().ConvertFromString(text)!;
                if (brush.CanFreeze) brush.Freeze();
                return brush;
            });
        }
        catch { return fallback; }
    }
}
