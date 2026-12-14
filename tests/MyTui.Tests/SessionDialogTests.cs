using MyTui.Sessions;
using MyTui.UI;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.Tests;

public class SessionDialogTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("my-tui-session-dialog").FullName;

    [Theory]
    [InlineData("New session", "Start")]
    [InlineData("Edit session", "Save")]
    public void SessionDialogFocusesAndSelectsNameByDefault(string title, string accept)
    {
        using IApplication app = Application.Create();
        SessionDialog.Elements elements = CreateDialog(app, title, accept);
        using Dialog dialog = elements.Dialog;

        Assert.True(elements.Name.HasFocus);
        Assert.Equal("zsh", elements.Name.SelectedText);
        Assert.False(elements.Command.HasFocus);
    }

    [Fact]
    public void TabOrderMovesFromNameToCwdToBrowseToCommandToArgs()
    {
        using IApplication app = Application.Create();
        SessionDialog.Elements elements = CreateDialog(app, "New session", "Start");
        using Dialog dialog = elements.Dialog;

        Assert.True(elements.Name.HasFocus);

        dialog.AdvanceFocus(NavigationDirection.Forward, TabBehavior.TabStop);
        Assert.True(elements.Cwd.HasFocus);

        dialog.AdvanceFocus(NavigationDirection.Forward, TabBehavior.TabStop);
        Assert.True(elements.Browse.HasFocus);

        dialog.AdvanceFocus(NavigationDirection.Forward, TabBehavior.TabStop);
        Assert.True(elements.Command.HasFocus);

        dialog.AdvanceFocus(NavigationDirection.Forward, TabBehavior.TabStop);
        Assert.True(elements.Args.HasFocus);
    }

    [Fact]
    public void BrowseButtonSitsInlineWithCwdWithoutOverlappingOrStealingDefaultAccept()
    {
        using IApplication app = Application.Create();
        SessionDialog.Elements elements = CreateDialog(app, "New session", "Start");
        using Dialog dialog = elements.Dialog;

        dialog.Layout(new System.Drawing.Size(80, 24));

        Assert.Equal(elements.Cwd.Frame.Y, elements.Browse.Frame.Y);
        Assert.Equal(1, elements.Browse.Viewport.Height);
        Assert.True(elements.Browse.Frame.Bottom <= elements.Command.Frame.Y);
        Assert.Equal(elements.Name.Frame.Right, elements.Browse.Frame.Right);
        Assert.True(
            elements.Cwd.Frame.X + elements.Cwd.Frame.Width < elements.Browse.Frame.X,
            $"Expected gap between Cwd ({elements.Cwd.Frame}) and Browse ({elements.Browse.Frame}).");
        Assert.False(elements.Browse.IsDefault);
        Button start = Assert.Single(dialog.Buttons, button => button.Text == "Start");
        Assert.Same(start, dialog.DefaultAcceptView);
    }

    [Fact]
    public void BrowseButtonUpdatesCwdWithoutAcceptingTheDialog()
    {
        string alpha = Directory.CreateDirectory(Path.Combine(_root, "alpha")).FullName;
        string beta = Directory.CreateDirectory(Path.Combine(_root, "beta")).FullName;
        string? receivedStart = null;

        using IApplication app = Application.Create();
        SessionDialog.Elements elements = CreateDialog(
            app,
            "New session",
            "Start",
            cwd: alpha,
            browseFolder: start =>
            {
                receivedStart = start;
                return beta;
            });
        using Dialog dialog = elements.Dialog;

        elements.Cwd.Text = Path.Combine(alpha, "missing");
        dialog.DefaultAcceptView!.InvokeCommand(Command.Accept);
        Assert.Equal("cwd is not a directory.", elements.Error.Text);
        Assert.True(dialog.Canceled);

        elements.Browse.InvokeCommand(Command.Accept);

        Assert.Equal(Path.GetFullPath(alpha), receivedStart);
        Assert.Equal(beta, elements.Cwd.Text);
        Assert.Equal("", elements.Error.Text);
        Assert.True(dialog.Canceled);
        Assert.True(elements.Cwd.HasFocus);
        Assert.Equal(0, elements.Cwd.SelectedLength);

        dialog.DefaultAcceptView!.InvokeCommand(Command.Accept);

        Assert.False(dialog.Canceled);
        SessionDraft? draft = elements.Draft();
        Assert.NotNull(draft);
        Assert.Equal(beta, draft.Value.Cwd);
    }

    [Fact]
    public void CancelingFolderBrowserKeepsExistingCwdAndDialogOpen()
    {
        string alpha = Directory.CreateDirectory(Path.Combine(_root, "alpha")).FullName;
        using IApplication app = Application.Create();
        SessionDialog.Elements elements = CreateDialog(
            app,
            "New session",
            "Start",
            cwd: alpha,
            browseFolder: _ => null);
        using Dialog dialog = elements.Dialog;

        elements.Browse.InvokeCommand(Command.Accept);

        Assert.Equal(alpha, elements.Cwd.Text);
        Assert.True(dialog.Canceled);
        Assert.True(elements.Cwd.HasFocus);
    }

    [Fact]
    public void FocusingCwdSelectsCurrentPathSoPastingReplacesIt()
    {
        string alpha = Directory.CreateDirectory(Path.Combine(_root, "alpha")).FullName;
        string target = Directory.CreateDirectory(Path.Combine(_root, "Mobile Documents", "com~apple~CloudDocs")).FullName;
        using IApplication app = Application.Create();
        SessionDialog.Elements elements = CreateDialog(app, "New session", "Start", cwd: alpha);
        using Dialog dialog = elements.Dialog;

        elements.Cwd.SetFocus();
        Assert.Equal(alpha, elements.Cwd.SelectedText);

        string pasted = OperatingSystem.IsWindows()
            ? $"\"{target}\""
            : $"\"{target.Replace(" ", "\\ ").Replace("~", "\\~")}\"";
        elements.Cwd.InsertText(pasted);

        Assert.Equal(pasted, elements.Cwd.Text);
        Assert.True(elements.Cwd.NewKeyDownEvent(Key.Enter));

        SessionDraft? draft = elements.Draft();
        Assert.NotNull(draft);
        Assert.Equal(target, draft.Value.Cwd);
    }

    [Fact]
    public void CancelButtonWorksEvenWhenFieldsAreInvalid()
    {
        using IApplication app = Application.Create();
        SessionDialog.Elements elements = CreateDialog(app, "New session", "Start");
        using Dialog dialog = elements.Dialog;

        elements.Name.Text = "";
        elements.Cwd.Text = Path.Combine(_root, "missing");

        dialog.Buttons.Single(button => button.Text == "Cancel").InvokeCommand(Command.Accept);

        Assert.Null(elements.Draft());
        Assert.Equal("", elements.Error.Text);
    }

    [Fact]
    public void BrowseStartResolvesExistingCurrentParentOrFallback()
    {
        string alpha = Directory.CreateDirectory(Path.Combine(_root, "alpha")).FullName;
        string beta = Directory.CreateDirectory(Path.Combine(_root, "beta")).FullName;

        Assert.Equal(Path.GetFullPath(alpha), SessionDialog.BrowseStart(alpha, beta));
        Assert.Equal(
            Path.GetFullPath(alpha),
            SessionDialog.BrowseStart(Path.Combine(alpha, "missing", "deeper"), beta));
        Assert.Equal(Path.GetFullPath(beta), SessionDialog.BrowseStart("", beta));
        Assert.Null(SessionDialog.BrowseStart("", Path.Combine(_root, "missing")));
    }

    [Fact]
    public void NormalizeCwdExpandsLeadingTildeToUserProfile()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home))
        {
            return;
        }

        Assert.Equal(home, SessionDialog.NormalizeCwd("~"));
        Assert.Equal(Path.Combine(home, "Projects"), SessionDialog.NormalizeCwd("~/Projects"));
    }

    private SessionDialog.Elements CreateDialog(
        IApplication app,
        string title,
        string accept,
        string? cwd = null,
        Func<string?, string?>? browseFolder = null)
    {
        var initial = new SessionDraft("zsh", cwd ?? _root, "/bin/sh", "");
        SessionDialog.Elements elements = SessionDialog.Create(
            app,
            title,
            initial,
            accept,
            mustResolve: false,
            browseFolder: browseFolder);
        elements.Dialog.BeginInit();
        elements.Dialog.EndInit();
        return elements;
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"")]
    [InlineData("'")]
    public void ShellEscapedCloudDirectoryResolvesToAnExistingDirectory(string quote)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = Directory.CreateDirectory(
            Path.Combine(_root, "Library", "Mobile Documents", "com~apple~CloudDocs", "Documents", "Johanna", "Victoria")).FullName;
        string escaped = directory.Replace(" ", "\\ ").Replace("~", "\\~");

        string cwd = SessionDialog.NormalizeCwd($"  {quote}{escaped}{quote}  ");

        Assert.Equal(directory, cwd);
        Assert.True(Directory.Exists(cwd));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"")]
    [InlineData("'")]
    public void UnescapedPathsWithSpacesAndShellCharactersArePreserved(string quote)
    {
        string directory = Directory.CreateDirectory(Path.Combine(_root, "notes ~ $HOME")).FullName;

        Assert.Equal(directory, SessionDialog.NormalizeCwd($"{quote}{directory}{quote}"));
    }

    [Fact]
    public void ExistingLiteralBackslashesTakePrecedenceOverShellEscaping()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = Directory.CreateDirectory(Path.Combine(_root, "notes\\ archive")).FullName;
        Directory.CreateDirectory(Path.Combine(_root, "notes archive"));

        Assert.Equal(directory, SessionDialog.NormalizeCwd(directory));
        Assert.Equal(directory, SessionDialog.NormalizeCwd($"\"{directory}\""));
    }

    [Fact]
    public void MissingDirectoriesRemainInvalid()
    {
        string directory = Path.Combine(_root, "missing folder");
        string input = OperatingSystem.IsWindows() ? directory : directory.Replace(" ", "\\ ");

        Assert.False(Directory.Exists(SessionDialog.NormalizeCwd(input)));
    }

    [UnixFact(Timeout = 15000)]
    public async Task SessionStartsAndPersistsTheNormalizedWorkingDirectory()
    {
        string directory = Directory.CreateDirectory(Path.Combine(_root, "Mobile Documents", "com~apple~CloudDocs")).FullName;
        string input = $"\"{directory.Replace(" ", "\\ ").Replace("~", "\\~")}\"";
        string state = Path.Combine(_root, "state.json");
        var manager = SessionManager.Load(state);
        Session session = manager.Create(
            "cloud", SessionDialog.NormalizeCwd(input), "/bin/sh", ["-c", "printf ready > started.txt"]);
        try
        {
            session.Start(80, 24);
            string marker = Path.Combine(directory, "started.txt");
            for (int attempt = 0; attempt < 100 && (!File.Exists(marker) || File.ReadAllText(marker) != "ready"); attempt++)
            {
                await Task.Delay(30);
            }

            Assert.True(File.Exists(marker));
            Assert.Equal("ready", File.ReadAllText(marker));
            Assert.Equal(directory, SessionManager.Load(state).Focused!.Cwd);
        }
        finally
        {
            session.Stop();
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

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
