using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DepartureBoardMaker;
using DepartureBoardMaker.Models;
using DepartureBoardMaker.Services;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length >= 2)
        {
            RenderBoardFixture(args[0], args[1], args.Length >= 3 && TimeSpan.TryParse(args[2], out var time)
                ? time : TimeSpan.FromHours(17.5));
            return;
        }
        var scene = new BoardScene
        {
            Name = "UI確認",
            Tiles =
            [
                new BoardTile
                {
                    Row = 0, Column = 0,
                    TextRuns =
                    [
                        new BoardTextRun { Text = "表示", TextColor = "#FFFF0000", FontFamily = "Meiryo" },
                        new BoardTextRun { Text = "確認", BreakBefore = true, TextColor = "#FFFFFFFF", FontFamily = "Yu Gothic UI" }
                    ]
                },
                new BoardTile { Text = "高さに収まるスクロール表示", Row = 1, Column = 0, AnimationType = TileAnimationType.Marquee }
            ]
        };
        var project = new BoardProject
        {
            Rows = 2,
            Columns = 1,
            RowHeights = [38, 24],
            ColumnWidths = [420],
            LedModeEnabled = true,
            LedScale = 4,
            Scenes = [scene],
            Rules = [new DisplayRule { Name = "終日", SceneId = scene.Id }]
        };

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        ValidateRenderingCompatibilityDetection();
        ValidateChromeRemoteDesktopConnectionDetection();
        ValidateInlineMarkup();
        ValidatePathsBlinkAndMonospacedSpacing();
        ValidateLedPixelAlignmentAndForegroundReplacement();
        ValidateBlinkStateStyles();
        ValidateValueSpecificBlinkPresentation();
        ValidateStateBlinkClockAcrossNormalFrames();
        ValidateArrowBlinkDuringApproach();
        ValidatePhaseBlinkAcrossDisplayFrames();
        ValidatePhaseBlinkWithMarquee();
        ValidateMixedDeparturePhaseBlink();
        ValidateSvgAndTimeGlyphImages();
        ValidateMarqueeWaitDuration();
        ValidateUnchangedMarqueeIsRetainedAcrossOtherRowSwitch();
        ValidateInterruptedRowIsShiftedWithSameTileInstance();
        ValidateStandardDepartureBoardTemplate();
        var timeline = new TimelineWindow(project, () => { }, () => { }) { Opacity = 0, ShowInTaskbar = false };
        var display = new DisplayWindow { Opacity = 0, ShowInTaskbar = false };
        var main = new MainWindow { Opacity = 0, ShowInTaskbar = false };
        timeline.Show();
        display.UpdateDisplay(project, scene, DateTime.Today.AddHours(10));
        display.Show();
        main.Show();
        ValidateManualTimeEntry(main);
        ValidateArbitrarySimulationSpeed(main);
        ValidateExternalTrainControlToggle(main);
        ValidateTemplateScopeButtonsAndOudiaUnlink(main);
        ValidateCellAddressSelection(main);

        var installedFonts = Fonts.SystemFontFamilies.Select(font => font.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var testFonts = new[]
            { "Yu Gothic UI", "HGDot_GothicB24-23", "JF Dot jiskan24", "JF Dot jiskan16" };
        foreach (var font in testFonts.Where(installedFonts.Contains))
        {
            var outputPath = Path.Combine(Path.GetTempPath(),
                $"departure-board-maker-led-font-{font.Replace(' ', '-')}.png");
            RenderLedFontSample(project, font, outputPath);
            Console.WriteLine($"OK: LEDフォント描画 {font} -> {outputPath}");
        }

        app.Dispatcher.BeginInvoke(() =>
        {
            timeline.Close();
            display.Close();
            main.Close();
            app.Shutdown();
        }, DispatcherPriority.ApplicationIdle);
        app.Run();

        if (MonitorService.GetMonitors().Count == 0)
            throw new InvalidOperationException("表示先モニターが検出されませんでした。");
        Console.WriteLine("OK: 編集画面、タイムライン画面、LED表示専用画面、モニター検出");
    }

    private static void ValidateRenderingCompatibilityDetection()
    {
        if (!RenderingCompatibilityService.ShouldUseSoftwareRendering(
                ["--software-rendering"], false) ||
            !RenderingCompatibilityService.ShouldUseSoftwareRendering(
                [], true) ||
            RenderingCompatibilityService.ShouldUseSoftwareRendering(
                [], false) ||
            RenderingCompatibilityService.ShouldUseSoftwareRendering(
                ["--hardware-rendering"], true))
            throw new InvalidOperationException("リモート操作環境の描画方式を正しく判定できませんでした。");
        Console.WriteLine("OK: Chromeリモートデスクトップ接続中だけソフトウェア描画");
    }

    private static void ValidateValueSpecificBlinkPresentation()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"departure-board-maker-blink-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var run = new BoardTextRun { ContentSource = TileContentSource.Destination };
            var tile = new BoardTile
            {
                AnimationType = TileAnimationType.BlinkDiscrete, TextRuns = [run],
                AnimationState1TextColor = "#FF0000FF"
            };
            run.ValueBlinkPresentations["東京"] = new BlinkStatePresentation(
                "#FFFF0000", "#FF111111", "tokyo-1.png", "#FF00FF00", "#FF222222", "tokyo-2.png");
            run.ValueBlinkPresentations["新宿"] = new BlinkStatePresentation();
            var neighboringRun = new BoardTextRun { ContentSource = TileContentSource.Destination };
            var frame = new BoardFrame { Tiles = [tile, new BoardTile { Column = 1, TextRuns = [neighboringRun] }] };
            var project = new BoardProject
            {
                ProjectDirectory = directory, Scenes = [new BoardScene { Frames = [frame] }],
                Departures = [
                    new Departure { DepartureTime = TimeSpan.FromHours(10), Destination = "東京" },
                    new Departure { DepartureTime = TimeSpan.FromHours(11), Destination = "新宿" },
                    new Departure { DepartureTime = TimeSpan.FromHours(12), Destination = "品川" }
                ]
            };
            ProjectStore.ApplyBlinkPresentationToMatchingCells(frame, run, "東京",
                run.ValueBlinkPresentations["東京"]);
            if (neighboringRun.ValueBlinkPresentations.Count != 1 ||
                !neighboringRun.ValueBlinkPresentations.ContainsKey("東京"))
                throw new InvalidOperationException("点滅テンプレートの一括適用が別の値に波及しました。");

            var path = Path.Combine(directory, "board.dbs");
            ProjectStore.SaveAsync(path, project).GetAwaiter().GetResult();
            if (!File.ReadAllText(path).Contains("\"State2ForegroundImagePath\": \"tokyo-2.png\"", StringComparison.Ordinal))
                throw new InvalidOperationException("点滅テンプレートの画像が相対パスで保存されません。");
            var restored = ProjectStore.LoadAsync(path).GetAwaiter().GetResult();
            var restoredTile = restored.Scenes[0].Frames[0].Tiles[0];
            var tokyo = TileStyleResolver.Resolve(restoredTile, restored, TimeSpan.FromMinutes(599));
            var shinjuku = TileStyleResolver.Resolve(restoredTile, restored, TimeSpan.FromMinutes(659));
            var shinagawa = TileStyleResolver.Resolve(restoredTile, restored, TimeSpan.FromMinutes(719));
            if (tokyo.BlinkPresentation != new BlinkStatePresentation(
                    "#FFFF0000", "#FF111111", Path.Combine(directory, "tokyo-1.png"),
                    "#FF00FF00", "#FF222222", Path.Combine(directory, "tokyo-2.png")) ||
                shinjuku.BlinkPresentation != new BlinkStatePresentation() ||
                shinagawa.BlinkPresentation?.State1TextColor != "#FF0000FF")
                throw new InvalidOperationException("行先別の点滅テンプレート、空の設定、または既存設定を復元できません。");
        }
        finally { Directory.Delete(directory, true); }
        Console.WriteLine("OK: 値別の点滅テンプレート、状態画像の相対パス、旧設定との互換");
    }

    private static void ValidateArrowBlinkDuringApproach()
    {
        var time = TimeSpan.FromHours(8);
        var phase = new DeparturePhaseRule { RelativeStartSeconds = -60, AnimationType = TileAnimationType.None };
        var departure = new Departure { DepartureTime = time.Add(TimeSpan.FromSeconds(30)), Platform = "1" };
        var project = new BoardProject
        {
            Departures = [departure], DeparturePhaseRules = [phase], LeftArrowPlatforms = "1", RightArrowPlatforms = "2"
        };
        var frame = new BoardFrame { RequiredPhaseRuleId = phase.Id };
        var normal = new BoardFrame();
        foreach (var (source, track, arrow) in new[]
        {
            (TileContentSource.PlatformLeftArrow, "1", "←"),
            (TileContentSource.PlatformRightArrow, "2", "→")
        })
        {
            departure.Platform = track;
            var run = new BoardTextRun { ContentSource = source };
            run.ValueBlinkPresentations[track] = new BlinkStatePresentation(State2ForegroundImagePath: "arrow.png");
            var tile = new BoardTile { AnimationType = TileAnimationType.BlinkDiscrete, TextRuns = [run] };
            var style = TileStyleResolver.Resolve(tile, project, time);
            var clock = TimeSpan.FromSeconds(17.5);
            if (style.AnimationOverride is not null || style.BlinkPresentation?.State2ForegroundImagePath != "arrow.png" ||
                TileContentResolver.Resolve(run, project, time) != arrow ||
                TileAnimationEngine.GetElapsedSeconds(tile, normal, project, time, clock, style) != 17.5 ||
                TileAnimationEngine.GetElapsedSeconds(tile, frame, project, time, clock, style) != 17.5)
                throw new InvalidOperationException("接近表示中の番線矢印の点滅、またはフレーム間の位相が失われました。");
            departure.Platform = track == "1" ? "2" : "1";
            if (TileStyleResolver.Resolve(tile, project, time).BlinkPresentation?.State2ForegroundImagePath is not null)
                throw new InvalidOperationException("反対番線でも状態別矢印が表示されます。");
        }
        Console.WriteLine("OK: 接近表示中の左右矢印とフレーム切替に依存しない点滅位相");
    }

    private static void ValidateStandardDepartureBoardTemplate()
    {
        var main = new MainWindow();
        try
        {
            const System.Reflection.BindingFlags instancePrivate =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(MainWindow).GetMethod("CreateStandardTemplate_Click", instancePrivate)!
                .Invoke(main, [main, new RoutedEventArgs()]);
            var project = (BoardProject)typeof(MainWindow).GetField("_project", instancePrivate)!.GetValue(main)!;
            var tiles = project.Scenes.Single(scene => scene.IsDepartureBoard).Frames.Single().Tiles;
            if (project.Rows != 6 || project.Columns != 4 ||
                !project.ColumnWidths.SequenceEqual(new double[] { 140, 105, 300, 155 }) ||
                !tiles.Where(tile => tile.Row == 1).OrderBy(tile => tile.Column)
                    .Select(tile => tile.TextRuns.Single().Text).SequenceEqual(new[] { "種別", "時刻", "行先", "番線" }) ||
                tiles.Single(tile => tile.Row == 0 && tile.Column == 0).ColumnSpan != 3 ||
                tiles.Single(tile => tile.Row == 5).ColumnSpan != 4)
                throw new InvalidOperationException("標準発車標テンプレートの4列レイアウトが正しくありません。");
            var timeRuns = tiles.Where(tile => tile.Row is >= 2 and <= 4 && tile.Column == 1)
                .OrderBy(tile => tile.Row).Select(tile => tile.TextRuns.Single()).ToList();
            if (timeRuns.Any(run => run.ContentSource != TileContentSource.DepartureTime) ||
                !timeRuns.Select(run => run.DepartureOffset).SequenceEqual(new[] { 0, 1, 2 }))
                throw new InvalidOperationException("標準発車標テンプレートの3本分の時刻欄が正しくありません。");
        }
        finally { main.Close(); }
        Console.WriteLine("OK: 標準発車標の4列レイアウトと3本分の時刻欄");
    }

    private static void ValidateStateBlinkClockAcrossNormalFrames()
    {
        BoardTile MakeTile(string text) => new()
        {
            AnimationType = TileAnimationType.BlinkDiscrete,
            BlinkVisibleSeconds = 1, BlinkHiddenSeconds = 1,
            AnimationState1BackgroundColor = "#FFFF0000",
            AnimationState2BackgroundColor = "#FF0000FF",
            TextRuns = [new BoardTextRun { Text = text }]
        };
        var first = MakeTile("日本語");
        var second = MakeTile("English");
        var scene = new BoardScene
        {
            Frames = [new BoardFrame { DurationSeconds = 1, Tiles = [first] },
                new BoardFrame { DurationSeconds = 1, Tiles = [second] }]
        };
        var project = new BoardProject { Scenes = [scene], Rows = 1, Columns = 1 };
        var preview = new BoardPreviewControl();
        preview.ShowBoard(project, scene, TimeSpan.Zero, TimeSpan.FromSeconds(0.1));
        var visuals = (System.Collections.IDictionary)typeof(BoardPreviewControl)
            .GetField("_tileVisuals", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(preview)!;
        SolidColorBrush Background(BoardTile tile)
        {
            var visual = visuals[tile]!;
            return (SolidColorBrush)((Border)visual.GetType().GetProperty("Background")!.GetValue(visual)!).Background;
        }
        var before = Background(first);
        if (before.Color != Colors.Red)
            throw new InvalidOperationException("状態別点滅の最初の色を表示できません。");

        // 切替時に別の経過時刻を渡しても、描画側で同じ時計を引き継ぐ。
        preview.ShowBoard(project, scene, TimeSpan.Zero, TimeSpan.FromSeconds(1.1), checkLayout: false);
        WaitForDispatcherCondition(() => visuals.Contains(second), TimeSpan.FromSeconds(2),
            "状態別点滅の確認用フレームに切り替わりません。");
        var after = Background(second);
        if (after.Color != before.Color)
            throw new InvalidOperationException($"フレーム切替時に状態別点滅の色が飛びました: 切替前 {before.Color}、切替後 {after.Color}");
        var initialColor = after.Color;
        WaitForDispatcherCondition(() => after.Color != initialColor, TimeSpan.FromSeconds(2),
            "フレーム切替後に状態別点滅が進行しません。");
        if (after.Color != before.Color)
            throw new InvalidOperationException("切替前後の状態別点滅が同じ時計で進行していません。");
        Console.WriteLine("OK: 表示内容が変わるフレーム切替でも状態別点滅の時計が継続");
    }

    private static void ValidatePhaseBlinkAcrossDisplayFrames()
    {
        foreach (var animation in new[] { TileAnimationType.BlinkDiscrete, TileAnimationType.Blink })
        foreach (var custom in new[] { false, true })
        {
            BoardTile MakeTile() => new()
            {
                AnimationState1BackgroundColor = custom ? "#FF001122" : "",
                TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Destination }]
            };
            var firstTile = MakeTile();
            var secondTile = MakeTile();
            var first = new BoardFrame { DurationSeconds = 0.6, Tiles = [firstTile] };
            var second = new BoardFrame { DurationSeconds = 0.6, Tiles = [secondTile] };
            var scene = new BoardScene { Frames = [first, second] };
            var phase = new DeparturePhaseRule
            {
                RelativeStartSeconds = -60, RelativeEndSeconds = 0, AnimationType = animation,
                BlinkVisibleSeconds = 0.4, BlinkHiddenSeconds = 0.8
            };
            var project = new BoardProject
            {
                Rows = 1, Columns = 1, RowHeights = [40], ColumnWidths = [240], Scenes = [scene],
                DeparturePhaseRules = [phase],
                Departures = [new Departure { DepartureTime = TimeSpan.FromHours(10), Destination = "東京" }]
            };
            var simulation = TimeSpan.FromHours(10) - TimeSpan.FromSeconds(30);
            var preview = new BoardPreviewControl();
            preview.ShowBoard(project, scene, simulation, TimeSpan.FromSeconds(0.1));
            var visuals = (System.Collections.IDictionary)typeof(BoardPreviewControl)
                .GetField("_tileVisuals", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(preview)!;
            UIElement? previousText = null;
            if (custom)
            {
                var firstVisual = visuals[firstTile]!;
                var firstText = (UIElement)firstVisual.GetType().GetProperty("Text")!.GetValue(firstVisual)!;
                previousText = firstText;
                WaitForDispatcherCondition(() => firstText.Opacity < 0.4, TimeSpan.FromSeconds(2),
                    "運行フェーズの状態別点滅が消灯側へ進みません。");
            }
            preview.ShowBoard(project, scene, simulation, TimeSpan.FromSeconds(0.8), checkLayout: false);
            WaitForDispatcherCondition(() => visuals.Contains(secondTile), TimeSpan.FromSeconds(2),
                "点滅確認用の表示フレームへ切り替わりません。");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            var visual = visuals[secondTile]!;
            var target = (UIElement)visual.GetType().GetProperty(custom ? "Text" : "Root")!.GetValue(visual)!;
            if (custom)
            {
                var prior = (UIElement)previousText!;
                if (Math.Abs(target.Opacity - prior.Opacity) >= 0.01)
                    throw new InvalidOperationException($"点滅の時計が一致しません: {animation}, 旧={prior.Opacity}, 新={target.Opacity}");
            }
            else if (target.Opacity >= 0.7)
                throw new InvalidOperationException($"フレーム切替で運行フェーズの点滅が先頭へ戻りました: {animation}, 状態別={custom}, opacity={target.Opacity}");
            var elapsed = TileAnimationEngine.GetElapsedSeconds(secondTile, second, project, simulation,
                TimeSpan.FromSeconds(0.8));
            if (Math.Abs(elapsed - 0.7) > 0.001)
                throw new InvalidOperationException("運行フェーズの開始時刻が表示フレームに依存しています。");
            elapsed = TileAnimationEngine.GetElapsedSeconds(firstTile, first, project,
                simulation + TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(0.9));
            if (Math.Abs(elapsed - 0.8) > 0.001)
                throw new InvalidOperationException("運行フェーズの点滅がシミュレーション倍速の影響を受けています。");
            FrameSequenceEngine.GetActiveFrameSelections(scene, project, TimeSpan.FromHours(10.1), TimeSpan.FromSeconds(1));
            elapsed = TileAnimationEngine.GetElapsedSeconds(firstTile, first, project, simulation,
                TimeSpan.FromSeconds(1.1));
            if (elapsed != 0)
                throw new InvalidOperationException("終了後に再び入った運行フェーズの点滅が初期化されません。");
        }
        Console.WriteLine("OK: 運行フェーズの点滅がフレームを越えて継続（非対称時間・フェード・状態別表示・倍速）");
    }

    private static void ValidatePhaseBlinkWithMarquee()
    {
        var departure = new Departure
        {
            DepartureTime = TimeSpan.FromHours(10), Destination = "東京",
            Remarks = new string('案', 100)
        };
        var blinkingTile = new BoardTile
        {
            TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Destination }]
        };
        var marqueeTile = new BoardTile
        {
            Row = 1, AnimationType = TileAnimationType.Marquee,
            TextRuns = [new BoardTextRun { Text = new string('知', 100) }]
        };
        var remarksTile = new BoardTile
        {
            Row = 2, AnimationType = TileAnimationType.Marquee,
            TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Remarks }]
        };
        var scene = new BoardScene { Frames = [new BoardFrame { Tiles = [blinkingTile, marqueeTile, remarksTile] }] };
        var project = new BoardProject
        {
            Rows = 3, Columns = 1, RowHeights = [24, 24, 24], ColumnWidths = [100],
            LedModeEnabled = true, Scenes = [scene], Departures = [departure],
            DeparturePhaseRules = [new DeparturePhaseRule
            {
                RelativeStartSeconds = -10, RelativeEndSeconds = 0, AnimationType = TileAnimationType.BlinkDiscrete
            }]
        };
        var preview = new BoardPreviewControl();
        preview.ShowBoard(project, scene, departure.DepartureTime.Add(TimeSpan.FromSeconds(-11)), TimeSpan.FromSeconds(1));
        var grid = (Grid)preview.FindName("PreviewGrid");
        Border Foreground(int row) => grid.Children.OfType<Border>()
            .Single(element => Grid.GetRow(element) == row && Panel.GetZIndex(element) >= 10000);
        var before = Foreground(0);
        var announcement = Foreground(1);
        preview.ShowBoard(project, scene, departure.DepartureTime.Add(TimeSpan.FromSeconds(-9)),
            TimeSpan.FromSeconds(2), checkLayout: false);
        WaitForDispatcherCondition(() => !ReferenceEquals(Foreground(0), before), TimeSpan.FromSeconds(2),
            "運行フェーズに入っても点滅対象のセルが更新されません。");
        if (!ReferenceEquals(Foreground(1), announcement))
            throw new InvalidOperationException("運行フェーズの切替で別行のスクロールが再生成されました。");
        var layers = (Grid)Foreground(2).Child;
        var content = layers.Children.OfType<Grid>().Single();
        if (content.HasAnimatedProperties || !content.Children.OfType<Canvas>().Any())
            throw new InvalidOperationException("備考スクロールに列車の運行フェーズ点滅が波及しています。");
        Console.WriteLine("OK: 運行フェーズ中も備考・別行のスクロールは点滅せず継続");
    }

    private static void ValidateMixedDeparturePhaseBlink()
    {
        var time = TimeSpan.FromHours(10);
        var first = new Departure { DepartureTime = time.Add(TimeSpan.FromSeconds(5)), Destination = "東京" };
        var second = new Departure { DepartureTime = time.Add(TimeSpan.FromMinutes(5)), Destination = "新宿" };
        var phase = new DeparturePhaseRule { RelativeStartSeconds = -10, AnimationType = TileAnimationType.BlinkDiscrete };
        var project = new BoardProject { Departures = [first, second], DeparturePhaseRules = [phase] };
        var imageRun = new BoardTextRun { ContentSource = TileContentSource.DepartureTime };
        var tile = new BoardTile
        {
            TextRuns =
            [
                new BoardTextRun { Text = "案内" },
                new BoardTextRun { ContentSource = TileContentSource.Destination },
                imageRun,
                new BoardTextRun { ContentSource = TileContentSource.Destination, DepartureOffset = 1 }
            ]
        };
        var style = TileStyleResolver.Resolve(tile, project, time);
        var block = new TextBlock();
        var image = new Image();
        TextInlineService.Populate(block, tile, project, time, style,
            run => ReferenceEquals(run, imageRun) ? image : null, TimeSpan.FromSeconds(1));
        var inlines = block.Inlines.OfType<System.Windows.Documents.Run>().ToArray();
        if (style.AnimationOverride is not null || block.HasAnimatedProperties ||
            inlines.Length != 3 || inlines[0].Foreground.HasAnimatedProperties ||
            !inlines[1].Foreground.HasAnimatedProperties || inlines[2].Foreground.HasAnimatedProperties ||
            !image.HasAnimatedProperties)
            throw new InvalidOperationException("運行フェーズの点滅が対象列車の文字・前面画像に限定されていません。");
        if (TileStyleResolver.Resolve(tile, project, time.Add(TimeSpan.FromSeconds(7))).ScopedBlinks is not null)
            throw new InvalidOperationException("運行フェーズ終了後も項目別の点滅が残っています。");
        Console.WriteLine("OK: 混在セルで対象列車の文字・前面画像だけを点滅");
    }

    private static void ValidateUnchangedMarqueeIsRetainedAcrossOtherRowSwitch()
    {
        var firstRowA = new BoardFrame
        {
            Name = "1行目A", TargetRow = 0, DurationSeconds = 1,
            Tiles =
            [
                new BoardTile { Row = 0, Column = 0, TextRuns = [new BoardTextRun { Text = "A" }] },
                new BoardTile { Row = 0, Column = 1, TextRuns = [new BoardTextRun { Text = "共通" }] }
            ]
        };
        var firstRowB = new BoardFrame
        {
            Name = "1行目B", TargetRow = 0, DurationSeconds = 1,
            Tiles =
            [
                new BoardTile { Row = 0, Column = 0, TextRuns = [new BoardTextRun { Text = "B" }] },
                new BoardTile { Row = 0, Column = 1, TextRuns = [new BoardTextRun { Text = "共通" }] }
            ]
        };
        var scrollingTile = new BoardTile
        {
            Row = 1, ColumnSpan = 2, AnimationType = TileAnimationType.Marquee,
            TextRuns = [new BoardTextRun { Text = "切り替わらない行のスクロール" }]
        };
        var scrollingRow = new BoardFrame
        {
            Name = "2行目スクロール", TargetRow = 1, DurationSeconds = 100, Tiles = [scrollingTile]
        };
        var scene = new BoardScene { Frames = [firstRowA, firstRowB, scrollingRow] };
        var project = new BoardProject
        {
            Rows = 2, Columns = 2, RowHeights = [40, 40], ColumnWidths = [120, 120], Scenes = [scene]
        };
        var preview = new BoardPreviewControl();
        preview.ShowBoard(project, scene, TimeSpan.FromHours(10), TimeSpan.FromSeconds(0.2));
        var grid = preview.FindName("PreviewGrid") as Grid
                   ?? throw new InvalidOperationException("表示専用グリッドが見つかりません。");
        var scrollingVisualBefore = grid.Children.Cast<UIElement>()
            .Single(element => Grid.GetRow(element) == 1 && Panel.GetZIndex(element) >= 10000);
        var switchingVisualBefore = grid.Children.Cast<UIElement>()
            .Single(element => Grid.GetRow(element) == 0 && Grid.GetColumn(element) == 0 &&
                               Panel.GetZIndex(element) >= 10000);
        var commonVisualBefore = grid.Children.Cast<UIElement>()
            .Single(element => Grid.GetRow(element) == 0 && Grid.GetColumn(element) == 1 &&
                               Panel.GetZIndex(element) >= 10000);
        preview.ShowBoard(project, scene, TimeSpan.FromHours(10), TimeSpan.FromSeconds(1.2),
            checkLayout: false);
        var scrollingVisualAfter = grid.Children.Cast<UIElement>()
            .Single(element => Grid.GetRow(element) == 1 && Panel.GetZIndex(element) >= 10000);
        if (!ReferenceEquals(scrollingVisualBefore, scrollingVisualAfter))
            throw new InvalidOperationException(
                "別行のフレーム切替で、継続中のスクロール描画が作り直されています。");
        var switchingVisualDuringBuild = grid.Children.Cast<UIElement>()
            .Single(element => Grid.GetRow(element) == 0 && Grid.GetColumn(element) == 0 &&
                               Panel.GetZIndex(element) >= 10000);
        if (!ReferenceEquals(switchingVisualBefore, switchingVisualDuringBuild))
            throw new InvalidOperationException("新表示の完成前に旧セルが消え、黒画面が発生します。");
        WaitForDispatcherCondition(() => grid.Children.Cast<UIElement>().Any(element =>
                Grid.GetRow(element) == 0 && Grid.GetColumn(element) == 0 &&
                Panel.GetZIndex(element) >= 10000 &&
                !ReferenceEquals(element, switchingVisualBefore) && element.Opacity > 0.5),
            TimeSpan.FromSeconds(2), "分割したセル描画が完了しませんでした。");
        if (grid.Children.Contains(switchingVisualBefore))
            throw new InvalidOperationException("新旧フレームが同時に表示されています。");
        var commonVisualAfter = grid.Children.Cast<UIElement>()
            .Single(element => Grid.GetRow(element) == 0 && Grid.GetColumn(element) == 1 &&
                               Panel.GetZIndex(element) >= 10000);
        if (!ReferenceEquals(commonVisualBefore, commonVisualAfter))
            throw new InvalidOperationException("見た目が同じセルまでフレーム切替時に再生成されています。");
        if (!ReferenceEquals(scrollingVisualBefore, scrollingVisualAfter))
            throw new InvalidOperationException("分割描画中にスクロール行が置換されました。");
        Console.WriteLine("OK: 別行の切替を分割描画し、スクロール行の描画・アニメーションを保持");
    }

    private static void ValidateChromeRemoteDesktopConnectionDetection()
    {
        var connected = RenderingCompatibilityService.DetectChromeRemoteDesktopConnection();
        Console.WriteLine($"OK: chromoting接続イベント読取（現在={(connected ? "接続中" : "未接続")}）");
    }

    private static void ValidatePathsBlinkAndMonospacedSpacing()
    {
        var directory = Path.Combine(Path.GetTempPath(), "board-path-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var tile = new BoardTile
            {
                ImagePath = "images/background.png", ForegroundImagePath = "images/front.svg",
                AnimationState2ForegroundImagePath = "images/off.gif",
                BlinkVisibleSeconds = 0.7, BlinkHiddenSeconds = 0.2,
                TimeGlyphForegroundImagePaths = new() { ["0"] = "images/0.png" }
            };
            var project = new BoardProject
            {
                ProjectDirectory = directory, OudiaFilePath = "diagram.oud2",
                Scenes = [new BoardScene { Frames = [new BoardFrame { Tiles = [tile] }] }]
            };
            var path = Path.Combine(directory, "test.dbs");
            ProjectStore.SaveAsync(path, project).GetAwaiter().GetResult();
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            if (Path.IsPathFullyQualified(json["OudiaFilePath"]!.GetValue<string>()) ||
                Path.IsPathFullyQualified(json["Scenes"]![0]!["Frames"]![0]!["Tiles"]![0]!["TimeGlyphForegroundImagePaths"]!["0"]!.GetValue<string>()))
                throw new InvalidOperationException("パスが既定で相対形式になっていません。");
            var restored = ProjectStore.LoadAsync(path).GetAwaiter().GetResult();
            var restoredTile = restored.Scenes[0].Frames[0].Tiles[0];
            if (restoredTile.ImagePath != Path.Combine(directory, "images", "background.png") ||
                restoredTile.TimeGlyphForegroundImagePaths["0"] != Path.Combine(directory, "images", "0.png"))
                throw new InvalidOperationException("DBSフォルダー基準のパス復元に失敗しました。");
            var moved = Path.Combine(directory, "sub");
            Directory.CreateDirectory(moved);
            var movedPath = Path.Combine(moved, "copy.dbs");
            ProjectStore.SaveAsync(movedPath, restored).GetAwaiter().GetResult();
            if (ProjectStore.LoadAsync(movedPath).GetAwaiter().GetResult().Scenes[0].Frames[0].Tiles[0].ImagePath != tile.ImagePath)
                throw new InvalidOperationException("名前を付けて保存で画像参照先が変わりました。");
            restored.UseRelativePaths = false;
            ProjectStore.SaveAsync(path, restored).GetAwaiter().GetResult();
            json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
            if (!Path.IsPathFullyQualified(json["OudiaFilePath"]!.GetValue<string>()))
                throw new InvalidOperationException("絶対パス保存を選べません。");
            var blink = BlinkTimingService.CreateOpacity(restoredTile, 1, true);
            if (Math.Abs(blink.Duration.TimeSpan.TotalSeconds - 0.9) > 0.0001 ||
                Math.Abs(blink.KeyFrames[1].KeyTime.TimeSpan.TotalSeconds - 0.7) > 0.0001)
                throw new InvalidOperationException("表示・非表示の個別点滅時間が反映されていません。");
            var phaseTiming = BlinkTimingService.ResolveTile(restoredTile,
                new EffectiveTileStyle("#FFFFFF", "#000000", 24, false,
                    TileAnimationType.BlinkDiscrete, 1, 0.3, 0.9));
            if (BlinkTimingService.GetDurations(phaseTiming, 1) != (0.3, 0.9))
                throw new InvalidOperationException("運行フェーズの個別点滅時間が優先されていません。");
            var partial = new TextBlock();
            TextInlineService.PopulateLiteral(partial, "[blink=0.7/0.2]点滅[/blink]", "Yu Gothic UI",
                24, Brushes.White, FontWeights.Normal);
            if (partial.Inlines.Count != 2 || !TextInlineService.HasAnimatedInline(partial))
                throw new InvalidOperationException("非対称時間の部分点滅構文を描画できません。");
        }
        finally { Directory.Delete(directory, true); }

        foreach (var font in new[] { "JF Dot jiskan24", "HGDot_GothicB24-23" }
                     .Where(name => Fonts.SystemFontFamilies.Any(font => font.Source == name)))
        foreach (var value in new[] { "鵜　坂", "爾薩体" })
        {
            var block = new TextBlock();
            TextInlineService.PopulateLiteral(block, value, font, 24, Brushes.White, FontWeights.Normal,
                characterSpacing: 3, snapToLogicalPixels: true);
            var chars = block.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()
                .Select(inline => (TextBlock)inline.Child).ToList();
            block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (chars.Count != 3 || chars.Any(character => character.Width != chars[0].Width) ||
                chars[^1].Margin.Right != 0 ||
                Math.Abs(block.DesiredSize.Width - (chars.Sum(character => character.Width) + 6)) > 0.01)
                throw new InvalidOperationException($"等幅文字列の空白幅・末尾字間が不正です: {font} {value} {block.DesiredSize.Width}");
        }
        Console.WriteLine("OK: 相対・絶対パス保存と保存先変更、点滅の個別時間、等幅フォントの空白と字間");
    }

    private static void ValidateInterruptedRowIsShiftedWithSameTileInstance()
    {
        var normalTile = new BoardTile
        {
            Row = 0, TextRuns = [new BoardTextRun { Text = "通常行" }]
        };
        var normal = new BoardFrame
        {
            Name = "通常", DurationSeconds = 100, Tiles = [normalTile]
        };
        var interrupt = new BoardFrame
        {
            Name = "割り込み", TargetRow = 0, ShiftRowsDownOnInterrupt = true,
            ShiftRowsDownCount = 1, PeriodicIntervalSeconds = 10, DurationSeconds = 1,
            Tiles =
            [
                new BoardTile
                {
                    Row = 0, TextRuns = [new BoardTextRun { Text = "割り込み表示" }]
                }
            ]
        };
        var scene = new BoardScene { Frames = [normal], PeriodicFrames = [interrupt] };
        var project = new BoardProject
        {
            Rows = 2, Columns = 1, RowHeights = [40, 40], ColumnWidths = [240], Scenes = [scene]
        };
        var preview = new BoardPreviewControl();
        preview.ShowBoard(project, scene, TimeSpan.Zero, TimeSpan.FromSeconds(9));
        var grid = preview.FindName("PreviewGrid") as Grid
                   ?? throw new InvalidOperationException("押し出し確認用グリッドが見つかりません。");
        var normalBefore = grid.Children.Cast<UIElement>()
            .Single(element => Grid.GetRow(element) == 0 && Panel.GetZIndex(element) >= 10000);
        var normalBackgroundBefore = grid.Children.Cast<UIElement>()
            .Single(element => Grid.GetRow(element) == 0 && Panel.GetZIndex(element) < 10000);
        preview.ShowBoard(project, scene, TimeSpan.Zero, TimeSpan.FromSeconds(10.1),
            checkLayout: false);
        WaitForDispatcherCondition(() => grid.Children.Cast<UIElement>().Any(element =>
                Grid.GetRow(element) == 1 && Panel.GetZIndex(element) >= 10000),
            TimeSpan.FromSeconds(2), "割り込みによって押し出された行が表示されませんでした。");
        if (grid.Children.Contains(normalBefore) || grid.Children.Contains(normalBackgroundBefore))
            throw new InvalidOperationException("押し出し前の位置に同じ行が残っています。");
        if (grid.Children.Count != 4)
            throw new InvalidOperationException($"割り込み切替後に追跡外の描画要素が残っています: {grid.Children.Count}個");
        Console.WriteLine("OK: 割り込みフレームで同一タイルを次の行へ押し出して表示");
    }

    private static void RenderBoardFixture(string projectPath, string outputPath, TimeSpan currentTime)
    {
        var project = ProjectStore.LoadAsync(projectPath).GetAwaiter().GetResult();
        var scene = project.Scenes.FirstOrDefault(item => item.IsDepartureBoard) ?? project.Scenes.First();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var preview = new BoardPreviewControl();
        var window = new Window
        {
            Width = 1905, Height = 768, Content = preview, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, Left = -10000, Top = -10000, Background = Brushes.Black
        };
        window.Loaded += (_, _) =>
        {
            preview.ShowBoard(project, scene, currentTime);
            app.Dispatcher.BeginInvoke(() =>
            {
                window.UpdateLayout();
                var width = Math.Max(1, (int)Math.Round(window.ActualWidth));
                var height = Math.Max(1, (int)Math.Round(window.ActualHeight));
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(window);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(outputPath);
                encoder.Save(stream);
                window.Close();
                app.Shutdown();
            }, DispatcherPriority.ApplicationIdle);
        };
        window.Show();
        app.Run();
        Console.WriteLine($"OK: DBS描画 -> {outputPath}");
    }

    private static void ValidateManualTimeEntry(MainWindow main)
    {
        var input = main.FindName("SimulationTimeBox") as TextBox
            ?? throw new InvalidOperationException("手動時刻入力欄が見つかりません。");
        var apply = main.FindName("SetSimulationTimeButton") as Button
            ?? throw new InvalidOperationException("時刻設定ボタンが見つかりません。");
        var clockText = main.FindName("ClockText") as TextBlock
            ?? throw new InvalidOperationException("シミュレーション時計表示が見つかりません。");
        input.Text = "12:34:56";
        var update = typeof(MainWindow).GetMethod("UpdateClockDisplay",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("時計表示更新処理が見つかりません。");
        update.Invoke(main, null);
        if (input.Text != "12:34:56")
            throw new InvalidOperationException("時計更新によって未適用の手動時刻が上書きされました。");
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!clockText.Text.StartsWith("12:34:56", StringComparison.Ordinal))
            throw new InvalidOperationException("手動入力したシミュレーション時刻を適用できませんでした。");
        Console.WriteLine("OK: 手動時刻入力の保持・適用");
    }

    private static void ValidateArbitrarySimulationSpeed(MainWindow main)
    {
        var speed = main.FindName("SpeedCombo") as ComboBox
            ?? throw new InvalidOperationException("シミュレーション倍率入力欄が見つかりません。");
        var apply = main.FindName("ApplySpeedButton") as Button
            ?? throw new InvalidOperationException("倍率適用ボタンが見つかりません。");
        if (!speed.IsEditable)
            throw new InvalidOperationException("シミュレーション倍率を任意入力できません。");
        speed.Text = "2.5";
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var clockField = typeof(MainWindow).GetField("_clock",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("シミュレーション時計が見つかりません。");
        var clock = (SimulationClock)clockField.GetValue(main)!;
        if (Math.Abs(clock.SpeedMultiplier - 2.5) > 0.0001)
            throw new InvalidOperationException("任意のシミュレーション倍率を適用できませんでした。");
        if (main.FindName("DisplayControlClockText") is not TextBlock)
            throw new InvalidOperationException("表示制御時刻の表示が見つかりません。");
        if (main.FindName("ExternalTrainControlStatusText") is not TextBlock)
            throw new InvalidOperationException("外部列車情報連携の接続先表示が見つかりません。");
        Console.WriteLine("OK: シミュレーション時刻と表示制御時刻の分離・任意倍率入力");
    }

    private static void ValidateExternalTrainControlToggle(MainWindow main)
    {
        var toggle = main.FindName("ExternalTrainControlEnabledCheck") as CheckBox
            ?? throw new InvalidOperationException("外部列車情報制御の有効切替が見つかりません。");
        var status = main.FindName("ExternalTrainControlStatusText") as TextBlock
            ?? throw new InvalidOperationException("外部列車情報制御の状態表示が見つかりません。");
        var serverField = typeof(MainWindow).GetField("_externalTrainControlServer",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("外部列車情報制御サーバーが見つかりません。");
        if (toggle.IsChecked == true || serverField.GetValue(main) is not null ||
            !status.Text.Contains("無効", StringComparison.Ordinal))
            throw new InvalidOperationException("起動時に外部列車情報制御パイプが無効になっていません。");
        toggle.IsChecked = false;
        toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        if (serverField.GetValue(main) is not null || !status.Text.Contains("無効", StringComparison.Ordinal))
            throw new InvalidOperationException("外部列車情報制御パイプを無効化できませんでした。");
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        if (serverField.GetValue(main) is null || !status.Text.Contains("待受中", StringComparison.Ordinal))
            throw new InvalidOperationException("外部列車情報制御パイプを再び有効化できませんでした。");
        Console.WriteLine("OK: 外部列車情報制御パイプの有効化・無効化・再有効化");
    }

    private static void ValidateTemplateScopeButtonsAndOudiaUnlink(MainWindow main)
    {
        var sameDisplay = main.FindName("ApplySameDisplayButton") as Button
            ?? throw new InvalidOperationException("同じ表示の全セル適用ボタンが見つかりません。");
        var allDisplays = main.FindName("ApplyCellAllDisplaysButton") as Button
            ?? throw new InvalidOperationException("このセルの全表示適用ボタンが見つかりません。");
        var allFrames = main.FindName("ApplyAllFramesButton") as Button
            ?? throw new InvalidOperationException("すべての表示フレーム適用ボタンが見つかりません。");
        if (main.FindName("PeriodicFramePriorityBox") is not TextBox)
            throw new InvalidOperationException("定期割込みの優先度入力欄が見つかりません。");
        if (main.FindName("RemarksMatchAndRadio") is not RadioButton ||
            main.FindName("RemarksMatchOrRadio") is not RadioButton ||
            main.FindName("RemarksMatchFormationCheck") is not CheckBox)
            throw new InvalidOperationException("列車備考コピーの属性・AND/OR選択UIが見つかりません。");
        if (main.FindName("FormationMatchAttributesPanel") is not WrapPanel formationAttributes ||
            formationAttributes.Children.OfType<CheckBox>().Count() != 7 ||
            main.FindName("FormationMatchOrRadio") is not RadioButton formationOr ||
            main.FindName("RemarksMatchAndRadio") is not RadioButton remarksAnd ||
            main.FindName("CopyFormationCarsButton") is not Button)
            throw new InvalidOperationException("独立した編成両数コピーの選択UIが見つかりません。");
        formationOr.IsChecked = true;
        if (remarksAnd.IsChecked != true)
            throw new InvalidOperationException("編成両数コピーのOR選択で備考コピーの条件が変わりました。");
        if (!Equals(sameDisplay.Content, "同じ表示の全セルに適用") ||
            !Equals(allDisplays.Content, "このセルの全表示に適用") ||
            !Equals(allFrames.Content, "すべての表示フレームに適用"))
            throw new InvalidOperationException("表示テンプレートの適用範囲が3つのボタンに分かれていません。");

        var projectField = typeof(MainWindow).GetField("_project",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("プロジェクト状態を確認できません。");
        var project = (BoardProject)projectField.GetValue(main)!;
        project.OudiaFilePath = @"D:\timetable.oud2";
        var retainedDeparture = new Departure { Destination = "保持確認" };
        project.Departures.Add(retainedDeparture);
        var unlink = main.FindName("UnlinkOudiaButton") as Button
            ?? throw new InvalidOperationException("OuDia紐付け解除ボタンが見つかりません。");
        unlink.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!string.IsNullOrEmpty(project.OudiaFilePath) || !project.Departures.Contains(retainedDeparture))
            throw new InvalidOperationException("OuDia紐付け解除時のパス消去または列車情報保持が正しくありません。");
        Console.WriteLine("OK: テンプレート2範囲・同一セルの全フレーム適用、OuDia紐付け解除と列車情報保持");
    }

    private static void ValidateCellAddressSelection(MainWindow main)
    {
        var projectField = typeof(MainWindow).GetField("_project",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("プロジェクト状態を確認できません。");
        var project = (BoardProject)projectField.GetValue(main)!;
        project.RowHeights[0] = 1;
        project.ColumnWidths[0] = 1;
        var render = typeof(MainWindow).GetMethod("RenderCurrentScene",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("編集画面を再描画できません。");
        render.Invoke(main, null);
        main.UpdateLayout();
        var board = main.FindName("BoardGrid") as Grid
            ?? throw new InvalidOperationException("発車標グリッドが見つかりません。");
        if (board.RowDefinitions[0].ActualHeight < 23.5 || board.ColumnDefinitions[0].ActualWidth < 23.5)
            throw new InvalidOperationException("極小セルの編集用クリック領域が確保されていません。");
        if (!board.Children.OfType<Border>().Any(border => Grid.GetRow(border) == 0 && Grid.GetColumn(border) == 0 &&
                                                  Panel.GetZIndex(border) >= 20000))
            throw new InvalidOperationException("極小セルのクリック領域がリサイズ境界より前面にありません。");
        if (project.RowHeights[0] != 1 || project.ColumnWidths[0] != 1)
            throw new InvalidOperationException("編集用クリック領域によって保存寸法が変更されました。");
        var editingField = typeof(MainWindow).GetField("_isEditing",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("編集状態を確認できません。");
        editingField.SetValue(main, false);
        render.Invoke(main, null);
        main.UpdateLayout();
        if (board.RowDefinitions[0].ActualHeight > 1.5 || board.ColumnDefinitions[0].ActualWidth > 1.5)
            throw new InvalidOperationException("プレビューでも極小セルが編集用サイズへ拡大されています。");
        editingField.SetValue(main, true);
        var scale = main.FindName("BoardScaleTransform") as ScaleTransform
            ?? throw new InvalidOperationException("編集倍率が見つかりません。");
        scale.ScaleX = 8;
        scale.ScaleY = 8;
        render.Invoke(main, null);
        main.UpdateLayout();
        var verticalSplitter = board.Children.OfType<GridSplitter>()
            .FirstOrDefault(splitter => Equals(splitter.Tag, "Column"));
        var horizontalSplitter = board.Children.OfType<GridSplitter>()
            .FirstOrDefault(splitter => Equals(splitter.Tag, "Row"));
        if (verticalSplitter is null || horizontalSplitter is null ||
            verticalSplitter.ActualWidth * scale.ScaleX > 6.5 ||
            horizontalSplitter.ActualHeight * scale.ScaleY > 6.5)
            throw new InvalidOperationException("LED拡大時にリサイズ境界まで拡大されています。");

        var row = main.FindName("CellRowSelectorBox") as TextBox
            ?? throw new InvalidOperationException("セル指定の行入力欄が見つかりません。");
        var column = main.FindName("CellColumnSelectorBox") as TextBox
            ?? throw new InvalidOperationException("セル指定の列入力欄が見つかりません。");
        var select = main.FindName("SelectCellButton") as Button
            ?? throw new InvalidOperationException("セル指定ボタンが見つかりません。");
        var selection = main.FindName("SelectionText") as TextBlock
            ?? throw new InvalidOperationException("選択セル表示が見つかりません。");
        row.Text = "1";
        column.Text = "1";
        select.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (selection.Text != "1行 1列")
            throw new InvalidOperationException("行・列番号を指定してセルを選択できませんでした。");
        project.Rows = Math.Max(2, project.Rows);
        project.Columns = Math.Max(2, project.Columns);
        while (project.RowHeights.Count < project.Rows) project.RowHeights.Add(20);
        while (project.ColumnWidths.Count < project.Columns) project.ColumnWidths.Add(30);
        project.RowHeights[0] = 10;
        project.RowHeights[1] = 20;
        project.ColumnWidths[0] = 30;
        project.ColumnWidths[1] = 40;
        var frame = project.Scenes[0].Frames[0];
        frame.Tiles.Clear();
        frame.Tiles.Add(new BoardTile { Row = 0, Column = 0, RowSpan = 2, ColumnSpan = 2 });
        ProjectStore.Normalize(frame.Tiles[0]);
        render.Invoke(main, null);
        row.Text = "1";
        column.Text = "1";
        select.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ((TextBox)main.FindName("RowHeightBox")!).Text = "55";
        ((TextBox)main.FindName("ColumnWidthBox")!).Text = "65";
        ((Button)main.FindName("ApplyCellPropertiesButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (project.RowHeights[0] != 55 || project.RowHeights[1] != 20 ||
            project.ColumnWidths[0] != 65 || project.ColumnWidths[1] != 40)
            throw new InvalidOperationException("結合セルの寸法編集が結合範囲内の別行・別列へ波及しました。");
        Console.WriteLine("OK: 極小セルの直接選択と結合セル寸法の非波及編集");
    }

    private static void ValidateInlineMarkup()
    {
        var project = new BoardProject
        {
            NoticeText = "[bold][font=JF Dot jiskan24][size=24][color=#FFFF4000][spacing=2][blink=0.5][baseline=3]案[/baseline]内[/blink][/spacing][/color][/size][/font][/bold]"
        };
        var tile = new BoardTile
        {
            TextRuns = [new BoardTextRun { ContentSource = TileContentSource.Notice }]
        };
        var block = new TextBlock();
        TextInlineService.Populate(block, tile, project, TimeSpan.Zero,
            new EffectiveTileStyle("#FFFFA000", "#FF000000", 28, false, null, 1));
        var characters = block.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()
            .Select(inline => inline.Child).OfType<TextBlock>().ToList();
        if (characters.Count != 2 || characters.Any(character => character.FontFamily.Source != "JF Dot jiskan24") ||
            characters.Any(character => Math.Abs(character.FontSize - 24) > 0.001) ||
            Math.Abs(characters[0].Margin.Right - 2) > 0.001 || Math.Abs(characters[^1].Margin.Right) > 0.001 ||
            Math.Abs(((characters.ElementAtOrDefault(0)?.RenderTransform as TranslateTransform)?.Y ?? 0) + 3) > 0.001 ||
            Math.Abs(((characters.ElementAtOrDefault(1)?.RenderTransform as TranslateTransform)?.Y ?? 0)) > 0.001 ||
            characters.Any(character => !character.HasAnimatedProperties) ||
            characters.Any(character => character.FontWeight != FontWeights.Bold) ||
            characters.Any(character => character.Foreground is not SolidColorBrush brush || brush.Color != Color.FromRgb(255, 64, 0)))
            throw new InvalidOperationException("選択範囲のフォント・大きさ・色・太字・字間・基準高さ構文を描画できませんでした。");

        var partialBlinkTile = new BoardTile
        {
            TextRuns =
            [
                new BoardTextRun { Text = "常時" },
                new BoardTextRun { Text = "[blink=0.5]点滅[/blink]常時", BreakBefore = true }
            ]
        };
        var partialBlinkBlock = new TextBlock();
        TextInlineService.Populate(partialBlinkBlock, partialBlinkTile, project,
            TimeSpan.FromSeconds(0.75), new EffectiveTileStyle("#FFFFA000", "#FF000000", 28, false, null, 1));
        var blinkingCharacters = partialBlinkBlock.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()
            .Select(inline => inline.Child).OfType<TextBlock>().ToList();
        var steadyText = string.Concat(partialBlinkBlock.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text));
        if (blinkingCharacters.Count != 2 || blinkingCharacters.Any(character => !character.HasAnimatedProperties) ||
            blinkingCharacters.Any(character => character.Opacity > 0.01) || steadyText != "常時常時")
            throw new InvalidOperationException("選択範囲だけを現在の点滅位相で点滅させられませんでした。");
        if (!TextInlineService.HasAnimatedInline(partialBlinkBlock))
            throw new InvalidOperationException("部分点滅をアニメーション要素として検出できませんでした。");
        if (!Equals(partialBlinkBlock.Tag, "常時[blink=0.5]点滅[/blink]常時"))
            throw new InvalidOperationException("改行を含む部分点滅セルが定期更新で再作成されます。");

        var emptyAffixProject = new BoardProject
        {
            Departures = [new Departure { DepartureTime = TimeSpan.FromHours(1), Remarks = "" }]
        };
        var emptyAffixTile = new BoardTile
        {
            TextRuns =
            [
                new BoardTextRun
                {
                    ContentSource = TileContentSource.Remarks,
                    UseCustomText = true,
                    Text = "カスタム本文",
                    Prefix = "前置",
                    Suffix = "後置"
                }
            ]
        };
        var emptyAffixBlock = new TextBlock();
        var emptyAffixText = TextInlineService.Populate(emptyAffixBlock, emptyAffixTile, emptyAffixProject,
            TimeSpan.Zero, new EffectiveTileStyle("#FFFFFFFF", "#FF000000", 28, false, null, 1));
        var renderedEmptyAffixText = string.Concat(emptyAffixBlock.Inlines
            .OfType<System.Windows.Documents.Run>().Select(run => run.Text));
        if (emptyAffixText.Length != 0 || renderedEmptyAffixText.Length != 0 ||
            !Equals(emptyAffixBlock.Tag, ""))
            throw new InvalidOperationException("元本文が空なのにカスタム本文または前置・後置文字が描画されました。");

        var verticalBlock = new TextBlock();
        var verticalTile = new BoardTile
        {
            TextRuns = [new BoardTextRun { Text = "上\n下", FontSize = 28, VerticalCharacterSpacing = 6 }]
        };
        TextInlineService.Populate(verticalBlock, verticalTile, new BoardProject(), TimeSpan.Zero,
            new EffectiveTileStyle("#FFFFA000", "#FF000000", 28, false, null, 1));
        if (verticalBlock.LineStackingStrategy != LineStackingStrategy.BlockLineHeight ||
            Math.Abs(verticalBlock.LineHeight - 34) > 0.001)
            throw new InvalidOperationException("文字全体の縦字間が行高に反映されませんでした。");

        var wholeBaselineBlock = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var baselineReferenceBlock = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        TextInlineService.Populate(wholeBaselineBlock,
            new BoardTile { TextRuns = [new BoardTextRun { Text = "全体", CharacterSpacing = 0.1, BaselineOffset = 5 }] },
            new BoardProject(), TimeSpan.Zero,
            new EffectiveTileStyle("#FFFFA000", "#FF000000", 28, false, null, 1));
        TextInlineService.Populate(baselineReferenceBlock,
            new BoardTile { TextRuns = [new BoardTextRun { Text = "全体", CharacterSpacing = 0.1 }] },
            new BoardProject(), TimeSpan.Zero,
            new EffectiveTileStyle("#FFFFA000", "#FF000000", 28, false, null, 1));
        var wholeBaselineTransform = wholeBaselineBlock.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()
            .Select(inline => inline.Child).OfType<TextBlock>().First().RenderTransform as TranslateTransform;
        if (Math.Abs((wholeBaselineTransform?.Y ?? 0) + 5) > 0.001)
            throw new InvalidOperationException("文字全体の基準高さがpx単位で反映されませんでした。");
        var shiftedInk = RenderInkBounds(wholeBaselineBlock, 160, 80);
        var referenceInk = RenderInkBounds(baselineReferenceBlock, 160, 80);
        if (shiftedInk.Y != referenceInk.Y - 5 || shiftedInk.Height != referenceInk.Height)
            throw new InvalidOperationException(
                $"文字全体の描画位置が指定pxだけ上へ移動しませんでした。shifted={shiftedInk}, reference={referenceInk}");

        var typeRun = new BoardTextRun
        {
            ContentSource = TileContentSource.TrainType,
            TextColor = "#FFFFFFFF",
            ValuePresentations = new Dictionary<string, BoardTextPresentation>
            {
                ["特急"] = new() { TextColor = "#FFFF0000" }
            }
        };
        var typeTile = new BoardTile { TextRuns = [typeRun] };
        var typeProject = new BoardProject
        {
            Departures = [new Departure { DepartureTime = TimeSpan.FromHours(1), Type = "特急" }]
        };
        ProjectStore.Normalize(typeTile);
        var typeBlock = new TextBlock();
        TextInlineService.Populate(typeBlock, typeTile, typeProject, TimeSpan.Zero,
            new EffectiveTileStyle(typeTile.TextColor, typeTile.BackgroundColor, typeTile.FontSize, false, null, 1));
        var specialRun = typeBlock.Inlines.OfType<System.Windows.Documents.Run>().Single();
        if (specialRun.Foreground is not SolidColorBrush specialBrush || specialBrush.Color != Colors.Red)
            throw new InvalidOperationException("列車種別専用の文字色を描画できませんでした。");
        typeProject.Departures[0].Type = "普通";
        TextInlineService.Populate(typeBlock, typeTile, typeProject, TimeSpan.Zero,
            new EffectiveTileStyle(typeTile.TextColor, typeTile.BackgroundColor, typeTile.FontSize, false, null, 1));
        var ordinaryRun = typeBlock.Inlines.OfType<System.Windows.Documents.Run>().Single();
        if (ordinaryRun.Foreground is not SolidColorBrush ordinaryBrush || ordinaryBrush.Color != Colors.White)
            throw new InvalidOperationException("同一セルの別種別へ直前の種別色が漏れました。");
        var marquee = TextInlineService.CreatePixelMarqueeAnimation(200.4, -320.7, 60, true);
        var marqueeClock = (System.Windows.Media.Animation.AnimationClock)marquee.CreateClock(true);
        var marqueeTransform = new TranslateTransform();
        var synchronizedForegroundTransform = new TranslateTransform();
        marqueeTransform.ApplyAnimationClock(TranslateTransform.XProperty, marqueeClock);
        synchronizedForegroundTransform.ApplyAnimationClock(TranslateTransform.XProperty, marqueeClock);
        marqueeClock.Controller!.SeekAlignedToLastTick(TimeSpan.FromSeconds(1.234),
            System.Windows.Media.Animation.TimeSeekOrigin.BeginTime);
        if (Math.Abs(marqueeTransform.X - Math.Round(marqueeTransform.X)) > 0.001 ||
            Math.Abs(marqueeTransform.X - synchronizedForegroundTransform.X) > 0.001 ||
            Math.Abs(marquee.Duration.TimeSpan.TotalSeconds - 522d / 60) > 0.001)
            throw new InvalidOperationException("軽量スクロールが整数px単位または指定速度になっていません。");
        Console.WriteLine("OK: 全表示項目共通の範囲書式（フォント・大きさ・色・太字・字間・基準高さ・点滅）");
        Console.WriteLine("OK: 改行を含む文字列の部分点滅と再描画時の点滅位相維持");
        Console.WriteLine("OK: 空本文のカスタム表示・前置文字・後置文字の非表示");
        Console.WriteLine("OK: 文字全体の縦字間");
        Console.WriteLine("OK: 文字全体と選択範囲の基準高さ（px）");
        Console.WriteLine("OK: 同一セル内の列車種別ごとの文字色分離");
        Console.WriteLine("OK: キーフレームを大量生成しないLEDスクロールの整数px移動");
    }

    private static void ValidateBlinkStateStyles()
    {
        var tile = new BoardTile
        {
            AnimationType = TileAnimationType.BlinkDiscrete,
            AnimationState1TextColor = "#FFFF0000",
            AnimationState2TextColor = "#FF00FF00",
            AnimationState1BackgroundColor = "#FF000000",
            AnimationState2BackgroundColor = "#FF0000FF",
            AnimationState1ForegroundImagePath = "first.png",
            AnimationState2ForegroundImagePath = "second.png",
            TextAlignment = TileTextAlignment.Right,
            ContinueAnimationAcrossFrames = true
        };
        var text = new TextBlock();
        TextInlineService.Populate(text, new BoardTile
        {
            TextRuns = [new BoardTextRun { Text = "点滅" }]
        }, new BoardProject(), TimeSpan.Zero,
            new EffectiveTileStyle("#FFFFFFFF", "#FF000000", 20, false));
        var background = new Border();
        var first = new Image();
        var second = new Image();
        BlinkStateAnimationService.Apply(tile,
            new EffectiveTileStyle("#FFFFFFFF", "#FF000000", 20, false), text, background,
            [first], [second], 1, true, 0.5);
        if (!BlinkStateAnimationService.HasCustomStates(tile) ||
            text.Foreground is not SolidColorBrush { HasAnimatedProperties: true } ||
            background.Background is not SolidColorBrush { HasAnimatedProperties: true } ||
            !first.HasAnimatedProperties || !second.HasAnimatedProperties)
            throw new InvalidOperationException("点滅の2状態へ文字色・背景色・前面画像を設定できませんでした。");
        var restored = ProjectStore.Deserialize(ProjectStore.Serialize(new BoardProject
        {
            Scenes = [new BoardScene { Frames = [new BoardFrame { Tiles = [tile] }] }]
        }));
        var restoredTile = restored.Scenes[0].Frames[0].Tiles[0];
        if (restoredTile.TextAlignment != TileTextAlignment.Right || !restoredTile.ContinueAnimationAcrossFrames ||
            restoredTile.AnimationState2TextColor != "#FF00FF00")
            throw new InvalidOperationException("文字揃え・継続アニメーション・点滅状態設定を保存復元できませんでした。");
        Console.WriteLine("OK: 点滅2状態の文字色・背景色・前面画像、文字揃え、フレーム間アニメーション継続");
    }

    private static void ValidateLedPixelAlignmentAndForegroundReplacement()
    {
        var ledProject = new BoardProject { LedModeEnabled = true };
        var spacingTile = new BoardTile
        {
            UseLedEffect = true,
            TextRuns =
            [
                new BoardTextRun
                {
                    Text = "宮内湖東", FontFamily = "HGDot_GothicB24-23", FontSize = 25,
                    CharacterSpacing = -1
                }
            ]
        };
        var spacingBlock = new TextBlock();
        TextInlineService.Populate(spacingBlock, spacingTile, ledProject, TimeSpan.Zero,
            new EffectiveTileStyle("#FFFFFFFF", "#FF000000", 25, false));
        spacingBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        spacingBlock.Arrange(new Rect(0, 0, Math.Ceiling(spacingBlock.DesiredSize.Width),
            Math.Ceiling(spacingBlock.DesiredSize.Height)));
        var characters = spacingBlock.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()
            .Select(inline => inline.Child).OfType<TextBlock>().ToList();
        if (characters.Count != 4 || characters.Any(character =>
                Math.Abs(character.Width - Math.Round(character.Width)) > 0.001 ||
                Math.Abs(character.Margin.Right - Math.Round(character.Margin.Right)) > 0.001))
            throw new InvalidOperationException("LED文字の字幅・カーニングが論理1pxへ揃っていません。");
        var centeredHost = new Grid { Width = 144, Height = 24 };
        var centeredContent = new Border
        {
            Width = 81, Height = 23,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        centeredHost.Children.Add(centeredContent);
        centeredHost.Measure(new Size(144, 24));
        centeredHost.Arrange(new Rect(0, 0, 144, 24));
        LedMaskService.SnapContentOrigin(ledProject, spacingTile, centeredContent, centeredHost);
        var centeredOrigin = centeredContent.TranslatePoint(new Point(0, 0), centeredHost);
        var originCorrection = centeredContent.RenderTransform as TranslateTransform;
        var correctedX = centeredOrigin.X + (originCorrection?.X ?? 0);
        var correctedY = centeredOrigin.Y + (originCorrection?.Y ?? 0);
        if (Math.Abs(correctedX - Math.Round(correctedX)) > 0.001 ||
            Math.Abs(correctedY - Math.Round(correctedY)) > 0.001)
            throw new InvalidOperationException(
                $"中央揃えの文字原点がLEDの論理1pxへ揃っていません。origin={centeredOrigin}, " +
                $"transform={centeredContent.RenderTransform}");

        var raster = LedDotRasterService.Create(ledProject, spacingTile, spacingBlock)
                     ?? throw new InvalidOperationException("LED文字を論理1pxドットへ変換できませんでした。");
        if (raster.Source is not BitmapSource sourcePixels ||
            sourcePixels.PixelWidth != (int)raster.Width || sourcePixels.PixelHeight != (int)raster.Height ||
            raster.OpacityMask is not DrawingBrush mask || mask.Viewport != new Rect(0, 0, 1, 1))
            throw new InvalidOperationException("LEDの元画像とマスクの論理1pxが一致していません。");
        if (LedMaskService.CreateInactiveDotLayer(ledProject, spacingTile) is not Border standardLens ||
            standardLens.Background is not DrawingBrush)
            throw new InvalidOperationException("標準LED表示の消灯レンズ層を生成できませんでした。");
        ledProject.LedAppearance = LedAppearanceMode.Simple;
        if (LedMaskService.CreateInactiveDotLayer(ledProject, spacingTile) is not null)
            throw new InvalidOperationException("シンプルLED表示に消灯レンズが混入しています。");
        ledProject.LedAppearance = LedAppearanceMode.Realistic;
        ledProject.LedDotShape = LedDotShape.RoundedSquare;
        ledProject.LedInactiveDotBrightness = 0.12;
        ledProject.LedGlowIntensity = 0.6;
        if (LedMaskService.CreateInactiveDotLayer(ledProject, spacingTile) is not Border realisticLens ||
            realisticLens.Background is not DrawingBrush)
            throw new InvalidOperationException("リアルLED表示のレンズ反射層を生成できませんでした。");
        ValidateStaticAndScrollingLedColors();

        var directory = Path.Combine(Path.GetTempPath(), $"departure-board-maker-foreground-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var imagePath = Path.Combine(directory, "type.svg");
            File.WriteAllText(imagePath,
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"64\" height=\"24\"><text x=\"0\" y=\"20\">普通</text></svg>");
            var destinationRun = new BoardTextRun
                { ContentSource = TileContentSource.Destination, Text = "{value}", UseCustomText = true };
            var suffixRun = new BoardTextRun { Text = " 接続" };
            var imageTile = new BoardTile
            {
                UseLedEffect = true,
                UseContentSpecificImages = true,
                TextRuns = [destinationRun, suffixRun]
            };
            var imageProject = new BoardProject
            {
                LedModeEnabled = true,
                Departures = [new Departure { DepartureTime = TimeSpan.FromHours(1), Destination = "新府" }]
            };
            imageTile.ForegroundImagePathsByValue[
                TileImageResolver.GetValueKey(destinationRun, imageProject, TimeSpan.Zero)] = imagePath;
            var replacement = ForegroundImageContentService.CreateReplacementFactory(
                imageProject, imageTile, TimeSpan.Zero,
                TileImageResolver.ResolveForegroundPath(imageTile, imageProject, TimeSpan.Zero));
            var imageBlock = new TextBlock();
            TextInlineService.Populate(imageBlock, imageTile, imageProject, TimeSpan.Zero,
                new EffectiveTileStyle("#FFFFFFFF", "#FF000000", 24, false), replacement);
            var inlineImages = imageBlock.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()
                .Select(inline => inline.Child).OfType<Image>().ToList();
            var remainingText = string.Concat(imageBlock.Inlines.Select(inline => inline switch
            {
                System.Windows.Documents.Run run => run.Text,
                System.Windows.Documents.InlineUIContainer { Child: TextBlock character } => character.Text,
                _ => ""
            }));
            if (inlineImages.Count != 1 || Math.Abs(inlineImages[0].Width - 64) > 0.001 ||
                Math.Abs(inlineImages[0].Height - 24) > 0.001 || remainingText != " 接続")
                throw new InvalidOperationException(
                    $"前面画像を対応文字列の代替として配置できませんでした。images={inlineImages.Count}, " +
                    $"size={(inlineImages.Count > 0 ? $"{inlineImages[0].Width}x{inlineImages[0].Height}" : "-")}, " +
                    $"text={remainingText}");

            var phaseRun = new BoardTextRun { ContentSource = TileContentSource.Destination };
            var phaseTile = new BoardTile
            {
                UseLedEffect = true, UseContentSpecificImages = true,
                AnimationType = TileAnimationType.Marquee, TextAlignment = TileTextAlignment.Right,
                TextRuns = [phaseRun]
            };
            var phaseProject = new BoardProject
            {
                LedModeEnabled = true,
                Departures = [new Departure { DepartureTime = TimeSpan.FromHours(1), Destination = "新府" }],
                DeparturePhaseRules =
                [
                    new DeparturePhaseRule
                    {
                        RelativeStartSeconds = -60, RelativeEndSeconds = 0,
                        AnimationType = TileAnimationType.Marquee
                    }
                ]
            };
            phaseTile.ForegroundImagePathsByValue[
                TileImageResolver.GetValueKey(phaseRun, phaseProject, TimeSpan.FromMinutes(59.5))] = imagePath;
            var effectivePhasePath = TileImageResolver.ResolveForegroundPath(
                phaseTile, phaseProject, TimeSpan.FromMinutes(59.5));
            var phaseReplacement = ForegroundImageContentService.CreateReplacementFactory(
                phaseProject, phaseTile, TimeSpan.FromMinutes(59.5), effectivePhasePath);
            var phaseBlock = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                TextAlignment = TextAlignment.Right
            };
            TextInlineService.Populate(phaseBlock, phaseTile, phaseProject, TimeSpan.FromMinutes(59.5),
                TileStyleResolver.Resolve(phaseTile, phaseProject, TimeSpan.FromMinutes(59.5)), phaseReplacement);
            var phaseImage = phaseBlock.Inlines.OfType<System.Windows.Documents.InlineUIContainer>()
                .Select(inline => inline.Child).OfType<Image>().SingleOrDefault();
            if (effectivePhasePath != imagePath || phaseImage is null ||
                Math.Abs(phaseImage.Width - 64) > 0.001 ||
                TileStyleResolver.Resolve(phaseTile, phaseProject, TimeSpan.FromMinutes(59.5)).AnimationOverride !=
                TileAnimationType.Marquee)
                throw new InvalidOperationException("運行フェーズの文字演出を既存の前面画像へ適用できませんでした。");

            phaseProject.DeparturePhaseRules[0].HideDeparture = true;
            var hiddenForegroundPath = TileImageResolver.ResolveForegroundPath(
                phaseTile, phaseProject, TimeSpan.FromMinutes(59.5));
            var hiddenReplacement = ForegroundImageContentService.CreateReplacementFactory(
                phaseProject, phaseTile, TimeSpan.FromMinutes(59.5), hiddenForegroundPath);
            var hiddenBlock = new TextBlock();
            TextInlineService.Populate(hiddenBlock, phaseTile, phaseProject, TimeSpan.FromMinutes(59.5),
                TileStyleResolver.Resolve(phaseTile, phaseProject, TimeSpan.FromMinutes(59.5)), hiddenReplacement);
            if (hiddenForegroundPath is not null || hiddenBlock.Inlines
                    .OfType<System.Windows.Documents.InlineUIContainer>()
                    .Any(inline => inline.Child is Image))
                throw new InvalidOperationException("運行フェーズで非表示になった文字の前面画像が残っています。");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
        Console.WriteLine("OK: LED文字のカーニングを論理1pxへ固定、前面画像へ文字と同じ運行フェーズ演出・非表示を適用");
    }

    private static void WaitForDispatcherCondition(Func<bool> condition, TimeSpan timeout,
        string errorMessage)
    {
        var limit = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < limit)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
        if (!condition()) throw new InvalidOperationException(errorMessage);
    }

    private static void ValidateSvgAndTimeGlyphImages()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"departure-board-maker-svg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var svgPath = Path.Combine(directory, "8.svg");
            File.WriteAllText(svgPath,
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"8\" height=\"12\"><rect width=\"8\" height=\"12\" fill=\"#ffa000\"/></svg>");
            var source = ImageAssetService.Load(svgPath, 32, 16) as BitmapSource;
            if (source is null || source.PixelWidth != 32 || source.PixelHeight != 16)
                throw new InvalidOperationException("SVGがセルの論理解像度でラスタ化されませんでした。");

            var paths = "0123456789:".ToDictionary(character => character.ToString(), _ => svgPath);
            var blackBackgroundPath = Path.Combine(directory, "black-background.svg");
            File.WriteAllText(blackBackgroundPath,
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2\" height=\"1\"><rect width=\"2\" height=\"1\" fill=\"black\"/><rect x=\"1\" width=\"1\" height=\"1\" fill=\"#ff8000\"/></svg>");
            var ledForeground = (BitmapSource)ImageAssetService.LoadLedForeground(blackBackgroundPath, 0, 0)!;
            var foregroundPixels = new byte[8];
            ledForeground.CopyPixels(foregroundPixels, 8, 0);
            if (foregroundPixels[3] != 0 || foregroundPixels[5] != 128 ||
                foregroundPixels[6] != 255 || foregroundPixels[7] != 255)
                throw new InvalidOperationException("LED前面画像の黒背景が消灯にならないか、点灯色が変わっています。");
            var timeRun = new BoardTextRun { ContentSource = TileContentSource.DepartureTime };
            var tile = new BoardTile
            {
                UseLedEffect = true,
                UseTimeGlyphForegroundImages = true,
                TimeGlyphForegroundImagePaths = paths,
                TextRuns = [timeRun]
            };
            var project = new BoardProject
            {
                LedModeEnabled = true,
                Departures = [new Departure { DepartureTime = new TimeSpan(18, 27, 0) }]
            };
            if (!TimeGlyphImageService.TryResolve(tile, project, TimeSpan.Zero, out var resolvedRun,
                    out var glyphPaths) || !ReferenceEquals(resolvedRun, timeRun) || glyphPaths.Count != 5)
                throw new InvalidOperationException("発時刻を0～9とコロンの画像に分解できませんでした。");
            var colonPath = Path.Combine(directory, "colon.svg");
            File.WriteAllText(colonPath,
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"3\" height=\"5\"><rect width=\"3\" height=\"5\" fill=\"white\"/></svg>");
            paths[":"] = colonPath;
            foreach (var hour in new[] { 0, 8, 18 })
            foreach (var blankLeadingZero in new[] { false, true })
            {
                tile.BlankLeadingHourZeroInTimeGlyphImages = blankLeadingZero;
                var departureTime = new TimeSpan(hour, 25, 0);
                project.Departures[0].DepartureTime = departureTime;
                var displayTime = departureTime - TimeSpan.FromMinutes(1);
                var expectedText = blankLeadingZero && hour < 10 ? $" {hour}:25" : $"{hour:00}:25";
                var textBlock = new TextBlock();
                var shown = TextInlineService.Populate(textBlock, tile, project, displayTime,
                    TileStyleResolver.Resolve(tile, project, displayTime));
                if (shown != expectedText)
                    throw new InvalidOperationException($"通常文字の時の十の位が正しく処理されません: {hour:00}:25");
                if (!TimeGlyphImageService.TryResolve(tile, project, departureTime - TimeSpan.FromMinutes(1),
                        out _, out var glyphs) || glyphs.Count != 5 ||
                    glyphs[0].IsBlank != (blankLeadingZero && hour < 10) ||
                    glyphs.Skip(1).Any(glyph => glyph.IsBlank))
                    throw new InvalidOperationException($"発車時刻の時の十の位が正しく処理されません: {hour:00}:25");

                var panel = (StackPanel)TimeGlyphImageService.CreatePanel(tile, timeRun,
                    glyphs, project, departureTime - TimeSpan.FromMinutes(1))!;
                panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                panel.Arrange(new Rect(panel.DesiredSize));
                double[] expectedX = [0, 9, 18, 22, 31];
                for (var index = 0; index < expectedX.Length; index++)
                {
                    var origin = panel.Children[index].TranslatePoint(new Point(), panel);
                    if (origin != new Point(expectedX[index], index == 2 ? 3 : 0))
                        throw new InvalidOperationException($"時刻画像が1ドット間隔で配置されません: {index}, {origin}");
                }
                if ((panel.Children[0] is Border) != (blankLeadingZero && hour < 10) ||
                    panel.Children[1] is not Image)
                    throw new InvalidOperationException("時の十の位の空白幅または一の位の表示が失われています。");
            }
            var delayRun = new BoardTextRun
            {
                ContentSource = TileContentSource.DelayDuration, Prefix = "遅れ", Suffix = "分"
            };
            var delayTile = new BoardTile
            {
                UseDelayGlyphForegroundImages = true,
                DelayGlyphMaximumDigits = 2,
                DelayGlyphForegroundImagePaths = new Dictionary<string, string>
                {
                    [DelayGlyphImageService.BlankKey] = svgPath,
                    ["5"] = svgPath
                },
                DelayGlyphPrefixImagePath = svgPath,
                DelayGlyphSuffixImagePath = svgPath,
                TextRuns = [delayRun]
            };
            var delayProject = new BoardProject
            {
                LedModeEnabled = true,
                Departures =
                [
                    new Departure
                    {
                        DepartureTime = TimeSpan.FromHours(1), DelaySeconds = 5 * 60
                    }
                ]
            };
            if (!DelayGlyphImageService.TryResolve(delayTile, delayProject, TimeSpan.Zero,
                    out var delayContent) || delayContent is null ||
                !ReferenceEquals(delayContent.Run, delayRun) || delayContent.ImagePaths.Count != 2 ||
                delayContent.Prefix != "遅れ" || delayContent.Suffix != "分" ||
                delayContent.PrefixImagePath != svgPath || delayContent.SuffixImagePath != svgPath)
                throw new InvalidOperationException("遅延時分を固定桁のブランク・数字画像に分解できませんでした。");
            var delayPanel = DelayGlyphImageService.CreatePanel(delayContent, delayTile, delayProject,
                TileStyleResolver.Resolve(delayTile, delayProject, TimeSpan.Zero), TimeSpan.Zero) as StackPanel;
            if (delayPanel is null || delayPanel.Children.Count != 4 ||
                delayPanel.Children.Cast<UIElement>().Any(child => child is not Image))
                throw new InvalidOperationException("前置文字・ブランク・数字画像・後置文字の順で描画されませんでした。");
            delayProject.UseMajorDelayDisplay = true;
            delayProject.MajorDelayThresholdMinutes = 5;
            if (DelayGlyphImageService.TryResolve(delayTile, delayProject, TimeSpan.Zero, out _))
                throw new InvalidOperationException("大幅遅れを数値画像で置換しています。");
            var image = new Image { Source = source };
            LedMaskService.ApplySourcePixelRasterization(project, tile, image);
            var layer = new Grid();
            layer.Children.Add(image);
            LedMaskService.ApplyCellMask(project, tile, layer);
            var animatedLayer = new Grid();
            LedMaskService.ApplyCellMask(project, tile, animatedLayer, cacheComposite: false);
            var movingSource = new TextBlock { Text = "移動" };
            LedMaskService.ApplySourcePixelRasterization(project, tile, movingSource);
            LedMaskService.ApplyAnimatedSourceMask(project, tile, movingSource);
            var movingLayer = new Grid();
            LedMaskService.ApplyCellMask(project, tile, movingLayer, cacheComposite: false, applyMask: false);
            if (layer.OpacityMask is null || layer.CacheMode is not BitmapCache ||
                animatedLayer.OpacityMask is null || animatedLayer.CacheMode is not null ||
                movingSource.OpacityMask is null || movingSource.CacheMode is not BitmapCache ||
                movingLayer.OpacityMask is not null || movingLayer.CacheMode is not null ||
                RenderOptions.GetBitmapScalingMode(image) != BitmapScalingMode.NearestNeighbor)
                throw new InvalidOperationException("SVGにLEDマスクと最近傍拡大を適用できませんでした。");
            Console.WriteLine("OK: SVGの論理解像度変換・LEDマスク併用・時刻／固定桁遅延分割画像");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static void ValidateMarqueeWaitDuration()
    {
        var tile = new BoardTile
        {
            AnimationType = TileAnimationType.Marquee,
            ScrollSpeed = 40,
            TextRuns = [new BoardTextRun { Text = "[size=72]割込みスクロール確認[/size]", FontSize = 12 }]
        };
        var frame = new BoardFrame { DurationSeconds = 1, WaitForMarqueeCompletion = true, Tiles = [tile] };
        var project = new BoardProject
        {
            Rows = 1, Columns = 1, RowHeights = [48], ColumnWidths = [100],
            Scenes = [new BoardScene { Frames = [frame] }]
        };
        var duration = FrameSequenceEngine.GetDuration(frame, project, TimeSpan.Zero);
        if (duration <= 5)
            throw new InvalidOperationException("実際の字形幅によるスクロール完了時間が反映されていません。");
        Console.WriteLine("OK: 部分書式を含む実字形幅でのスクロール完了待機");
    }

    private static void RenderLedFontSample(BoardProject project, string fontFamily, string outputPath)
    {
        var renderProject = new BoardProject
        {
            LedModeEnabled = true,
            LedScale = 8,
            LedDotDiameter = project.LedDotDiameter,
            LedAppearance = LedAppearanceMode.Realistic,
            LedGlowIntensity = 0.6,
            LedInactiveDotBrightness = 0.1
        };
        var tile = new BoardTile
        {
            UseLedEffect = true,
            TextRuns =
            [
                new BoardTextRun
                {
                    Text = "鵜渡宮 仏鉄新府", FontFamily = fontFamily, FontSize = 25,
                    TextColor = "#FFFFA000", CharacterSpacing = -1
                }
            ]
        };
        var source = new Grid
        {
            Width = 160,
            Height = 48,
            Background = Brushes.Black,
            LayoutTransform = new ScaleTransform(renderProject.LedScale, renderProject.LedScale)
        };
        var text = new TextBlock
        {
            Foreground = Brushes.Orange,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        TextInlineService.Populate(text, tile, renderProject, TimeSpan.Zero,
            new EffectiveTileStyle("#FFFFA000", "#FF000000", 25, false));
        LedMaskService.ApplySourcePixelRasterization(renderProject, tile, text);
        var raster = LedDotRasterService.Create(renderProject, tile, text)
                     ?? throw new InvalidOperationException("LEDフォント見本をドット化できませんでした。");
        source.Children.Add(raster);
        LedMaskService.ApplyCellMask(renderProject, tile, source, applyMask: false);

        var host = new Border { Width = 1280, Height = 384, Background = Brushes.Black, Child = source };
        host.Measure(new Size(host.Width, host.Height));
        host.Arrange(new Rect(0, 0, host.Width, host.Height));
        host.UpdateLayout();
        LedMaskService.SnapContentOrigin(renderProject, tile, raster, source);

        var bitmap = new RenderTargetBitmap((int)host.Width, (int)host.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(outputPath);
        encoder.Save(stream);
    }

    private static void ValidateStaticAndScrollingLedColors()
    {
        var tile = new BoardTile { UseLedEffect = true };
        foreach (var mode in Enum.GetValues<LedAppearanceMode>())
        foreach (var shape in Enum.GetValues<LedDotShape>())
        foreach (var color in new[] { Color.FromRgb(255, 75, 0), Colors.Lime, Colors.White,
                     Color.FromArgb(128, 17, 83, 149) })
        foreach (var scale in new[] { 8d, 6.75 })
        {
            var project = new BoardProject
            {
                LedModeEnabled = true, LedAppearance = mode, LedDotShape = shape, LedGlowIntensity = 0.6
            };
            var fixedSource = new Border { Width = 4, Height = 3, Background = new SolidColorBrush(color) };
            var fixedImage = LedDotRasterService.Create(project, tile, fixedSource)!;
            var repeated = LedDotRasterService.Create(project, tile, fixedSource)!;
            if (!ReferenceEquals(fixedImage.Source, repeated.Source))
                throw new InvalidOperationException("固定LEDの画素キャッシュが再利用されていません。");
            var scrollingSource = new Border { Width = 4, Height = 3, Background = new SolidColorBrush(color) };
            LedMaskService.ApplyAnimatedSourceMask(project, tile, scrollingSource);
            var fixedPixels = RenderLedColorPixels(fixedImage, scale);
            var scrollingPixels = RenderLedColorPixels(scrollingSource, scale);
            var maximumDifference = fixedPixels.Zip(scrollingPixels, (a, b) => Math.Abs(a - b)).Max();
            if (maximumDifference > 1)
                throw new InvalidOperationException($"固定／スクロールのLED色に差があります: {mode}/{shape}/{color}, 倍率{scale}, 差{maximumDifference}");
            if (!fixedPixels.Where((_, index) => index % 4 != 3).Any(value => value > 0))
                throw new InvalidOperationException("色比較用LEDが消灯しています。");
            if (color.B == 0 && fixedPixels.Where((_, index) => index % 4 == 0).Any(value => value != 0))
                throw new InvalidOperationException("赤・緑・橙のLEDへ青色が混入しています。");
        }
        foreach (var mode in Enum.GetValues<LedAppearanceMode>())
        foreach (var font in new[] { "Yu Gothic UI", "JF Dot jiskan24" })
        {
            var project = new BoardProject { LedModeEnabled = true, LedAppearance = mode };
            TextBlock MakeText()
            {
                var text = new TextBlock();
                TextInlineService.PopulateLiteral(text, "普通 鵜坂", font, 24,
                    new SolidColorBrush(Color.FromRgb(255, 75, 0)), FontWeights.Normal,
                    characterSpacing: -1, snapToLogicalPixels: true);
                LedMaskService.ApplySourcePixelRasterization(project, tile, text);
                return text;
            }
            var fixedText = LedDotRasterService.Create(project, tile, MakeText())!;
            var movingText = MakeText();
            LedMaskService.ApplyAnimatedSourceMask(project, tile, movingText);
            var fixedPixels = RenderLedColorPixels(fixedText, 6.75);
            var movingPixels = RenderLedColorPixels(movingText, 6.75);
            // 生文字と等倍スナップショットでは輪郭の丸めに数階調の差が生じる。
            // 単色画素の厳密比較に加え、文字全体のRGB各成分と明るさも比較する。
            if (fixedPixels.Length != movingPixels.Length)
                throw new InvalidOperationException($"固定／スクロールの文字描画が異なります: {mode}/{font}");
            for (var component = 0; component < 3; component++)
            {
                var fixedTotal = fixedPixels.Where((_, i) => i % 4 == component).Sum(value => (long)value);
                var movingTotal = movingPixels.Where((_, i) => i % 4 == component).Sum(value => (long)value);
                // 異なるラスタ経路の輪郭・半透明画素の丸めは1%まで許容する。
                // 設定色の増幅やチャンネルの飽和による色差は許容しない。
                if (Math.Abs(fixedTotal - movingTotal) > Math.Max(1, fixedTotal * 0.01))
                    throw new InvalidOperationException($"固定／スクロールの文字色・明るさが異なります: {mode}/{font}, 成分{component}, 固定{fixedTotal}, 移動{movingTotal}");
            }
        }
        var large = new Border { Width = 128, Height = 65, Background = Brushes.Orange };
        var largeRaster = LedDotRasterService.Create(new BoardProject { LedModeEnabled = true }, tile, large)!;
        if (largeRaster.Source is not BitmapSource || largeRaster.OpacityMask is null)
            throw new InvalidOperationException("大きいLED内容で描画方式が切り替わっています。");
        Console.WriteLine("OK: 全LEDモード・形状・整数／非整数倍率で固定／スクロールの描画色が一致");
    }

    private static byte[] RenderLedColorPixels(FrameworkElement content, double scale)
    {
        var host = new Border
        {
            Width = content.Width, Height = content.Height, Background = Brushes.Black,
            Child = content, LayoutTransform = new ScaleTransform(scale, scale)
        };
        var size = new Size(Math.Ceiling(host.Width * scale), Math.Ceiling(host.Height * scale));
        host.Measure(size);
        host.Arrange(new Rect(size));
        host.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var pixels = new byte[(int)size.Width * (int)size.Height * 4];
        bitmap.CopyPixels(pixels, (int)size.Width * 4, 0);
        host.Child = null;
        return pixels;
    }

    private static Int32Rect RenderInkBounds(FrameworkElement content, int width, int height)
    {
        var host = new Grid { Width = width, Height = height, Background = Brushes.Transparent };
        host.Children.Add(content);
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        bitmap.CopyPixels(pixels, stride, 0);
        var minX = width;
        var minY = height;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (pixels[y * stride + x * 4 + 3] == 0) continue;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }
        host.Children.Clear();
        return maxX < 0 ? Int32Rect.Empty : new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }
}
