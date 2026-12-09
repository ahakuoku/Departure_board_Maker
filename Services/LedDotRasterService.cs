using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

/// <summary>固定内容を論理1px画像へ確定し、動画・スクロールと同じ発光マスクで表示する。</summary>
public static class LedDotRasterService
{
    private const int MaximumRasterDimension = 16384;
    private const int MaximumCachedRasters = 48;
    private static readonly Dictionary<RasterCacheKey, BitmapSource> Cache = [];
    private static readonly Queue<RasterCacheKey> CacheOrder = [];
    private static readonly object CacheLock = new();

    public static Image? Create(BoardProject project, BoardTile tile, FrameworkElement source)
    {
        if (!project.LedModeEnabled || !tile.UseLedEffect) return null;

        source.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = Math.Max(1, (int)Math.Ceiling(
            double.IsNaN(source.Width) ? source.DesiredSize.Width : source.Width));
        var height = Math.Max(1, (int)Math.Ceiling(
            double.IsNaN(source.Height) ? source.DesiredSize.Height : source.Height));
        if (width > MaximumRasterDimension || height > MaximumRasterDimension) return null;
        source.Width = width;
        source.Height = height;
        source.Measure(new Size(width, height));
        source.Arrange(new Rect(0, 0, width, height));
        source.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(source);
        var stride = checked(width * 4);
        var pixels = new byte[checked(stride * height)];
        bitmap.CopyPixels(pixels, stride, 0);
        // 不透明な黒の前面画像も消灯画素として扱い、背面のレンズを残す。
        for (var index = 0; index < pixels.Length; index += 4)
            if (Math.Max(pixels[index], Math.Max(pixels[index + 1], pixels[index + 2])) <=
                pixels[index + 3] * 0.015)
                Array.Clear(pixels, index, 4);

        var key = new RasterCacheKey(width, height, ComputePixelHash(pixels));
        BitmapSource cached;
        lock (CacheLock)
        {
            if (!Cache.TryGetValue(key, out cached!))
            {
                cached = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32,
                    null, pixels, stride);
                cached.Freeze();
                Cache[key] = cached;
                CacheOrder.Enqueue(key);
                while (CacheOrder.Count > MaximumCachedRasters) Cache.Remove(CacheOrder.Dequeue());
            }
        }
        var result = new Image
        {
            Source = cached, Width = width, Height = height, Stretch = Stretch.Fill,
            HorizontalAlignment = source.HorizontalAlignment, VerticalAlignment = source.VerticalAlignment,
            Margin = source.Margin, SnapsToDevicePixels = true, UseLayoutRounding = true,
            IsHitTestVisible = false
        };
        // 色の増幅やRGB成分の飽和を行わず、スクロール・点滅と同じ透明度による
        // レンズ陰影・グローを使う。固定／移動や画像サイズによって色を変えない。
        LedMaskService.ApplyAnimatedSourceMask(project, tile, result);
        return result;
    }

    private static ulong ComputePixelHash(byte[] pixels)
    {
        var hash = 14695981039346656037UL;
        foreach (var value in pixels) { hash ^= value; hash *= 1099511628211UL; }
        return hash;
    }

    private readonly record struct RasterCacheKey(int Width, int Height, ulong PixelHash);
}
