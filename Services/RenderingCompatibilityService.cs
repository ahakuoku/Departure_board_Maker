using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DepartureBoardSimulator.Services;

/// <summary>
/// Chromeリモートデスクトップの接続中だけソフトウェア描画へ退避し、
/// ホストが常駐しているだけの状態ではWPFの既定描画を使用する。
/// </summary>
public static class RenderingCompatibilityService
{
    private const int ChromeRemoteDesktopConnectedEventId = 1;
    private const int ChromeRemoteDesktopDisconnectedEventId = 2;

    private static IReadOnlyCollection<string> _arguments = [];
    private static Timer? _connectionMonitor;
    private static bool? _lastConnectionState;
    private static int _monitorRunning;

    public static bool IsSoftwareRenderingEnabled { get; private set; }
    public static bool IsChromeRemoteDesktopConnected { get; private set; }
    public static string DiagnosticsPath =>
        Path.Combine(AppContext.BaseDirectory, "rendering-diagnostics.log");

    public static void Configure(IReadOnlyCollection<string> arguments)
    {
        _arguments = arguments;
        var connected = DetectChromeRemoteDesktopConnection();
        IsChromeRemoteDesktopConnected = connected;
        _lastConnectionState = connected;

        var useSoftware = ShouldUseSoftwareRendering(arguments, connected);
        ApplyRenderMode(useSoftware);
        WriteDiagnostics("Startup", connected, useSoftware, false);

        if (!HasArgument(arguments, "--hardware-rendering") &&
            !HasArgument(arguments, "--software-rendering"))
            _connectionMonitor = new Timer(MonitorConnectionState, null,
                TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public static void Shutdown()
    {
        _connectionMonitor?.Dispose();
        _connectionMonitor = null;
    }

    public static bool ShouldUseSoftwareRendering(
        IReadOnlyCollection<string> arguments, bool isChromeRemoteDesktopConnected)
    {
        if (HasArgument(arguments, "--hardware-rendering")) return false;
        if (HasArgument(arguments, "--software-rendering")) return true;
        return isChromeRemoteDesktopConnected;
    }

    public static bool DetectChromeRemoteDesktopConnection()
    {
        try
        {
            var hostStartedAt = GetChromeRemoteDesktopHostStartTime();
            if (hostStartedAt is null) return false;

            const string queryText =
                "*[System[Provider[@Name='chromoting'] and (EventID=1 or EventID=2)]]";
            var query = new EventLogQuery("Application", PathType.LogName, queryText)
            {
                ReverseDirection = true
            };
            using var reader = new EventLogReader(query);
            using var latestEvent = reader.ReadEvent();
            if (latestEvent?.TimeCreated is not { } eventTime || eventTime < hostStartedAt)
                return false;
            return latestEvent.Id == ChromeRemoteDesktopConnectedEventId;
        }
        catch
        {
            // 状態を取得できない場合は通常描画を維持する。
            return false;
        }
    }

    private static void MonitorConnectionState(object? state)
    {
        if (Interlocked.Exchange(ref _monitorRunning, 1) != 0) return;
        try
        {
            var connected = DetectChromeRemoteDesktopConnection();
            if (_lastConnectionState == connected) return;

            _lastConnectionState = connected;
            IsChromeRemoteDesktopConnected = connected;
            var useSoftware = ShouldUseSoftwareRendering(_arguments, connected);
            ApplyRenderMode(useSoftware);
            WriteDiagnostics("ConnectionStateChanged", connected, useSoftware, true);
        }
        finally
        {
            Volatile.Write(ref _monitorRunning, 0);
        }
    }

    private static void ApplyRenderMode(bool useSoftware)
    {
        void Apply()
        {
            RenderOptions.ProcessRenderMode = useSoftware
                ? RenderMode.SoftwareOnly
                : RenderMode.Default;
            IsSoftwareRenderingEnabled = useSoftware;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            Apply();
        else
            dispatcher.BeginInvoke(Apply);
    }

    private static DateTime? GetChromeRemoteDesktopHostStartTime()
    {
        var processes = Process.GetProcessesByName("remoting_host");
        try
        {
            DateTime? earliest = null;
            foreach (var process in processes)
            {
                var startedAt = process.StartTime;
                if (earliest is null || startedAt < earliest) earliest = startedAt;
            }
            return earliest;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static void WriteDiagnostics(string trigger, bool connected,
        bool softwareRequested, bool append)
    {
        try
        {
            var line = $"{DateTime.Now:O}\tTrigger={trigger}\t" +
                       $"ChromeRemoteDesktopConnected={connected}\t" +
                       $"WpfTier={RenderCapability.Tier >> 16}\t" +
                       $"RequestedMode={(softwareRequested ? "SoftwareOnly" : "Default")}" +
                       Environment.NewLine;
            if (append)
                File.AppendAllText(DiagnosticsPath, line);
            else
                File.WriteAllText(DiagnosticsPath, line);
        }
        catch
        {
            // 診断ログを書けなくても描画方式の切替は継続する。
        }
    }

    private static bool HasArgument(IEnumerable<string> arguments, string expected) =>
        arguments.Any(argument => string.Equals(argument, expected,
            StringComparison.OrdinalIgnoreCase));
}
