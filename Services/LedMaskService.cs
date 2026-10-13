using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Concurrent;
using System.Windows.Threading;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator.Services;

public static class LedMaskService
{
    private static readonly ConcurrentDictionary<DotBrushKey, DrawingBrush> DotBrushCache = new();
    private static readonly ConcurrentDictionary<LensBrushKey, DrawingBrush> LensBrushCache = new();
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
        bool cacheComposite = true, bool applyMask = true, bool includeGlow = true)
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
        var key = new DotBrushKey(diameter, project.LedAppearance, project.LedDotShape,
            includeGlow ? Math.Clamp(project.LedGlowIntensity, 0, 1) : 0);
        visual.OpacityMask = DotBrushCache.GetOrAdd(key, CreateDotBrush);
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

    /// <summary>消灯中のLEDレンズをセル全面へ敷く。内容レイヤーより背面に置いて使用する。</summary>
    public static FrameworkElement? CreateInactiveDotLayer(BoardProject project, BoardTile tile)
    {
        if (!project.LedModeEnabled || !tile.UseLedEffect ||
            project.LedAppearance == LedAppearanceMode.Simple || project.LedInactiveDotBrightness <= 0)
            return null;
        var key = new LensBrushKey(Math.Clamp(project.LedDotDiameter, 0.1, 1),
            project.LedAppearance, project.LedDotShape,
            Math.Clamp(project.LedInactiveDotBrightness, 0, 0.4));
        return new Border
        {
            Background = LensBrushCache.GetOrAdd(key, CreateLensBrush),
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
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

    internal static Geometry CreateDotGeometry(LedDotShape shape, double diameter,
        double centerX = 0.5, double centerY = 0.5)
    {
        var half = diameter / 2;
        return shape switch
        {
            LedDotShape.RoundedSquare => new RectangleGeometry(
                new Rect(centerX - half, centerY - half, diameter, diameter),
                diameter * 0.22, diameter * 0.22),
            LedDotShape.Oval => new EllipseGeometry(new Point(centerX, centerY), half, half * 0.72),
            _ => new EllipseGeometry(new Point(centerX, centerY), half, half)
        };
    }

    private static DrawingBrush CreateDotBrush(DotBrushKey key)
    {
        var group = new DrawingGroup();
        using (var context = group.Open())
        {
            if (key.Mode != LedAppearanceMode.Simple && key.Glow > 0)
            {
                var glowAlpha = key.Mode == LedAppearanceMode.Realistic
                    ? 0.38 * key.Glow
                    : 0.14 * key.Glow;
                context.DrawEllipse(CreateOpacityGradient(glowAlpha, 0), null,
                    new Point(0.5, 0.5), 0.5, 0.5);
            }
            Brush dotBrush = key.Mode switch
            {
                LedAppearanceMode.Standard => CreateOpacityGradient(1, 0.62),
                LedAppearanceMode.Realistic => CreateOpacityGradient(1, 0.34),
                _ => Brushes.White
            };
            context.DrawGeometry(dotBrush, null,
                CreateDotGeometry(key.Shape, key.Diameter));
        }
        group.Freeze();
        return CreateTiledBrush(group);
    }

    private static DrawingBrush CreateLensBrush(LensBrushKey key)
    {
        var level = (byte)Math.Clamp(Math.Round(key.Brightness * 255), 0, 255);
        var group = new DrawingGroup();
        using (var context = group.Open())
        {
            Brush lens;
            if (key.Mode == LedAppearanceMode.Realistic)
            {
                var center = (byte)Math.Clamp(level * 1.45, 0, 255);
                var edge = (byte)Math.Clamp(level * 0.42, 0, 255);
                lens = CreateColorGradient(Color.FromRgb(center, center, center),
                    Color.FromRgb(edge, edge, edge), 255);
            }
            else
            {
                lens = new SolidColorBrush(Color.FromRgb(level, level, level));
                lens.Freeze();
            }
            context.DrawGeometry(lens, null, CreateDotGeometry(key.Shape, key.Diameter));
            if (key.Mode == LedAppearanceMode.Realistic)
            {
                var highlight = new SolidColorBrush(Color.FromArgb(
                    (byte)Math.Clamp(45 + key.Brightness * 180, 0, 110), 255, 255, 255));
                highlight.Freeze();
                var radius = Math.Max(0.025, key.Diameter * 0.075);
                context.DrawEllipse(highlight, null,
                    new Point(0.5 - key.Diameter * 0.17, 0.5 - key.Diameter * 0.17), radius, radius);
            }
        }
        group.Freeze();
        return CreateTiledBrush(group);
    }

    internal static RadialGradientBrush CreateColorGradient(Color center, Color edge, byte alpha)
    {
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.36, 0.32),
            RadiusX = 0.62,
            RadiusY = 0.62
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, center.R, center.G, center.B), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, center.R, center.G, center.B), 0.42));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, edge.R, edge.G, edge.B), 1));
        brush.Freeze();
        return brush;
    }

    private static RadialGradientBrush CreateOpacityGradient(double centerOpacity, double edgeOpacity)
    {
        var centerAlpha = (byte)Math.Clamp(Math.Round(centerOpacity * 255), 0, 255);
        var edgeAlpha = (byte)Math.Clamp(Math.Round(edgeOpacity * 255), 0, 255);
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5),
            GradientOrigin = new Point(0.36, 0.32),
            RadiusX = 0.62,
            RadiusY = 0.62
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(centerAlpha, 255, 255, 255), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(centerAlpha, 255, 255, 255), 0.42));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(edgeAlpha, 255, 255, 255), 1));
        brush.Freeze();
        return brush;
    }

    private static DrawingBrush CreateTiledBrush(Drawing drawing)
    {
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

    private readonly record struct DotBrushKey(double Diameter, LedAppearanceMode Mode,
        LedDotShape Shape, double Glow);
    private readonly record struct LensBrushKey(double Diameter, LedAppearanceMode Mode,
        LedDotShape Shape, double Brightness);
}
