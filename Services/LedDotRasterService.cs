using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

/// <summary>
/// LED対象の内容を、論理1pxごとの色を保ったドット描画へ確定する。
/// 文字と反復マスクを別々に拡大するとカーニングやViewboxの倍率によって位相がずれるため、
/// 先に等倍でラスタライズし、その各画素から直接ドットを作る。
/// </summary>
public static class LedDotRasterService
{
    private const int MaximumRasterDimension = 16384;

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
        bitmap.Freeze();

        var stride = checked(width * 4);
        var pixels = new byte[checked(stride * height)];
        bitmap.CopyPixels(pixels, stride, 0);
        var drawing = BuildDotDrawing(pixels, width, height, stride,
            Math.Clamp(project.LedDotDiameter, 0.1, 1));

        var result = new Image
        {
            Source = new DrawingImage(drawing),
            Width = width,
            Height = height,
            Stretch = Stretch.Fill,
            HorizontalAlignment = source.HorizontalAlignment,
            VerticalAlignment = source.VerticalAlignment,
            Margin = source.Margin,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(result, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(result, EdgeMode.Aliased);
        return result;
    }

    private static DrawingGroup BuildDotDrawing(byte[] pixels, int width, int height, int stride,
        double diameter)
    {
        var group = new DrawingGroup
        {
            ClipGeometry = new RectangleGeometry(new Rect(0, 0, width, height))
        };
        var brushes = new Dictionary<uint, SolidColorBrush>();
        using (var context = group.Open())
        {
            // DrawingImageの論理寸法を、透明な余白を含めて元画像と完全に一致させる。
            context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
            var radius = diameter / 2;
            for (var y = 0; y < height; y++)
            {
                var row = y * stride;
                for (var x = 0; x < width; x++)
                {
                    var index = row + x * 4;
                    var alpha = pixels[index + 3];
                    if (alpha == 0) continue;

                    var blue = Unpremultiply(pixels[index], alpha);
                    var green = Unpremultiply(pixels[index + 1], alpha);
                    var red = Unpremultiply(pixels[index + 2], alpha);
                    var key = ((uint)alpha << 24) | ((uint)red << 16) | ((uint)green << 8) | blue;
                    if (!brushes.TryGetValue(key, out var brush))
                    {
                        brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
                        brush.Freeze();
                        brushes[key] = brush;
                    }
                    context.DrawEllipse(brush, null, new Point(x + 0.5, y + 0.5), radius, radius);
                }
            }
        }
        group.Freeze();
        return group;
    }

    private static byte Unpremultiply(byte value, byte alpha) => alpha == 255
        ? value
        : (byte)Math.Clamp((value * 255 + alpha / 2) / alpha, 0, 255);
}
