using MyTui.Terminal;

namespace MyTui.Sessions;

/// <summary>
/// One terminal slot inside a session's Terminal tab. A session starts with one primary pane
/// and can split side-by-side into additional shell panes rooted at the session's folder.
/// </summary>
internal sealed class TerminalPane
{
    internal Guid Id { get; } = Guid.NewGuid();

    internal bool IsPrimary { get; init; }

    internal string Command { get; set; } = "";

    internal List<string> Args { get; } = [];

    internal TerminalSession? Terminal { get; set; }

    internal string? StartError { get; set; }

    internal bool IsRunning => Terminal is { } process && !process.HasExited && process.IsRunning;

    internal bool IsBusy => Session.IsBusySession(Command, Args, IsRunning, Terminal?.IsBusy == true);

    internal string DisplayName(string sessionName)
    {
        if (IsPrimary)
        {
            return sessionName;
        }

        string leaf = Path.GetFileName(Command);
        return string.IsNullOrWhiteSpace(leaf) ? sessionName : leaf;
    }
}
