namespace MyTui.Terminal;

/// <summary>
/// One process hosted on a platform PTY: POSIX PTY on macOS/Linux, ConPTY + Job Object on Windows.
/// </summary>
internal sealed class PtySession : IDisposable
{
    private readonly IPtyBackend _backend;

    private PtySession(IPtyBackend backend) => _backend = backend;

    internal int Pid => _backend.Pid;

    internal int? ExitCode => _backend.ExitCode;

    internal bool IsRunningInstance => _backend.IsRunning;

    internal bool IsBusy => _backend.IsBusy;

    internal event Action<byte[]>? Output
    {
        add => _backend.Output += value;
        remove => _backend.Output -= value;
    }

    internal static PtySession Start(
        string file,
        IReadOnlyList<string> arguments,
        int columns,
        int rows,
        IReadOnlyDictionary<string, string>? environment = null,
        string? workingDirectory = null)
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("PTY sessions require macOS, Linux, or Windows.");
        }

        if (string.IsNullOrWhiteSpace(file))
        {
            throw new ArgumentException("A command path is required.", nameof(file));
        }

        if (columns < 1 || rows < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(columns), "Columns and rows must be at least 1.");
        }

        if (!File.Exists(file))
        {
            throw new FileNotFoundException("Command was not found.", file);
        }

        IPtyBackend backend = OperatingSystem.IsWindows()
            ? WindowsPtyBackend.Start(file, arguments, columns, rows, environment, workingDirectory)
            : UnixPtyBackend.Start(file, arguments, columns, rows, environment, workingDirectory);
        return new PtySession(backend);
    }

    internal void StartReading() => _backend.StartReading();

    internal void Write(ReadOnlySpan<byte> data) => _backend.Write(data);

    internal void Resize(int columns, int rows) => _backend.Resize(columns, rows);

    internal bool PollExited() => _backend.PollExited();

    internal static bool IsRunning(int pid) =>
        OperatingSystem.IsWindows()
            ? WindowsPtyBackend.IsProcessRunning(pid)
            : UnixPtyBackend.IsProcessRunning(pid);

    internal void Kill() => _backend.Kill();

    public void Dispose() => _backend.Dispose();

    internal static int DecodeWaitStatus(int status)
    {
        int signal = status & 0x7f;
        if (signal == 0 || signal == 0x7f)
        {
            return (status >> 8) & 0xff;
        }

        return 128 + signal;
    }
}
