using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class LedMaskService
{
    public static void ApplySourcePixelRasterization(BoardProject project, BoardTile tile, FrameworkElement visual)
    {
        if (!project.LedModeEnabled || !tile.UseLedEffect)
        {
            visual.CacheMode = null;
            return;
        }

        // 拡大前のWPF描画を等倍で確定し、ボード全体のLED倍率で拡大する。
        visual.CacheMode = new BitmapCache
        {
            RenderAtScale = 1,
            EnableClearType = false,
            SnapsToDevicePixels = true
        };
        visual.SnapsToDevicePixels = true;
        visual.UseLayoutRounding = true;
        // LED化する前の1pxに中間色を作らず、添付例のように文字輪郭を画素単位で確定する。
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Aliased);
        TextOptions.SetTextFormattingMode(visual, TextFormattingMode.Display);
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
    }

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
            // ボード全体がLED倍率で拡大されるため、拡大前の1pxごとに1ドットを置く。
            Viewport = new Rect(0, 0, 1, 1),
            Stretch = Stretch.Fill
        };
        brush.Freeze();
        var overlay = new Rectangle
        {
            Fill = brush,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        // ボード拡大後もドット境界を補間しない。
        RenderOptions.SetBitmapScalingMode(overlay, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(overlay, EdgeMode.Aliased);
        return overlay;
    }
}
