using System.Windows;
using System.Windows.Input;
using DepartureBoardSimulator.Models;
using DepartureBoardSimulator.Services;

namespace DepartureBoardSimulator;

public partial class DisplayWindow : Window
{
    public DisplayWindow() => InitializeComponent();

    public void ShowOnMonitor(MonitorDescriptor monitor)
    {
        Show();
        MonitorService.PlaceFullscreen(this, monitor);
        Activate();
    }

    public void UpdateDisplay(BoardProject project, BoardScene? scene, DateTime currentTime,
        bool checkLayout = true) =>
        Preview.ShowBoard(project, scene, currentTime.TimeOfDay, checkLayout);

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
