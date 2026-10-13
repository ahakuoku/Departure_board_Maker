using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;
using Svg.Skia;

namespace DepartureBoardSimulator.Services;

public static class ImageAssetService
{
    private static readonly ConcurrentDictionary<string, ImageSource> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Load(string? path, double logicalWidth, double logicalHeight,
        bool preserveAspect = false)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var fullPath = Path.GetFullPath(path);
            var stamp = File.GetLastWriteTimeUtc(fullPath).Ticks;
            var width = Math.Max(0, (int)Math.Ceiling(logicalWidth));
            var height = Math.Max(0, (int)Math.Ceiling(logicalHeight));
            var key = $"{fullPath}|{stamp}|{width}x{height}|{preserveAspect}";
            return Cache.GetOrAdd(key, _ => Path.GetExtension(fullPath)
                .Equals(".svg", StringComparison.OrdinalIgnoreCase)
                    ? LoadSvg(fullPath, width, height, preserveAspect)
                    : LoadBitmap(fullPath));
        }
        catch
        {
            return null;
        }
    }

    private static BitmapImage LoadBitmap(string path)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(path, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapImage LoadSvg(string path, int requestedWidth, int requestedHeight,
        bool preserveAspect)
    {
        using var svg = new SKSvg();
        var picture = svg.Load(path) ?? throw new InvalidDataException("SVGを読み込めません。");
        var bounds = picture.CullRect;
        var sourceWidth = Math.Max(1, bounds.Width);
        var sourceHeight = Math.Max(1, bounds.Height);
        var width = requestedWidth;
        var height = requestedHeight;
        if (preserveAspect)
        {
            if (height > 0) width = Math.Max(1, (int)Math.Round(height * sourceWidth / sourceHeight));
            else if (width > 0) height = Math.Max(1, (int)Math.Round(width * sourceHeight / sourceWidth));
        }
        if (width <= 0) width = Math.Max(1, (int)Math.Ceiling(sourceWidth));
        if (height <= 0) height = Math.Max(1, (int)Math.Ceiling(sourceHeight));

        using var surface = SKSurface.Create(new SKImageInfo(width, height,
            SKColorType.Bgra8888, SKAlphaType.Premul));
        if (surface is null) throw new InvalidOperationException("SVGの描画面を作成できません。");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(width / sourceWidth, height / sourceHeight);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawPicture(picture);
        canvas.Flush();
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(data.ToArray());
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

}
