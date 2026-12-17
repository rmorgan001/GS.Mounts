using System.IO.Pipes;
using System.Text;

namespace GS.Mounts.Desktop;

// Only one window runs for a person. A second launch hands its address to the first, which comes to the front,
// and ends.
internal sealed class SingleInstance : IDisposable
{
    private const string Name = "GreenSwampMounts.Desktop";

    // One window for each signed-in user: the mutex is the user's own, so the pipe is too, or a second user's
    // window could not make it and would find the first user's, which it may not use.
    private static string PipeName => Name + "." + Environment.UserName;

    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <summary>An address another launch has asked this window to show.</summary>
    public event Action<string>? Requested
    {
        add
        {
            string? early;
            lock (_gate)
            {
                _requested += value;
                (early, _early) = (_early, null);
            }

            // A request that came before the window was listening is shown now.
            if (early is not null) value?.Invoke(early);
        }
        remove
        {
            lock (_gate) _requested -= value;
        }
    }

    private readonly Lock _gate = new();
    private Action<string>? _requested;
    private string? _early;

    /// <summary>
    /// Takes the place of the one window, or, if there is one already, asks it to show the address and returns null.
    /// </summary>
    public static SingleInstance? TryStart(string address)
    {
        var mutex = new Mutex(true, @"Local\" + Name, out var first);
        if (first)
        {
            var only = new SingleInstance(mutex);
            _ = Task.Run(only.ListenAsync);
            return only;
        }

        mutex.Dispose();
        Ask(address);
        return null;
    }

    // The first window may still be starting, so the connection is tried for a few seconds.
    private static void Ask(string address)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                pipe.Connect(250);
                var bytes = Encoding.UTF8.GetBytes(address);
                pipe.Write(bytes, 0, bytes.Length);
                return;
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(150);
            }
        }

        Log.Write("The window already running did not answer");
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                var address = await reader.ReadToEndAsync(_stop.Token);
                Action<string>? handler;
                lock (_gate)
                {
                    handler = _requested;
                    if (handler is null) _early = address.Trim();
                }

                handler?.Invoke(address.Trim());
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception e)
            {
                // Keep listening, but not in a tight loop if the pipe cannot be made.
                Log.Write($"Single instance pipe: {e.Message}");
                try
                {
                    await Task.Delay(500, _stop.Token);
                }
                catch (Exception d) when (d is OperationCanceledException or ObjectDisposedException)
                {
                    return;
                }
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
        _stop.Dispose();
    }
}
