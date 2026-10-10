using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using DepartureBoardSimulator.Models;
using DepartureBoardSimulator.Services;

namespace DepartureBoardSimulator;

public partial class BoardPreviewControl : UserControl
{
    private readonly Dictionary<string, BitmapImage> _imageCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<BoardTile, TileVisual> _tileVisuals = [];
    private BoardProject? _project;
    private BoardScene? _scene;
    private BoardFrame? _frame;
    private int _layoutSignature;

    public BoardPreviewControl() => InitializeComponent();

    public void ShowBoard(BoardProject project, BoardScene? scene, TimeSpan currentTime)
    {
        ProjectStore.Normalize(project);
        var frame = FrameSequenceEngine.GetActiveFrame(scene, currentTime);
        var signature = GetLayoutSignature(project, scene, frame);
        if (!ReferenceEquals(_project, project) || !ReferenceEquals(_scene, scene) || !ReferenceEquals(_frame, frame) || signature != _layoutSignature)
        {
            _project = project;
            _scene = scene;
            _frame = frame;
            _layoutSignature = signature;
            Render(currentTime);
            return;
        }
        UpdateTexts(currentTime);
    }

    private void Render(TimeSpan currentTime)
    {
        PreviewGrid.Children.Clear();
        PreviewGrid.RowDefinitions.Clear();
        PreviewGrid.ColumnDefinitions.Clear();
        _tileVisuals.Clear();
        if (_project is null || _scene is null || _frame is null) return;

        PreviewGrid.Width = _project.ColumnWidths.Take(_project.Columns).Sum();
        PreviewGrid.Height = _project.RowHeights.Take(_project.Rows).Sum();
        for (var row = 0; row < _project.Rows; row++)
            PreviewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_project.RowHeights.ElementAtOrDefault(row) is > 0 and var height ? height : 96) });
        for (var column = 0; column < _project.Columns; column++)
            PreviewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_project.ColumnWidths.ElementAtOrDefault(column) is > 0 and var width ? width : 180) });

        foreach (var tile in _frame.Tiles.Where(tile => tile.Row >= 0 && tile.Row < _project.Rows && tile.Column >= 0 && tile.Column < _project.Columns).OrderBy(tile => tile.Layer))
        {
            var visual = CreateTile(tile, currentTime);
            Grid.SetRow(visual, tile.Row);
            Grid.SetColumn(visual, tile.Column);
            Grid.SetRowSpan(visual, Math.Min(tile.RowSpan, _project.Rows - tile.Row));
            Grid.SetColumnSpan(visual, Math.Min(tile.ColumnSpan, _project.Columns - tile.Column));
            Panel.SetZIndex(visual, tile.Layer);
            PreviewGrid.Children.Add(visual);
        }
    }

    private Border CreateTile(BoardTile tile, TimeSpan currentTime)
    {
        var style = TileStyleResolver.Resolve(tile, _project!, currentTime);
        var border = new Border
        {
            Background = ToBrush(style.BackgroundColor, Brushes.Black),
            ClipToBounds = true
        };
        var layers = new Grid();
        var primary = CreateContentLayer(tile, currentTime, tile.ImagePath, tile.ForegroundImagePath, style, true);
        layers.Children.Add(primary.Root);
        var animationType = style.AnimationOverride ?? tile.AnimationType;
        var animationInterval = style.AnimationOverride is not null
            ? style.AnimationIntervalSeconds
            : TileAnimationEngine.GetIntervalSeconds(tile);
        switch (animationType)
        {
            case TileAnimationType.Marquee when primary.Text is not null:
                StartMarquee(border, primary.Root, primary.Text, TileAnimationEngine.GetScrollSpeed(tile));
                break;
            case TileAnimationType.Blink:
                StartBlink(primary.Root, animationInterval, false);
                break;
            case TileAnimationType.BlinkDiscrete:
                StartBlink(primary.Root, animationInterval, true);
                break;
            case TileAnimationType.Alternate:
                var alternate = CreateLegacyContentLayer(tile.AlternateText, tile.AlternateImagePath, style);
                layers.Children.Add(alternate.Root);
                StartAlternating(primary.Root, alternate.Root, animationInterval);
                break;
        }
        if (LedMaskService.CreateCellOverlay(_project!, tile) is { } ledMask)
        {
            Panel.SetZIndex(ledMask, int.MaxValue);
            layers.Children.Add(ledMask);
        }
        border.Child = layers;
        if (primary.Text is not null) _tileVisuals[tile] = new TileVisual(border, primary.Root, primary.Text, animationType, animationInterval);
        return border;
    }

    private ContentLayer CreateContentLayer(BoardTile tile, TimeSpan currentTime, string? imagePath, string? foregroundImagePath, EffectiveTileStyle style, bool ensureText)
    {
        var root = new Grid();
        if (CreateImage(imagePath) is { } image) root.Children.Add(image);
        TextBlock? block = null;
        if (ensureText || tile.TextRuns.Count > 0)
        {
            block = new TextBlock
            {
                Foreground = ToBrush(style.TextColor, Brushes.Orange),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4)
            };
            PopulateRuns(block, tile, currentTime, style);
            if (tile.AnimationType != TileAnimationType.Marquee)
                root.Children.Add(new Viewbox
                {
                    Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                    Margin = new Thickness(2), Child = block
                });
            else
                root.Children.Add(block);
        }
        if (CreateImage(foregroundImagePath) is { } foreground) root.Children.Add(foreground);
        return new ContentLayer(root, block);
    }

    private ContentLayer CreateLegacyContentLayer(string? text, string? imagePath, EffectiveTileStyle style)
    {
        var root = new Grid();
        if (CreateImage(imagePath) is { } image) root.Children.Add(image);
        var block = new TextBlock
        {
            Text = text ?? "", Foreground = ToBrush(style.TextColor, Brushes.Orange), FontSize = style.FontSize,
            FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4)
        };
        root.Children.Add(block);
        return new ContentLayer(root, block);
    }

    private void PopulateRuns(TextBlock block, BoardTile tile, TimeSpan currentTime, EffectiveTileStyle style)
    {
        ProjectStore.Normalize(tile);
        var values = new List<string>();
        block.Inlines.Clear();
        foreach (var (run, index) in tile.TextRuns.Select((run, index) => (run, index)))
        {
            var value = TileContentResolver.Resolve(run, _project!, currentTime);
            if (run.BreakBefore && block.Inlines.Count > 0)
            {
                block.Inlines.Add(new LineBreak());
                values.Add("\n");
            }
            values.Add(value);
            var lines = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                if (lineIndex > 0) block.Inlines.Add(new LineBreak());
                block.Inlines.Add(new Run(lines[lineIndex])
                {
                    Foreground = ToBrush(index == 0 ? style.TextColor : run.TextColor, Brushes.Orange),
                    FontFamily = new FontFamily(run.FontFamily),
                    FontSize = index == 0 ? Math.Max(6, run.FontSize * style.FontSize / Math.Max(6, tile.FontSize)) : run.FontSize,
                    FontWeight = run.Bold || style.Bold ? FontWeights.Bold : FontWeights.Normal
                });
            }
        }
        block.Tag = string.Concat(values);
    }

    private Image? CreateImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            if (!_imageCache.TryGetValue(path, out var bitmap))
            {
                bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                _imageCache[path] = bitmap;
            }
            var image = new Image { Source = bitmap, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            return image;
        }
        catch { return null; }
    }

    private void UpdateTexts(TimeSpan currentTime)
    {
        if (_project is null || _scene is null || _frame is null) return;
        foreach (var tile in _frame.Tiles)
        {
            if (!_tileVisuals.TryGetValue(tile, out var visual)) continue;
            var value = string.Concat(tile.TextRuns.Select(run => TileContentResolver.Resolve(run, _project, currentTime)));
            var textChanged = !Equals(visual.Text.Tag, value);
            var style = TileStyleResolver.Resolve(tile, _project, currentTime);
            var animationType = style.AnimationOverride ?? tile.AnimationType;
            var animationInterval = style.AnimationOverride is not null ? style.AnimationIntervalSeconds : TileAnimationEngine.GetIntervalSeconds(tile);
            if (visual.AnimationType != animationType || Math.Abs(visual.AnimationIntervalSeconds - animationInterval) > 0.001)
            {
                Render(currentTime);
                return;
            }
            visual.Text.Foreground = ToBrush(style.TextColor, Brushes.Orange);
            visual.Text.FontSize = style.FontSize;
            visual.Text.FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
            visual.Viewport.Background = ToBrush(style.BackgroundColor, Brushes.Black);
            if (textChanged) PopulateRuns(visual.Text, tile, currentTime, style);
            if (textChanged && tile.AnimationType == TileAnimationType.Marquee)
                StartMarquee(visual.Viewport, visual.Root, visual.Text, TileAnimationEngine.GetScrollSpeed(tile));
        }
    }

    private static void StartMarquee(Border viewport, Grid root, TextBlock text, double speed)
    {
        text.HorizontalAlignment = HorizontalAlignment.Left;
        text.VerticalAlignment = VerticalAlignment.Top;
        text.TextAlignment = TextAlignment.Left;
        text.TextWrapping = TextWrapping.NoWrap;
        text.Margin = new Thickness(0);
        Canvas canvas;
        Viewbox textHost;
        if (text.Parent is Viewbox existingHost && existingHost.Parent is Canvas existingCanvas)
        {
            textHost = existingHost;
            canvas = existingCanvas;
        }
        else
        {
            if (text.Parent is Panel parent) parent.Children.Remove(text);
            if (text.Parent is Decorator decorator) decorator.Child = null;
            textHost = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = text };
            canvas = new Canvas();
            canvas.Children.Add(textHost);
            root.Children.Add(canvas);
        }
        var transform = textHost.RenderTransform as TranslateTransform ?? new TranslateTransform();
        textHost.RenderTransform = transform;
        void Configure()
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = 0;
            text.Width = double.NaN;
            text.Height = double.NaN;
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var rawWidth = Math.Max(1, Math.Ceiling(text.DesiredSize.Width) + 4);
            var rawHeight = Math.Max(1, Math.Ceiling(text.DesiredSize.Height) + 2);
            var scale = Math.Min(1, Math.Max(1, viewport.ActualHeight - 2) / rawHeight);
            var width = rawWidth * scale;
            var height = rawHeight * scale;
            textHost.Width = width;
            textHost.Height = height;
            Canvas.SetTop(textHost, Math.Max(0, (viewport.ActualHeight - height) / 2));
            if (width <= viewport.ActualWidth)
            {
                Canvas.SetLeft(textHost, Math.Max(0, (viewport.ActualWidth - width) / 2));
                return;
            }
            Canvas.SetLeft(textHost, 0);
            var distance = viewport.ActualWidth + width + 4;
            transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(viewport.ActualWidth, -width - 4,
                TimeSpan.FromSeconds(distance / speed)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        if (viewport.IsLoaded) Configure();
        else viewport.Loaded += (_, _) => Configure();
    }

    private static void StartBlink(UIElement content, double interval, bool discrete)
    {
        if (!discrete)
        {
            content.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromSeconds(interval / 2))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            return;
        }
        var cycle = TimeSpan.FromSeconds(interval * 2);
        var animation = new DoubleAnimationUsingKeyFrames { Duration = cycle, RepeatBehavior = RepeatBehavior.Forever };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(interval))));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(cycle)));
        content.BeginAnimation(OpacityProperty, animation);
    }

    private static void StartAlternating(UIElement first, UIElement second, double interval)
    {
        var cycle = TimeSpan.FromSeconds(interval * 2);
        var change = TimeSpan.FromSeconds(interval);
        var firstAnimation = new DoubleAnimationUsingKeyFrames { Duration = cycle, RepeatBehavior = RepeatBehavior.Forever };
        firstAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        firstAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(change)));
        firstAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(cycle)));
        var secondAnimation = new DoubleAnimationUsingKeyFrames { Duration = cycle, RepeatBehavior = RepeatBehavior.Forever };
        secondAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        secondAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(change)));
        secondAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(cycle)));
        first.BeginAnimation(OpacityProperty, firstAnimation);
        second.BeginAnimation(OpacityProperty, secondAnimation);
    }

    private static Brush ToBrush(string value, Brush fallback)
    {
        try { return (Brush)new BrushConverter().ConvertFromString(value)!; }
        catch { return fallback; }
    }

    private static int GetLayoutSignature(BoardProject project, BoardScene? scene, BoardFrame? frame)
    {
        var hash = new HashCode();
        hash.Add(scene?.Id);
        hash.Add(frame?.Id);
        hash.Add(project.Rows);
        hash.Add(project.Columns);
        foreach (var value in project.RowHeights) hash.Add(value);
        foreach (var value in project.ColumnWidths) hash.Add(value);
        hash.Add(project.LedModeEnabled); hash.Add(project.LedScale); hash.Add(project.LedDotDiameter);
        foreach (var tile in frame?.Tiles ?? [])
        {
            hash.Add(tile.Row); hash.Add(tile.Column); hash.Add(tile.RowSpan); hash.Add(tile.ColumnSpan); hash.Add(tile.Layer); hash.Add(tile.UseLedEffect);
            hash.Add(tile.ImagePath); hash.Add(tile.ForegroundImagePath); hash.Add(tile.Text); hash.Add(tile.ContentSource); hash.Add(tile.DepartureOffset);
            hash.Add(tile.Prefix); hash.Add(tile.Suffix); hash.Add(tile.FontSize); hash.Add(tile.TextColor); hash.Add(tile.BackgroundColor);
            hash.Add(tile.AnimationType); hash.Add(tile.AnimationIntervalSeconds); hash.Add(tile.ScrollSpeed);
            hash.Add(tile.AlternateText); hash.Add(tile.AlternateImagePath);
            foreach (var run in tile.TextRuns)
            {
                hash.Add(run.Id); hash.Add(run.Name); hash.Add(run.Text); hash.Add(run.UseCustomText); hash.Add(run.BreakBefore);
                hash.Add(run.ContentSource); hash.Add(run.DepartureOffset);
                hash.Add(run.Prefix); hash.Add(run.Suffix); hash.Add(run.FontFamily); hash.Add(run.FontSize); hash.Add(run.TextColor); hash.Add(run.Bold);
            }
        }
        return hash.ToHashCode();
    }

    private sealed record ContentLayer(Grid Root, TextBlock? Text);
    private sealed record TileVisual(Border Viewport, Grid Root, TextBlock Text, TileAnimationType AnimationType, double AnimationIntervalSeconds);
}
