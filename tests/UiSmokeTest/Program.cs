using System.Windows;
using System.Windows.Threading;
using DepartureBoardSimulator;
using DepartureBoardSimulator.Models;
using DepartureBoardSimulator.Services;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var scene = new BoardScene
        {
            Name = "UI確認",
            Tiles = [new BoardTile { Text = "表示確認", Row = 0, Column = 0 }]
        };
        var project = new BoardProject
        {
            Rows = 1,
            Columns = 1,
            RowHeights = [96],
            ColumnWidths = [420],
            LedModeEnabled = true,
            LedScale = 4,
            Scenes = [scene],
            Rules = [new DisplayRule { Name = "終日", SceneId = scene.Id }]
        };

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var timeline = new TimelineWindow(project, () => { }, () => { }) { Opacity = 0, ShowInTaskbar = false };
        var display = new DisplayWindow { Opacity = 0, ShowInTaskbar = false };
        var main = new MainWindow { Opacity = 0, ShowInTaskbar = false };
        timeline.Show();
        display.UpdateDisplay(project, scene, DateTime.Today.AddHours(10));
        display.Show();
        main.Show();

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
}
