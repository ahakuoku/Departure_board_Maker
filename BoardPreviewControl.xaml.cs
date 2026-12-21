using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Documents;
using System.Windows.Threading;
using DepartureBoardMaker.Models;
using DepartureBoardMaker.Services;

namespace DepartureBoardMaker;

public partial class BoardPreviewControl : UserControl
{
    private readonly Dictionary<BoardTile, TileVisual> _tileVisuals = [];
    private readonly Dictionary<BoardTile, RenderedTileElements> _renderedTileElements = [];
    private BoardProject? _project;
    private BoardScene? _scene;
    private string _frameSignature = "";
    private int _layoutSignature;
    private long _lastContentUpdateSecond = long.MinValue;
    private int _renderGeneration;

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
        var sceneChanged = !ReferenceEquals(_scene, scene);
        if (projectChanged || sceneChanged || _frameSignature != frameSignature ||
            signature != _layoutSignature)
        {
            var preserveUnchangedTiles = !projectChanged && !sceneChanged && !checkLayout &&
                                         signature == _layoutSignature;
            _project = project;
            _scene = scene;
            _frameSignature = frameSignature;
            _layoutSignature = signature;
            Render(simulationTime, displayControlTime, preserveUnchangedTiles);
            return;
        }
        var contentUpdateSecond = (long)Math.Floor(simulationTime.TotalSeconds);
        if (!checkLayout && contentUpdateSecond == _lastContentUpdateSecond) return;
        _lastContentUpdateSecond = contentUpdateSecond;
        UpdateTexts(simulationTime, displayControlTime);
    }

private void Render(TimeSpan simulationTime, TimeSpan displayControlTime,
        bool preserveUnchangedTiles = false, HashSet<BoardTile>? refreshTiles = null)
    {
        var renderGeneration = ++_renderGeneration;
        _lastContentUpdateSecond = (long)Math.Floor(simulationTime.TotalSeconds);
        if (!preserveUnchangedTiles)
        {
            PreviewGrid.Children.Clear();
            PreviewGrid.RowDefinitions.Clear();
            PreviewGrid.ColumnDefinitions.Clear();
            _tileVisuals.Clear();
            _renderedTileElements.Clear();
        }
        if (_project is null || _scene is null) return;

        if (!preserveUnchangedTiles)
        {
            PreviewGrid.Width = _project.ColumnWidths.Take(_project.Columns).Sum();
            PreviewGrid.Height = _project.RowHeights.Take(_project.Rows).Sum();
            for (var row = 0; row < _project.Rows; row++)
                PreviewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_project.RowHeights.ElementAtOrDefault(row) is > 0 and var height ? height : 96) });
            for (var column = 0; column < _project.Columns; column++)
                PreviewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_project.ColumnWidths.ElementAtOrDefault(column) is > 0 and var width ? width : 180) });
        }

        var activeTiles = FrameSequenceEngine.GetActiveTiles(
                _scene, _project, simulationTime, displayControlTime)
            .Where(item => item.LayoutRow >= 0 && item.LayoutRow < _project.Rows &&
                           item.Tile.Column >= 0 && item.Tile.Column < _project.Columns)
            .OrderBy(item => item.Tile.Layer).ToList();
        if (preserveUnchangedTiles)
            ReuseEquivalentTiles(activeTiles, simulationTime);
        var activeByTile = activeTiles.GroupBy(item => item.Tile)
            .ToDictionary(group => group.Key, group => group.First());
        var staleElements = new List<(BoardTile Tile, RenderedTileElements Rendered)>();
        foreach (var (tile, rendered) in _renderedTileElements.ToList())
        {
            if (refreshTiles?.Contains(tile) != true && activeByTile.TryGetValue(tile, out var active) &&
                active.LayoutRow == rendered.DisplayRow && ReferenceEquals(active.Frame, rendered.Frame))
                continue;
            if (preserveUnchangedTiles)
            {
                // 新しいセルが完成するまで旧表示を残し、切替瞬間の黒画面を防ぐ。
                staleElements.Add((tile, rendered));
                continue;
            }
            PreviewGrid.Children.Remove(rendered.Background);
            PreviewGrid.Children.Remove(rendered.Foreground);
            _renderedTileElements.Remove(tile);
            _tileVisuals.Remove(tile);
        }
        if (preserveUnchangedTiles)
        {
            var pending = activeTiles.Where(item =>
                refreshTiles?.Contains(item.Tile) == true ||
                !_renderedTileElements.TryGetValue(item.Tile, out var rendered) ||
                rendered.DisplayRow != item.LayoutRow || !ReferenceEquals(rendered.Frame, item.Frame)).ToList();
            _lastContentUpdateSecond = long.MinValue;
            QueueIncrementalRender(pending, simulationTime, displayControlTime, renderGeneration,
                _project, _scene, staleElements);
            return;
        }
        var backgrounds = new Dictionary<BoardTile, Border>();
        foreach (var item in activeTiles)
        {
            var tile = item.Tile;
            if (_renderedTileElements.TryGetValue(tile, out var rendered))
            {
                backgrounds[tile] = rendered.Background;
                continue;
            }
            var background = CreateTileBackground(tile, simulationTime, item.LayoutRow);
            backgrounds[tile] = background;
            PlaceTile(background, tile, item.LayoutRow);
            Panel.SetZIndex(background, tile.Layer);
            PreviewGrid.Children.Add(background);
        }
        foreach (var item in activeTiles)
        {
            var tile = item.Tile;
            if (_renderedTileElements.ContainsKey(tile)) continue;
            var visual = CreateTile(tile, simulationTime, displayControlTime,
                backgrounds[tile], item.Frame, item.LayoutRow);
            PlaceTile(visual, tile, item.LayoutRow);
            Panel.SetZIndex(visual, 10000 + tile.Layer);
            PreviewGrid.Children.Add(visual);
            _renderedTileElements[tile] = new RenderedTileElements(
                backgrounds[tile], visual, item.Frame, item.LayoutRow);
        }
    }

    private void QueueIncrementalRender(IReadOnlyList<ActiveFrameTile> pending,
        TimeSpan simulationTime, TimeSpan displayControlTime, int renderGeneration,
        BoardProject project, BoardScene scene,
        List<(BoardTile Tile, RenderedTileElements Rendered)> staleElements)
    {
        if (pending.Count == 0)
        {
            foreach (var stale in staleElements) RemoveRenderedTile(stale.Tile, stale.Rendered);
            return;
        }
        var index = 0;
        var prepared = new List<(ActiveFrameTile Item, Border Background, Border Foreground,
            TileVisual? Visual)>();
        void DiscardPrepared()
        {
            prepared.Clear();
        }
        void RenderBatch()
        {
            if (renderGeneration != _renderGeneration || !ReferenceEquals(project, _project) ||
                !ReferenceEquals(scene, _scene))
            {
                DiscardPrepared();
                return;
            }
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            while (index < pending.Count)
            {
                var item = pending[index++];
                var tile = item.Tile;
                var background = CreateTileBackground(tile, simulationTime, item.LayoutRow);
                PlaceTile(background, tile, item.LayoutRow);
                Panel.SetZIndex(background, tile.Layer);
                _tileVisuals.TryGetValue(tile, out var previousTileVisual);
                var visual = CreateTile(tile, simulationTime, displayControlTime, background,
                    item.Frame, item.LayoutRow);
                PlaceTile(visual, tile, item.LayoutRow);
                Panel.SetZIndex(visual, 10000 + tile.Layer);
                _tileVisuals.TryGetValue(tile, out var tileVisual);
                _tileVisuals.Remove(tile);
                if (previousTileVisual is not null) _tileVisuals[tile] = previousTileVisual;
                prepared.Add((item, background, visual, tileVisual));
                // 1回のDispatcher処理を短くし、Render優先度のスクロール合成を間に通す。
                if (stopwatch.ElapsedMilliseconds >= 4) break;
            }
            if (index < pending.Count)
                Dispatcher.BeginInvoke(RenderBatch, DispatcherPriority.Background);
            else
            {
                foreach (var item in prepared) PreviewGrid.Children.Add(item.Background);
                foreach (var item in prepared) PreviewGrid.Children.Add(item.Foreground);
                foreach (var stale in staleElements) RemoveRenderedTile(stale.Tile, stale.Rendered);
                staleElements.Clear();
                foreach (var item in prepared)
                {
                    _renderedTileElements[item.Item.Tile] = new RenderedTileElements(
                        item.Background, item.Foreground, item.Item.Frame, item.Item.LayoutRow);
                    if (item.Visual is not null) _tileVisuals[item.Item.Tile] = item.Visual;
                }
                RemoveOrphanedRenderedElements();
                _lastContentUpdateSecond = long.MinValue;
            }
        }
        Dispatcher.BeginInvoke(RenderBatch, DispatcherPriority.Background);
    }

    private void RemoveRenderedTile(BoardTile tile, RenderedTileElements rendered)
    {
        // 管理上のキーがフレーム切替中に差し替わっていても、呼出し元が保持している
        // 旧要素は必ず描画ツリーから外す。ここで早期 return すると押し出し前の行が残る。
        PreviewGrid.Children.Remove(rendered.Background);
        PreviewGrid.Children.Remove(rendered.Foreground);
        if (_renderedTileElements.TryGetValue(tile, out var current) &&
            ReferenceEquals(current, rendered))
        {
            _renderedTileElements.Remove(tile);
            _tileVisuals.Remove(tile);
        }
    }

    private void RemoveOrphanedRenderedElements()
    {
        var tracked = _renderedTileElements.Values
            .SelectMany(item => new UIElement[] { item.Background, item.Foreground })
            .ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var child in PreviewGrid.Children.Cast<UIElement>()
                     .Where(child => !tracked.Contains(child)).ToList())
            PreviewGrid.Children.Remove(child);
    }

    private void ReuseEquivalentTiles(IReadOnlyList<ActiveFrameTile> activeTiles,
        TimeSpan currentTime)
    {
        var activeTileSet = activeTiles.Select(item => item.Tile).ToHashSet();
        var candidates = _renderedTileElements
            .Where(pair => !activeTileSet.Contains(pair.Key) &&
                           _tileVisuals.TryGetValue(pair.Key, out var visual) &&
                           visual.AnimationType == TileAnimationType.None &&
                           !TextInlineService.HasAnimatedInline(visual.Text))
            .Select(pair => (Tile: pair.Key, pair.Value,
                Fingerprint: GetStaticVisualFingerprint(pair.Key, currentTime)))
            .ToList();
        var used = new HashSet<BoardTile>();
        foreach (var item in activeTiles)
        {
            if (_renderedTileElements.TryGetValue(item.Tile, out var existing) &&
                existing.DisplayRow == item.LayoutRow && ReferenceEquals(existing.Frame, item.Frame)) continue;
            var style = TileStyleResolver.Resolve(item.Tile, _project!, currentTime);
            if (style.ScopedBlinks is not null ||
                (style.AnimationOverride ?? item.Tile.AnimationType) != TileAnimationType.None) continue;
            var fingerprint = GetStaticVisualFingerprint(item.Tile, currentTime);
            var match = candidates.FirstOrDefault(candidate => !used.Contains(candidate.Tile) &&
                candidate.Fingerprint == fingerprint &&
                IsSameRenderSlot(candidate.Tile, candidate.Value.DisplayRow,
                    item.Tile, item.LayoutRow));
            if (match.Tile is null || !_tileVisuals.Remove(match.Tile, out var visual)) continue;
            used.Add(match.Tile);
            _renderedTileElements.Remove(match.Tile);
            _renderedTileElements[item.Tile] = match.Value with
                { Frame = item.Frame, DisplayRow = item.LayoutRow };
            _tileVisuals[item.Tile] = visual with { Frame = item.Frame };
        }
    }

    private int GetStaticVisualFingerprint(BoardTile tile, TimeSpan currentTime)
    {
        var hash = new HashCode();
        hash.Add(tile.UseLedEffect);
        hash.Add(tile.TextAlignment);
        hash.Add(TileStyleResolver.Resolve(tile, _project!, currentTime));
        hash.Add(TileImageResolver.ResolveBackgroundPath(tile, _project!, currentTime));
        hash.Add(TileImageResolver.ResolveForegroundPath(tile, _project!, currentTime));
        hash.Add(tile.UseTimeGlyphForegroundImages);
        hash.Add(tile.BlankLeadingHourZeroInTimeGlyphImages);
        hash.Add(tile.UseDelayGlyphForegroundImages);
        hash.Add(tile.DelayGlyphMaximumDigits);
        hash.Add(tile.DelayGlyphPrefixImagePath);
        hash.Add(tile.DelayGlyphSuffixImagePath);
        AddDictionaryToHash(ref hash, tile.TimeGlyphForegroundImagePaths);
        AddDictionaryToHash(ref hash, tile.DelayGlyphForegroundImagePaths);
        AddDictionaryToHash(ref hash, tile.ForegroundImagePathsByValue);
        AddDictionaryToHash(ref hash, tile.ForegroundImagePathsByContent);
        foreach (var run in tile.TextRuns)
        {
            hash.Add(run.BreakBefore);
            hash.Add(TileContentResolver.Resolve(run, _project!, currentTime, tile.BlankLeadingHourZeroInTimeGlyphImages));
            hash.Add(ProjectStore.ResolveTextPresentation(run, _project!, currentTime));
        }
        return hash.ToHashCode();
    }

    private static void AddDictionaryToHash(ref HashCode hash,
        IReadOnlyDictionary<string, string> values)
    {
        foreach (var pair in values.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            hash.Add(pair.Key);
            hash.Add(pair.Value);
        }
    }

    private static bool IsSameRenderSlot(BoardTile first, int firstDisplayRow,
        BoardTile second, int secondDisplayRow) =>
        firstDisplayRow == secondDisplayRow && first.Column == second.Column &&
        first.RowSpan == second.RowSpan && first.ColumnSpan == second.ColumnSpan &&
        first.Layer == second.Layer;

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
        var blinkStates = style.BlinkPresentation!;
        var foregroundImagePath = BlinkStateAnimationService.GetPrimaryForegroundImagePath(blinkStates, animationType,
            normalForegroundImagePath);
        var primary = CreateContentLayer(tile, currentTime, null,
            foregroundImagePath, style, true,
            !string.Equals(foregroundImagePath, normalForegroundImagePath,
                StringComparison.OrdinalIgnoreCase), displayRow, displayControlTime);
        if (LedMaskService.CreateInactiveDotLayer(_project!, tile) is { } inactiveDots)
            layers.Children.Add(inactiveDots);
        layers.Children.Add(primary.Root);
        var secondaryForegrounds = new List<FrameworkElement>();
        var customBlinkStates = animationType is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete &&
                                BlinkStateAnimationService.HasCustomStates(blinkStates);
        if (customBlinkStates && ForegroundImageContentService.CreateStandaloneImage(
                blinkStates.State2ForegroundImagePath, _project!, tile) is { } secondForeground)
        {
            secondForeground.Opacity = 0;
            primary.Root.Children.Add(secondForeground);
            secondaryForegrounds.Add(secondForeground);
        }
        var animationInterval = style.AnimationOverride is not null
            ? style.AnimationIntervalSeconds
            : TileAnimationEngine.GetIntervalSeconds(tile);
        var animationElapsed = TileAnimationEngine.GetElapsedSeconds(tile, frame, _project!,
            currentTime, displayControlTime, style);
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
        var usesMarquee = TileAnimationEngine.UsesMarquee(tile, animationType);
        if (!usesMarquee)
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
        if (usesMarquee && (primary.Text is not null || primary.ForegroundVisuals.Count > 0))
            StartMarquee(border, primary.Root, primary.Text, primary.ForegroundVisuals,
                TileAnimationEngine.GetScrollSpeed(tile), tile.TextAlignment, !frame.WaitForMarqueeCompletion,
                TileAnimationEngine.GetFrameElapsedSeconds(tile, frame, displayControlTime));
        switch (animationType)
        {
            case TileAnimationType.Blink:
                if (customBlinkStates)
                    BlinkStateAnimationService.Apply(tile, style, primary.Text, background,
                        primary.ForegroundVisuals, secondaryForegrounds, animationInterval, false, animationElapsed, _project);
                else
                    StartBlink(primary.Root, animationInterval, false, animationElapsed, BlinkTimingService.ResolveTile(tile, style));
                break;
            case TileAnimationType.BlinkDiscrete:
                if (customBlinkStates)
                    BlinkStateAnimationService.Apply(tile, style, primary.Text, background,
                        primary.ForegroundVisuals, secondaryForegrounds, animationInterval, true, animationElapsed, _project);
                else
                    StartBlink(primary.Root, animationInterval, true, animationElapsed, BlinkTimingService.ResolveTile(tile, style));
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
        bool forceWholeForegroundReplacement = false, int? displayRow = null, TimeSpan? displayControlTime = null)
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
                               : null), displayControlTime);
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
            style.BlinkPresentation!, animationType, normalForegroundPath);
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

    private FrameworkElement? CreateTimeGlyphPanel(BoardTile tile, BoardTextRun run,
        IReadOnlyList<TimeGlyphImage> glyphs, TimeSpan currentTime) =>
        TimeGlyphImageService.CreatePanel(tile, run, glyphs, _project!, currentTime);

    private void UpdateTexts(TimeSpan currentTime, TimeSpan displayControlTime)
    {
        if (_project is null || _scene is null) return;
        var refreshTiles = new HashSet<BoardTile>();
        foreach (var tile in _tileVisuals.Keys.ToList())
        {
            if (!_tileVisuals.TryGetValue(tile, out var visual)) continue;
            var value = string.Concat(tile.TextRuns.Select(run =>
                TileContentResolver.Resolve(run, _project, currentTime, tile.BlankLeadingHourZeroInTimeGlyphImages)));
            var textChanged = !Equals(visual.Text.Tag, value);
            var style = TileStyleResolver.Resolve(tile, _project, currentTime);
            var styleChanged = visual.Style != style;
            if (!Equals(visual.Style.ScopedBlinks, style.ScopedBlinks) ||
                (textChanged || styleChanged) && style.ScopedBlinks is not null)
            {
                refreshTiles.Add(tile);
                continue;
            }
            if ((textChanged || styleChanged) && visual.LedRasterized)
            {
                refreshTiles.Add(tile);
                continue;
            }
            if ((textChanged || styleChanged) &&
                (tile.UseTimeGlyphForegroundImages || tile.UseDelayGlyphForegroundImages))
            {
                refreshTiles.Add(tile);
                continue;
            }
            var animationType = style.AnimationOverride ?? tile.AnimationType;
            var animationInterval = style.AnimationOverride is not null ? style.AnimationIntervalSeconds : TileAnimationEngine.GetIntervalSeconds(tile);
            var backgroundImagePath = TileImageResolver.ResolveBackgroundPath(tile, _project, currentTime);
            var foregroundImagePath = BlinkStateAnimationService.GetPrimaryForegroundImagePath(style.BlinkPresentation!, animationType,
                TileImageResolver.ResolveForegroundPath(tile, _project, currentTime));
            if (!string.Equals(visual.BackgroundImagePath, backgroundImagePath, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(visual.ForegroundImagePath, foregroundImagePath, StringComparison.OrdinalIgnoreCase))
            {
                refreshTiles.Add(tile);
                continue;
            }
            if (visual.AnimationType != animationType || Math.Abs(visual.AnimationIntervalSeconds - animationInterval) > 0.001)
            {
                refreshTiles.Add(tile);
                continue;
            }
            if ((styleChanged || textChanged && BlinkStateAnimationService.HasCustomStates(style.BlinkPresentation!)) &&
                animationType is TileAnimationType.Blink or TileAnimationType.BlinkDiscrete)
            {
                refreshTiles.Add(tile);
                continue;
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
                if (!TileAnimationEngine.UsesMarquee(tile, animationType))
                    LedMaskService.SnapContentOrigin(_project, tile, visual.Text, visual.Root);
                _tileVisuals[tile] = visual with { Style = style };
            }
            if ((textChanged || styleChanged) && TileAnimationEngine.UsesMarquee(tile, animationType))
                StartMarquee(visual.Viewport, visual.Root, visual.Text, visual.ForegroundVisuals,
                    TileAnimationEngine.GetScrollSpeed(tile), tile.TextAlignment, !visual.WaitForMarqueeCompletion,
                    TileAnimationEngine.GetFrameElapsedSeconds(tile, visual.Frame, displayControlTime));
        }
        if (refreshTiles.Count > 0)
            Render(currentTime, displayControlTime, preserveUnchangedTiles: true, refreshTiles: refreshTiles);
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
        double elapsedSeconds = 0, BoardTile? tile = null)
    {
        if (tile is not null && BlinkTimingService.HasCustomTiming(tile))
        {
            var custom = BlinkTimingService.CreateOpacity(tile, interval, discrete);
            var customClock = (AnimationClock)custom.CreateClock(true);
            content.ApplyAnimationClock(OpacityProperty, customClock);
            SeekAnimationClock(customClock, elapsedSeconds, custom.Duration.TimeSpan.TotalSeconds, true);
            return;
        }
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
            hash.Add(tile.BlankLeadingHourZeroInTimeGlyphImages);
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
                foreach (var entry in run.ValueBlinkPresentations.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    hash.Add(entry.Key);
                    hash.Add(entry.Value);
                }
                hash.Add(ProjectStore.ResolveTextPresentation(run, project, currentTime));
            }
        }
        return hash.ToHashCode();
    }

    private sealed record ContentLayer(Grid Root, TextBlock? Text, IReadOnlyList<FrameworkElement> ForegroundVisuals);
    private sealed record RenderedTileElements(Border Background, Border Foreground,
        BoardFrame Frame, int DisplayRow);
    private sealed record TileVisual(Border Viewport, Border Background, Grid Root, TextBlock Text,
        BoardFrame Frame, TileAnimationType AnimationType, double AnimationIntervalSeconds, bool WaitForMarqueeCompletion,
        EffectiveTileStyle Style, string? BackgroundImagePath, string? ForegroundImagePath,
        IReadOnlyList<FrameworkElement> ForegroundVisuals, bool LedRasterized);
}
