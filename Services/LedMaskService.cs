using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class LedMaskService
{
    public static Rectangle? CreateCellOverlay(BoardProject project, BoardTile tile)
    {
        if (!project.LedModeEnabled || !tile.UseLedEffect) return null;
        var scale = Math.Clamp(project.LedScale, 2, 16);
        var diameter = Math.Clamp(project.LedDotDiameter, 0.1, 1);
        var stride = scale * 4;
        var pixels = new byte[stride * scale];
        var radius = scale * diameter / 2;
        var center = (scale - 1) / 2.0;
        for (var y = 0; y < scale; y++)
        for (var x = 0; x < scale; x++)
        {
            var outside = Math.Pow(x - center, 2) + Math.Pow(y - center, 2) > radius * radius;
            var offset = y * stride + x * 4;
            pixels[offset + 3] = outside ? (byte)255 : (byte)0;
        }
        var bitmap = BitmapSource.Create(scale, scale, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        var brush = new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 1, 1),
            Stretch = Stretch.Fill
        };
        brush.Freeze();
        return new Rectangle
        {
            Fill = brush,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true
        };
    }
}
