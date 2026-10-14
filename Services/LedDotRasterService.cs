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
            Math.Clamp(project.LedDotDiameter, 0.1, 1), project.LedAppearance,
            project.LedDotShape, Math.Clamp(project.LedGlowIntensity, 0, 1));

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
        double diameter, LedAppearanceMode mode, LedDotShape shape, double glowIntensity)
    {
        var group = new DrawingGroup
        {
            ClipGeometry = new RectangleGeometry(new Rect(0, 0, width, height))
        };
        var brushes = new Dictionary<uint, Brush>();
        var glowBrushes = new Dictionary<uint, Brush>();
        var highlightBrushes = new Dictionary<uint, SolidColorBrush>();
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
                    var intensity = Math.Max(red, Math.Max(green, blue)) / 255d;
                    // 前面画像の不透明な黒背景は点灯LEDではない。反射ハイライトも加えない。
                    if (intensity <= 0.015) continue;
                    var key = ((uint)alpha << 24) | ((uint)red << 16) | ((uint)green << 8) | blue;
                    var sourceColor = Color.FromArgb(alpha, red, green, blue);
                    if (!brushes.TryGetValue(key, out var brush))
                    {
                        if (mode == LedAppearanceMode.Simple)
                        {
                            var solid = new SolidColorBrush(sourceColor);
                            solid.Freeze();
                            brush = solid;
                        }
                        else
                        {
                            // 白を混ぜると、3色LEDの赤・緑・橙へ本来存在しない色成分が加わり、
                            // 固定表示だけがスクロール表示より白っぽくなる。RGB比を維持した
                            // 明暗だけでレンズの立体感を作る。
                            var centerScale = 1 +
                                (mode == LedAppearanceMode.Realistic ? 0.42 : 0.2) * intensity;
                            var edgeScale = mode == LedAppearanceMode.Realistic ? 0.5 : 0.72;
                            brush = LedMaskService.CreateColorGradient(
                                ScaleRgb(sourceColor, centerScale),
                                ScaleRgb(sourceColor, edgeScale), alpha);
                        }
                        brushes[key] = brush;
                    }
                    if (mode != LedAppearanceMode.Simple && glowIntensity > 0)
                    {
                        if (!glowBrushes.TryGetValue(key, out var glowBrush))
                        {
                            var glowAlpha = (byte)Math.Clamp(alpha * glowIntensity *
                                (mode == LedAppearanceMode.Realistic ? 0.55 : 0.2) * intensity, 0, 255);
                            var gradient = new RadialGradientBrush
                            {
                                Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5),
                                RadiusX = 0.5, RadiusY = 0.5
                            };
                            gradient.GradientStops.Add(new GradientStop(
                                Color.FromArgb(glowAlpha, red, green, blue), 0));
                            gradient.GradientStops.Add(new GradientStop(
                                Color.FromArgb((byte)(glowAlpha / 3), red, green, blue), 0.55));
                            gradient.GradientStops.Add(new GradientStop(
                                Color.FromArgb(0, red, green, blue), 1));
                            gradient.Freeze();
                            glowBrush = gradient;
                            glowBrushes[key] = glowBrush;
                        }
                        var glowRadius = Math.Min(0.72, radius +
                            (mode == LedAppearanceMode.Realistic ? 0.2 : 0.1));
                        context.DrawEllipse(glowBrush, null,
                            new Point(x + 0.5, y + 0.5), glowRadius, glowRadius);
                    }
                    context.DrawGeometry(brush, null,
                        LedMaskService.CreateDotGeometry(shape, diameter, x + 0.5, y + 0.5));
                    if (mode == LedAppearanceMode.Realistic)
                    {
                        if (!highlightBrushes.TryGetValue(key, out var highlight))
                        {
                            // 反射点も白ではなく同色の高輝度発光として描き、色相を崩さない。
                            var highlightColor = ScaleRgb(sourceColor, 1 + 0.65 * intensity);
                            highlight = new SolidColorBrush(Color.FromArgb(
                                (byte)Math.Clamp(alpha * 0.36 * intensity, 0, 255),
                                highlightColor.R, highlightColor.G, highlightColor.B));
                            highlight.Freeze();
                            highlightBrushes[key] = highlight;
                        }
                        var highlightRadius = Math.Max(0.025, diameter * 0.07);
                        context.DrawEllipse(highlight, null,
                            new Point(x + 0.5 - diameter * 0.17, y + 0.5 - diameter * 0.17),
                            highlightRadius, highlightRadius);
                    }
                }
            }
        }
        group.Freeze();
        return group;
    }

    private static byte Unpremultiply(byte value, byte alpha) => alpha == 255
        ? value
        : (byte)Math.Clamp((value * 255 + alpha / 2) / alpha, 0, 255);

    private static Color ScaleRgb(Color source, double scale) => Color.FromArgb(source.A,
        (byte)Math.Clamp(Math.Round(source.R * scale), 0, 255),
        (byte)Math.Clamp(Math.Round(source.G * scale), 0, 255),
        (byte)Math.Clamp(Math.Round(source.B * scale), 0, 255));
}
