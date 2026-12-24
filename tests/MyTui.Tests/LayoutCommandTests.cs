using System.Drawing;
using MyTui.Sessions;
using MyTui.UI;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.Tests;

public class LayoutCommandTests
{
    [Fact]
    public void F2F3AndF4ToggleTerminalFilesAndPreviewIndependently()
    {
        using var workspace = new TestWorkspace();
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.False(workspace.Screen.Files.Visible);
        Assert.False(workspace.Preview.Visible);

        // F3 opens the dedicated Files panel beside Terminal and focuses Files.
        Assert.True(workspace.Screen.HandleChord(Key.F3, inTerminal: true));
        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        Assert.True(workspace.Screen.Files.HasFocus);
        Assert.Equal(workspace.Screen.Terminal.Frame.X + workspace.Screen.Terminal.Frame.Width, workspace.Screen.Files.Frame.X);

        // F3 again hides Files and leaves Terminal open.
        Assert.True(workspace.Screen.HandleChord(Key.F3));
        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.False(workspace.Screen.Files.Visible);

        // F2 hides Terminal; when Files and Preview are closed, Content hides and Sessions fills.
        Assert.True(workspace.Screen.HandleChord(Key.F2, inTerminal: true));
        Assert.False(workspace.Screen.Content.Visible);

        // F3 opens Files even while Terminal is hidden.
        Assert.True(workspace.Screen.HandleChord(Key.F3));
        Assert.True(workspace.Screen.Content.Visible);
        Assert.False(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        Assert.True(workspace.Screen.Files.HasFocus);

        // F3 closes the last open content panel, hiding Content.
        Assert.True(workspace.Screen.HandleChord(Key.F3));
        Assert.False(workspace.Screen.Content.Visible);

        // Toggle Terminal Panel brings Terminal back.
        workspace.Screen.ExecuteCommand("toggle-terminal");
        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.False(workspace.Screen.Files.Visible);

        // F4 toggles Preview on the right; F3 places Files between Terminal and Preview.
        Assert.True(workspace.Screen.HandleChord(Key.F4));
        Assert.True(workspace.Preview.Visible);
        Assert.True(workspace.Screen.HandleChord(Key.F3));
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        Assert.True(workspace.Preview.Visible);
        Assert.Equal(workspace.Screen.Terminal.Frame.X + workspace.Screen.Terminal.Frame.Width, workspace.Screen.Files.Frame.X);
        Assert.Equal(workspace.Screen.Files.Frame.X + workspace.Screen.Files.Frame.Width, workspace.Preview.Frame.X);

        Assert.True(workspace.Screen.HandleChord(Key.F4));
        Assert.False(workspace.Preview.Visible);
        Assert.True(workspace.Screen.Files.Visible);
    }

    [Fact]
    public void F11TogglesMaximizeOnTheFocusedPanelAndF12RestoresTheLayout()
    {
        using var workspace = new TestWorkspace();
        ListView sessions = workspace.Screen.Sessions.SubViews.OfType<ListView>().Single();
        sessions.SetFocus();

        Assert.True(workspace.Screen.HandleChord(Key.F11));
        Assert.True(workspace.Screen.Sessions.Visible);
        Assert.False(workspace.Screen.Content.Visible);
        Assert.True(Caption(workspace.Screen.Sessions).Maximized);

        Assert.True(workspace.Screen.HandleChord(Key.F11));
        workspace.AssertDefaultLayout();

        // F11 while Files has focus maximizes Files and hides Sessions, Terminal, and Preview.
        Assert.True(workspace.Screen.HandleChord(Key.F3));
        Assert.True(workspace.Screen.Files.HasFocus);
        Assert.True(workspace.Screen.HandleChord(Key.F11));
        Assert.False(workspace.Screen.Sessions.Visible);
        Assert.False(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        Assert.Equal(workspace.Screen.Content.Viewport.Width, workspace.Screen.Files.Frame.Width);
        Assert.True(Caption(workspace.Screen.Files).Maximized);

        Assert.True(workspace.Screen.HandleChord(Key.F11));
        Assert.True(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        Assert.False(Caption(workspace.Screen.Files).Maximized);

        workspace.ResizeSessions();
        workspace.Run("Toggle Preview Panel");
        Assert.True(workspace.Preview.Visible);
        Assert.Equal(44, workspace.Screen.Sessions.Frame.Width);

        workspace.Grid.SetFocus();
        Assert.True(workspace.Screen.HandleChord(Key.F11, inTerminal: true));
        Assert.False(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.False(workspace.Screen.Files.Visible);
        Assert.False(workspace.Preview.Visible);
        Assert.True(Caption(workspace.Screen.Content).Maximized);

        Assert.True(workspace.Screen.HandleChord(Key.F12, inTerminal: true));
        workspace.AssertDefaultLayout();
    }

    private static PanelCaption Caption(FrameView frame) =>
        frame.Border.GetOrCreateView().SubViews.OfType<PanelCaption>().Single();

    [Fact]
    public void RefreshTerminalOutputShowsTheTerminalAndRequestsARedraw()
    {
        using var workspace = new TestWorkspace();
        Assert.True(workspace.Screen.Terminal.Visible);
        workspace.Grid.Draw();
        Assert.False(workspace.Grid.NeedsDraw);

        workspace.Run("Refresh Terminal Output");
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Grid.NeedsDraw);

        // Hide Terminal while keeping Files open, then refresh Terminal output to bring it back.
        workspace.Run("Show Files");
        workspace.Run("Toggle Terminal Panel");
        Assert.False(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        workspace.Grid.Draw();

        workspace.Run("Refresh Terminal Output");
        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Grid.Visible);
        Assert.True(workspace.Grid.NeedsDraw);
    }

    [Fact]
    public void AVisibleOrSizedGridAsksToDrawWhileTheProgramIsIdle()
    {
        using IApplication app = Application.Create();
        using var grid = new CellGridView((_, _) => false, () => { }, _ => { }, _ => { })
        {
            App = app,
            Width = 10,
            Height = 4,
        };
        using var parent = new View { App = app, Width = 20, Height = 10, CanFocus = true };
        parent.Add(grid);
        parent.Layout();
        grid.Draw();
        Assert.False(grid.NeedsDraw);

        grid.Visible = false;
        grid.Visible = true;
        Assert.True(grid.NeedsDraw);

        grid.Draw();
        Assert.False(grid.NeedsDraw);
        grid.Width = 14;
        parent.Layout();
        Assert.True(grid.Viewport.Width > 0);
        Assert.True(grid.NeedsDraw);
    }

    [Fact]
    public void SessionsFooterCentersTheCommandPalettePhrase()
    {
        using var workspace = new TestWorkspace();
        Label label = workspace.Screen.Sessions.SubViews.OfType<Label>().Single();
        string text = label.Text.ToString()!;
        Assert.Equal(CommandPalette.FormatFooter(label.Viewport.Width), text);
        Assert.Contains("Command Palette \u2014 F9", text);
        Assert.StartsWith("\u2500", text);
    }

    [Fact]
    public void F1TogglesTheSessionsPanelFromTheTerminal()
    {
        using var workspace = new TestWorkspace();
        Assert.True(workspace.Screen.Sessions.Visible);
        workspace.Screen.ExecuteCommand("terminal");
        workspace.Grid.SetFocus();

        Assert.True(workspace.Grid.NewKeyDownEvent(Key.F1));
        Assert.False(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Screen.Content.Visible);

        Assert.True(workspace.Screen.HandleChord(Key.F1, inTerminal: true));
        Assert.True(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Screen.Sessions.HasFocus);
    }

    [Fact]
    public void CenterPanelCanBeHiddenAndShownWithoutLosingOpenFilesPanel()
    {
        using var workspace = new TestWorkspace();
        workspace.Run("Show Files");
        workspace.Run("Toggle Center Panel");

        Assert.False(workspace.Screen.Content.Visible);
        workspace.Screen.ExecuteCommand("center");
        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        workspace.Screen.ExecuteCommand("center");
        Assert.True(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Screen.Sessions.HasFocus);

        workspace.Run("Toggle Center Panel");

        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
    }

    [Theory]
    [InlineData("Sessions")]
    [InlineData("Files")]
    [InlineData("Preview")]
    public void CenterPanelCanBeRevealedWhenAnotherPanelIsMaximized(string panel)
    {
        using var workspace = new TestWorkspace();
        workspace.Maximize(panel);

        workspace.Run("Toggle Center Panel");

        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Grid.HasFocus);
    }

    [Theory]
    [InlineData("Sessions")]
    [InlineData("Files")]
    [InlineData("Preview")]
    [InlineData("Center")]
    public void RestoreLayoutClearsHiddenAndMaximizedPanelsAndResetsWidth(string panel)
    {
        using var workspace = new TestWorkspace();
        workspace.Run("Show Files");
        workspace.ResizeSessions();
        Assert.Equal(44, workspace.Screen.Sessions.Frame.Width);
        workspace.Run("Toggle Sessions Panel");
        workspace.Run("Toggle Preview Panel");
        workspace.Maximize(panel);

        workspace.Run("Restore layout");

        workspace.AssertDefaultLayout();
        workspace.Run("Restore layout");
        workspace.AssertDefaultLayout();
    }

    [Theory]
    [InlineData("Sessions", "Show Terminal")]
    [InlineData("Sessions", "Show Files")]
    [InlineData("Preview", "Show Terminal")]
    [InlineData("Preview", "Show Files")]
    public void ShowPanelRestoresDefaultLayoutBeforeFocusingTheRequestedPanel(
        string panel, string command)
    {
        bool files = command == "Show Files";
        using var workspace = new TestWorkspace();
        workspace.Run(files ? "Show Terminal" : "Show Files");
        workspace.ResizeSessions();
        workspace.Run("Toggle Sessions Panel");
        workspace.Maximize(panel);

        workspace.Run(command);

        Assert.True(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.Equal(files, workspace.Screen.Files.Visible);
        Assert.False(workspace.Preview.Visible);
        Assert.Equal(SessionSplitter.DefaultWidth, workspace.Screen.Sessions.Frame.Width);
        Assert.True(files ? workspace.Screen.Files.HasFocus : workspace.Grid.HasFocus);
        // Showing a terminal is not the same as starting its process.
        Assert.Null(workspace.Grid.Session);
        workspace.Run(command);
        Assert.Equal(files, workspace.Screen.Files.Visible);
    }

    [Theory]
    [InlineData("Show Terminal")]
    [InlineData("Show Files")]
    public void ShowPanelRevealsAMinimizedCenterPanel(string command)
    {
        bool files = command == "Show Files";
        using var workspace = new TestWorkspace();
        workspace.Run("Toggle Center Panel");

        workspace.Run(command);

        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(files ? workspace.Screen.Files.Visible : workspace.Screen.Terminal.Visible);
        Assert.True(files ? workspace.Screen.Files.HasFocus : workspace.Grid.HasFocus);
    }

    [Theory]
    [InlineData("Show Terminal")]
    [InlineData("Show Files")]
    public void ShowPanelPreservesTheLayoutWhenContentIsAlreadyVisible(string command)
    {
        bool files = command == "Show Files";
        using var workspace = new TestWorkspace();
        workspace.ResizeSessions();
        workspace.Run("Toggle Preview Panel");

        workspace.Run(command);

        Assert.True(workspace.Preview.Visible);
        Assert.Equal(44, workspace.Screen.Sessions.Frame.Width);
        Assert.Equal(files, workspace.Screen.Files.Visible);
        workspace.Run("Toggle Sessions Panel");
        workspace.Run(command);
        Assert.False(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Preview.Visible);
    }

    [Fact]
    public void ShowTerminalPreservesAMaximizedCenterPanelAndShowFilesUnmaximizesIt()
    {
        using var workspace = new TestWorkspace();
        workspace.Maximize("Center");

        workspace.Run("Show Terminal");
        Assert.False(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.False(workspace.Screen.Files.Visible);
        Assert.True(workspace.Grid.HasFocus);

        workspace.Run("Show Files");
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        Assert.True(workspace.Screen.Files.HasFocus);
    }

    [Fact]
    public void DraggedSessionsWidthSurvivesRelaunchUntilRestoreLayout()
    {
        string directory = Directory.CreateTempSubdirectory("my-tui-width").FullName;
        try
        {
            using (var first = new TestWorkspace(directory))
            {
                first.ResizeSessions();
                first.Run("Show Files");
                Assert.Equal(44, first.Screen.Sessions.Frame.Width);
                Assert.Equal(44, SessionManager.Load(first.StatePath).SessionsWidth);
            }

            using (var second = new TestWorkspace(directory, createSession: false))
            {
                Assert.Equal(44, second.Screen.Sessions.Frame.Width);
                second.Run("Restore layout");
                Assert.Equal(SessionSplitter.DefaultWidth, second.Screen.Sessions.Frame.Width);
                Assert.Null(SessionManager.Load(second.StatePath).SessionsWidth);
            }

            using (var third = new TestWorkspace(directory, createSession: false))
            {
                third.AssertDefaultLayout();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void DraggedFilesWidthSurvivesRelaunchUntilRestoreLayout()
    {
        string directory = Directory.CreateTempSubdirectory("my-tui-files-width").FullName;
        try
        {
            int dragged;
            using (var first = new TestWorkspace(directory))
            {
                first.Run("Toggle Files Panel");
                int initial = first.Screen.Files.Frame.Width;
                first.ResizeFiles(-8);
                dragged = initial + 8;
                Assert.Equal(dragged, first.Screen.Files.Frame.Width);
                Assert.Equal(dragged, SessionManager.Load(first.StatePath).FilesWidth);
            }

            using (var second = new TestWorkspace(directory, createSession: false))
            {
                second.Run("Toggle Files Panel");
                Assert.Equal(dragged, second.Screen.Files.Frame.Width);
                second.Run("Restore layout");
                Assert.Null(SessionManager.Load(second.StatePath).FilesWidth);
                second.Run("Toggle Files Panel");
                Assert.Equal(FilesSplitter.DefaultWidth, second.Screen.Files.Frame.Width);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void DraggedPreviewWidthSurvivesRelaunchUntilRestoreLayout()
    {
        string directory = Directory.CreateTempSubdirectory("my-tui-preview-width").FullName;
        try
        {
            int dragged;
            using (var first = new TestWorkspace(directory))
            {
                first.Run("Toggle Preview Panel");
                int initial = first.Preview.Frame.Width;
                first.ResizePreview(-10);
                dragged = initial + 10;
                Assert.Equal(dragged, first.Preview.Frame.Width);
                Assert.Equal(dragged, SessionManager.Load(first.StatePath).PreviewWidth);
            }

            using (var second = new TestWorkspace(directory, createSession: false))
            {
                second.Run("Toggle Preview Panel");
                Assert.Equal(dragged, second.Preview.Frame.Width);
                second.Run("Restore layout");
                Assert.Null(SessionManager.Load(second.StatePath).PreviewWidth);
                second.Run("Toggle Preview Panel");
                Assert.Equal(PreviewSplitter.DefaultWidth(second.Screen.Content.Viewport.Width), second.Preview.Frame.Width);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class TestWorkspace : IDisposable
    {
        private readonly string _directory;
        private readonly bool _deleteDirectory;
        private readonly IApplication _app = Application.Create();
        private readonly View _parent;

        internal string StatePath => Path.Combine(_directory, "state.json");

        internal TestWorkspace(string? directory = null, bool createSession = true)
        {
            _directory = directory ?? Directory.CreateTempSubdirectory("my-tui-layout").FullName;
            _deleteDirectory = directory is null;
            if (createSession)
            {
                SessionManager.Load(StatePath).Create("test", _directory, "/bin/sh", []);
            }

            Screen = new SessionScreen(_app);
            _parent = new View { App = _app, Width = 100, Height = 30, CanFocus = true };
            _parent.Add(Screen.Sessions, Screen.Content);
            _parent.Layout();
            Screen.Start(StatePath);
        }

        internal SessionScreen Screen { get; }
        internal FrameView Preview => Screen.Preview;
        internal CellGridView Grid => Screen.Terminal.SubViews.OfType<CellGridView>().Single();

        internal void Run(string title) => Screen.ExecuteCommand(
            Assert.Single(CommandPalette.Matches("", filesActive: true), entry => entry.Title == title).Id);

        internal void Maximize(string panel)
        {
            if (panel == "Preview")
            {
                Run("Toggle Preview Panel");
            }
            else if (panel == "Files")
            {
                Run("Toggle Files Panel");
            }

            FrameView frame = panel switch
            {
                "Sessions" => Screen.Sessions,
                "Files" => Screen.Files,
                "Preview" => Preview,
                _ => Screen.Content,
            };
            frame.Border.GetOrCreateView().SubViews.OfType<PanelCaption>().Single().Activate(0);
        }

        internal void ResizeSessions()
        {
            View border = Screen.Sessions.Border.GetOrCreateView();
            Point start = border.ViewportToScreen(new Point(Screen.Sessions.Frame.Width - 1, 5));
            Send(start, MouseFlags.LeftButtonPressed);
            Send(start with { X = start.X + 16 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
            Send(start with { X = start.X + 16 }, MouseFlags.LeftButtonReleased);

            void Send(Point point, MouseFlags flags) => border.NewMouseEvent(new Mouse
            {
                View = border,
                ScreenPosition = point,
                Position = border.ScreenToViewport(point),
                Flags = flags,
            });
        }

        internal void ResizeFiles(int deltaX)
        {
            View border = Screen.Files.Border.GetOrCreateView();
            Point start = border.ViewportToScreen(new Point(0, 5));
            Send(start, MouseFlags.LeftButtonPressed);
            Send(start with { X = start.X + deltaX }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
            Send(start with { X = start.X + deltaX }, MouseFlags.LeftButtonReleased);

            void Send(Point point, MouseFlags flags) => border.NewMouseEvent(new Mouse
            {
                View = border,
                ScreenPosition = point,
                Position = border.ScreenToViewport(point),
                Flags = flags,
            });
        }

        internal void ResizePreview(int deltaX)
        {
            View border = Preview.Border.GetOrCreateView();
            Point start = border.ViewportToScreen(new Point(0, 5));
            Send(start, MouseFlags.LeftButtonPressed);
            Send(start with { X = start.X + deltaX }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
            Send(start with { X = start.X + deltaX }, MouseFlags.LeftButtonReleased);

            void Send(Point point, MouseFlags flags) => border.NewMouseEvent(new Mouse
            {
                View = border,
                ScreenPosition = point,
                Position = border.ScreenToViewport(point),
                Flags = flags,
            });
        }

        internal void AssertDefaultLayout()
        {
            Assert.True(Screen.Sessions.Visible);
            Assert.True(Screen.Content.Visible);
            Assert.True(Screen.Terminal.Visible);
            Assert.False(Screen.Files.Visible);
            Assert.False(Preview.Visible);
            Assert.Equal(SessionSplitter.DefaultWidth, Screen.Sessions.Frame.Width);
            Assert.Equal(SessionSplitter.DefaultWidth, Screen.Content.Frame.X);
            Assert.All(new[] { Screen.Sessions, Screen.Content, Screen.Files, Preview }, frame =>
                Assert.False(frame.Border.GetOrCreateView().SubViews.OfType<PanelCaption>().Single().Maximized));
        }

        public void Dispose()
        {
            Screen.Dispose();
            _parent.Dispose();
            _app.Dispose();
            if (_deleteDirectory)
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
    }
}
