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
    public void F2AndF3ToggleTheVisibleTabAndF4TogglesPreview()
    {
        using var workspace = new TestWorkspace();
        Assert.Equal("Terminal", workspace.Tabs.Value!.Title);

        Assert.True(workspace.Screen.HandleChord(Key.F2, inTerminal: true));
        Assert.False(workspace.Screen.Content.Visible);

        Assert.True(workspace.Screen.HandleChord(Key.F3));
        Assert.True(workspace.Screen.Content.Visible);
        Assert.Equal("Files", workspace.Tabs.Value!.Title);
        Assert.True(workspace.Tabs.Value.HasFocus);

        Assert.True(workspace.Screen.HandleChord(Key.F3));
        Assert.False(workspace.Screen.Content.Visible);

        workspace.Screen.ExecuteCommand("toggle-terminal");
        Assert.True(workspace.Screen.Content.Visible);
        Assert.Equal("Terminal", workspace.Tabs.Value!.Title);

        Assert.False(workspace.Preview.Visible);
        Assert.True(workspace.Screen.HandleChord(Key.F4));
        Assert.True(workspace.Preview.Visible);
        Assert.True(workspace.Screen.HandleChord(Key.F4));
        Assert.False(workspace.Preview.Visible);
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

        workspace.ResizeSessions();
        workspace.Run("Toggle Preview Panel");
        Assert.True(workspace.Preview.Visible);
        Assert.Equal(44, workspace.Screen.Sessions.Frame.Width);

        workspace.Grid.SetFocus();
        Assert.True(workspace.Screen.HandleChord(Key.F11, inTerminal: true));
        Assert.False(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Screen.Content.Visible);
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
        Assert.Equal("Terminal", workspace.Tabs.Value!.Title);
        workspace.Grid.Draw();
        Assert.False(workspace.Grid.NeedsDraw);

        workspace.Run("Refresh Terminal Output");
        Assert.Equal("Terminal", workspace.Tabs.Value!.Title);
        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Grid.NeedsDraw);

        workspace.Run("Show Files");
        Assert.Equal("Files", workspace.Tabs.Value!.Title);
        workspace.Grid.Draw();

        workspace.Run("Refresh Terminal Output");
        Assert.Equal("Terminal", workspace.Tabs.Value!.Title);
        Assert.True(workspace.Screen.Content.Visible);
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
    public void CenterPanelCanBeHiddenAndShownWithoutChangingTheTab()
    {
        using var workspace = new TestWorkspace();
        workspace.Run("Show Files");
        workspace.Run("Toggle Center Panel");

        Assert.False(workspace.Screen.Content.Visible);
        workspace.Screen.ExecuteCommand("center");
        Assert.True(workspace.Screen.Content.Visible);
        workspace.Screen.ExecuteCommand("center");
        Assert.True(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Screen.Sessions.HasFocus);

        workspace.Run("Toggle Center Panel");

        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Tabs.Visible);
        Assert.Equal("Files", workspace.Tabs.Value!.Title);
        Assert.True(workspace.Tabs.Value.HasFocus);
        Assert.Equal(SessionTab.Files, workspace.SavedTab);
    }

    [Theory]
    [InlineData("Sessions")]
    [InlineData("Preview")]
    public void CenterPanelCanBeRevealedWhenAnotherPanelIsMaximized(string panel)
    {
        using var workspace = new TestWorkspace();
        workspace.Maximize(panel);

        workspace.Run("Toggle Center Panel");

        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Tabs.Visible);
        Assert.True(workspace.Tabs.Value!.HasFocus);
    }

    [Theory]
    [InlineData("Sessions")]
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
        Assert.Equal("Files", workspace.Tabs.Value!.Title);
        Assert.Equal(SessionTab.Files, workspace.SavedTab);
        workspace.Run("Restore layout");
        workspace.AssertDefaultLayout();
    }

    [Theory]
    [InlineData("Sessions", "Show Terminal", "Terminal")]
    [InlineData("Sessions", "Show Files", "Files")]
    [InlineData("Preview", "Show Terminal", "Terminal")]
    [InlineData("Preview", "Show Files", "Files")]
    public void ShowTabRestoresDefaultLayoutBeforeSelectingAndFocusingTheTab(
        string panel, string command, string title)
    {
        SessionTab tab = title == "Files" ? SessionTab.Files : SessionTab.Terminal;
        using var workspace = new TestWorkspace();
        workspace.Run(command == "Show Files" ? "Show Terminal" : "Show Files");
        workspace.ResizeSessions();
        workspace.Run("Toggle Sessions Panel");
        workspace.Maximize(panel);

        workspace.Run(command);

        workspace.AssertDefaultLayout();
        Assert.Equal(title, workspace.Tabs.Value!.Title);
        Assert.True(workspace.Tabs.Value.HasFocus);
        Assert.Equal(tab, workspace.SavedTab);
        // Showing a terminal is not the same as starting its process.
        Assert.Null(workspace.Grid.Session);
        workspace.Run(command);
        Assert.Equal(title, workspace.Tabs.Value.Title);
        Assert.Equal(tab, workspace.SavedTab);
    }

    [Theory]
    [InlineData("Show Terminal", "Terminal")]
    [InlineData("Show Files", "Files")]
    public void ShowTabRevealsAMinimizedCenterPanel(string command, string title)
    {
        using var workspace = new TestWorkspace();
        workspace.Run("Toggle Center Panel");

        workspace.Run(command);

        Assert.True(workspace.Screen.Content.Visible);
        Assert.True(workspace.Tabs.Visible);
        Assert.Equal(title, workspace.Tabs.Value!.Title);
        Assert.True(workspace.Tabs.Value.HasFocus);
    }

    [Theory]
    [InlineData("Show Terminal", "Terminal")]
    [InlineData("Show Files", "Files")]
    public void ShowTabPreservesTheLayoutWhenTheTabsAreAlreadyVisible(string command, string title)
    {
        using var workspace = new TestWorkspace();
        workspace.ResizeSessions();
        workspace.Run("Toggle Preview Panel");

        workspace.Run(command);

        Assert.True(workspace.Preview.Visible);
        Assert.Equal(44, workspace.Screen.Sessions.Frame.Width);
        Assert.Equal(title, workspace.Tabs.Value!.Title);
        workspace.Run("Toggle Sessions Panel");
        workspace.Run(command);
        Assert.False(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Preview.Visible);
    }

    [Theory]
    [InlineData("Show Terminal", "Terminal")]
    [InlineData("Show Files", "Files")]
    public void ShowTabPreservesAMaximizedCenterPanel(string command, string title)
    {
        using var workspace = new TestWorkspace();
        workspace.Maximize("Center");

        workspace.Run(command);

        Assert.False(workspace.Screen.Sessions.Visible);
        Assert.True(workspace.Tabs.Visible);
        Assert.Equal(title, workspace.Tabs.Value!.Title);
        Assert.True(workspace.Tabs.Value.HasFocus);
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
        internal Tabs Tabs => Screen.Content.SubViews.OfType<Tabs>().Single();
        internal FrameView Preview => Screen.Content.SubViews.OfType<FrameView>().Single();
        internal CellGridView Grid => Tabs.SubViews.SelectMany(view => view.SubViews).OfType<CellGridView>().Single();
        internal SessionTab SavedTab => SessionManager.Load(StatePath).Focused!.Tab;

        internal void Run(string title) => Screen.ExecuteCommand(
            Assert.Single(CommandPalette.Matches("", filesActive: true), entry => entry.Title == title).Id);

        internal void Maximize(string panel)
        {
            if (panel == "Preview")
            {
                Run("Toggle Preview Panel");
            }

            FrameView frame = panel switch
            {
                "Sessions" => Screen.Sessions,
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
            Assert.True(Tabs.Visible);
            Assert.False(Preview.Visible);
            Assert.Equal(SessionSplitter.DefaultWidth, Screen.Sessions.Frame.Width);
            Assert.Equal(SessionSplitter.DefaultWidth, Screen.Content.Frame.X);
            Assert.All(new[] { Screen.Sessions, Screen.Content, Preview }, frame =>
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
