using System.Drawing;
using MyTui.Sessions;
using MyTui.Terminal;
using MyTui.UI;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Text;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.Tests;

public class TerminalSplitterTests
{
    [Theory]
    [InlineData(1, 25, true)]
    [InlineData(1, 24, false)]
    [InlineData(2, 38, true)]
    [InlineData(2, 37, false)]
    [InlineData(1, 80, true)]
    [InlineData(0, 80, false)]
    public void CanSplitChecksRoomForMinimumPaneWidthsAndDividers(int currentPanes, int available, bool expected)
    {
        Assert.Equal(expected, TerminalSplitter.CanSplit(currentPanes, available));
    }

    [Theory]
    [InlineData(81, 0.5, 0.5, 40, 40)]
    [InlineData(80, 0.5, 0.5, 40, 39)]
    [InlineData(81, 0.25, 0.75, 20, 60)]
    [InlineData(81, 0.01, 0.99, 12, 68)]
    [InlineData(81, 0.99, 0.01, 68, 12)]
    [InlineData(21, 0.5, 0.5, 10, 10)]
    public void ComputeWidthsDividesColumnsWithoutGapsAndRespectsMinimums(
        int totalWidth, double w0, double w1, int expected0, int expected1)
    {
        int[] widths = TerminalSplitter.ComputeWidths([w0, w1], totalWidth);

        Assert.Equal([expected0, expected1], widths);
        Assert.Equal(totalWidth - 1, widths.Sum());
    }

    [Fact]
    public void ComputeWidthsSupportsThreePanesAndSumsExactly()
    {
        int[] widths = TerminalSplitter.ComputeWidths([0.5, 0.25, 0.25], 82);

        Assert.Equal(3, widths.Length);
        Assert.Equal(80, widths.Sum());
        Assert.Equal([40, 20, 20], widths);
    }

    [Fact]
    public void DragWeightsClampsBothSidesToMinimumWidth()
    {
        (double left, double right) = TerminalSplitter.DragWeights(40, 40, 1.0, deltaColumns: 10);
        Assert.Equal([50, 30], TerminalSplitter.ComputeWidths([left, right], 81));

        (left, right) = TerminalSplitter.DragWeights(40, 40, 1.0, deltaColumns: 50);
        Assert.Equal([68, 12], TerminalSplitter.ComputeWidths([left, right], 81));

        (left, right) = TerminalSplitter.DragWeights(40, 40, 1.0, deltaColumns: -50);
        Assert.Equal([12, 68], TerminalSplitter.ComputeWidths([left, right], 81));
    }

    [Fact]
    public void SplitControlsGlyphsAreSingleColumnAndCloseOnlyActivatesWhenSplit()
    {
        Assert.Equal(1, TerminalSplitControls.SplitGlyph.ToString().GetColumns());
        Assert.Equal(1, TerminalSplitControls.CloseGlyph.ToString().GetColumns());

        using var frame = new FrameView { Width = 40, Height = 10 };
        int splits = 0;
        int closes = 0;
        TerminalSplitControls controls = TerminalSplitControls.Attach(frame, () => splits++, () => closes++);
        frame.Layout();

        Assert.False(controls.CanClose);
        Assert.Equal(3, controls.Frame.Width);
        controls.Activate(1);
        controls.Activate(4);
        controls.ActivateClose();
        Assert.Equal(1, splits);
        Assert.Equal(0, closes);

        controls.CanClose = true;
        frame.Layout();
        Assert.Equal(6, controls.Frame.Width);
        controls.Activate(1);
        controls.Activate(4);
        Assert.Equal(2, splits);
        Assert.Equal(1, closes);
    }

    [Fact]
    public void PaneHeaderFormatsFocusIndicatorAndCloseMark()
    {
        string active = TerminalPaneHeader.Format("1  zsh", 24, active: true);
        string inactive = TerminalPaneHeader.Format("2  zsh", 24, active: false);

        Assert.Equal(24, active.EnumerateRunes().Count());
        Assert.Equal(24, inactive.EnumerateRunes().Count());
        Assert.Contains(TerminalPaneHeader.ActiveGlyph, active);
        Assert.DoesNotContain(TerminalPaneHeader.ActiveGlyph, inactive);
        Assert.EndsWith(TerminalPaneHeader.CloseGlyph.ToString(), active);
        Assert.EndsWith(TerminalPaneHeader.CloseGlyph.ToString(), inactive);
    }

    [Fact]
    public void SessionCannotCloseTheLastTerminalStanding()
    {
        string directory = Directory.CreateTempSubdirectory("my-tui-split-model").FullName;
        try
        {
            var manager = SessionManager.Load(Path.Combine(directory, "state.json"));
            Session session = manager.Create("work", directory, "/bin/sh", []);

            Assert.Single(session.Panes);
            Assert.False(session.IsSplit);
            Assert.False(session.ClosePaneAt(0));
            Assert.Single(session.Panes);

            TerminalPane split = session.AddSplitPane("/bin/sh");
            Assert.Equal(2, session.Panes.Count);
            Assert.True(session.IsSplit);
            Assert.Equal(1, session.ActivePaneIndex);
            Assert.Same(split, session.ActivePane);

            // Closing the original left pane promotes the split pane and locks it as the last standing terminal.
            Assert.True(session.ClosePaneAt(0));
            Assert.Single(session.Panes);
            Assert.False(session.IsSplit);
            Assert.Same(split, session.ActivePane);
            Assert.False(session.ClosePaneAt(0));
            Assert.Single(session.Panes);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SplitAndCloseWorkViaBorderIconsPaneHeaderAndCommandPalette()
    {
        using var workspace = new TestWorkspace();

        // Starts unsplit: border close icon is hidden and Command Palette cannot close the last terminal.
        Assert.Single(workspace.Grids);
        Assert.Empty(workspace.Dividers);
        Assert.Empty(workspace.Headers);
        Assert.True(workspace.SplitControls.Visible);
        Assert.False(workspace.SplitControls.CanClose);

        workspace.Run("Close Split Terminal");
        Assert.Single(workspace.Grids);
        Assert.Equal("Cannot close the last terminal", workspace.Footer);

        // Split via the [◫] border icon.
        workspace.SplitControls.ActivateSplit();
        Assert.Equal(2, workspace.Grids.Count);
        Assert.Single(workspace.Dividers);
        Assert.Equal(2, workspace.Headers.Count);
        Assert.True(workspace.SplitControls.CanClose);
        Assert.False(workspace.Headers[0].Active);
        Assert.True(workspace.Headers[1].Active);

        // Split again via Command Palette.
        workspace.Run("Split Terminal");
        Assert.Equal(3, workspace.Grids.Count);
        Assert.Equal(2, workspace.Dividers.Count);
        Assert.Equal(3, workspace.Headers.Count);

        // Close the middle pane via its own header close button.
        workspace.Headers[1].ActivateClose();
        Assert.Equal(2, workspace.Grids.Count);
        Assert.Single(workspace.Dividers);
        Assert.Equal(2, workspace.Headers.Count);

        // Close the active pane via the [×] border icon -> back to single terminal.
        workspace.SplitControls.ActivateClose();
        Assert.Single(workspace.Grids);
        Assert.Empty(workspace.Dividers);
        Assert.Empty(workspace.Headers);
        Assert.False(workspace.SplitControls.CanClose);
        Assert.Equal(0, workspace.Grids[0].Frame.X);
        Assert.Equal(0, workspace.Grids[0].Frame.Y);

        // Trying to close again cannot close the last terminal standing.
        workspace.SplitControls.ActivateClose();
        workspace.Run("Close Split Terminal");
        Assert.Single(workspace.Grids);
    }

    [Fact]
    public void MouseClicksOnBorderIconsAndPaneHeaderFocusSplitAndClosePanes()
    {
        using var workspace = new TestWorkspace();

        // Click [◫] on Content.Border to split.
        workspace.ClickSplitControl(column: 1);
        Assert.Equal(2, workspace.Grids.Count);
        Assert.True(workspace.SplitControls.CanClose);
        Assert.False(workspace.Headers[0].Active);
        Assert.True(workspace.Headers[1].Active);

        // Click left pane header label area to focus pane 0.
        workspace.ClickPaneHeader(paneIndex: 0, column: 2);
        Assert.True(workspace.Headers[0].Active);
        Assert.False(workspace.Headers[1].Active);

        // Click pane 1's close glyph (last column) to close pane 1 specifically.
        workspace.ClickPaneHeader(paneIndex: 1, column: workspace.Headers[1].Viewport.Width - 1);
        Assert.Single(workspace.Grids);
        Assert.False(workspace.SplitControls.CanClose);

        // Clicking past [◫] when unsplit cannot close the last terminal standing.
        workspace.ClickSplitControl(column: 4);
        Assert.Single(workspace.Grids);
    }

    [Fact]
    public void CtrlShiftArrowsNavigateBetweenSplitPanesWithWrapAround()
    {
        using var workspace = new TestWorkspace();

        // Safe no-op when unsplit.
        Assert.True(workspace.Grids[0].NewKeyDownEvent(Key.CursorLeft.WithCtrl.WithShift));
        Assert.Single(workspace.Grids);

        // Split into 3 panes; pane 2 is focused.
        workspace.Run("Split Terminal");
        workspace.Run("Split Terminal");
        Assert.Equal(3, workspace.Grids.Count);
        Assert.True(workspace.Headers[2].Active);

        // Ctrl+Shift+Right wraps from pane 2 to pane 0.
        Assert.True(workspace.Grids[2].NewKeyDownEvent(Key.CursorRight.WithCtrl.WithShift));
        Assert.True(workspace.Headers[0].Active);
        Assert.False(workspace.Headers[2].Active);

        // Ctrl+Shift+Left wraps from pane 0 back to pane 2.
        Assert.True(workspace.Grids[0].NewKeyDownEvent(Key.CursorLeft.WithCtrl.WithShift));
        Assert.True(workspace.Headers[2].Active);

        // Ctrl+Shift+Left steps to pane 1.
        Assert.True(workspace.Grids[2].NewKeyDownEvent(Key.CursorLeft.WithCtrl.WithShift));
        Assert.True(workspace.Headers[1].Active);

        // Command Palette commands step the same way.
        workspace.Run("Previous Split Terminal");
        Assert.True(workspace.Headers[0].Active);
        workspace.Run("Next Split Terminal");
        Assert.True(workspace.Headers[1].Active);
    }

    [Fact]
    public void DraggingTheDividerResizesPanesAndSurvivesSessionSwitchesUntilRestoreLayout()
    {
        using var workspace = new TestWorkspace(secondSession: true);
        workspace.Run("Split Terminal");
        Assert.Equal(2, workspace.Grids.Count);

        int initialLeft = workspace.Grids[0].Frame.Width;
        int initialRight = workspace.Grids[1].Frame.Width;
        int total = initialLeft + initialRight;

        workspace.DragDivider(0, deltaX: 10);
        Assert.Equal(initialLeft + 10, workspace.Grids[0].Frame.Width);
        Assert.Equal(initialRight - 10, workspace.Grids[1].Frame.Width);
        Assert.Equal(workspace.Grids[0].Frame.Width, workspace.Dividers[0].Frame.X);
        Assert.Equal(workspace.Grids[0].Frame.Width + 1, workspace.Grids[1].Frame.X);

        // Dragging past the edge clamps at MinimumPaneWidth.
        workspace.DragDivider(0, deltaX: 200);
        Assert.Equal(TerminalSplitter.MinimumPaneWidth, workspace.Grids[1].Frame.Width);
        Assert.Equal(total - TerminalSplitter.MinimumPaneWidth, workspace.Grids[0].Frame.Width);

        int clampedLeft = workspace.Grids[0].Frame.Width;

        // Switching to the second (unsplit) session and back preserves the first session's split and ratio.
        workspace.Screen.ExecuteCommand(CommandPalette.GotoId(1));
        Assert.Single(workspace.Grids);
        Assert.False(workspace.SplitControls.CanClose);

        workspace.Screen.ExecuteCommand(CommandPalette.GotoId(0));
        Assert.Equal(2, workspace.Grids.Count);
        Assert.True(workspace.SplitControls.CanClose);
        Assert.Equal(clampedLeft, workspace.Grids[0].Frame.Width);

        // Restore layout equalizes split widths without closing the split panes.
        workspace.Run("Restore layout");
        Assert.Equal(2, workspace.Grids.Count);
        Assert.InRange(Math.Abs(workspace.Grids[0].Frame.Width - workspace.Grids[1].Frame.Width), 0, 1);
    }

    [Fact]
    public void SplitTerminalKeepsFilesAfterLastTerminalPaneAndBeforePreview()
    {
        using var workspace = new TestWorkspace(width: 140);
        Assert.True(workspace.SplitControls.Visible);

        workspace.Run("Show Files");
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        Assert.True(workspace.SplitControls.Visible);
        Assert.Equal(workspace.TerminalView.Frame.X + workspace.TerminalView.Frame.Width, workspace.Screen.Files.Frame.X);

        workspace.Run("Toggle Preview Panel");
        Assert.True(workspace.Screen.Preview.Visible);
        Assert.Equal(workspace.TerminalView.Frame.X + workspace.TerminalView.Frame.Width, workspace.Screen.Files.Frame.X);
        Assert.Equal(workspace.Screen.Files.Frame.X + workspace.Screen.Files.Frame.Width, workspace.Screen.Preview.Frame.X);

        workspace.Run("Split Terminal");
        Assert.Equal(2, workspace.Grids.Count);
        Assert.True(workspace.SplitControls.Visible);
        Assert.True(workspace.SplitControls.CanClose);
        Assert.True(workspace.Screen.Files.Visible);
        Assert.True(workspace.Screen.Preview.Visible);

        // Files stays strictly after the last terminal pane and before Preview.
        CellGridView lastTerminal = workspace.Grids[^1];
        Assert.Equal(workspace.TerminalView.Frame.Width, lastTerminal.Frame.X + lastTerminal.Frame.Width);
        Assert.Equal(workspace.TerminalView.Frame.X + workspace.TerminalView.Frame.Width, workspace.Screen.Files.Frame.X);
        Assert.Equal(workspace.Screen.Files.Frame.X + workspace.Screen.Files.Frame.Width, workspace.Screen.Preview.Frame.X);

        // Maximizing Files hides split controls; splitting from maximized Files reveals Terminal beside Files.
        PanelCaption filesCaption = workspace.Screen.Files.Border.GetOrCreateView().SubViews.OfType<PanelCaption>().Single();
        filesCaption.Activate(0);
        Assert.False(workspace.SplitControls.Visible);
        Assert.False(workspace.Screen.Terminal.Visible);

        workspace.Run("Split Terminal");
        Assert.True(workspace.Screen.Terminal.Visible);
        Assert.True(workspace.Screen.Files.Visible);
        Assert.True(workspace.SplitControls.Visible);
        Assert.Equal(3, workspace.Grids.Count);
        Assert.Equal(workspace.TerminalView.Frame.X + workspace.TerminalView.Frame.Width, workspace.Screen.Files.Frame.X);
        Assert.Equal(workspace.Screen.Files.Frame.X + workspace.Screen.Files.Frame.Width, workspace.Screen.Preview.Frame.X);
    }

    [UnixFact(Timeout = 15000)]
    public async Task SplitPaneStartsDefaultShellInCurrentSessionFolderAndCleansUpOnClose()
    {
        string folder = Directory.CreateTempSubdirectory("my-tui-split-cwd").FullName;
        try
        {
            using var workspace = new TestWorkspace(directory: folder, command: "/bin/sh", args: ["-c", "exec /bin/cat"]);
            workspace.Screen.ExecuteCommand("start");
            TerminalSession original = workspace.Grids[0].Session!;
            Assert.True(original.IsRunning);

            workspace.Run("Split Terminal");
            Assert.Equal(2, workspace.Grids.Count);
            TerminalSession split = workspace.Grids[1].Session!;
            Assert.True(split.IsRunning);
            Assert.NotSame(original, split);
            Assert.NotEqual(original.Pid, split.Pid);

            // Verify the split pane's working directory matches the session's initial folder.
            string marker = Path.Combine(folder, "split-cwd.txt");
            split.Submit("pwd > split-cwd.txt");
            string expectedLeaf = Path.GetFileName(folder);
            Assert.True(SpinWait.SpinUntil(
                () => File.Exists(marker) && File.ReadAllText(marker).Trim().EndsWith(expectedLeaf, StringComparison.Ordinal),
                8000),
                "Expected split terminal pwd to end with session folder name: " + split.Capture().PlainText);

            int splitPid = split.Pid;
            workspace.Run("Close Split Terminal");
            Assert.Single(workspace.Grids);
            Assert.Same(original, workspace.Grids[0].Session);
            Assert.True(original.IsRunning);
            Assert.True(SpinWait.SpinUntil(() => !PtySession.IsRunning(splitPid), 5000));
            await Task.CompletedTask;
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class TestWorkspace : IDisposable
    {
        private readonly string _directory;
        private readonly bool _deleteDirectory;
        private readonly IApplication _app = Application.Create();
        private readonly View _parent;

        internal TestWorkspace(
            string? directory = null,
            string command = "/bin/sh",
            IReadOnlyList<string>? args = null,
            bool secondSession = false,
            int width = 110)
        {
            _directory = directory ?? Directory.CreateTempSubdirectory("my-tui-split-ui").FullName;
            _deleteDirectory = directory is null;
            string statePath = Path.Combine(_directory, "state.json");
            var manager = SessionManager.Load(statePath);
            manager.Create("first", _directory, command, args ?? []);
            if (secondSession)
            {
                manager.Create("second", _directory, command, args ?? []);
                manager.Focus(0);
            }

            Screen = new SessionScreen(_app);
            _parent = new View { App = _app, Width = width, Height = 30, CanFocus = true };
            _parent.Add(Screen.Sessions, Screen.Content);
            _parent.Layout();
            Screen.Start(statePath);
        }

        internal SessionScreen Screen { get; }
        internal View TerminalView => Screen.Terminal;
        internal IReadOnlyList<CellGridView> Grids => TerminalView.SubViews.OfType<CellGridView>().ToList();
        internal IReadOnlyList<TerminalDivider> Dividers => TerminalView.SubViews.OfType<TerminalDivider>().ToList();
        internal IReadOnlyList<TerminalPaneHeader> Headers => TerminalView.SubViews.OfType<TerminalPaneHeader>().ToList();
        internal TerminalSplitControls SplitControls =>
            Screen.Content.Border.GetOrCreateView().SubViews.OfType<TerminalSplitControls>().Single();
        internal string Footer => Screen.Sessions.SubViews.OfType<Label>().Single().Text.ToString()!;

        internal void Run(string title) => Screen.ExecuteCommand(
            Assert.Single(CommandPalette.Matches("", filesActive: true), entry => entry.Title == title).Id);

        internal void ClickSplitControl(int column)
        {
            TerminalSplitControls controls = SplitControls;
            Point local = new(column, 0);
            controls.NewMouseEvent(new Mouse
            {
                View = controls,
                Position = local,
                ScreenPosition = controls.ViewportToScreen(local),
                Flags = MouseFlags.LeftButtonClicked,
            });
        }

        internal void ClickPaneHeader(int paneIndex, int column)
        {
            TerminalPaneHeader header = Headers[paneIndex];
            Point local = new(column, 0);
            header.NewMouseEvent(new Mouse
            {
                View = header,
                Position = local,
                ScreenPosition = header.ViewportToScreen(local),
                Flags = MouseFlags.LeftButtonClicked,
            });
        }

        internal void DragDivider(int index, int deltaX)
        {
            TerminalDivider divider = Dividers[index];
            Point start = divider.ViewportToScreen(new Point(0, 5));
            Send(start, MouseFlags.LeftButtonPressed);
            Send(start with { X = start.X + deltaX }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
            Send(start with { X = start.X + deltaX }, MouseFlags.LeftButtonReleased);

            void Send(Point point, MouseFlags flags) => divider.NewMouseEvent(new Mouse
            {
                View = divider,
                ScreenPosition = point,
                Position = divider.ScreenToViewport(point),
                Flags = flags,
            });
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

    private sealed class UnixFactAttribute : FactAttribute
    {
        public UnixFactAttribute()
        {
            if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
            {
                Skip = "The PTY host is macOS and Linux only.";
            }
            else if (!File.Exists("/bin/sh") || !File.Exists("/bin/cat"))
            {
                Skip = "Requires /bin/sh and /bin/cat.";
            }
        }
    }
}
