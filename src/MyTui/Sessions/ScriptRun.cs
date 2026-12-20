using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace MyTui.Sessions;

/// <summary>A non-interactive script with bounded, live output, separate from the session PTY.</summary>
internal sealed class ScriptRun : IDisposable
{
    internal const int MaxOutputChars = 256 * 1024;

    private readonly object _gate = new();
    private readonly Process _process;
    private readonly CancellationTokenSource _cancel = new();
    private readonly StringBuilder _output = new();
    private bool _running = true;
    private bool _stopped;
    private bool _truncated;
    private int? _exitCode;
    private string? _error;
    private int _version = 1;

    private ScriptRun(Process process, string path, string cwd)
    {
        _process = process;
        Path = path;
        Cwd = cwd;
    }

    internal string Path { get; }
    internal string Cwd { get; }
    internal Task Completion { get; private set; } = Task.CompletedTask;

    internal bool IsRunning
    {
        get { lock (_gate) { return _running; } }
    }

    internal int Version
    {
        get { lock (_gate) { return _version; } }
    }

    internal readonly record struct Snapshot(int Version, string Text, string Status);

    internal Snapshot Capture()
    {
        lock (_gate)
        {
            string status = _running ? "running" : _stopped ? "stopped" : _error is not null ? "failed" : $"exited {_exitCode}";
            string text = $"Script: {Path}\nWorking directory: {Cwd}\n\n" + _output;
            if (_truncated)
            {
                text += "\n[output truncated]";
            }

            text += _running ? "\n\n[Running — F9 → Stop script]" : $"\n\n[{status}]";
            if (_error is not null)
            {
                text += "\n" + _error;
            }

            return new Snapshot(_version, text, status);
        }
    }

    internal static bool IsRunnable(string path) => IsRunnable(path, OperatingSystem.IsWindows());

    internal static bool IsRunnable(string path, bool isWindows)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.EndsWith(".sh", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return isWindows
            && (path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase));
    }

    internal static string RunnableHint =>
        OperatingSystem.IsWindows() ? "a .ps1, .cmd, .bat, or .sh file" : "a .sh file";

    internal static ScriptRun Start(string root, string path, IReadOnlyDictionary<string, string>? environment = null)
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Running scripts requires macOS, Linux, or Windows.");
        }

        path = System.IO.Path.GetFullPath(path);
        root = System.IO.Path.GetFullPath(root);
        if (!IsRunnable(path) || !File.Exists(path))
        {
            throw new IOException($"Select an existing {RunnableHint} to run.");
        }

        if (!Workspace.IsInside(root, path))
        {
            throw new IOException("The script is outside the session directory.");
        }

        (string fileName, IReadOnlyList<string> args) = OperatingSystem.IsWindows()
            ? ResolveWindowsInvocation(path)
            : ResolveUnixInvocation(path);

        var info = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
        };
        foreach (string argument in args)
        {
            info.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach ((string key, string value) in environment)
            {
                info.Environment[key] = value;
            }
        }

        var process = new Process { StartInfo = info };
        try
        {
            process.Start();
            process.StandardInput.Close(); // Interactive scripts belong in Terminal.
        }
        catch
        {
            process.Dispose();
            throw;
        }

        var run = new ScriptRun(process, path, root);
        run.Completion = run.ReadOutputAsync();
        return run;
    }

    private static (string FileName, IReadOnlyList<string> Args) ResolveUnixInvocation(string path)
    {
        // Invoke the shebang interpreter explicitly so scripts need not have executable permission.
        // Without a shebang, .sh files use the portable system shell, not the user's login shell.
        string? firstLine;
        using (var reader = File.OpenText(path))
        {
            firstLine = reader.ReadLine();
        }

        IReadOnlyList<string> interpreter = firstLine?.StartsWith("#!", StringComparison.Ordinal) == true
            ? CommandLine.Split(firstLine[2..])
            : ["/bin/sh"];
        if (interpreter.Count == 0)
        {
            throw new IOException("The script has an empty shebang.");
        }

        return (interpreter[0], [.. interpreter.Skip(1), path]);
    }

    private static (string FileName, IReadOnlyList<string> Args) ResolveWindowsInvocation(string path)
    {
        if (path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            string shell = ResolvePowerShell();
            return (shell, ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path]);
        }

        if (path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            string comspec = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";
            return (comspec, ["/d", "/c", path]);
        }

        string posixShell = ResolveWindowsPosixShell();
        return (posixShell, [path]);
    }

    private static string ResolvePowerShell()
    {
        if (CommandLine.Resolve("pwsh.exe") is { } pwsh)
        {
            return pwsh;
        }

        if (CommandLine.Resolve("powershell.exe") is { } powershell)
        {
            return powershell;
        }

        string? systemRoot = Environment.GetEnvironmentVariable("SystemRoot");
        if (!string.IsNullOrWhiteSpace(systemRoot))
        {
            string fallback = System.IO.Path.Combine(systemRoot, "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
            if (File.Exists(fallback))
            {
                return fallback;
            }
        }

        throw new IOException("PowerShell (pwsh.exe or powershell.exe) was not found.");
    }

    private static string ResolveWindowsPosixShell()
    {
        if (CommandLine.Resolve("bash.exe") is { } bash)
        {
            return bash;
        }

        if (CommandLine.Resolve("sh.exe") is { } sh)
        {
            return sh;
        }

        string? programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            string gitBash = System.IO.Path.Combine(programFiles, "Git", "bin", "bash.exe");
            if (File.Exists(gitBash))
            {
                return gitBash;
            }
        }

        throw new IOException("No POSIX shell (bash.exe or sh.exe) was found on PATH to run .sh scripts.");
    }

    internal void Stop()
    {
        lock (_gate)
        {
            if (!_running || _stopped)
            {
                return;
            }

            // Kill descendants as well as the interpreter (e.g. a script waiting on sleep).
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException) { } // Exited between checking and killing.
            catch (Win32Exception ex)
            {
                _error = ex.Message;
                _version++;
                return;
            }

            _stopped = true;
            // Let ReadOutputAsync drain the pipes before its timeout cancels pending reads.
        }
    }

    public void Dispose() => Stop();

    private async Task ReadOutputAsync()
    {
        Task stdout = PumpAsync(_process.StandardOutput);
        Task stderr = PumpAsync(_process.StandardError);
        try
        {
            await _process.WaitForExitAsync().ConfigureAwait(false);
            // A background descendant may keep a pipe open after the interpreter exits.
            try
            {
                await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _cancel.Cancel();
            }

            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            lock (_gate) { _error = ex.Message; }
        }
        finally
        {
            lock (_gate)
            {
                _exitCode = _process.HasExited ? _process.ExitCode : null;
                _running = false;
                _version++;
                _process.Dispose();
                _cancel.Dispose();
            }
        }
    }

    private async Task PumpAsync(StreamReader reader)
    {
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), _cancel.Token).ConfigureAwait(false)) > 0)
        {
            lock (_gate)
            {
                int take = Math.Min(count, MaxOutputChars - _output.Length);
                if (take > 0)
                {
                    _output.Append(buffer, 0, take);
                }

                bool wasTruncated = _truncated;
                _truncated |= take < count;
                if (take > 0 || wasTruncated != _truncated)
                {
                    _version++;
                }
            }
        }
    }
}
