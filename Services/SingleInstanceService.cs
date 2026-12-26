using System.IO;
using System.IO.Pipes;
using System.Text;

namespace FlowZip.Services;

/// <summary>
/// Single-instance coordinator using Mutex + NamedPipe so opening new files routes into tabs
/// of the existing FlowZip window instead of spawning duplicate processes.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = "FlowZip_SingleInstance_MainWindow_Mutex";
    private const string PipeName = "FlowZip_SingleInstance_IPC_Pipe";

    private Mutex? _mutex;
    private CancellationTokenSource? _cts;

    public bool TryAcquirePrimary()
    {
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
            return false;
        }
        return true;
    }

    public static bool ForwardArgsToPrimary(string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1200);
            string payload = string.Join("\n", args);
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void StartListening(Action<string[]> onArgsReceived)
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    using var sr = new StreamReader(server, Encoding.UTF8);
                    string payload = await sr.ReadToEndAsync();
                    string[] args = payload.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    onArgsReceived(args);
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(200, ct); }
            }
        }, ct);
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _mutex?.ReleaseMutex(); _mutex?.Dispose(); } catch { }
    }
}
