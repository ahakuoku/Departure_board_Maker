using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Concurrent;
using System.Windows.Threading;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class LedMaskService
{
    private static readonly ConcurrentDictionary<double, DrawingBrush> DotBrushCache = new();
    public static void ApplySourcePixelRasterization(BoardProject project, BoardTile tile, FrameworkElement visual)
    {
        if (!project.LedModeEnabled || !tile.UseLedEffect)
        {
            visual.CacheMode = null;
            return;
        }

        visual.Width = double.NaN;
        visual.Height = double.NaN;
        visual.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // キャッシュ1pxと論理1pxの幅を一致させる。端数幅のままキャッシュすると右端ほど位相がずれる。
        visual.Width = Math.Max(1, Math.Ceiling(visual.DesiredSize.Width));
        visual.Height = Math.Max(1, Math.Ceiling(visual.DesiredSize.Height));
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

    public static void ApplyCellMask(BoardProject project, BoardTile tile, FrameworkElement visual,
        bool cacheComposite = true, bool applyMask = true)
    {
        if (!project.LedModeEnabled || !tile.UseLedEffect)
        {
            visual.OpacityMask = null;
            visual.CacheMode = null;
            return;
        }
        if (!applyMask)
        {
            visual.OpacityMask = null;
            visual.CacheMode = null;
            visual.SnapsToDevicePixels = true;
            visual.UseLayoutRounding = true;
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
            RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
            return;
        }
        var diameter = Math.Clamp(project.LedDotDiameter, 0.1, 1);
        visual.OpacityMask = DotBrushCache.GetOrAdd(diameter, CreateDotBrush);
        // 文字／画像とドットマスクを同じ等倍キャッシュへ合成してから拡大する。
        // 親Viewboxが非整数倍率でも、両者が別々に再サンプリングされないため位相はずれない。
        visual.CacheMode = cacheComposite
            ? new BitmapCache
            {
                RenderAtScale = 1,
                EnableClearType = false,
                SnapsToDevicePixels = true
            }
            : null;
        visual.SnapsToDevicePixels = true;
        visual.UseLayoutRounding = true;
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
    }

    public static void ApplyAnimatedSourceMask(BoardProject project, BoardTile tile,
        FrameworkElement visual)
    {
        // 文字は生成時に等倍ラスタライズ済み。ここでは画像のレイアウト寸法を変えず、
        // マスク込みの描画結果だけを一度キャッシュして移動できる状態にする。
        ApplyCellMask(project, tile, visual);
    }

    /// <summary>
    /// 中央／右揃えで生じる0.5px単位の配置を、セル内の論理整数pxへ補正する。
    /// 文字幅だけでなく表示原点も揃えないと、LEDマスクとの位相が1pxずれて見える。
    /// </summary>
    public static void SnapContentOrigin(BoardProject project, BoardTile tile,
        FrameworkElement visual, UIElement ancestor)
    {
        if (!project.LedModeEnabled || !tile.UseLedEffect) return;

        void Snap()
        {
            if (!visual.IsArrangeValid || !ancestor.IsAncestorOf(visual)) return;
            // 再解決前の補正値を含めず、現在のレイアウト座標から毎回計算し直す。
            visual.RenderTransform = null;
            var origin = visual.TranslatePoint(new Point(0, 0), ancestor);
            var snappedX = Math.Round(origin.X, MidpointRounding.AwayFromZero);
            var snappedY = Math.Round(origin.Y, MidpointRounding.AwayFromZero);
            var offsetX = snappedX - origin.X;
            var offsetY = snappedY - origin.Y;
            if (Math.Abs(offsetX) < 0.001 && Math.Abs(offsetY) < 0.001)
            {
                visual.RenderTransform = null;
                return;
            }
            visual.RenderTransform = new TranslateTransform(offsetX, offsetY);
        }

        if (visual.IsArrangeValid && ancestor.IsAncestorOf(visual)) Snap();
        else if (!visual.IsLoaded) visual.Loaded += (_, _) => Snap();
        else visual.Dispatcher.BeginInvoke(Snap, DispatcherPriority.Loaded);
    }

    private static DrawingBrush CreateDotBrush(double diameter)
    {
        // 内容そのものを円形ドットで抜く。同一ビジュアル内で合成するため、別レイヤーとの位相差が生じない。
        var dot = new EllipseGeometry(new Point(0.5, 0.5), diameter / 2, diameter / 2);
        dot.Freeze();
        var drawing = new GeometryDrawing(Brushes.White, null, dot);
        drawing.Freeze();
        var brush = new DrawingBrush(drawing)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 1, 1),
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 1, 1),
            Stretch = Stretch.Fill,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top
        };
        brush.Freeze();
        return brush;
    }
}
