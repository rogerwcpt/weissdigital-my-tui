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
    private readonly List<TerminalPane> _panes = [];
    private readonly List<double> _paneWeights = [];
    private int _activePaneIndex;

    private Session()
    {
        _panes.Add(new TerminalPane { IsPrimary = true });
        _paneWeights.Add(1.0);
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

    internal IReadOnlyList<TerminalPane> Panes => _panes;

    internal IReadOnlyList<double> PaneWeights => _paneWeights;

    internal int ActivePaneIndex => _activePaneIndex;

    internal TerminalPane ActivePane => _panes[_activePaneIndex];

    internal bool IsSplit => _panes.Count > 1;

    internal TerminalSession? Terminal => ActivePane.Terminal;

    internal string? SelectedPath { get; set; }

    internal ScriptRun? Script { get; private set; }

    internal bool ShowingScriptOutput { get; set; }

    internal string? StartError
    {
        get => ActivePane.StartError;
        set => ActivePane.StartError = value;
    }

    internal bool HasAttention { get; set; }

    internal bool HasResumePrompt => !IsSplit && ActivePane.Terminal is null && !string.IsNullOrWhiteSpace(ResumeCommand);

    internal bool IsRunning => _panes.Any(pane => pane.IsRunning);

    /// <summary>
    /// A shell is busy while a command is in the foreground or it still has a child process.
    /// Any other command is busy for as long as it is running.
    /// </summary>
    internal bool IsBusy => _panes.Any(pane =>
        pane.IsPrimary
            ? IsBusySession(_runningCommand ?? Command, _runningArgs ?? Args, pane.IsRunning, pane.Terminal?.IsBusy == true)
            : pane.IsBusy);

    internal string WindowTitle => Name;

    internal string ListLabel
    {
        get
        {
            if (IsRunning)
            {
                return Name;
            }

            if (_panes.Any(pane => pane.Terminal is { HasExited: true }))
            {
                return Name + " · exited";
            }

            return Name + " · stopped";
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

    internal void Start(int columns, int rows, bool resume) => StartPane(ActivePane, columns, rows, resume);

    internal void StartPane(TerminalPane pane, int columns, int rows, bool resume = false)
    {
        if (pane.IsRunning)
        {
            return;
        }

        pane.Terminal?.Dispose();
        pane.Terminal = null;
        if (pane.IsPrimary)
        {
            _runningCommand = null;
            _runningArgs = null;
        }
        if (!Directory.Exists(Cwd))
        {
            throw new IOException($"cwd is not a directory: {Cwd}");
        }

        string command;
        IReadOnlyList<string> args;
        if (pane.IsPrimary && resume && !string.IsNullOrWhiteSpace(ResumeCommand))
        {
            IReadOnlyList<string> tokens = CommandLine.SplitCommandLine(ResumeCommand);
            if (tokens.Count == 0)
            {
                throw new IOException($"Cannot find command: {ResumeCommand}");
            }

            command = tokens[0];
            args = tokens.Count > 1 ? tokens.Skip(1).ToArray() : [];
        }
        else if (pane.IsPrimary)
        {
            command = Command;
            args = Args;
        }
        else
        {
            command = pane.Command;
            args = pane.Args;
        }

        string? file = CommandLine.Resolve(command);
        if (file is null)
        {
            throw new IOException($"Cannot find command: {command}");
        }

        List<string> argv = [file, .. args];
        pane.Terminal = TerminalSession.Start(
            file,
            argv,
            Math.Max(columns, 1),
            Math.Max(rows, 1),
            pane.DisplayName(Name),
            Env,
            Cwd);
        if (pane.IsPrimary)
        {
            _runningCommand = command;
            _runningArgs = args;
        }

        pane.StartError = null;
        HasAttention = false;
    }

    internal string ResolveSplitShell()
    {
        try
        {
            return ShellLocator.Resolve();
        }
        catch (InvalidOperationException) when (IsInteractiveShell(Command, Args))
        {
            return Command;
        }
    }

    /// <summary>Splits the active terminal pane side-by-side into a new shell pane in the same folder.</summary>
    internal TerminalPane AddSplitPane(string? shellOverride = null)
    {
        string shell = string.IsNullOrWhiteSpace(shellOverride) ? ResolveSplitShell() : shellOverride.Trim();
        var pane = new TerminalPane
        {
            IsPrimary = false,
            Command = shell,
        };
        int index = Math.Clamp(_activePaneIndex, 0, _panes.Count - 1);
        double half = _paneWeights[index] / 2.0;
        _paneWeights[index] = half;
        _panes.Insert(index + 1, pane);
        _paneWeights.Insert(index + 1, half);
        _activePaneIndex = index + 1;
        NormalizeWeights();
        return pane;
    }

    /// <summary>Closes the pane at <paramref name="index"/> unless it is the last terminal standing.</summary>
    internal bool ClosePaneAt(int index)
    {
        if (_panes.Count <= 1 || index < 0 || index >= _panes.Count)
        {
            return false;
        }

        TerminalPane pane = _panes[index];
        StopPane(pane);

        double freed = _paneWeights[index];
        _panes.RemoveAt(index);
        _paneWeights.RemoveAt(index);

        int receiver = index > 0 ? index - 1 : 0;
        _paneWeights[receiver] += freed;
        NormalizeWeights();

        if (_activePaneIndex == index)
        {
            _activePaneIndex = Math.Min(index, _panes.Count - 1);
        }
        else if (_activePaneIndex > index)
        {
            _activePaneIndex--;
        }

        return true;
    }

    internal void SetActivePane(int index)
    {
        if (index >= 0 && index < _panes.Count)
        {
            _activePaneIndex = index;
        }
    }

    internal void SetAdjacentWeights(int leftIndex, double leftWeight, double rightWeight)
    {
        if (leftIndex < 0 || leftIndex + 1 >= _paneWeights.Count)
        {
            return;
        }

        _paneWeights[leftIndex] = Math.Max(0.001, leftWeight);
        _paneWeights[leftIndex + 1] = Math.Max(0.001, rightWeight);
        NormalizeWeights();
    }

    internal void ResetPaneWeights()
    {
        if (_paneWeights.Count == 0)
        {
            return;
        }

        double equal = 1.0 / _paneWeights.Count;
        for (int i = 0; i < _paneWeights.Count; i++)
        {
            _paneWeights[i] = equal;
        }
    }

    private void NormalizeWeights()
    {
        double total = 0;
        for (int i = 0; i < _paneWeights.Count; i++)
        {
            if (_paneWeights[i] <= 0 || double.IsNaN(_paneWeights[i]) || double.IsInfinity(_paneWeights[i]))
            {
                _paneWeights[i] = 1.0;
            }

            total += _paneWeights[i];
        }

        if (total <= 0)
        {
            ResetPaneWeights();
            return;
        }

        for (int i = 0; i < _paneWeights.Count; i++)
        {
            _paneWeights[i] /= total;
        }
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
        foreach (TerminalPane pane in _panes)
        {
            StopPane(pane, force);
        }

        HasAttention = false;
    }

    internal void StopPane(TerminalPane pane, bool force = false)
    {
        TerminalSession? process = pane.Terminal;
        pane.Terminal = null;
        if (pane.IsPrimary)
        {
            _runningCommand = null;
            _runningArgs = null;
        }

        if (!IsRunning)
        {
            HasAttention = false;
        }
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
