using System.Text.Json;
using System.IO;
using DepartureBoardMaker.Models;

namespace DepartureBoardMaker.Services;

[Flags]
public enum TextTemplateApplyParts
{
    None = 0,
    Template = 1 << 0,
    FontFamily = 1 << 1,
    FontSize = 1 << 2,
    TextColor = 1 << 3,
    Bold = 1 << 4,
    CharacterSpacing = 1 << 5,
    PrefixSuffix = 1 << 6,
    BreakBefore = 1 << 7,
    VerticalCharacterSpacing = 1 << 8,
    BaselineOffset = 1 << 9,
    All = Template | FontFamily | FontSize | TextColor | Bold | CharacterSpacing |
          PrefixSuffix | BreakBefore | VerticalCharacterSpacing | BaselineOffset
}

public static class ProjectStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public static string Serialize(BoardProject project)
    {
        Normalize(project);
        return JsonSerializer.Serialize(project, Options);
    }

    public static BoardProject Deserialize(string json)
    {
        var project = JsonSerializer.Deserialize<BoardProject>(json, Options)
            ?? throw new InvalidDataException("プロジェクトを読み込めませんでした。");
        Normalize(project);
        return project;
    }

    public static void Normalize(BoardProject project)
    {
        ProjectPathService.ResolvePaths(project);
        project.OudiaFilePath ??= "";
        project.OudiaDiagramName ??= "";
        project.OudiaStationName ??= "";
        project.OudiaDirection = project.OudiaDirection is "上り" or "下り" ? project.OudiaDirection : "下り";
        project.Departures ??= [];
        project.TrainTypeDisplayRules ??= [];
        project.DeparturePhaseRules ??= [];
        foreach (var rule in project.DeparturePhaseRules)
        {
            if (!Enum.IsDefined(rule.Target)) rule.Target = DeparturePhaseTarget.All;
            if (!Enum.IsDefined(rule.TimeBasis)) rule.TimeBasis = DeparturePhaseTimeBasis.Departure;
            rule.Platform1 ??= "";
            rule.Platform2 ??= "";
        }
        foreach (var departure in project.Departures)
        {
            departure.SourceKey ??= "";
            departure.Remarks ??= "";
            if (departure.DelaySeconds == 0 && departure.DelayMinutes > 0)
                departure.DelaySeconds = departure.DelayMinutes * 60;
            departure.DelaySeconds = Math.Clamp(departure.DelaySeconds, 0, 86400);
            departure.DelayMinutes = departure.DelaySeconds / 60;
        }
        var boundaryTicks = project.ServiceDayBoundary.Ticks % TimeSpan.TicksPerDay;
        if (boundaryTicks < 0) boundaryTicks += TimeSpan.TicksPerDay;
        project.ServiceDayBoundary = new TimeSpan(boundaryTicks);
        project.PassingDestinationText ??= "通過";
        project.DelayDisplayThresholdMinutes = Math.Clamp(project.DelayDisplayThresholdMinutes, 0, 1440);
        project.MajorDelayThresholdMinutes = Math.Clamp(project.MajorDelayThresholdMinutes, 0, 1440);
        project.MinimumConsecutivePassingCount = Math.Clamp(project.MinimumConsecutivePassingCount, 2, 99);
        project.LedScale = Math.Clamp(project.LedScale, 2, 16);
        project.LedDotDiameter = Math.Clamp(project.LedDotDiameter, 0.1, 1);
        if (!Enum.IsDefined(project.LedAppearance)) project.LedAppearance = LedAppearanceMode.Standard;
        if (!Enum.IsDefined(project.LedDotShape)) project.LedDotShape = LedDotShape.Circle;
        project.LedInactiveDotBrightness = Math.Clamp(project.LedInactiveDotBrightness, 0, 0.4);
        project.LedGlowIntensity = Math.Clamp(project.LedGlowIntensity, 0, 1);
        for (var index = 0; index < project.RowHeights.Count; index++)
            project.RowHeights[index] = Math.Max(1, Math.Round(project.RowHeights[index], MidpointRounding.AwayFromZero));
        for (var index = 0; index < project.ColumnWidths.Count; index++)
            project.ColumnWidths[index] = Math.Max(1, Math.Round(project.ColumnWidths[index], MidpointRounding.AwayFromZero));
        foreach (var scene in project.Scenes) Normalize(scene);
        MigrateStationNameTemplatesAndPresentations(project);
    }

    public static void Normalize(BoardScene scene)
    {
        scene.PeriodicFrames ??= [];
        if (scene.Frames.Count == 0)
            scene.Frames.Add(new BoardFrame { Name = "表示 1", Tiles = scene.Tiles });
        foreach (var frame in scene.Frames)
            NormalizeFrame(frame);
        foreach (var frame in scene.PeriodicFrames)
            NormalizeFrame(frame, periodic: true);
    }

    private static void NormalizeFrame(BoardFrame frame, bool periodic = false)
    {
        frame.DurationSeconds = Math.Clamp(frame.DurationSeconds, 0.2, 3600);
        frame.PeriodicIntervalSeconds = Math.Clamp(frame.PeriodicIntervalSeconds, frame.DurationSeconds, 86400);
        frame.PeriodicPriority = Math.Clamp(frame.PeriodicPriority, -10000, 10000);
        frame.TargetRow = Math.Max(-1, frame.TargetRow);
        if (frame.TargetRow < 0) frame.ShiftRowsDownOnInterrupt = false;
        frame.ShiftRowsDownCount = Math.Clamp(frame.ShiftRowsDownCount, 1, 10000);
        frame.SyncTargetRow = periodic ? -1 : Math.Max(-1, frame.SyncTargetRow);
        frame.RequiredPhaseRuleId = periodic ? "" : frame.RequiredPhaseRuleId ?? "";
        frame.SyncTargetFrameId = periodic ? "" : frame.SyncTargetFrameId ?? "";
        foreach (var tile in frame.Tiles) Normalize(tile);
    }

    public static void Normalize(BoardTile tile)
    {
        tile.ImagePathsByValue ??= [];
        tile.ForegroundImagePathsByValue ??= [];
        tile.ImagePathsByContent ??= [];
        tile.ForegroundImagePathsByContent ??= [];
        tile.TimeGlyphForegroundImagePaths ??= [];
        tile.DelayGlyphForegroundImagePaths ??= [];
        if (string.IsNullOrWhiteSpace(tile.DelayGlyphPrefixImagePath)) tile.DelayGlyphPrefixImagePath = null;
        if (string.IsNullOrWhiteSpace(tile.DelayGlyphSuffixImagePath)) tile.DelayGlyphSuffixImagePath = null;
        tile.DelayGlyphMaximumDigits = tile.DelayGlyphMaximumDigits <= 0
            ? 2
            : Math.Clamp(tile.DelayGlyphMaximumDigits, 1, 6);
        tile.AnimationState1TextColor ??= "";
        tile.AnimationState1BackgroundColor ??= "";
        tile.AnimationState1ForegroundImagePath ??= "";
        tile.AnimationState2TextColor ??= "";
        tile.AnimationState2BackgroundColor ??= "";
        tile.AnimationState2ForegroundImagePath ??= "";
        if (!Enum.IsDefined(tile.TextAlignment)) tile.TextAlignment = TileTextAlignment.Center;
        if (tile.TextRuns.Count == 0)
        {
            tile.TextRuns.Add(new BoardTextRun
            {
                Name = "文字 1", Text = tile.Text, ContentSource = tile.ContentSource,
                DepartureOffset = tile.DepartureOffset, Prefix = tile.Prefix, Suffix = tile.Suffix,
                FontSize = tile.FontSize, TextColor = tile.TextColor
            });
        }
        foreach (var run in tile.TextRuns)
        {
            run.ValueTemplates ??= [];
            run.ValueBlinkPresentations ??= [];
            run.ValuePresentations ??= [];
            run.FontSize = Math.Max(6, run.FontSize);
            if (string.IsNullOrWhiteSpace(run.FontFamily)) run.FontFamily = "Yu Gothic UI";
            run.CharacterSpacing = Math.Clamp(run.CharacterSpacing, -100, 100);
            run.VerticalCharacterSpacing = Math.Clamp(run.VerticalCharacterSpacing, -100, 100);
            run.BaselineOffset = Math.Clamp(run.BaselineOffset, -1000, 1000);
            run.CharacterSpacingOverrides ??= "";
            foreach (var presentation in run.ValuePresentations.Values)
            {
                presentation.Prefix ??= "";
                presentation.Suffix ??= "";
                presentation.FontFamily = string.IsNullOrWhiteSpace(presentation.FontFamily)
                    ? "Yu Gothic UI" : presentation.FontFamily;
                presentation.FontSize = Math.Max(6, presentation.FontSize);
                presentation.TextColor = string.IsNullOrWhiteSpace(presentation.TextColor)
                    ? "#FFFFA000" : presentation.TextColor;
                presentation.CharacterSpacing = Math.Clamp(presentation.CharacterSpacing, -100, 100);
                presentation.VerticalCharacterSpacing = Math.Clamp(presentation.VerticalCharacterSpacing, -100, 100);
                presentation.BaselineOffset = Math.Clamp(presentation.BaselineOffset, -1000, 1000);
                presentation.CharacterSpacingOverrides ??= "";
            }
        }
        SyncLegacyText(tile);
    }

    public static void SyncLegacyText(BoardTile tile)
    {
        if (tile.TextRuns.FirstOrDefault() is not { } run) return;
        tile.Text = run.Text;
        tile.ContentSource = run.ContentSource;
        tile.DepartureOffset = run.DepartureOffset;
        tile.Prefix = run.Prefix;
        tile.Suffix = run.Suffix;
        tile.FontSize = run.FontSize;
        tile.TextColor = run.TextColor;
    }

    public static int ApplyTextTemplateToAllMatchingCells(BoardProject project, BoardTextRun source,
        TimeSpan? currentTime = null, TextTemplateApplyParts parts = TextTemplateApplyParts.All,
        BoardFrame? frameScope = null)
    {
        if (parts == TextTemplateApplyParts.None) return 0;
        var changed = 0;
        source.ValueTemplates ??= [];
        var effectiveTime = currentTime ?? TimeSpan.Zero;
        var isDepartureSource = UsesDeparture(source.ContentSource);
        var sourceKey = TileContentResolver.GetTemplateKey(source, project, effectiveTime);
        if (isDepartureSource && string.IsNullOrEmpty(sourceKey)) return 0;
        var sourceHasMappedTemplate = source.ValueTemplates.TryGetValue(sourceKey, out var mappedTemplate);
        var sourceUsesTemplate = source.ValueTemplates.Count > 0 ? sourceHasMappedTemplate : source.UseCustomText;
        var sourceTemplate = sourceHasMappedTemplate ? mappedTemplate ?? "" : source.Text ?? "";
        var applyTemplate = parts.HasFlag(TextTemplateApplyParts.Template);
        var applyPresentation = (parts & ~TextTemplateApplyParts.Template) != TextTemplateApplyParts.None;
        var sourcePresentation = ResolveTextPresentation(source, project, effectiveTime);
        var allFrames = project.Scenes.SelectMany(scene => scene.Frames.Concat(scene.PeriodicFrames)).ToList();
        var resolvedFrameScope = frameScope ?? allFrames.FirstOrDefault(frame =>
            frame.Tiles.Any(tile => tile.TextRuns.Any(run => ReferenceEquals(run, source))));
        var targetFrames = resolvedFrameScope is null ? allFrames : [resolvedFrameScope];
        foreach (var tile in targetFrames.SelectMany(frame => frame.Tiles))
        {
            Normalize(tile);
            foreach (var target in tile.TextRuns.Where(target =>
                         !ReferenceEquals(target, source) && target.ContentSource == source.ContentSource))
            {
                if (isDepartureSource && !string.IsNullOrEmpty(sourceKey))
                {
                    // 現在そのセルに出ている列車ではなく、テンプレート元の値をキーに全セルへ登録する。
                    // 別の行先・種別を表示中のセルにも安全に保持でき、将来その値へ切り替わった時だけ適用される。
                    var targetKey = TileContentResolver.GetTemplateKey(target, project, effectiveTime);
                    var currentlyMatches = string.Equals(targetKey, sourceKey, StringComparison.Ordinal);
                    if (applyTemplate || (applyPresentation && !currentlyMatches))
                    {
                        var template = applyTemplate
                            ? sourceUsesTemplate ? sourceTemplate : "{value}"
                            : target.ValueTemplates.GetValueOrDefault(sourceKey, "{value}");
                        if (applyTemplate && !sourceUsesTemplate && !applyPresentation)
                            target.ValueTemplates.Remove(sourceKey);
                        else
                            target.ValueTemplates[sourceKey] = template;
                    }
                    target.UseCustomText = target.ValueTemplates.Count > 0;
                    if (applyPresentation)
                    {
                        var targetPresentation = target.ValuePresentations.TryGetValue(sourceKey, out var existing)
                            ? existing with { }
                            : CaptureTextPresentation(target);
                        CopyTextPresentation(sourcePresentation, targetPresentation, parts);
                        target.ValuePresentations[sourceKey] = targetPresentation;
                    }
                }
                else
                {
                    if (applyTemplate)
                    {
                        target.Text = source.Text;
                        target.UseCustomText = source.UseCustomText;
                    }
                    if (applyPresentation) CopyTextPresentation(sourcePresentation, target, parts);
                }
                if (applyTemplate) target.Name = source.Name;
                changed++;
            }
            SyncLegacyText(tile);
        }
        return changed;
    }

    public static int ApplyTextTemplateToAllValues(BoardProject project, BoardTextRun source,
        TimeSpan currentTime, TextTemplateApplyParts parts = TextTemplateApplyParts.All)
    {
        if (parts == TextTemplateApplyParts.None || source.ContentSource == TileContentSource.StaticText) return 0;
        source.ValueTemplates ??= [];
        source.ValuePresentations ??= [];
        var sourceKey = TileContentResolver.GetTemplateKey(source, project, currentTime);
        if (string.IsNullOrEmpty(sourceKey)) return 0;
        var keys = TileContentResolver.GetAllTemplateKeys(source, project, currentTime)
            .Concat(source.ValueTemplates.Keys)
            .Concat(source.ValuePresentations.Keys)
            .Append(sourceKey)
            .Where(key => !string.IsNullOrEmpty(key))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var sourceHasMappedTemplate = source.ValueTemplates.TryGetValue(sourceKey, out var mappedTemplate);
        var sourceUsesTemplate = source.ValueTemplates.Count > 0 ? sourceHasMappedTemplate : source.UseCustomText;
        var sourceTemplate = sourceHasMappedTemplate ? mappedTemplate ?? "" : source.Text ?? "";
        var sourcePresentation = ResolveTextPresentation(source, project, currentTime);
        if (parts.HasFlag(TextTemplateApplyParts.Template))
        {
            // このセルの既定テンプレートにすることで、今後OuDiaから新しい値が追加されても適用する。
            source.Text = sourceTemplate;
            source.ValueTemplates.Clear();
            source.UseCustomText = sourceUsesTemplate;
        }
        if ((parts & ~TextTemplateApplyParts.Template) != TextTemplateApplyParts.None)
        {
            CopyTextPresentation(sourcePresentation, source, parts);
            foreach (var presentation in source.ValuePresentations.Values)
                CopyTextPresentation(sourcePresentation, presentation, parts);
        }
        return keys.Count;
    }

    public static int ApplyImagesToAllMatchingCells(BoardProject project, BoardTile sourceTile,
        BoardTextRun sourceRun, TimeSpan currentTime, string backgroundPath, string foregroundPath,
        bool applyBackground, bool applyForeground, BoardFrame? frameScope = null)
    {
        if (!applyBackground && !applyForeground) return 0;
        var sourceTemplateKey = sourceRun.ContentSource == TileContentSource.StaticText
            ? TileContentResolver.Resolve(sourceRun, project, currentTime)
            : TileContentResolver.GetTemplateKey(sourceRun, project, currentTime);
        if (string.IsNullOrEmpty(sourceTemplateKey)) return 0;
        var valueKey = TileImageResolver.GetValueKey(sourceRun.ContentSource, sourceTemplateKey);
        var allFrames = project.Scenes.SelectMany(scene => scene.Frames.Concat(scene.PeriodicFrames)).ToList();
        var resolvedFrameScope = frameScope ?? allFrames.FirstOrDefault(frame => frame.Tiles.Contains(sourceTile));
        var targetFrames = resolvedFrameScope is null ? allFrames : [resolvedFrameScope];
        var changed = 0;
        foreach (var targetTile in targetFrames.SelectMany(frame => frame.Tiles)
                     .Where(tile => !ReferenceEquals(tile, sourceTile) &&
                                    tile.TextRuns.Any(run => run.ContentSource == sourceRun.ContentSource)))
        {
            Normalize(targetTile);
            targetTile.UseContentSpecificImages = true;
            if (applyBackground) targetTile.ImagePathsByValue[valueKey] = backgroundPath;
            if (applyForeground) targetTile.ForegroundImagePathsByValue[valueKey] = foregroundPath;
            changed++;
        }
        return changed;
    }

    public static void ApplyBlinkPresentationToMatchingCells(BoardFrame frame, BoardTextRun source,
        string value, BlinkStatePresentation presentation)
    {
        foreach (var tile in frame.Tiles)
        {
            Normalize(tile);
            foreach (var run in tile.TextRuns.Where(run => run.ContentSource == source.ContentSource))
                run.ValueBlinkPresentations[value] = presentation with { };
        }
    }

    public static void ApplyBlinkPresentationToAllValues(BoardProject project, BoardTextRun run,
        TimeSpan currentTime, BlinkStatePresentation presentation)
    {
        var values = TileContentResolver.GetAllTemplateKeys(run, project, currentTime)
            .Concat(run.ValueBlinkPresentations.Keys).Where(value => value.Length > 0).Distinct().ToList();
        foreach (var value in values)
            run.ValueBlinkPresentations[value] = presentation with { };
    }

    public static int ApplyTileToAllFrames(BoardScene scene, BoardFrame sourceFrame, BoardTile sourceTile)
    {
        Normalize(scene);
        Normalize(sourceTile);
        var row2 = sourceTile.Row + Math.Max(1, sourceTile.RowSpan) - 1;
        var column2 = sourceTile.Column + Math.Max(1, sourceTile.ColumnSpan) - 1;
        var changed = 0;
        foreach (var frame in scene.Frames.Concat(scene.PeriodicFrames)
                     .Where(frame => !ReferenceEquals(frame, sourceFrame)))
        {
            frame.Tiles.RemoveAll(tile =>
                tile.Row <= row2 && tile.Row + Math.Max(1, tile.RowSpan) - 1 >= sourceTile.Row &&
                tile.Column <= column2 && tile.Column + Math.Max(1, tile.ColumnSpan) - 1 >= sourceTile.Column);
            frame.Tiles.Add(CloneTile(sourceTile));
            changed++;
        }
        return changed;
    }

    private static BoardTile CloneTile(BoardTile tile)
    {
        var clone = JsonSerializer.Deserialize<BoardTile>(JsonSerializer.Serialize(tile, Options), Options)
            ?? throw new InvalidDataException("セルを複製できませんでした。");
        foreach (var run in clone.TextRuns) run.Id = Guid.NewGuid().ToString("N");
        Normalize(clone);
        return clone;
    }

    public static int ApplyImagesToAllValues(BoardProject project, BoardTile tile, BoardTextRun run,
        TimeSpan currentTime, string backgroundPath, string foregroundPath,
        bool applyBackground, bool applyForeground)
    {
        if (!applyBackground && !applyForeground) return 0;
        Normalize(tile);
        var templateKeys = TileContentResolver.GetAllTemplateKeys(run, project, currentTime).ToList();
        var currentKey = run.ContentSource == TileContentSource.StaticText
            ? TileContentResolver.Resolve(run, project, currentTime)
            : TileContentResolver.GetTemplateKey(run, project, currentTime);
        if (!string.IsNullOrEmpty(currentKey)) templateKeys.Add(currentKey);
        var valueKeys = templateKeys.Where(key => !string.IsNullOrEmpty(key))
            .Distinct(StringComparer.Ordinal)
            .Select(key => TileImageResolver.GetValueKey(run.ContentSource, key))
            .ToList();
        tile.UseContentSpecificImages = true;
        // セルの既定画像へ設定して既存の値別指定を消すことで、将来追加される表示値にも適用する。
        if (applyBackground)
        {
            tile.ImagePath = string.IsNullOrWhiteSpace(backgroundPath) ? null : backgroundPath;
            tile.ImagePathsByValue.Clear();
            tile.ImagePathsByContent.Clear();
        }
        if (applyForeground)
        {
            tile.ForegroundImagePath = string.IsNullOrWhiteSpace(foregroundPath) ? null : foregroundPath;
            tile.ForegroundImagePathsByValue.Clear();
            tile.ForegroundImagePathsByContent.Clear();
        }
        return valueKeys.Count;
    }

    /// <summary>
    /// 「表示テンプレートと文字書式を全セルへ適用」で選択された文字要素の設定を複製する。
    /// 表示する列車を決めるContentSource/DepartureOffsetと、要素固有のIdは変更しない。
    /// </summary>
    public static BoardTextPresentation CaptureTextPresentation(BoardTextRun run) => new()
    {
        BreakBefore = run.BreakBefore,
        Prefix = run.Prefix,
        Suffix = run.Suffix,
        FontFamily = run.FontFamily,
        FontSize = run.FontSize,
        TextColor = run.TextColor,
        Bold = run.Bold,
        CharacterSpacing = run.CharacterSpacing,
        VerticalCharacterSpacing = run.VerticalCharacterSpacing,
        BaselineOffset = run.BaselineOffset,
        CharacterSpacingOverrides = run.CharacterSpacingOverrides
    };

    public static BoardTextPresentation ResolveTextPresentation(
        BoardTextRun run, BoardProject project, TimeSpan currentTime)
    {
        run.ValuePresentations ??= [];
        if (!UsesValueSpecificPresentation(run.ContentSource))
            return CaptureTextPresentation(run);
        var key = TileContentResolver.GetTemplateKey(run, project, currentTime);
        return !string.IsNullOrEmpty(key) && run.ValuePresentations.TryGetValue(key, out var presentation)
            ? presentation
            : CaptureTextPresentation(run);
    }

    /// <summary>駅名の書式はOuDiaの駅ごとに分けず、セル共通の書式として扱う。</summary>
    public static bool UsesValueSpecificPresentation(TileContentSource source) =>
        source is not TileContentSource.StaticText and not TileContentSource.StationName;

    /// <summary>駅名の表示文字列テンプレートも駅ごとに分けず、セル共通として扱う。</summary>
    public static bool UsesValueSpecificTemplate(TileContentSource source) =>
        source is not TileContentSource.StaticText and not TileContentSource.StationName;

    private static void MigrateStationNameTemplatesAndPresentations(BoardProject project)
    {
        foreach (var run in project.Scenes
                     .SelectMany(scene => scene.Frames.Concat(scene.PeriodicFrames))
                     .SelectMany(frame => frame.Tiles)
                     .SelectMany(tile => tile.TextRuns)
                     .Where(run => run.ContentSource == TileContentSource.StationName))
        {
            if (run.ValueTemplates.Count > 0)
            {
                var template = !string.IsNullOrEmpty(project.OudiaStationName) &&
                               run.ValueTemplates.TryGetValue(project.OudiaStationName, out var currentTemplate)
                    ? currentTemplate
                    : run.ValueTemplates.Values.First();
                run.Text = template;
                run.UseCustomText = true;
                run.ValueTemplates.Clear();
            }
            if (run.ValuePresentations.Count > 0)
            {
                var presentation = !string.IsNullOrEmpty(project.OudiaStationName) &&
                                   run.ValuePresentations.TryGetValue(project.OudiaStationName, out var currentPresentation)
                    ? currentPresentation
                    : run.ValuePresentations.Values.First();
                ApplyTextPresentation(run, presentation);
                run.ValuePresentations.Clear();
            }
        }
    }

    public static void ApplyTextPresentation(BoardTextRun target, BoardTextPresentation presentation)
    {
        target.BreakBefore = presentation.BreakBefore;
        target.Prefix = presentation.Prefix;
        target.Suffix = presentation.Suffix;
        target.FontFamily = presentation.FontFamily;
        target.FontSize = presentation.FontSize;
        target.TextColor = presentation.TextColor;
        target.Bold = presentation.Bold;
        target.CharacterSpacing = presentation.CharacterSpacing;
        target.VerticalCharacterSpacing = presentation.VerticalCharacterSpacing;
        target.BaselineOffset = presentation.BaselineOffset;
        target.CharacterSpacingOverrides = presentation.CharacterSpacingOverrides;
    }

    private static void CopyTextPresentation(BoardTextPresentation source, BoardTextRun target, TextTemplateApplyParts parts)
    {
        var presentation = CaptureTextPresentation(target);
        CopyTextPresentation(source, presentation, parts);
        ApplyTextPresentation(target, presentation);
    }

    private static void CopyTextPresentation(
        BoardTextPresentation source, BoardTextPresentation target, TextTemplateApplyParts parts)
    {
        if (parts.HasFlag(TextTemplateApplyParts.BreakBefore)) target.BreakBefore = source.BreakBefore;
        if (parts.HasFlag(TextTemplateApplyParts.PrefixSuffix))
        {
            target.Prefix = source.Prefix;
            target.Suffix = source.Suffix;
        }
        if (parts.HasFlag(TextTemplateApplyParts.FontFamily)) target.FontFamily = source.FontFamily;
        if (parts.HasFlag(TextTemplateApplyParts.FontSize)) target.FontSize = source.FontSize;
        if (parts.HasFlag(TextTemplateApplyParts.TextColor)) target.TextColor = source.TextColor;
        if (parts.HasFlag(TextTemplateApplyParts.Bold)) target.Bold = source.Bold;
        if (parts.HasFlag(TextTemplateApplyParts.CharacterSpacing))
        {
            target.CharacterSpacing = source.CharacterSpacing;
            target.CharacterSpacingOverrides = source.CharacterSpacingOverrides;
        }
        if (parts.HasFlag(TextTemplateApplyParts.VerticalCharacterSpacing))
            target.VerticalCharacterSpacing = source.VerticalCharacterSpacing;
        if (parts.HasFlag(TextTemplateApplyParts.BaselineOffset))
            target.BaselineOffset = source.BaselineOffset;
    }

    private static bool UsesDeparture(TileContentSource source) => source is
        TileContentSource.DepartureTime or TileContentSource.TrainType or TileContentSource.Destination or
        TileContentSource.Platform or TileContentSource.TrainNumber or TileContentSource.TrainName or
        TileContentSource.TrainNameNumber or TileContentSource.Summary or TileContentSource.DelayStatus or
        TileContentSource.DelayDuration or TileContentSource.DelayOrDepartureTime or
        TileContentSource.DeparturePhase or TileContentSource.FormationCars or TileContentSource.Remarks or
        TileContentSource.PlatformLeftArrow or TileContentSource.PlatformRightArrow;

    public static BoardScene CloneScene(BoardScene scene)
    {
        Normalize(scene);
        var clone = JsonSerializer.Deserialize<BoardScene>(JsonSerializer.Serialize(scene, Options), Options)
            ?? throw new InvalidDataException("シーンを複製できませんでした。");
        Normalize(clone);
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Name += " のコピー";
        foreach (var frame in clone.Frames) frame.Id = Guid.NewGuid().ToString("N");
        foreach (var frame in clone.PeriodicFrames) frame.Id = Guid.NewGuid().ToString("N");
        return clone;
    }

    public static BoardFrame CloneFrame(BoardFrame frame)
    {
        var clone = JsonSerializer.Deserialize<BoardFrame>(JsonSerializer.Serialize(frame, Options), Options)
            ?? throw new InvalidDataException("フレームを複製できませんでした。");
        clone.Id = Guid.NewGuid().ToString("N");
        clone.Name += " のコピー";
        foreach (var tile in clone.Tiles) Normalize(tile);
        return clone;
    }
    public static async Task SaveAsync(string path, BoardProject project)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var json = System.Text.Json.Nodes.JsonNode.Parse(Serialize(project))!;
        if (project.UseRelativePaths) ProjectPathService.Relativize(json, directory);
        await File.WriteAllTextAsync(path, json.ToJsonString(Options));
        project.ProjectDirectory = directory;
    }

    public static async Task<BoardProject> LoadAsync(string path)
    {
        var project = JsonSerializer.Deserialize<BoardProject>(await File.ReadAllTextAsync(path), Options)
            ?? throw new InvalidDataException("プロジェクトを読み込めませんでした。");
        project.ProjectDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Normalize(project);
        return project;
    }
}
