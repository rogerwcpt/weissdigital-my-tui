namespace MyTui.Terminal;

/// <summary>
/// Platform-specific PTY implementation behind <see cref="PtySession"/>.
/// </summary>
internal interface IPtyBackend : IDisposable
{
    int Pid { get; }

    int? ExitCode { get; }

    bool IsRunning { get; }

    bool IsBusy { get; }

    event Action<byte[]>? Output;

    void StartReading();

    void Write(ReadOnlySpan<byte> data);

    void Resize(int columns, int rows);

    bool PollExited();

    void Kill();
}
