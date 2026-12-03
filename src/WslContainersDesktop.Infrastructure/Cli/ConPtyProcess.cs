using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Win32.SafeHandles;

namespace WslContainersDesktop.Infrastructure.Cli;

/// <summary>Owns a Windows pseudoconsole and exactly one child process, never a container lifecycle.</summary>
public sealed class ConPtyProcess(string executablePath, IReadOnlyList<string> arguments) : IWslcTerminalProcess
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly SemaphoreSlim _inputGate = new(1, 1);
    private readonly Channel<string> _output = Channel.CreateBounded<string>(new BoundedChannelOptions(8)
    {
        FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = true,
    });
    private NamedPipeServerStream? _input;
    private NamedPipeServerStream? _reader;
    private SafeProcessHandle? _process;
    private IntPtr _console;
    private Task? _pump;
    private Task? _exit;
    private Task? _close;
    private bool _started;
    private bool _disposed;

    /// <inheritdoc />
    public bool HasExited => _process is { IsInvalid: false, IsClosed: false } process &&
        Native.WaitForSingleObject(process, 0) == 0;

    /// <inheritdoc />
    public int ExitCode
    {
        get
        {
            if (_process is null || !Native.GetExitCodeProcess(_process, out uint code))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return unchecked((int)code);
        }
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_started) throw new InvalidOperationException("The terminal process has already started.");
        _started = true;
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("ConPTY requires Windows.");
        NamedPipeClientStream? childInput = null;
        NamedPipeClientStream? childOutput = null;
        IntPtr attributes = IntPtr.Zero;
        bool attributesInitialized = false;
        try
        {
            (_input, childInput) = await CreatePipeAsync(PipeDirection.Out, cancellationToken).ConfigureAwait(false);
            (_reader, childOutput) = await CreatePipeAsync(PipeDirection.In, cancellationToken).ConfigureAwait(false);
            Marshal.ThrowExceptionForHR(Native.CreatePseudoConsole(new Coord(80, 24),
                childInput.SafePipeHandle, childOutput.SafePipeHandle, 0, out _console));
            _pump = PumpAsync(_reader);

            nuint size = 0;
            Native.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            attributes = Marshal.AllocHGlobal(checked((int)size));
            if (!Native.InitializeProcThreadAttributeList(attributes, 1, 0, ref size))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            attributesInitialized = true;
            if (!Native.UpdateProcThreadAttribute(attributes, 0, (IntPtr)0x00020016,
                _console, (nuint)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var startup = new StartupInfoEx
            {
                // Null standard handles prevent duplication of a redirected parent's pipes (terminal#11276).
                StartupInfo = new StartupInfo { Size = Marshal.SizeOf<StartupInfoEx>(), Flags = 0x00000100 },
                AttributeList = attributes,
            };
            string command = string.Join(" ", new[] { executablePath }.Concat(arguments).Select(QuoteArgument));
            cancellationToken.ThrowIfCancellationRequested();
            if (!Native.CreateProcess(null, new StringBuilder(command), IntPtr.Zero, IntPtr.Zero,
                false, 0x00080000, IntPtr.Zero, null, ref startup, out ProcessInformation info))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "The terminal process could not be started.");
            _process = new SafeProcessHandle(info.Process, true);
            using var thread = new SafeWaitHandle(info.Thread, true);
            _exit = ObserveExitAsync(_process);
        }
        catch
        {
            childInput?.Dispose();
            childOutput?.Dispose();
            await CloseAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            childInput?.Dispose();
            childOutput?.Dispose();
            if (attributesInitialized) Native.DeleteProcThreadAttributeList(attributes);
            if (attributes != IntPtr.Zero) Marshal.FreeHGlobal(attributes);
        }
    }

    /// <inheritdoc />
    public IAsyncEnumerable<string> ReadOutputAsync(CancellationToken cancellationToken = default) =>
        _output.Reader.ReadAllAsync(cancellationToken);

    /// <inheritdoc />
    public async Task WriteInputAsync(string input, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
        await _inputGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_closing.IsCancellationRequested, this);
            if (_input is null) throw new InvalidOperationException("The terminal has not started.");
            await _input.WriteAsync(Encoding.UTF8.GetBytes(input), linked.Token).ConfigureAwait(false);
        }
        finally { _inputGate.Release(); }
    }

    /// <inheritdoc />
    public Task FlushInputAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public void Resize(int columns, int rows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, 500);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, 300);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_close is not null, this);
            if (_console == IntPtr.Zero) throw new InvalidOperationException("The terminal has not started.");
            Marshal.ThrowExceptionForHR(Native.ResizePseudoConsole(_console, new Coord((short)columns, (short)rows)));
        }
    }

    /// <inheritdoc />
    public void Kill()
    {
        if (_process is { IsInvalid: false, IsClosed: false } process && !HasExited &&
            !Native.TerminateProcess(process, 1) && !HasExited)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    /// <inheritdoc />
    public Task CloseAsync()
    {
        lock (_gate) { return _close ??= CloseCoreAsync(); }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_close is not { IsCompleted: true })
            throw new InvalidOperationException("Await CloseAsync before disposing a pseudoconsole.");
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _closing.Dispose();
            _inputGate.Dispose();
        }
    }

    private async Task CloseCoreAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        try
        {
            Kill();
            await _inputGate.WaitAsync().ConfigureAwait(false);
            try { _input?.Dispose(); }
            finally { _inputGate.Release(); }
        }
        finally
        {
            try
            {
                if (_exit is not null) await _exit.ConfigureAwait(false);
                else await CloseConsoleAsync().ConfigureAwait(false);
                if (_pump is not null) await _pump.ConfigureAwait(false);
                if (_process is { IsInvalid: false, IsClosed: false } process)
                    await Task.Run(() =>
                    {
                        if (Native.WaitForSingleObject(process, uint.MaxValue) != 0)
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                    }).ConfigureAwait(false);
            }

            finally
            {
                _reader?.Dispose();
                _process?.Dispose();
                _output.Writer.TryComplete();
            }
        }
    }

    private async Task ObserveExitAsync(SafeProcessHandle process)
    {
        await Task.Run(() =>
        {
            if (Native.WaitForSingleObject(process, uint.MaxValue) != 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }).ConfigureAwait(false);
        await CloseConsoleAsync().ConfigureAwait(false);
    }

    private Task CloseConsoleAsync()
    {
        IntPtr console;
        lock (_gate) { console = _console; _console = IntPtr.Zero; }
        // ClosePseudoConsole may wait for its output pipe. PumpAsync keeps draining during teardown.
        return console == IntPtr.Zero ? Task.CompletedTask : Task.Run(() => Native.ClosePseudoConsole(console));
    }

    private async Task PumpAsync(Stream stream)
    {
        Exception? failure = null;
        try
        {
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true),
                detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
            var buffer = new char[4096];
            int prefix = 0;
            int count;
            while ((count = await reader.ReadAsync(buffer.AsMemory(prefix)).ConfigureAwait(false)) != 0)
            {
                count += prefix;
                char trailing = buffer[count - 1];
                prefix = char.IsHighSurrogate(trailing) ? 1 : 0;
                count -= prefix;
                if (!_closing.IsCancellationRequested && count > 0)
                {
                    try { await _output.Writer.WriteAsync(new string(buffer, 0, count), _closing.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
                }
                // JSON bridge messages must contain whole UTF-16 scalars, not just whole UTF-8 bytes.
                if (prefix != 0) buffer[0] = trailing;
            }
            if (prefix != 0) throw new DecoderFallbackException("Terminal output ended inside a Unicode scalar.");
        }
        catch (Exception error)
        {
            failure = error;
            // A failed decoder must not leave ConPTY blocked writing to a pipe with no reader.
            stream.Dispose();
            throw;
        }
        finally { _output.Writer.TryComplete(failure); }
    }

    private static async Task<(NamedPipeServerStream, NamedPipeClientStream)> CreatePipeAsync(
        PipeDirection direction, CancellationToken token)
    {
        string name = $"Hakonexa.Terminal.{Guid.NewGuid():N}";
        var server = new NamedPipeServerStream(name, direction, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 65536, 65536);
        var client = new NamedPipeClientStream(".", name,
            direction == PipeDirection.In ? PipeDirection.Out : PipeDirection.In, PipeOptions.None);
        try
        {
            Task connection = server.WaitForConnectionAsync(token);
            await client.ConnectAsync(5000, token).ConfigureAwait(false);
            await connection.ConfigureAwait(false);
            return (server, client);
        }
        catch { client.Dispose(); server.Dispose(); throw; }
    }

    private static string QuoteArgument(string value)
    {
        var result = new StringBuilder("\"");
        int slashes = 0;
        foreach (char character in value)
        {
            if (character == '\\') { slashes++; continue; }
            if (character == '"') result.Append('\\', slashes * 2 + 1);
            else result.Append('\\', slashes);
            slashes = 0;
            result.Append(character);
        }
        return result.Append('\\', slashes * 2).Append('"').ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Coord(short x, short y)
    {
        public readonly short X = x;
        public readonly short Y = y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, ReservedSize;
        public IntPtr ReservedBytes, StandardInput, StandardOutput, StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo StartupInfo;
        public IntPtr AttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    private static class Native
    {
        [DllImport("kernel32.dll")]
        internal static extern int CreatePseudoConsole(Coord size, SafePipeHandle input, SafePipeHandle output, uint flags, out IntPtr console);
        [DllImport("kernel32.dll")]
        internal static extern int ResizePseudoConsole(IntPtr console, Coord size);
        [DllImport("kernel32.dll")]
        internal static extern void ClosePseudoConsole(IntPtr console);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, uint flags, ref nuint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, nuint size, IntPtr previous, IntPtr returned);
        [DllImport("kernel32.dll")]
        internal static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CreateProcess(string? application, StringBuilder command, IntPtr processAttributes,
            IntPtr threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint flags, IntPtr environment,
            string? directory, ref StartupInfoEx startup, out ProcessInformation process);
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern uint WaitForSingleObject(SafeProcessHandle handle, uint timeout);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool TerminateProcess(SafeProcessHandle process, uint code);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
    }
}
