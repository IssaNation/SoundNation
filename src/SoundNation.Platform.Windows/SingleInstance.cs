using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace SoundNation.Platform.Windows;

/// <summary>
/// Keeps one copy of the app per user session. The first copy owns a named mutex and listens on
/// a named pipe; a later copy finds the mutex owned, asks the first copy over the pipe to show
/// its window, and exits.
/// </summary>
/// <remarks>
/// <para>The slot is the mutex's ownership, not its existence: a later copy's handle never keeps the
/// slot, and when the first copy ends without releasing it (a crash), the next copy takes it over.
/// A mutex belongs to the thread that owns it, so a thread of this object's own holds it; this object
/// can then be disposed on any thread, and two of them in one process behave like two copies.</para>
/// <para>The mutex lives in the session's <c>Local\</c> namespace. Pipe names are machine-wide, so the
/// pipe name also carries the user's SID and the session ID, and the pipe accepts only the current
/// user (<see cref="PipeOptions.CurrentUserOnly"/>).</para>
/// </remarks>
public sealed class SingleInstance : IDisposable
{
    private const string ActivateMessage = "activate";
    private const int MaxMessageBytes = 64;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    private readonly string _mutexName;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stopListening = new();
    private readonly ManualResetEventSlim _release = new();
    private Mutex? _mutex;
    private Thread? _owner;
    private Task? _listener;
    private bool _disposed;

    /// <summary>
    /// Claims the single-instance slot for <paramref name="applicationId"/>, or finds that
    /// another copy already holds it.
    /// </summary>
    /// <param name="applicationId">A name shared by every copy of the app, for example "SoundNation".</param>
    public SingleInstance(string applicationId)
    {
        var scopedName = ScopedName(applicationId);
        _pipeName = scopedName;
        _mutexName = $@"Local\{scopedName}";
        Claim(TimeSpan.Zero);
    }

    /// <summary>
    /// Raised in the first copy, on a thread-pool thread, when another copy asks it to show its window.
    /// </summary>
    public event EventHandler? ActivationRequested;

    /// <summary>
    /// Gets a value indicating whether this is the first copy. When <see langword="false"/>, call
    /// <see cref="TryActivateFirstInstance"/>; if that fails, <see cref="TryClaimSlot"/>, and exit
    /// unless it succeeds.
    /// </summary>
    public bool IsFirstInstance { get; private set; }

    /// <summary>
    /// Tries once more to claim the slot, for a copy that is not the first one. It succeeds when the
    /// first copy has gone since, for example when it was exiting and so could not be activated.
    /// </summary>
    /// <param name="timeout">How long to wait for the first copy to go. Not at all by default.</param>
    /// <returns><see langword="true"/> when this copy is now the first copy.</returns>
    public bool TryClaimSlot(TimeSpan timeout = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsFirstInstance)
        {
            Claim(timeout);
        }

        return IsFirstInstance;
    }

    /// <summary>
    /// Starts accepting activation requests from later copies. Only the first copy may listen.
    /// </summary>
    public void ListenForActivation()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsFirstInstance)
        {
            throw new InvalidOperationException("Only the first instance listens for activation requests.");
        }

        _listener ??= Task.Run(() => ListenAsync(_stopListening.Token));
    }

    /// <summary>
    /// Stops accepting activation requests, once the window can no longer be shown. The slot stays
    /// claimed until <see cref="Dispose"/>: a copy started in between finds no one listening, and
    /// claims the slot if this copy has gone by then.
    /// </summary>
    public void StopListening()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _stopListening.Cancel();
        _listener?.Wait(StopTimeout);
    }

    /// <summary>
    /// Asks the first copy to show its window.
    /// </summary>
    /// <param name="timeout">How long to wait for the first copy to accept the request.</param>
    /// <returns><see langword="true"/> when the first copy received the request.</returns>
    public bool TryActivateFirstInstance(TimeSpan timeout)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        try
        {
            client.Connect(timeout);
            AllowServerToTakeForeground(client);
            client.Write(Encoding.UTF8.GetBytes(ActivateMessage));
            client.Flush();
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (IOException)
        {
            // The first copy closed the pipe between connecting and writing, for example while exiting.
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // The pipe exists but this copy may not use it: it belongs to another user, or to a copy
            // running with other rights, for example one started as administrator.
            return false;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopListening.Cancel();
        _listener?.Wait(StopTimeout);
        _stopListening.Dispose();

        // The owner thread releases the slot and ends.
        _release.Set();
        _owner?.Join();
        _release.Dispose();
        _mutex?.Dispose();
    }

    /// <summary>
    /// Gets the name shared by every copy of the app run by this user in this session.
    /// </summary>
    internal static string ScopedName(string applicationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        if (applicationId.Contains('\\', StringComparison.Ordinal))
        {
            throw new ArgumentException("The application ID cannot contain a backslash.", nameof(applicationId));
        }

        return $"{applicationId}.{CurrentUserSid()}.{CurrentSessionId()}";
    }

    private static void AllowServerToTakeForeground(NamedPipeClientStream client)
    {
        // Windows lets only the foreground process bring a window to the front. This copy was just
        // started by the user, so it has that right and can pass it to the first copy. Failure is
        // harmless: the first copy's taskbar button flashes instead.
        if (NativeMethods.GetNamedPipeServerProcessId(client.SafePipeHandle, out var serverProcessId))
        {
            _ = NativeMethods.AllowSetForegroundWindow(serverProcessId);
        }
    }

    private static string CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? "unknown-user";
    }

    private static int CurrentSessionId()
    {
        using var process = Process.GetCurrentProcess();
        return process.SessionId;
    }

    private void Claim(TimeSpan timeout)
    {
        try
        {
            _mutex ??= new Mutex(initiallyOwned: false, _mutexName);
        }
        catch (UnauthorizedAccessException)
        {
            // The mutex exists, but its access list keeps this copy out: another copy holds the slot
            // with other rights, for example one started as administrator.
            return;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // Something other than a mutex has the name, so this copy cannot hold the slot either.
            return;
        }

        var mutex = _mutex;
        var tried = new TaskCompletionSource<bool>();
        var owner = new Thread(() =>
        {
            bool claimed;
            try
            {
                claimed = mutex.WaitOne(timeout);
            }
            catch (AbandonedMutexException)
            {
                // The copy that held the slot ended without releasing it (it crashed or was stopped).
                // This thread owns it now.
                claimed = true;
            }

            tried.SetResult(claimed);
            if (claimed)
            {
                // Held until Dispose. A background thread, so it never keeps the process alive; if the
                // process ends without Dispose, Windows frees the slot for the next copy.
                _release.Wait();
                mutex.ReleaseMutex();
            }
        })
        {
            IsBackground = true,
            Name = "Single instance slot",
        };
        owner.Start();

        if (tried.Task.GetAwaiter().GetResult())
        {
            _owner = owner;
            IsFirstInstance = true;
        }
    }

    private static bool IsActivateMessage(ReadOnlySpan<byte> message) =>
        message.SequenceEqual(Encoding.UTF8.GetBytes(ActivateMessage));

    private static async Task<int> ReadMessageAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        // A client that connects and never writes must not stall the listener.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ReadTimeout);

        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), timeout.Token).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxMessageBytes];
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await using (server.ConfigureAwait(false))
                {
                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                    var length = await ReadMessageAsync(server, buffer, cancellationToken).ConfigureAwait(false);
                    if (IsActivateMessage(buffer.AsSpan(0, length)))
                    {
                        ActivationRequested?.Invoke(this, EventArgs.Empty);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                // The read timed out; wait for the next client.
            }
            catch (IOException)
            {
                // The client went away mid-message, or the previous pipe instance is still closing.
                // The pause keeps a persistent failure from spinning a core.
                await Task.Delay(RetryDelay, CancellationToken.None).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                // Another user owns a pipe with this name; activation requests cannot reach us.
                return;
            }
        }
    }
}
