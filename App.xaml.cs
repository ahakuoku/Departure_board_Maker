using System.Windows;
using DepartureBoardSimulator.Services;

namespace DepartureBoardSimulator;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Chromeリモートデスクトップの接続中だけソフトウェア描画へ退避する。
        RenderingCompatibilityService.Configure(e.Args);
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        RenderingCompatibilityService.Shutdown();
        base.OnExit(e);
    }
}
