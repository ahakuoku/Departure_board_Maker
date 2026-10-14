using System.IO;
using System.IO.Pipes;
using System.Text;

namespace DepartureBoardSimulator.Services;

public sealed class ExternalTrainControlServer : IDisposable
{
    public const string PipeName = "DepartureBoardSimulator.TrainControl.v1";
    public const int MaximumMessageCharacters = 1024 * 1024;
    private readonly Func<string, Task<string>> _requestHandler;
    private readonly CancellationTokenSource _cancellation = new();
    private Task? _serverTask;

    public ExternalTrainControlServer(Func<string, Task<string>> requestHandler) =>
        _requestHandler = requestHandler;

    public void Start() => _serverTask ??= Task.Run(() => RunAsync(_cancellation.Token));

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellationToken);
                using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true)
                    { AutoFlush = true, NewLine = "\n" };
                while (pipe.IsConnected && !cancellationToken.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(cancellationToken);
                    if (line is null) break;
                    string response;
                    try
                    {
                        response = line.Length > MaximumMessageCharacters
                            ? "{\"protocol\":\"departure-board.train-control/1\",\"ok\":false,\"error\":{\"code\":\"MESSAGE_TOO_LARGE\",\"message\":\"1メッセージは1MiB以下にしてください。\"}}"
                            : await _requestHandler(line);
                    }
                    catch (Exception exception)
                    {
                        response = System.Text.Json.JsonSerializer.Serialize(new
                        {
                            protocol = ExternalTrainProtocol.ProtocolName,
                            ok = false,
                            error = new { code = "INTERNAL_ERROR", message = exception.Message }
                        });
                    }
                    await writer.WriteLineAsync(response.AsMemory(), cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
                                                exception is IOException or UnauthorizedAccessException)
            {
                // 別インスタンスの終了直後など、パイプ名が解放されるまで短く待って再試行する。
                await Task.Delay(250, cancellationToken);
            }
        }
    }

    public void Dispose()
    {
        _cancellation.Cancel();
        _cancellation.Dispose();
    }
}
