using MyTui.Persistence;
using MyTui.Terminal;

namespace MyTui.Sessions;

/// <summary>
/// One saved session plus the process that exists only while this launch is running.
/// Pid, exit code, and the inherited environment are not part of the saved shape.
/// </summary>
internal sealed class Session
{
    private string? _runningCommand;
    private IReadOnlyList<string>? _runningArgs;

    private Session()
    {
    }

    internal Guid Id { get; private init; }

    internal string Name { get; set; } = "";

    internal string Cwd { get; set; } = "";

    internal string Command { get; set; } = "";

    internal string? ResumeCommand { get; set; }

    internal List<string> Args { get; } = [];

    internal Dictionary<string, string> Env { get; } = [];

    internal DateTimeOffset Created { get; private init; }

    internal SessionTab Tab { get; set; } = SessionTab.Terminal;

    internal TerminalSession? Terminal { get; private set; }

    internal string? SelectedPath { get; set; }

    internal ScriptRun? Script { get; private set; }

    internal bool ShowingScriptOutput { get; set; }

    internal string? StartError { get; set; }

    internal bool HasAttention { get; set; }

    internal bool HasResumePrompt => Terminal is null && !string.IsNullOrWhiteSpace(ResumeCommand);

    internal bool IsRunning => Terminal is { } process && !process.HasExited && process.IsRunning;

    /// <summary>
    /// A shell is busy while a command is in the foreground or it still has a child process.
    /// Any other command is busy for as long as it is running.
    /// </summary>
    internal bool IsBusy => IsBusySession(_runningCommand ?? Command, _runningArgs ?? Args, IsRunning, Terminal?.IsBusy == true);

    internal string WindowTitle => Name;

    internal string ListLabel
    {
        get
        {
            if (Terminal is null)
            {
                return Name + " · stopped";
            }

            if (Terminal.HasExited)
            {
                return Name + " · exited";
            }

            return Name;
        }
    }

    /// <summary>Shells wait at a prompt. Everything else is the command the session was started to run.</summary>
    internal static bool IsBusySession(string command, IReadOnlyList<string> args, bool running, bool foregroundWork)
    {
        if (!running)
        {
            return false;
        }

        if (foregroundWork)
        {
            return true;
        }

        return !IsInteractiveShell(command, args);
    }

    private static bool IsInteractiveShell(string command, IReadOnlyList<string> args)
    {
        string normalized = NormalizeShellName(command);
        if (normalized is "cmd")
        {
            foreach (string arg in args)
            {
                if (string.Equals(arg, "/c", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        if (normalized is "pwsh" or "powershell")
        {
            foreach (string arg in args)
            {
                if (IsPowerShellNonInteractiveArg(arg))
                {
                    return false;
                }
            }

            return true;
        }

        if (!IsPosixShellName(normalized))
        {
            return false;
        }

        foreach (string arg in args)
        {
            if (arg is "-c" or "--command")
            {
                return false;
            }

            if (arg.Length > 1 && arg[0] == '-' && arg[1] != '-' && arg.Contains('c'))
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeShellName(string command)
    {
        int slash = command.LastIndexOfAny(['/', '\\']);
        string name = slash >= 0 ? command[(slash + 1)..] : command;
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return name.ToLowerInvariant();
    }

    private static bool IsPosixShellName(string name) =>
        name is "sh" or "bash" or "zsh" or "fish" or "dash" or "ksh" or "mksh" or "csh" or "tcsh" or "nu";

    private static bool IsPowerShellNonInteractiveArg(string arg) =>
        arg.Equals("-c", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("-command", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("-f", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("-file", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("-e", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("-ec", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("-encodedcommand", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("-noninteractive", StringComparison.OrdinalIgnoreCase);

    internal string StatusLine
    {
        get
        {
            if (!string.IsNullOrEmpty(StartError) && !IsRunning)
            {
                return Fit($"{Name}  {StartError}");
            }

            if (Terminal is { } process)
            {
                if (!process.HasExited)
                {
                    return Fit($"{Name}  {Cwd}  pid {process.Pid}");
                }

                string code = process.ExitCode?.ToString() ?? "?";
                return Fit($"{Name}  {Cwd}  exited {code}  Enter starts");
            }

            return Fit($"{Name}  {Cwd}  stopped  Enter starts");
        }
    }

    internal static Session Create(
        string name,
        string cwd,
        string command,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string>? env,
        string? resumeCommand = null)
    {
        var session = new Session
        {
            Id = Guid.NewGuid(),
            Name = name.Trim(),
            Cwd = cwd,
            Command = command.Trim(),
            ResumeCommand = NormalizeResumeCommand(resumeCommand),
            Created = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
        };
        session.Args.AddRange(args);
        CopyEnv(env, session.Env);
        return session;
    }

    internal static bool TryRestore(PersistedSession dto, out Session session)
    {
        session = null!;
        if (!Guid.TryParse(dto.Id, out Guid id) || string.IsNullOrWhiteSpace(dto.Command))
        {
            return false;
        }

        string name = string.IsNullOrWhiteSpace(dto.Name) ? Path.GetFileName(dto.Command) : dto.Name.Trim();
        string fallbackCwd = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : "/";
        session = new Session
        {
            Id = id,
            Name = name,
            Cwd = string.IsNullOrWhiteSpace(dto.Cwd) ? fallbackCwd : dto.Cwd,
            Command = dto.Command.Trim(),
            ResumeCommand = NormalizeResumeCommand(dto.ResumeCommand),
            Created = dto.Created,
            Tab = SessionTabNames.Parse(dto.LastFocusedTab),
        };
        if (dto.Args is not null)
        {
            session.Args.AddRange(dto.Args.Where(arg => !string.IsNullOrEmpty(arg)));
        }

        CopyEnv(dto.Env, session.Env);
        return true;
    }

    internal void Start(int columns, int rows) => Start(columns, rows, resume: false);

    internal void Start(int columns, int rows, bool resume)
    {
        if (IsRunning)
        {
            return;
        }

        Terminal?.Dispose();
        Terminal = null;
        _runningCommand = null;
        _runningArgs = null;
        if (!Directory.Exists(Cwd))
        {
            throw new IOException($"cwd is not a directory: {Cwd}");
        }

        string command;
        IReadOnlyList<string> args;
        if (resume && !string.IsNullOrWhiteSpace(ResumeCommand))
        {
            IReadOnlyList<string> tokens = CommandLine.SplitCommandLine(ResumeCommand);
            if (tokens.Count == 0)
            {
                throw new IOException($"Cannot find command: {ResumeCommand}");
            }

            command = tokens[0];
            args = tokens.Count > 1 ? tokens.Skip(1).ToArray() : [];
        }
        else
        {
            command = Command;
            args = Args;
        }

        string? file = CommandLine.Resolve(command);
        if (file is null)
        {
            throw new IOException($"Cannot find command: {command}");
        }

        List<string> argv = [file, .. args];
        Terminal = TerminalSession.Start(
            file,
            argv,
            Math.Max(columns, 1),
            Math.Max(rows, 1),
            Name,
            Env,
            Cwd);
        _runningCommand = command;
        _runningArgs = args;
        StartError = null;
        HasAttention = false;
    }

    internal void RunScript(string path)
    {
        if (Script?.IsRunning == true)
        {
            throw new InvalidOperationException("A script is already running. Stop it before running another.");
        }

        ScriptRun run = ScriptRun.Start(Cwd, path, Env);
        Script?.Dispose();
        Script = run;
        ShowingScriptOutput = true;
    }

    internal void StopScript() => Script?.Stop();

    internal void Stop(bool force = false)
    {
        TerminalSession? process = Terminal;
        Terminal = null;
        _runningCommand = null;
        _runningArgs = null;
        HasAttention = false;
        if (force)
        {
            process?.Kill();
        }

        process?.Dispose();
    }

    internal PersistedSession ToPersisted() => new()
    {
        Id = Id.ToString("D"),
        Name = Name,
        Cwd = Cwd,
        Command = Command,
        ResumeCommand = NormalizeResumeCommand(ResumeCommand),
        Args = [.. Args],
        Env = new Dictionary<string, string>(Env),
        Created = Created,
        LastFocusedTab = SessionTabNames.Format(Tab),
    };

    private static string? NormalizeResumeCommand(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void CopyEnv(IReadOnlyDictionary<string, string>? source, Dictionary<string, string> target)
    {
        if (source is null)
        {
            return;
        }

        foreach ((string key, string value) in source)
        {
            if (key.Length == 0 || key.Contains('=') || key.Contains('\0') || value.Contains('\0'))
            {
                continue;
            }

            target[key] = value;
        }
    }

    private static string Fit(string text)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ');
        return text.Length <= 200 ? text : text[..200];
    }
}
