using System.Reflection;
using MyTui.Sessions;
using MyTui.UI;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.Tests;

[Collection("HostTheme")]
public class CommanderKeyTests
{
    [Fact]
    public void F5DuplicatesTheFocusedSessionAndF8ClosesIt()
    {
        using var workspace = new TestWorkspace();
        workspace.Screen.ExecuteCommand("files");
        workspace.SessionsList.SetFocus();
        Assert.False(workspace.Screen.HandleChord(Key.F6));
        Assert.False(workspace.Screen.HandleChord(Key.F7));
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(workspace.FilePath)!, "not-created")));
        Assert.True(workspace.Screen.HandleChord(Key.F5));
        Assert.Equal("test session-2", SessionManager.Load(workspace.StatePath).Focused!.Name);
        Assert.Equal(2, SessionManager.Load(workspace.StatePath).Sessions.Count);
        Assert.True(File.Exists(workspace.FilePath));
        workspace.SessionsList.SetFocus();
        workspace.PressWithDialog(Key.F8, dialog =>
        {
            Assert.Equal("Close session", dialog.Title);
            ((Dialog)dialog).Result = 1;
            workspace.App.RequestStop((IRunnable)dialog);
        });
        Assert.Single(SessionManager.Load(workspace.StatePath).Sessions);
        Assert.Equal("test session", SessionManager.Load(workspace.StatePath).Sessions[0].Name);
        Assert.True(File.Exists(workspace.FilePath));
    }

    [Fact]
    public void RenameStaysInThePalette()
    {
        using var workspace = new TestWorkspace();
        workspace.SessionsList.SetFocus();
        workspace.RunWithDialog(() => workspace.Screen.ExecuteCommand("rename"), dialog =>
        {
            Assert.Equal("Rename session", dialog.Title);
            dialog.SubViews.OfType<TextField>().Single().Text = "renamed session";
            dialog.NewKeyDownEvent(Key.Enter);
        });

        Assert.Equal("renamed session", SessionManager.Load(workspace.StatePath).Focused!.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PaletteRenamesFilesAndNestedFilesAndKeepsTheSelection(bool nested)
    {
        using var workspace = new TestWorkspace();
        string source = nested ? workspace.NestedFilePath : workspace.FilePath;
        workspace.Select(source);
        workspace.RunWithDialog(() => workspace.Screen.ExecuteCommand("rename-file"), dialog =>
        {
            Assert.Equal("Rename file", dialog.Title);
            dialog.SubViews.OfType<TextField>().Single().Text = "renamed.txt";
            dialog.NewKeyDownEvent(Key.Enter);
        });

        string target = Path.Combine(Path.GetDirectoryName(source)!, "renamed.txt");
        Assert.False(File.Exists(source));
        Assert.Equal("preview text", File.ReadAllText(target));
        Assert.Equal(target, workspace.Tree.SelectedObject!.Path);
        Assert.Equal("test session", SessionManager.Load(workspace.StatePath).Focused!.Name);
        Assert.True(workspace.Tree.HasFocus);
        Assert.Equal("preview text", workspace.Text.Content);
    }

    [Fact]
    public void F5CopiesAFileIntoAChosenFolderAndF6MovesIt()
    {
        using var workspace = new TestWorkspace();
        string destination = Directory.CreateDirectory(Path.Combine(workspace.Root, "dest")).FullName;
        string parked = Directory.CreateDirectory(Path.Combine(workspace.Root, "parked")).FullName;
        workspace.Select(workspace.FilePath);

        workspace.PressWithDialog(Key.F5, dialog =>
        {
            Assert.Equal("Copy to", dialog.Title);
            var open = Assert.IsType<OpenDialog>(dialog);
            open.Path = destination;
            open.Result = new[] { destination };
            workspace.App.RequestStop(open);
        });

        string copied = Path.Combine(destination, "notes.txt");
        Assert.Equal("preview text", File.ReadAllText(copied));
        Assert.Equal("preview text", File.ReadAllText(workspace.FilePath));
        Assert.Equal(copied, workspace.Tree.SelectedObject!.Path);

        workspace.PressWithDialog(Key.F6, dialog =>
        {
            Assert.Equal("Move to", dialog.Title);
            var open = Assert.IsType<OpenDialog>(dialog);
            open.Path = parked;
            open.Result = new[] { parked };
            workspace.App.RequestStop(open);
        });

        Assert.False(File.Exists(copied));
        Assert.Equal("preview text", File.ReadAllText(Path.Combine(parked, "notes.txt")));
        Assert.True(File.Exists(workspace.FilePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F7CreatesAFolderBesideAFileOrInsideASelectedFolder(bool insideFolder)
    {
        using var workspace = new TestWorkspace();
        string parent = insideFolder
            ? Path.GetDirectoryName(workspace.NestedFilePath)!
            : Path.GetDirectoryName(workspace.FilePath)!;
        workspace.Select(insideFolder ? parent : workspace.FilePath);
        workspace.PressWithDialog(Key.F7, dialog =>
        {
            Assert.Equal("Create folder", dialog.Title);
            dialog.SubViews.OfType<TextField>().Single().Text = "fresh";
            dialog.NewKeyDownEvent(Key.Enter);
        });

        string created = Path.Combine(parent, "fresh");
        Assert.True(Directory.Exists(created));
        Assert.Equal(created, workspace.Tree.SelectedObject!.Path);
        Assert.True(workspace.Tree.HasFocus);
        Assert.True(File.Exists(workspace.FilePath));
        Assert.True(File.Exists(workspace.NestedFilePath));
    }

    [Fact]
    public void F7EscapeCancelsAndDoesNotOverwrite()
    {
        using var workspace = new TestWorkspace();
        workspace.Select(workspace.FilePath);
        workspace.PressWithDialog(Key.F7, dialog => dialog.NewKeyDownEvent(Key.Esc));
        Assert.True(File.Exists(workspace.FilePath));

        workspace.PressWithDialog(Key.F7, dialog =>
        {
            dialog.SubViews.OfType<TextField>().Single().Text = "notes.txt";
            ((Dialog)dialog).Result = 1;
            workspace.App.RequestStop((IRunnable)dialog);
        });

        Assert.Equal("preview text", File.ReadAllText(workspace.FilePath));
        Assert.False(Directory.Exists(workspace.FilePath));
        Assert.Equal(workspace.FilePath, workspace.Tree.SelectedObject!.Path);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void F8SessionCloseDefaultsToCancelAndEscapeCancels(bool running, bool escape)
    {
        using var workspace = new TestWorkspace();
        if (running)
        {
            workspace.Screen.ExecuteCommand("start");
            Assert.True(workspace.Grid.Session!.IsRunning);
        }

        workspace.SessionsList.SetFocus();
        workspace.PressWithDialog(Key.F8, dialog =>
        {
            Assert.Equal("Close session", dialog.Title);
            string message = dialog.SubViews.OfType<Label>().Single().Text;
            Assert.Contains("test session", message);
            Assert.Equal(running, message.Contains("still running"));
            Button cancel = ((Dialog)dialog).Buttons.Single(button => button.IsDefault);
            Assert.Equal("Cancel", cancel.Text);
            Assert.True(cancel.HasFocus);
            dialog.NewKeyDownEvent(escape ? Key.Esc : Key.Enter);
        });

        Assert.Single(SessionManager.Load(workspace.StatePath).Sessions);
        Assert.True(File.Exists(workspace.FilePath));
        Assert.True(workspace.SessionsList.HasFocus);
        if (running)
        {
            Assert.True(workspace.Grid.Session!.IsRunning);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F8ClosesTheSessionOnlyAfterConfirmation(bool running)
    {
        using var workspace = new TestWorkspace();
        if (running)
        {
            workspace.Screen.ExecuteCommand("start");
            Assert.True(workspace.Grid.Session!.IsRunning);
        }

        var terminal = workspace.Grid.Session;
        workspace.SessionsList.SetFocus();
        workspace.PressWithDialog(Key.F8, dialog =>
        {
            Assert.Equal("Close session", dialog.Title);
            ((Dialog)dialog).Buttons.Single(button => button.Text == "Close").SetFocus();
            dialog.NewKeyDownEvent(Key.Enter);
        });

        Assert.Empty(SessionManager.Load(workspace.StatePath).Sessions);
        Assert.Null(workspace.Grid.Session);
        Assert.True(File.Exists(workspace.FilePath));
        Assert.True(File.Exists(workspace.NestedFilePath));
        if (running)
        {
            Assert.False(terminal!.IsRunning);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PaletteCloseAlsoRequiresConfirmation(bool confirm)
    {
        using var workspace = new TestWorkspace();
        workspace.RunWithDialog(() => workspace.Screen.ExecuteCommand("close"), dialog =>
        {
            Assert.Equal("Close session", dialog.Title);
            if (confirm)
            {
                ((Dialog)dialog).Buttons.Single(button => button.Text == "Close").SetFocus();
            }

            dialog.NewKeyDownEvent(Key.Enter);
        });

        Assert.Equal(confirm ? 0 : 1, SessionManager.Load(workspace.StatePath).Sessions.Count);
        Assert.True(File.Exists(workspace.FilePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F8FileDeleteDefaultsToCancelAndEscapeCancels(bool escape)
    {
        using var workspace = new TestWorkspace();
        workspace.Select(workspace.FilePath);
        workspace.PressWithDialog(Key.F8, dialog =>
        {
            Assert.Equal("Delete file", dialog.Title);
            dialog.NewKeyDownEvent(escape ? Key.Esc : Key.Enter);
        });

        Assert.True(File.Exists(workspace.FilePath));
        Assert.Single(SessionManager.Load(workspace.StatePath).Sessions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F8DeletesOnlyTheSelectedFileOrFolderAfterConfirmation(bool directory)
    {
        using var workspace = new TestWorkspace();
        string source = directory ? Path.GetDirectoryName(workspace.NestedFilePath)! : workspace.FilePath;
        workspace.Select(source);
        workspace.PressWithDialog(Key.F8, dialog =>
        {
            Assert.Equal(directory ? "Delete folder" : "Delete file", dialog.Title);
            Assert.Contains("cannot be undone", dialog.SubViews.OfType<Label>().Single().Text);
            if (directory)
            {
                Assert.Contains("All contents", dialog.SubViews.OfType<Label>().Single().Text);
            }

            ((Dialog)dialog).Result = 1;
            workspace.App.RequestStop((IRunnable)dialog);
        });

        Assert.False(Path.Exists(source));
        Assert.True(Path.Exists(directory ? workspace.FilePath : workspace.NestedFilePath));
        Assert.Single(SessionManager.Load(workspace.StatePath).Sessions);
        Assert.True(workspace.Tree.HasFocus);
        Assert.NotEqual(source, workspace.Tree.SelectedObject?.Path);
    }

    [Theory]
    [InlineData("Sessions")]
    [InlineData("Files")]
    [InlineData("Terminal")]
    public void F4TogglesPreviewFromEveryPanelAndBackFromPreview(string panel)
    {
        using var workspace = new TestWorkspace();
        View focused;
        if (panel == "Files")
        {
            workspace.Select(workspace.FilePath);
            workspace.Screen.ExecuteCommand("preview"); // File selection opens Preview; start closed.
            focused = workspace.Tree;
        }
        else if (panel == "Terminal")
        {
            workspace.Screen.ExecuteCommand("terminal");
            focused = workspace.Grid;
        }
        else
        {
            focused = workspace.SessionsList;
        }

        focused.SetFocus();
        Assert.False(workspace.Preview.Visible);
        Assert.True(focused.NewKeyDownEvent(Key.F4));
        Assert.True(workspace.Preview.Visible);
        Assert.True(workspace.Preview.HasFocus);
        Assert.True(workspace.Preview.NewKeyDownEvent(Key.F4));
        Assert.False(workspace.Preview.Visible);
    }

    [Fact]
    public void RenameAndDeleteDoNotTargetPanelsBehindTerminalOrPreview()
    {
        using var workspace = new TestWorkspace();
        workspace.Screen.ExecuteCommand("terminal");
        workspace.Grid.SetFocus();
        Assert.False(workspace.Screen.HandleChord(Key.F5, inTerminal: true));
        Assert.False(workspace.Screen.HandleChord(Key.F6, inTerminal: true));
        Assert.False(workspace.Screen.HandleChord(Key.F7, inTerminal: true));
        Assert.False(workspace.Screen.HandleChord(Key.F8, inTerminal: true));
        Assert.False(workspace.Screen.HandleChord(Key.F5));
        Assert.False(workspace.Screen.HandleChord(Key.F6));
        Assert.False(workspace.Screen.HandleChord(Key.F7));
        Assert.False(workspace.Screen.HandleChord(Key.F8));

        workspace.Select(workspace.FilePath);
        workspace.Screen.ExecuteCommand("preview");
        workspace.Screen.ExecuteCommand("preview");
        Assert.True(workspace.Preview.HasFocus);
        Assert.False(workspace.Screen.HandleChord(Key.F5));
        Assert.False(workspace.Screen.HandleChord(Key.F6));
        Assert.False(workspace.Screen.HandleChord(Key.F7));
        Assert.False(workspace.Screen.HandleChord(Key.F8));
        Assert.True(File.Exists(workspace.FilePath));
        Assert.Single(SessionManager.Load(workspace.StatePath).Sessions);
    }

    [Fact]
    public void CtrlOptionDigitSwitchesNumberedSessionsFromTheTerminal()
    {
        using var workspace = new TestWorkspace();
        Assert.StartsWith("1  test session", LabelAt(workspace.SessionsList, 0));
        workspace.Screen.ExecuteCommand("duplicate");
        Assert.Equal("test session-2", SessionManager.Load(workspace.StatePath).Focused!.Name);
        Assert.StartsWith("2  test session-2", LabelAt(workspace.SessionsList, 1));

        workspace.Screen.ExecuteCommand("terminal");
        workspace.Grid.SetFocus();
        Assert.True(workspace.Grid.NewKeyDownEvent(Key.D1.WithCtrl.WithAlt));
        Assert.Equal("test session", SessionManager.Load(workspace.StatePath).Focused!.Name);
        Assert.Equal(0, workspace.SessionsList.SelectedItem);
        Assert.True(workspace.Grid.HasFocus);

        Assert.True(workspace.Screen.HandleChord(Key.D2.WithCtrl.WithAlt));
        Assert.Equal("test session-2", SessionManager.Load(workspace.StatePath).Focused!.Name);

        Assert.True(workspace.Screen.HandleChord(Key.D0.WithCtrl.WithAlt));
        Assert.Equal("test session-2", SessionManager.Load(workspace.StatePath).Focused!.Name);
        Assert.Equal(
            "No session 10",
            workspace.Screen.Sessions.SubViews.OfType<Label>().Single().Text.ToString());
    }

    private static string LabelAt(ListView list, int index)
    {
        object source = list.Source ?? throw new InvalidOperationException("Session list has no source.");
        System.Collections.IEnumerable? items = source.GetType()
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(field => field.GetValue(source))
            .OfType<System.Collections.IEnumerable>()
            .FirstOrDefault(value => value is not string);
        Assert.NotNull(items);
        return items.Cast<object>().ElementAt(index).ToString() ?? "";
    }

    private sealed class TestWorkspace : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("my-tui-commander").FullName;

        internal string Root => _directory;
        private readonly Window _window;
        private readonly SessionToken _token;

        internal TestWorkspace()
        {
            File.WriteAllText(FilePath, "preview text");
            Directory.CreateDirectory(Path.GetDirectoryName(NestedFilePath)!);
            File.WriteAllText(NestedFilePath, "preview text");
            string shell = OperatingSystem.IsWindows()
                ? Environment.GetEnvironmentVariable("COMSPEC") ?? @"C:\Windows\System32\cmd.exe"
                : "/bin/sh";
            string[] shellArgs = OperatingSystem.IsWindows() ? ["/d"] : [];
            SessionManager.Load(StatePath).Create("test session", _directory, shell, shellArgs);
            App = Application.Create();
            App.Init(DriverRegistry.Names.ANSI);
            App.Driver!.SetScreenSize(100, 30);
            Screen = new SessionScreen(App);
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
        internal string FilePath => Path.Combine(_directory, "notes.txt");
        internal string NestedFilePath => Path.Combine(_directory, "folder", "nested.txt");
        internal ListView SessionsList => Screen.Sessions.SubViews.OfType<ListView>().Single();
        internal Tabs Tabs => Screen.Content.SubViews.OfType<Tabs>().Single();
        internal TreeView<FileNode> Tree => Tabs.SubViews.SelectMany(view => view.SubViews).OfType<TreeView<FileNode>>().Single();
        internal CellGridView Grid => Tabs.SubViews.SelectMany(view => view.SubViews).OfType<CellGridView>().Single();
        internal FrameView Preview => Screen.Content.SubViews.OfType<FrameView>().Single();
        internal PreviewTextView Text => Preview.SubViews.OfType<PreviewTextView>().Single();

        internal void Select(string path)
        {
            Screen.ExecuteCommand("files");
            if (Path.GetDirectoryName(path) != _directory)
            {
                Tree.Expand(Workspace.Children(_directory, _directory).Single(node => node.Name == "folder"));
            }

            Tree.GoTo(Workspace.Children(_directory, Path.GetDirectoryName(path)!).Single(node => node.Path == path));
            Tree.SetFocus();
        }

        internal void PressWithDialog(Key key, Action<View> respond)
            => RunWithDialog(() => Assert.True(_window.NewKeyDownEvent(key)), respond);

        internal void RunWithDialog(Action action, Action<View> respond)
        {
            bool seen = false;
            object timeout = App.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
            {
                var dialog = Assert.IsAssignableFrom<View>(App.TopRunnableView);
                seen = true;
                respond(dialog);
                return false;
            })!;
            try
            {
                action();
                Assert.True(seen, "Expected a dialog.");
            }
            finally
            {
                App.RemoveTimeout(timeout);
            }
        }

        public void Dispose()
        {
            Screen.Dispose();
            App.End(_token);
            _window.Dispose();
            App.Dispose();
            Directory.Delete(_directory, recursive: true);
        }
    }
}
