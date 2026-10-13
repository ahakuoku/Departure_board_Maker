using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Documents;
using DepartureBoardSimulator.Models;
using DepartureBoardSimulator.Services;

namespace DepartureBoardSimulator;

public partial class BoardPreviewControl : UserControl
{
    private readonly Dictionary<BoardTile, TileVisual> _tileVisuals = [];
    private BoardProject? _project;
    private BoardScene? _scene;
    private string _frameSignature = "";
    private int _layoutSignature;
    private long _lastContentUpdateSecond = long.MinValue;

    public BoardPreviewControl() => InitializeComponent();

    public void ShowBoard(BoardProject project, BoardScene? scene, TimeSpan currentTime,
        bool checkLayout = true)
        => ShowBoard(project, scene, currentTime, currentTime, checkLayout);

    public void ShowBoard(BoardProject project, BoardScene? scene, TimeSpan simulationTime,
        TimeSpan displayControlTime, bool checkLayout = true)
    {
        var projectChanged = !ReferenceEquals(_project, project);
        // タイマー更新では同じプロジェクトを再正規化しない。編集直後の明示更新時だけ整合性を確認する。
        if (projectChanged || checkLayout) ProjectStore.Normalize(project);
        var frameSignature = FrameSequenceEngine.GetSelectionSignature(
            scene, project, simulationTime, displayControlTime);
        var signature = projectChanged || checkLayout
            ? GetLayoutSignature(project, scene, simulationTime, displayControlTime)
            : _layoutSignature;
        if (projectChanged || !ReferenceEquals(_scene, scene) || _frameSignature != frameSignature ||
            signature != _layoutSignature)
        {
            _project = project;
            _scene = scene;
            _frameSignature = frameSignature;
            _layoutSignature = signature;
            Render(simulationTime, displayControlTime);
            return;
        }
        var contentUpdateSecond = (long)Math.Floor(simulationTime.TotalSeconds);
        if (!checkLayout && contentUpdateSecond == _lastContentUpdateSecond) return;
        _lastContentUpdateSecond = contentUpdateSecond;
        UpdateTexts(simulationTime, displayControlTime);
    }

    private void Render(TimeSpan simulationTime, TimeSpan displayControlTime)
    {
        _lastContentUpdateSecond = (long)Math.Floor(simulationTime.TotalSeconds);
        PreviewGrid.Children.Clear();
        PreviewGrid.RowDefinitions.Clear();
        PreviewGrid.ColumnDefinitions.Clear();
        _tileVisuals.Clear();
        if (_project is null || _scene is null) return;

        PreviewGrid.Width = _project.ColumnWidths.Take(_project.Columns).Sum();
        PreviewGrid.Height = _project.RowHeights.Take(_project.Rows).Sum();
        for (var row = 0; row < _project.Rows; row++)
            PreviewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_project.RowHeights.ElementAtOrDefault(row) is > 0 and var height ? height : 96) });
        for (var column = 0; column < _project.Columns; column++)
            PreviewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_project.ColumnWidths.ElementAtOrDefault(column) is > 0 and var width ? width : 180) });

        var activeTiles = FrameSequenceEngine.GetActiveTiles(
                _scene, _project, simulationTime, displayControlTime)
            .Where(item => item.LayoutRow >= 0 && item.LayoutRow < _project.Rows &&
                           item.Tile.Column >= 0 && item.Tile.Column < _project.Columns)
            .OrderBy(item => item.Tile.Layer).ToList();
        var backgrounds = new Dictionary<BoardTile, Border>();
        foreach (var item in activeTiles)
        {
            var tile = item.Tile;
            var background = CreateTileBackground(tile, simulationTime, item.LayoutRow);
            backgrounds[tile] = background;
            PlaceTile(background, tile, item.LayoutRow);
            Panel.SetZIndex(background, tile.Layer);
            PreviewGrid.Children.Add(background);
        }
        foreach (var item in activeTiles)
        {
            var tile = item.Tile;
            var visual = CreateTile(tile, simulationTime, displayControlTime,
                backgrounds[tile], item.Frame, item.LayoutRow);
            PlaceTile(visual, tile, item.LayoutRow);
            Panel.SetZIndex(visual, 10000 + tile.Layer);
            PreviewGrid.Children.Add(visual);
        }
    }

    private void PlaceTile(UIElement visual, BoardTile tile, int displayRow)
    {
        Grid.SetRow(visual, displayRow);
        Grid.SetColumn(visual, tile.Column);
        Grid.SetRowSpan(visual, Math.Min(tile.RowSpan, _project!.Rows - displayRow));
        Grid.SetColumnSpan(visual, Math.Min(tile.ColumnSpan, _project.Columns - tile.Column));
    }

    private Border CreateTileBackground(BoardTile tile, TimeSpan currentTime, int displayRow)
    {
        var style = TileStyleResolver.Resolve(tile, _project!, currentTime);
        var border = new Border { Background = ToBrush(style.BackgroundColor, Brushes.Black), IsHitTestVisible = false };
        if (CreateImage(TileImageResolver.ResolveBackgroundPath(tile, _project!, currentTime), tile,
                displayRow) is { } image) border.Child = image;
        LedMaskService.ApplyCellMask(_project!, tile, border, includeGlow: false);
        return border;
    }

    private Border CreateTile(BoardTile tile, TimeSpan currentTime, TimeSpan displayControlTime,
        Border background, BoardFrame frame, int displayRow)
    {
        var style = TileStyleResolver.Resolve(tile, _project!, currentTime);
        var border = new Border
        {
            Background = Brushes.Transparent,
            ClipToBounds = false
        };
        var layers = new Grid
        {
            SnapsToDevicePixels = _project!.LedModeEnabled && tile.UseLedEffect,
            UseLayoutRounding = _project.LedModeEnabled && tile.UseLedEffect
        };
        var animationType = style.AnimationOverride ?? tile.AnimationType;
        var backgroundImagePath = TileImageResolver.ResolveBackgroundPath(tile, _project!, currentTime);
        var normalForegroundImagePath = TileImageResolver.ResolveForegroundPath(tile, _project!, currentTime);
        var foregroundImagePath = BlinkStateAnimationService.GetPrimaryForegroundImagePath(tile, animationType,
            normalForegroundImagePath);
        var primary = CreateContentLayer(tile, currentTime, null,
            foregroundImagePath, style, true,
            !string.Equals(foregroundImagePath, normalForegroundImagePath,
                StringComparison.OrdinalIgnoreCase), displayRow);
        if (LedMaskService.CreateInactiveDotLayer(_project!, tile) is { } inactiveDots)
            layers.Children.Add(inactiveDots);
        layers.Children.Add(primary.Root);
        var secondaryForegrounds = new List<FrameworkElement>();
        var customBlinkStates = animationType is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete &&
                                BlinkStateAnimationService.HasCustomStates(tile);
        if (customBlinkStates && ForegroundImageContentService.CreateStandaloneImage(
                tile.AnimationState2ForegroundImagePath, _project!, tile) is { } secondForeground)
        {
            secondForeground.Opacity = 0;
            primary.Root.Children.Add(secondForeground);
            secondaryForegrounds.Add(secondForeground);
        }
        var animationInterval = style.AnimationOverride is not null
            ? style.AnimationIntervalSeconds
            : TileAnimationEngine.GetIntervalSeconds(tile);
        var animationElapsed = FrameSequenceEngine.GetFrameAnimationElapsedSeconds(frame, displayControlTime);
        if (tile.ContinueAnimationAcrossFrames) animationElapsed = displayControlTime.TotalSeconds;
        var hasInlineAnimation = TextInlineService.HasAnimatedInline(primary.Text);
        Image? ledRaster = null;
        if (animationType == TileAnimationType.None && !hasInlineAnimation && primary.Text is not null)
        {
            ledRaster = LedDotRasterService.Create(_project!, tile, primary.Text);
            if (ledRaster is not null)
            {
                primary.Root.Children.Remove(primary.Text);
                primary.Root.Children.Add(ledRaster);
            }
        }
        if (animationType != TileAnimationType.Marquee)
        {
            if (ledRaster is not null)
                LedMaskService.SnapContentOrigin(_project!, tile, ledRaster, primary.Root);
            else if (primary.Text is not null)
                LedMaskService.SnapContentOrigin(_project!, tile, primary.Text, primary.Root);
            foreach (var foreground in secondaryForegrounds)
                LedMaskService.SnapContentOrigin(_project!, tile, foreground, primary.Root);
        }
        // 交互表示は第二レイヤーも持つため、従来どおり親レイヤー側でまとめてマスクする。
        var preMaskAnimatedContent = animationType != TileAnimationType.Alternate &&
            (hasInlineAnimation || animationType is
                TileAnimationType.Marquee or TileAnimationType.Blink or TileAnimationType.BlinkDiscrete);
        if (preMaskAnimatedContent)
        {
            if (primary.Text is not null)
                LedMaskService.ApplyAnimatedSourceMask(_project!, tile, primary.Text);
            foreach (var foreground in primary.ForegroundVisuals)
                LedMaskService.ApplyAnimatedSourceMask(_project!, tile, foreground);
            foreach (var foreground in secondaryForegrounds)
                LedMaskService.ApplyAnimatedSourceMask(_project!, tile, foreground);
        }
        border.ClipToBounds = false;
        switch (animationType)
        {
            case TileAnimationType.Marquee when primary.Text is not null || primary.ForegroundVisuals.Count > 0:
                StartMarquee(border, primary.Root, primary.Text, primary.ForegroundVisuals,
                    TileAnimationEngine.GetScrollSpeed(tile), tile.TextAlignment,
                    !frame.WaitForMarqueeCompletion, animationElapsed);
                break;
            case TileAnimationType.Blink:
                if (customBlinkStates)
                    BlinkStateAnimationService.Apply(tile, style, primary.Text, background,
                        primary.ForegroundVisuals, secondaryForegrounds, animationInterval, false, animationElapsed);
                else
                    StartBlink(primary.Root, animationInterval, false, animationElapsed);
                break;
            case TileAnimationType.BlinkDiscrete:
                if (customBlinkStates)
                    BlinkStateAnimationService.Apply(tile, style, primary.Text, background,
                        primary.ForegroundVisuals, secondaryForegrounds, animationInterval, true, animationElapsed);
                else
                    StartBlink(primary.Root, animationInterval, true, animationElapsed);
                break;
            case TileAnimationType.Alternate:
                var alternate = CreateLegacyContentLayer(tile, tile.AlternateText, tile.AlternateImagePath,
                    style, displayRow);
                layers.Children.Add(alternate.Root);
                if (alternate.Text is not null)
                    LedMaskService.SnapContentOrigin(_project!, tile, alternate.Text, alternate.Root);
                StartAlternating(primary.Root, alternate.Root, animationInterval, animationElapsed);
                break;
        }
        var cacheComposite = animationType == TileAnimationType.None && !hasInlineAnimation;
        LedMaskService.ApplyCellMask(_project!, tile, layers, cacheComposite,
            applyMask: !preMaskAnimatedContent && ledRaster is null);
        border.Child = layers;
        if (primary.Text is not null) _tileVisuals[tile] = new TileVisual(border, background, primary.Root,
            primary.Text, frame, animationType, animationInterval, frame.WaitForMarqueeCompletion, style,
            backgroundImagePath, foregroundImagePath, primary.ForegroundVisuals, ledRaster is not null);
        return border;
    }

    private ContentLayer CreateContentLayer(BoardTile tile, TimeSpan currentTime, string? imagePath,
        string? foregroundImagePath, EffectiveTileStyle style, bool ensureText,
        bool forceWholeForegroundReplacement = false, int? displayRow = null)
    {
        var root = new Grid
        {
            SnapsToDevicePixels = _project!.LedModeEnabled && tile.UseLedEffect,
            UseLayoutRounding = _project.LedModeEnabled && tile.UseLedEffect
        };
        if (CreateImage(imagePath, tile, displayRow ?? tile.Row) is { } image) root.Children.Add(image);
        TimeGlyphImageService.TryResolve(tile, _project!, currentTime, out var timeImageRun, out var timeImagePaths);
        DelayGlyphImageService.TryResolve(tile, _project!, currentTime, out var delayImageContent);
        TextBlock? block = null;
        if (ensureText || tile.TextRuns.Count > 0)
        {
            block = new TextBlock
            {
                Foreground = ToBrush(style.TextColor, Brushes.Orange),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = ToHorizontalAlignment(tile.TextAlignment),
                TextAlignment = ToTextAlignment(tile.TextAlignment),
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0),
                Padding = new Thickness(8, 6, 8, 8)
            };
            var foregroundReplacement = ForegroundImageContentService.CreateReplacementFactory(
                _project!, tile, currentTime, foregroundImagePath, forceWholeForegroundReplacement);
            TextInlineService.Populate(block, tile, _project!, currentTime, style,
                run => foregroundReplacement(run) ??
                       (delayImageContent is not null && ReferenceEquals(run, delayImageContent.Run)
                           ? DelayGlyphImageService.CreatePanel(delayImageContent, tile, _project!, style, currentTime)
                           : ReferenceEquals(run, timeImageRun)
                               ? CreateTimeGlyphPanel(tile, run, timeImagePaths, currentTime)
                               : null));
            if (ForegroundImageContentService.ContainsOnlyForegroundImage(block))
                block.Padding = new Thickness(0);
            LedMaskService.ApplySourcePixelRasterization(_project!, tile, block);
            root.Children.Add(block);
        }
        return new ContentLayer(root, block, []);
    }

    private ContentLayer CreateLegacyContentLayer(BoardTile tile, string? text, string? imagePath,
        EffectiveTileStyle style, int? displayRow = null)
    {
        var root = new Grid();
        if (CreateImage(imagePath, tile, displayRow ?? tile.Row) is { } image) root.Children.Add(image);
        var block = new TextBlock
        {
            Foreground = ToBrush(style.TextColor, Brushes.Orange), FontSize = style.FontSize,
            FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = ToHorizontalAlignment(tile.TextAlignment),
            TextAlignment = ToTextAlignment(tile.TextAlignment), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0), Padding = new Thickness(8, 6, 8, 8)
        };
        var defaultRun = tile.TextRuns.FirstOrDefault();
        TextInlineService.PopulateLiteral(block, text, defaultRun?.FontFamily ?? "Yu Gothic UI", style.FontSize,
            block.Foreground, block.FontWeight, defaultRun?.CharacterSpacing ?? 0,
            defaultRun?.VerticalCharacterSpacing ?? 0,
            defaultRun?.BaselineOffset ?? 0,
            _project!.LedModeEnabled && tile.UseLedEffect);
        LedMaskService.ApplySourcePixelRasterization(_project!, tile, block);
        root.Children.Add(block);
        return new ContentLayer(root, block, []);
    }

    private void PopulateRuns(TextBlock block, BoardTile tile, TimeSpan currentTime, EffectiveTileStyle style)
    {
        TimeGlyphImageService.TryResolve(tile, _project!, currentTime, out var timeImageRun,
            out var timeImagePaths);
        DelayGlyphImageService.TryResolve(tile, _project!, currentTime, out var delayImageContent);
        var animationType = style.AnimationOverride ?? tile.AnimationType;
        var normalForegroundPath = TileImageResolver.ResolveForegroundPath(tile, _project!, currentTime);
        var foregroundPath = BlinkStateAnimationService.GetPrimaryForegroundImagePath(
            tile, animationType, normalForegroundPath);
        var foregroundReplacement = ForegroundImageContentService.CreateReplacementFactory(
            _project!, tile, currentTime, foregroundPath,
            !string.Equals(foregroundPath, normalForegroundPath, StringComparison.OrdinalIgnoreCase));
        TextInlineService.Populate(block, tile, _project!, currentTime, style,
            run => foregroundReplacement(run) ??
                   (delayImageContent is not null && ReferenceEquals(run, delayImageContent.Run)
                       ? DelayGlyphImageService.CreatePanel(delayImageContent, tile, _project!, style, currentTime)
                       : ReferenceEquals(run, timeImageRun)
                           ? CreateTimeGlyphPanel(tile, run, timeImagePaths, currentTime)
                           : null));
        block.Padding = ForegroundImageContentService.ContainsOnlyForegroundImage(block)
            ? new Thickness(0)
            : new Thickness(8, 6, 8, 8);
    }

    private Image? CreateImage(string? path, BoardTile tile, int displayRow)
    {
        var width = _project!.ColumnWidths.Skip(tile.Column).Take(tile.ColumnSpan).Sum();
        var height = _project.RowHeights.Skip(displayRow).Take(tile.RowSpan).Sum();
        var source = ImageAssetService.Load(path, width, height);
        if (source is null) return null;
        var image = new Image { Source = source, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        return image;
    }

    private FrameworkElement CreateTimeGlyphPanel(BoardTile tile, BoardTextRun run,
        IReadOnlyList<string> paths, TimeSpan currentTime)
    {
        var presentation = ProjectStore.ResolveTextPresentation(run, _project!, currentTime);
        var height = Math.Max(1, presentation.FontSize * 1.2);
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var path in paths)
        {
            var source = ImageAssetService.Load(path, 0, height, preserveAspect: true);
            if (source is null) continue;
            var image = new Image { Source = source, Height = height, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            panel.Children.Add(image);
        }
        return panel;
    }

    private void UpdateTexts(TimeSpan currentTime, TimeSpan displayControlTime)
    {
        if (_project is null || _scene is null) return;
        foreach (var tile in _tileVisuals.Keys.ToList())
        {
            if (!_tileVisuals.TryGetValue(tile, out var visual)) continue;
            var value = string.Concat(tile.TextRuns.Select(run => TileContentResolver.Resolve(run, _project, currentTime)));
            var textChanged = !Equals(visual.Text.Tag, value);
            var style = TileStyleResolver.Resolve(tile, _project, currentTime);
            var styleChanged = visual.Style != style;
            if ((textChanged || styleChanged) && visual.LedRasterized)
            {
                Render(currentTime, displayControlTime);
                return;
            }
            if ((textChanged || styleChanged) &&
                (tile.UseTimeGlyphForegroundImages || tile.UseDelayGlyphForegroundImages))
            {
                Render(currentTime, displayControlTime);
                return;
            }
            var animationType = style.AnimationOverride ?? tile.AnimationType;
            var animationInterval = style.AnimationOverride is not null ? style.AnimationIntervalSeconds : TileAnimationEngine.GetIntervalSeconds(tile);
            var backgroundImagePath = TileImageResolver.ResolveBackgroundPath(tile, _project, currentTime);
            var foregroundImagePath = BlinkStateAnimationService.GetPrimaryForegroundImagePath(tile, animationType,
                TileImageResolver.ResolveForegroundPath(tile, _project, currentTime));
            if (!string.Equals(visual.BackgroundImagePath, backgroundImagePath, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(visual.ForegroundImagePath, foregroundImagePath, StringComparison.OrdinalIgnoreCase))
            {
                Render(currentTime, displayControlTime);
                return;
            }
            if (visual.AnimationType != animationType || Math.Abs(visual.AnimationIntervalSeconds - animationInterval) > 0.001)
            {
                Render(currentTime, displayControlTime);
                return;
            }
            if ((textChanged || styleChanged) && BlinkStateAnimationService.HasCustomStates(tile) &&
                animationType is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete)
            {
                Render(currentTime, displayControlTime);
                return;
            }
            if (styleChanged)
            {
                visual.Text.Foreground = ToBrush(style.TextColor, Brushes.Orange);
                visual.Text.FontSize = style.FontSize;
                visual.Text.FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal;
                visual.Background.Background = ToBrush(style.BackgroundColor, Brushes.Black);
            }
            if (textChanged || styleChanged)
            {
                PopulateRuns(visual.Text, tile, currentTime, style);
                LedMaskService.ApplySourcePixelRasterization(_project, tile, visual.Text);
                if (animationType != TileAnimationType.Marquee)
                    LedMaskService.SnapContentOrigin(_project, tile, visual.Text, visual.Root);
                _tileVisuals[tile] = visual with { Style = style };
            }
            if ((textChanged || styleChanged) && tile.AnimationType == TileAnimationType.Marquee)
                StartMarquee(visual.Viewport, visual.Root, visual.Text, visual.ForegroundVisuals,
                    TileAnimationEngine.GetScrollSpeed(tile), tile.TextAlignment, !visual.WaitForMarqueeCompletion,
                    tile.ContinueAnimationAcrossFrames ? displayControlTime.TotalSeconds :
                    FrameSequenceEngine.GetFrameAnimationElapsedSeconds(visual.Frame, displayControlTime));
        }
    }

    private static void StartMarquee(Border viewport, Grid root, TextBlock? text,
        IReadOnlyList<FrameworkElement> foregroundVisuals,
        double speed, TileTextAlignment alignment, bool repeat = true, double elapsedSeconds = 0)
    {
        if (text is not null)
        {
            text.HorizontalAlignment = HorizontalAlignment.Left;
            text.VerticalAlignment = VerticalAlignment.Top;
            text.TextAlignment = TextAlignment.Left;
            text.TextWrapping = TextWrapping.NoWrap;
            text.Margin = new Thickness(0);
        }
        Canvas? canvas = null;
        if (text?.Parent is Canvas existingCanvas)
            canvas = existingCanvas;
        else if (text is not null)
        {
            if (text.Parent is Panel parent) parent.Children.Remove(text);
            if (text.Parent is Decorator decorator) decorator.Child = null;
            canvas = new Canvas { ClipToBounds = false };
            canvas.Children.Add(text);
            root.Children.Add(canvas);
        }
        var transform = text?.RenderTransform as TranslateTransform ?? new TranslateTransform();
        if (text is not null) text.RenderTransform = transform;
        void Configure()
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = 0;
            var inkBounds = Rect.Empty;
            if (text is not null)
            {
                text.Width = double.NaN;
                text.Height = double.NaN;
                inkBounds = TextInlineService.MeasureInkBounds(text);
            }
            var width = inkBounds.IsEmpty ? 0 : Math.Ceiling(inkBounds.Width);
            foreach (var visual in foregroundVisuals)
            {
                visual.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                width = Math.Max(width, Math.Ceiling(visual.DesiredSize.Width));
            }
            width = Math.Max(1, width);
            root.Clip = new RectangleGeometry(new Rect(0, -100000,
                Math.Max(1, viewport.ActualWidth), 200000 + Math.Max(1, viewport.ActualHeight)));
            if (text is not null && canvas is not null)
                Canvas.SetTop(text, Math.Round(viewport.ActualHeight / 2 - (inkBounds.Top + inkBounds.Height / 2)));
            if (width <= viewport.ActualWidth)
            {
                if (text is not null && canvas is not null)
                    Canvas.SetLeft(text, Math.Round(alignment switch
                    {
                        TileTextAlignment.Left => -inkBounds.Left,
                        TileTextAlignment.Right => viewport.ActualWidth - inkBounds.Right,
                        _ => (viewport.ActualWidth - inkBounds.Width) / 2 - inkBounds.Left
                    }));
                return;
            }
            if (text is not null && canvas is not null) Canvas.SetLeft(text, 0);
            var start = viewport.ActualWidth - (inkBounds.IsEmpty ? 0 : inkBounds.Left);
            var end = -(inkBounds.IsEmpty ? width : Math.Max(inkBounds.Right, width)) - 4;
            var animation = TextInlineService.CreatePixelMarqueeAnimation(
                start, end, speed, repeat);
            var clock = (AnimationClock)animation.CreateClock(true);
            transform.ApplyAnimationClock(TranslateTransform.XProperty, clock);
            foreach (var visual in foregroundVisuals)
            {
                var visualTransform = visual.RenderTransform as TranslateTransform ?? new TranslateTransform();
                visual.RenderTransform = visualTransform;
                visualTransform.ApplyAnimationClock(TranslateTransform.XProperty, clock);
            }
            SeekAnimationClock(clock, elapsedSeconds,
                animation.Duration.HasTimeSpan ? animation.Duration.TimeSpan.TotalSeconds : 0, repeat);
        }
        if (viewport.IsLoaded) Configure();
        else viewport.Loaded += (_, _) => Configure();
    }

    private static void StartBlink(UIElement content, double interval, bool discrete,
        double elapsedSeconds = 0)
    {
        if (!discrete)
        {
            var fadeAnimation = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(interval / 2))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            var fadeClock = (AnimationClock)fadeAnimation.CreateClock(true);
            content.ApplyAnimationClock(OpacityProperty, fadeClock);
            SeekAnimationClock(fadeClock, elapsedSeconds, interval, true);
            return;
        }
        var cycle = TimeSpan.FromSeconds(interval * 2);
        var animation = new DoubleAnimationUsingKeyFrames { Duration = cycle, RepeatBehavior = RepeatBehavior.Forever };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(interval))));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(cycle)));
        var clock = (AnimationClock)animation.CreateClock(true);
        content.ApplyAnimationClock(OpacityProperty, clock);
        SeekAnimationClock(clock, elapsedSeconds, cycle.TotalSeconds, true);
    }

    private static void StartAlternating(UIElement first, UIElement second, double interval,
        double elapsedSeconds = 0)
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
        var firstClock = (AnimationClock)firstAnimation.CreateClock(true);
        var secondClock = (AnimationClock)secondAnimation.CreateClock(true);
        first.ApplyAnimationClock(OpacityProperty, firstClock);
        second.ApplyAnimationClock(OpacityProperty, secondClock);
        SeekAnimationClock(firstClock, elapsedSeconds, cycle.TotalSeconds, true);
        SeekAnimationClock(secondClock, elapsedSeconds, cycle.TotalSeconds, true);
    }

    private static void SeekAnimationClock(AnimationClock clock, double elapsedSeconds,
        double durationSeconds, bool repeat)
    {
        if (elapsedSeconds <= 0 || durationSeconds <= 0 || clock.Controller is null) return;
        var offset = repeat
            ? ((elapsedSeconds % durationSeconds) + durationSeconds) % durationSeconds
            : Math.Min(elapsedSeconds, durationSeconds);
        clock.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(offset), TimeSeekOrigin.BeginTime);
    }

    private static Brush ToBrush(string value, Brush fallback)
        => BrushCacheService.Get(value, fallback);

    private static HorizontalAlignment ToHorizontalAlignment(TileTextAlignment alignment) => alignment switch
    {
        TileTextAlignment.Left => HorizontalAlignment.Left,
        TileTextAlignment.Right => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Center
    };

    private static TextAlignment ToTextAlignment(TileTextAlignment alignment) => alignment switch
    {
        TileTextAlignment.Left => TextAlignment.Left,
        TileTextAlignment.Right => TextAlignment.Right,
        _ => TextAlignment.Center
    };

    private static int GetLayoutSignature(BoardProject project, BoardScene? scene,
        TimeSpan currentTime, TimeSpan displayControlTime)
    {
        var hash = new HashCode();
        hash.Add(scene?.Id);
        hash.Add(FrameSequenceEngine.GetSelectionSignature(scene, project, currentTime, displayControlTime));
        hash.Add(project.Rows);
        hash.Add(project.Columns);
        foreach (var value in project.RowHeights) hash.Add(value);
        foreach (var value in project.ColumnWidths) hash.Add(value);
        hash.Add(project.LedModeEnabled); hash.Add(project.LedScale); hash.Add(project.LedDotDiameter);
        hash.Add(project.LedAppearance); hash.Add(project.LedDotShape);
        hash.Add(project.LedInactiveDotBrightness); hash.Add(project.LedGlowIntensity);
        foreach (var item in FrameSequenceEngine.GetActiveTiles(
                     scene, project, currentTime, displayControlTime))
        {
            var tile = item.Tile;
            hash.Add(item.LayoutRow); hash.Add(tile.Column); hash.Add(tile.RowSpan); hash.Add(tile.ColumnSpan); hash.Add(tile.Layer); hash.Add(tile.UseLedEffect);
            hash.Add(tile.ImagePath); hash.Add(tile.ForegroundImagePath); hash.Add(tile.Text); hash.Add(tile.ContentSource); hash.Add(tile.DepartureOffset);
            hash.Add(tile.UseContentSpecificImages);
            hash.Add(tile.UseTimeGlyphForegroundImages);
            foreach (var pair in tile.TimeGlyphForegroundImagePaths.OrderBy(pair => pair.Key))
            {
                hash.Add(pair.Key);
                hash.Add(pair.Value);
            }
            hash.Add(tile.UseDelayGlyphForegroundImages);
            hash.Add(tile.DelayGlyphMaximumDigits);
            hash.Add(tile.DelayGlyphPrefixImagePath);
            hash.Add(tile.DelayGlyphSuffixImagePath);
            foreach (var pair in tile.DelayGlyphForegroundImagePaths.OrderBy(pair => pair.Key))
            {
                hash.Add(pair.Key);
                hash.Add(pair.Value);
            }
            hash.Add(TileImageResolver.ResolveBackgroundPath(tile, project, currentTime));
            hash.Add(TileImageResolver.ResolveForegroundPath(tile, project, currentTime));
            hash.Add(tile.Prefix); hash.Add(tile.Suffix); hash.Add(tile.FontSize); hash.Add(tile.TextColor); hash.Add(tile.BackgroundColor);
            hash.Add(tile.AnimationType); hash.Add(tile.AnimationIntervalSeconds); hash.Add(tile.ScrollSpeed);
            hash.Add(tile.TextAlignment); hash.Add(tile.ContinueAnimationAcrossFrames);
            hash.Add(tile.AnimationState1TextColor); hash.Add(tile.AnimationState1BackgroundColor); hash.Add(tile.AnimationState1ForegroundImagePath);
            hash.Add(tile.AnimationState2TextColor); hash.Add(tile.AnimationState2BackgroundColor); hash.Add(tile.AnimationState2ForegroundImagePath);
            hash.Add(tile.AlternateText); hash.Add(tile.AlternateImagePath);
            foreach (var run in tile.TextRuns)
            {
                hash.Add(run.Id); hash.Add(run.Name); hash.Add(run.Text); hash.Add(run.UseCustomText); hash.Add(run.BreakBefore);
                hash.Add(run.ContentSource); hash.Add(run.DepartureOffset);
                hash.Add(run.Prefix); hash.Add(run.Suffix); hash.Add(run.FontFamily); hash.Add(run.FontSize); hash.Add(run.TextColor); hash.Add(run.Bold);
                hash.Add(run.CharacterSpacing); hash.Add(run.VerticalCharacterSpacing); hash.Add(run.CharacterSpacingOverrides);
                hash.Add(run.BaselineOffset);
                hash.Add(ProjectStore.ResolveTextPresentation(run, project, currentTime));
            }
        }
        return hash.ToHashCode();
    }

    private sealed record ContentLayer(Grid Root, TextBlock? Text, IReadOnlyList<FrameworkElement> ForegroundVisuals);
    private sealed record TileVisual(Border Viewport, Border Background, Grid Root, TextBlock Text,
        BoardFrame Frame, TileAnimationType AnimationType, double AnimationIntervalSeconds, bool WaitForMarqueeCompletion,
        EffectiveTileStyle Style, string? BackgroundImagePath, string? ForegroundImagePath,
        IReadOnlyList<FrameworkElement> ForegroundVisuals, bool LedRasterized);
}
