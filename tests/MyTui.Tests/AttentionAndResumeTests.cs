using System.Reflection;
using System.Text.Json;
using MyTui.Sessions;
using MyTui.Terminal;
using MyTui.UI;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.Tests;

[Collection("HostTheme")]
public class AttentionAndResumeTests
{
    [Theory]
    [InlineData(null, new string[0])]
    [InlineData("", new string[0])]
    [InlineData("   ", new string[0])]
    [InlineData("claude", new[] { "claude" })]
    [InlineData("claude --resume", new[] { "claude", "--resume" })]
    [InlineData("\"/Applications/My Tool/agent\" --resume 'my session'", new[] { "/Applications/My Tool/agent", "--resume", "my session" })]
    [InlineData("\"C:\\Program Files\\Tool\\tool.exe\" --arg \"say \\\"hi\\\"\"", new[] { @"C:\Program Files\Tool\tool.exe", "--arg", "say \"hi\"" })]
    public void SplitCommandLineHandlesQuotesAndWindowsBackslashes(string? input, string[] expected)
    {
        Assert.Equal(expected, CommandLine.SplitCommandLine(input));
    }

    [Fact]
    public void ResumeCommandPersistsOptionallyAndRemainsBackwardCompatible()
    {
        string directory = Directory.CreateTempSubdirectory("my-tui-resume-state").FullName;
        string path = Path.Combine(directory, "state.json");
        try
        {
            // Legacy state.json without resumeCommand loads cleanly.
            Guid legacyId = Guid.NewGuid();
            File.WriteAllText(path, $$"""
                {
                  "sessions": [
                    {
                      "id": "{{legacyId:D}}",
                      "name": "legacy",
                      "cwd": "{{directory.Replace("\\", "\\\\")}}",
                      "command": "/bin/sh",
                      "args": [],
                      "env": {},
                      "created": "2026-01-01T00:00:00Z",
                      "lastFocusedTab": "terminal"
                    }
                  ],
                  "lastFocusedSessionId": "{{legacyId:D}}",
                  "lastFocusedTab": "terminal"
                }
                """);

            SessionManager loaded = SessionManager.Load(path);
            Session legacy = Assert.Single(loaded.Sessions);
            Assert.Null(legacy.ResumeCommand);
            Assert.False(legacy.HasResumePrompt);

            // Adding a session with resumeCommand persists it, while legacy omits the null field.
            Session resumable = loaded.Create("api-refactor", directory, "claude", [], null, "  claude --resume  ");
            Assert.Equal("claude --resume", resumable.ResumeCommand);
            Assert.True(resumable.HasResumePrompt);

            string savedJson = File.ReadAllText(path);
            using JsonDocument doc = JsonDocument.Parse(savedJson);
            JsonElement sessions = doc.RootElement.GetProperty("sessions");
            JsonElement legacyEl = sessions.EnumerateArray().Single(e => e.GetProperty("name").GetString() == "legacy");
            JsonElement resumeEl = sessions.EnumerateArray().Single(e => e.GetProperty("name").GetString() == "api-refactor");

            Assert.False(legacyEl.TryGetProperty("resumeCommand", out _));
            Assert.Equal("claude --resume", resumeEl.GetProperty("resumeCommand").GetString());
            Assert.False(resumeEl.TryGetProperty("hasAttention", out _));

            SessionManager restored = SessionManager.Load(path);
            Assert.Null(restored.Sessions[0].ResumeCommand);
            Assert.Equal("claude --resume", restored.Sessions[1].ResumeCommand);
            Assert.Null(restored.Sessions[1].Terminal);
            Assert.True(restored.Sessions[1].HasResumePrompt);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void NextAttentionIndexCyclesWrapsAroundAndReturnsMinusOneWhenEmpty()
    {
        string directory = Directory.CreateTempSubdirectory("my-tui-next-attn").FullName;
        string path = Path.Combine(directory, "state.json");
        try
        {
            SessionManager manager = SessionManager.Load(path);
            Assert.Equal(-1, manager.NextAttentionIndex());

            Session s0 = manager.Create("s0", directory, "/bin/sh", []);
            Session s1 = manager.Create("s1", directory, "/bin/sh", []);
            Session s2 = manager.Create("s2", directory, "/bin/sh", []);
            Session s3 = manager.Create("s3", directory, "/bin/sh", []);
            manager.Focus(0);

            Assert.Equal(-1, manager.NextAttentionIndex());

            s1.HasAttention = true;
            s3.HasAttention = true;
            Assert.Equal(1, manager.NextAttentionIndex());

            manager.Focus(1);
            s1.HasAttention = false;
            Assert.Equal(3, manager.NextAttentionIndex());

            // Wrap around from 3 back to 0.
            s0.HasAttention = true;
            manager.Focus(3);
            s3.HasAttention = false;
            Assert.Equal(0, manager.NextAttentionIndex());

            manager.Focus(0);
            s0.HasAttention = false;
            Assert.Equal(-1, manager.NextAttentionIndex());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CtrlOptionNCyclesWaitingSessionsClearsAttentionAndNoOpsWhenNoneWaiting()
    {
        using var workspace = new TestWorkspace(sessionCount: 4);
        List<Session> sessions = workspace.ManagerSessions;
        sessions[1].HasAttention = true;
        sessions[3].HasAttention = true;
        workspace.Screen.PollActivity();

        Assert.Contains("!", workspace.LabelAt(1));
        Assert.Contains("!", workspace.LabelAt(3));
        Assert.Equal(0, workspace.SessionsList.SelectedItem);

        // Press Ctrl+Option+N from the terminal pane -> jumps to 1 and clears 1.
        workspace.Screen.ExecuteCommand("terminal");
        workspace.Grid.SetFocus();
        Assert.True(workspace.Grid.NewKeyDownEvent(Key.N.WithCtrl.WithAlt));
        Assert.Equal(1, workspace.SessionsList.SelectedItem);
        Assert.False(sessions[1].HasAttention);
        Assert.DoesNotContain("!", workspace.LabelAt(1));
        Assert.True(sessions[3].HasAttention);

        // Flag session 0 to test wrap-around after visiting 3.
        sessions[0].HasAttention = true;

        // Next press -> jumps to 3 and clears 3.
        Assert.True(workspace.Screen.HandleChord(Key.N.WithCtrl.WithAlt));
        Assert.Equal(3, workspace.SessionsList.SelectedItem);
        Assert.False(sessions[3].HasAttention);

        // Next press -> wraps around to 0 and clears 0.
        Assert.True(workspace.Screen.HandleChord(Key.N.WithCtrl.WithAlt));
        Assert.Equal(0, workspace.SessionsList.SelectedItem);
        Assert.False(sessions[0].HasAttention);

        // Next press when none waiting -> silent no-op (stays on 0, footer stays default).
        string footerBefore = workspace.FooterText;
        Assert.True(workspace.Screen.HandleChord(Key.N.WithCtrl.WithAlt));
        Assert.Equal(0, workspace.SessionsList.SelectedItem);
        Assert.Equal(footerBefore, workspace.FooterText);
    }

    [UnixFact]
    public void UnfocusedAttentionSignalsFlagSidebarThrottleHostBellAndClearOnFocus()
    {
        int forwardedBells = 0;
        using var workspace = new TestWorkspace(sessionCount: 2, forwardBell: () => forwardedBells++);
        List<Session> sessions = workspace.ManagerSessions;

        // Start session 0 and session 1.
        sessions[0].Start(80, 24);
        sessions[1].Start(80, 24);
        Assert.True(WaitUntil(() => sessions[0].IsRunning && sessions[1].IsRunning));
        workspace.Screen.PollActivity();
        // Reset initial startup flags.
        sessions[0].HasAttention = false;
        sessions[1].HasAttention = false;
        forwardedBells = 0;

        // Focused session (0) ringing BEL should NOT flag or forward bell.
        sessions[0].Terminal!.Write("printf '\\a'\n"u8);
        Thread.Sleep(150);
        workspace.Screen.PollActivity();
        Assert.False(sessions[0].HasAttention);
        Assert.Equal(0, forwardedBells);

        // ConEmu progress in unfocused session (1) should NOT flag or forward bell.
        sessions[1].Terminal!.Write("printf '\\033]9;4;1;50\\a'\n"u8);
        Thread.Sleep(150);
        workspace.Screen.PollActivity();
        Assert.False(sessions[1].HasAttention);
        Assert.Equal(0, forwardedBells);

        // BEL in unfocused session (1) SHOULD flag without switching focus, and forward bell once.
        sessions[1].Terminal!.Write("printf '\\a'\n"u8);
        Assert.True(WaitUntil(() =>
        {
            workspace.Screen.PollActivity();
            return sessions[1].HasAttention;
        }));
        Assert.Equal(0, workspace.SessionsList.SelectedItem);
        Assert.Contains("!", workspace.LabelAt(1));
        Assert.Equal(1, forwardedBells);

        // Rapid second signal in session 1 within cooldown is throttled (no second bell forwarded).
        sessions[1].Terminal!.Write("printf '\\033]777;notify;Agent;Done\\033\\\\'\n"u8);
        Thread.Sleep(150);
        workspace.Screen.PollActivity();
        Assert.Equal(1, forwardedBells);

        // Focusing session 1 clears HasAttention and removes '!'.
        Assert.True(workspace.Screen.HandleChord(Key.N.WithCtrl.WithAlt));
        Assert.Equal(1, workspace.SessionsList.SelectedItem);
        Assert.False(sessions[1].HasAttention);
        Assert.DoesNotContain("!", workspace.LabelAt(1));

        // Now session 0 is unfocused; OSC 9 notification in session 0 flags it and forwards bell independently.
        sessions[0].Terminal!.Write("printf '\\033]9;Input needed\\a'\n"u8);
        Assert.True(WaitUntil(() =>
        {
            workspace.Screen.PollActivity();
            return sessions[0].HasAttention;
        }));
        Assert.Equal(2, forwardedBells);
    }

    [Fact]
    public void ResumePromptShowsOnlyForDormantSessionsWithResumeCommandAndNeverAutoStarts()
    {
        using var workspace = new TestWorkspace(
            sessions:
            [
                ("plain", "/bin/sh", [], null),
                ("agent", "/bin/sh", [], "claude --resume"),
            ]);

        // Session 0 has no resumeCommand -> prompt is hidden, neither session auto-started.
        Assert.Null(workspace.ManagerSessions[0].Terminal);
        Assert.Null(workspace.ManagerSessions[1].Terminal);
        Assert.False(workspace.ResumePromptLabel.Visible);

        // Focus dormant session 1 (has resumeCommand) -> shows one-line prompt, still does not auto-start.
        workspace.SessionsList.SelectedItem = 1;
        Assert.Null(workspace.ManagerSessions[1].Terminal);
        Assert.True(workspace.ResumePromptLabel.Visible);
        Assert.Equal(
            "[Enter] Resume: claude --resume  [n] Fresh shell",
            workspace.ResumePromptLabel.Text.ToString());

        // Switching back to session 0 hides the prompt.
        workspace.SessionsList.SelectedItem = 0;
        Assert.False(workspace.ResumePromptLabel.Visible);
    }

    [UnixFact]
    public void ResumePromptEnterRunsResumeCommandAndNOrEscRunsFreshCommand()
    {
        string temp = Directory.CreateTempSubdirectory("my-tui-resume-run").FullName;
        string markerEnter = Path.Combine(temp, "enter.txt");
        string markerN = Path.Combine(temp, "fresh-n.txt");
        string markerEsc = Path.Combine(temp, "fresh-esc.txt");
        try
        {
            using var workspace = new TestWorkspace(
                root: temp,
                sessions:
                [
                    ("enter-session", "/bin/sh", ["-c", $"printf FRESH > '{markerEnter}'"], $"/bin/sh -c 'printf RESUMED > \"{markerEnter}\"'"),
                    ("n-session", "/bin/sh", ["-c", $"printf FRESH_N > '{markerN}'"], $"/bin/sh -c 'printf RESUMED > \"{markerN}\"'"),
                    ("esc-session", "/bin/sh", ["-c", $"printf FRESH_ESC > '{markerEsc}'"], $"/bin/sh -c 'printf RESUMED > \"{markerEsc}\"'"),
                ]);

            // Session 0: Enter from session list runs resumeCommand.
            Assert.True(workspace.ResumePromptLabel.Visible);
            Assert.True(workspace.SessionsList.NewKeyDownEvent(Key.Enter));
            Assert.False(workspace.ResumePromptLabel.Visible);
            Assert.True(WaitUntil(() => File.Exists(markerEnter) && File.ReadAllText(markerEnter) == "RESUMED"));

            // Session 1: 'n' from terminal grid runs fresh command.
            workspace.SessionsList.SelectedItem = 1;
            Assert.True(workspace.ResumePromptLabel.Visible);
            workspace.Grid.SetFocus();
            Assert.True(workspace.Grid.NewKeyDownEvent(Key.N));
            Assert.False(workspace.ResumePromptLabel.Visible);
            Assert.True(WaitUntil(() => File.Exists(markerN) && File.ReadAllText(markerN) == "FRESH_N"));

            // Session 2: Esc from session list runs fresh command.
            workspace.SessionsList.SelectedItem = 2;
            Assert.True(workspace.ResumePromptLabel.Visible);
            workspace.SessionsList.SetFocus();
            Assert.True(workspace.SessionsList.NewKeyDownEvent(Key.Esc));
            Assert.False(workspace.ResumePromptLabel.Visible);
            Assert.True(WaitUntil(() => File.Exists(markerEsc) && File.ReadAllText(markerEsc) == "FRESH_ESC"));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static bool WaitUntil(Func<bool> condition, int timeoutMs = 4000) =>
        SpinWait.SpinUntil(condition, timeoutMs);

    private sealed class TestWorkspace : IDisposable
    {
        private readonly string _directory;
        private readonly bool _ownsDirectory;
        private readonly Window _window;
        private readonly SessionToken _token;

        internal TestWorkspace(int sessionCount = 2, Action? forwardBell = null)
            : this(BuildDefaultSessions(sessionCount), root: null, forwardBell: forwardBell)
        {
        }

        internal TestWorkspace(
            IReadOnlyList<(string Name, string Command, string[] Args, string? ResumeCommand)> sessions,
            string? root = null,
            Action? forwardBell = null)
        {
            if (root is null)
            {
                _directory = Directory.CreateTempSubdirectory("my-tui-attn").FullName;
                _ownsDirectory = true;
            }
            else
            {
                _directory = root;
                _ownsDirectory = false;
            }

            SessionManager seed = SessionManager.Load(StatePath);
            foreach ((string name, string command, string[] args, string? resume) in sessions)
            {
                seed.Create(name, _directory, command, args, null, resume);
            }

            seed.Focus(0);

            App = Application.Create();
            App.Init(DriverRegistry.Names.ANSI);
            App.Driver!.SetScreenSize(100, 30);
            Screen = new SessionScreen(App, forwardBell);
            _window = new Window();
            Screen.AttachTitle(_window);
            _window.Add(Screen.Sessions, Screen.Content);
            _token = App.Begin(_window)!;
            Screen.Start(StatePath);
            App.LayoutAndDraw();
        }

        internal IApplication App { get; }
        internal SessionScreen Screen { get; }
        internal string StatePath => Path.Combine(_directory, "state.json");
        internal ListView SessionsList => Screen.Sessions.SubViews.OfType<ListView>().Single();
        internal Tabs Tabs => Screen.Content.SubViews.OfType<Tabs>().Single();
        internal CellGridView Grid => Tabs.SubViews.SelectMany(view => view.SubViews).OfType<CellGridView>().Single();
        internal string FooterText => Screen.Sessions.SubViews.OfType<Label>().Single().Text.ToString() ?? "";

        internal Label ResumePromptLabel =>
            (Label)typeof(SessionScreen)
                .GetField("_resumePrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(Screen)!;

        internal List<Session> ManagerSessions
        {
            get
            {
                var manager = (SessionManager)typeof(SessionScreen)
                    .GetField("_manager", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(Screen)!;
                return manager.Sessions.ToList();
            }
        }

        internal string LabelAt(int index)
        {
            object source = SessionsList.Source ?? throw new InvalidOperationException("Session list has no source.");
            System.Collections.IEnumerable? items = source.GetType()
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Select(field => field.GetValue(source))
                .OfType<System.Collections.IEnumerable>()
                .FirstOrDefault(value => value is not string);
            Assert.NotNull(items);
            return items.Cast<object>().ElementAt(index).ToString() ?? "";
        }

        public void Dispose()
        {
            Screen.Dispose();
            App.End(_token);
            _window.Dispose();
            App.Dispose();
            if (_ownsDirectory && Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }

        private static IReadOnlyList<(string Name, string Command, string[] Args, string? ResumeCommand)> BuildDefaultSessions(int count)
        {
            string shell = OperatingSystem.IsWindows()
                ? Environment.GetEnvironmentVariable("COMSPEC") ?? @"C:\Windows\System32\cmd.exe"
                : "/bin/sh";
            string[] shellArgs = OperatingSystem.IsWindows() ? ["/d"] : [];
            return Enumerable.Range(1, count)
                .Select(i => ($"session-{i}", shell, shellArgs, (string?)null))
                .ToList();
        }
    }

    private sealed class UnixFactAttribute : FactAttribute
    {
        public UnixFactAttribute()
        {
            if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
            {
                Skip = "The PTY host is macOS and Linux only.";
            }
            else if (!File.Exists("/bin/sh"))
            {
                Skip = "Requires /bin/sh.";
            }
        }
    }
}
