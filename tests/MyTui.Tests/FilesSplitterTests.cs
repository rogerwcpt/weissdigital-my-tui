using System.Drawing;
using MyTui.UI;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.Tests;

public class FilesSplitterTests
{
    [Theory]
    [InlineData(28, 80, 28)]
    [InlineData(1, 80, 18)]
    [InlineData(100, 80, 60)]
    [InlineData(50, 120, 50)]
    [InlineData(28, 30, 15)]
    [InlineData(28, 10, 5)]
    [InlineData(28, 1, 0)]
    [InlineData(28, 0, 0)]
    public void WidthKeepsRoomForBothPanes(int preferred, int available, int expected)
    {
        Assert.Equal(expected, FilesSplitter.ClampWidth(preferred, available));
    }

    [Fact]
    public void LeftBorderDragsAndReleaseStopsResizing()
    {
        using IApplication app = Application.Create();
        using var parent = new View { App = app, Width = 100, Height = 20 };
        var terminal = new View { Width = 72, Height = Dim.Fill() };
        var files = new FrameView { X = Pos.Right(terminal), Width = Dim.Fill(), Height = Dim.Fill() };
        parent.Add(terminal, files);
        parent.Layout();
        int width = 28;
        using var splitter = new FilesSplitter(files, value =>
        {
            width = value;
            terminal.Width = 100 - value;
            parent.Layout();
        }) { Active = true };
        View border = files.Border.GetOrCreateView();
        Point start = border.ViewportToScreen(new Point(0, 5));

        Assert.True(Send(border, start, MouseFlags.LeftButtonPressed));
        Assert.True(app.Mouse.IsGrabbed(border));
        // Dragging left widens Files; dragging right narrows it.
        Assert.True(Send(border, start with { X = start.X - 10 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport));
        Assert.Equal(38, width);
        Assert.True(Send(border, start with { X = start.X + 6 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport));
        Assert.Equal(22, width);
        Assert.True(Send(border, start with { X = start.X + 6 }, MouseFlags.LeftButtonReleased));
        Assert.False(app.Mouse.IsGrabbed());
        Send(border, start with { X = start.X - 20 }, MouseFlags.PositionReport);
        Assert.Equal(22, width);
    }

    [Fact]
    public void CaptionsRightEdgeAndInteriorDoNotStartADrag()
    {
        using var files = new FrameView { Width = 28, Height = 20 };
        files.Layout();
        int calls = 0;
        using var splitter = new FilesSplitter(files, _ => calls++) { Active = true };
        View border = files.Border.GetOrCreateView();
        foreach (Point position in new[] { new Point(0, 0), new Point(0, 19), new Point(27, 5), new Point(10, 5) })
        {
            Point screen = border.ViewportToScreen(position);
            Send(border, screen, MouseFlags.LeftButtonPressed);
            Send(border, screen with { X = screen.X - 5 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
            Send(border, screen, MouseFlags.LeftButtonReleased);
        }

        Assert.Equal(0, calls);
    }

    [Fact]
    public void ReleaseAndCancelCommitTheDraggedWidthOnce()
    {
        using var files = new FrameView { Width = 28, Height = 20 };
        files.Layout();
        int commits = 0;
        using var splitter = new FilesSplitter(files, _ => { }, () => commits++) { Active = true };
        View border = files.Border.GetOrCreateView();
        Point start = border.ViewportToScreen(new Point(0, 5));

        Send(border, start, MouseFlags.LeftButtonPressed);
        Send(border, start with { X = start.X - 8 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
        Assert.Equal(0, commits);
        Send(border, start with { X = start.X - 8 }, MouseFlags.LeftButtonReleased);
        Assert.Equal(1, commits);

        splitter.Active = false;
        Assert.Equal(1, commits);
        splitter.Active = true;
        Send(border, start, MouseFlags.LeftButtonPressed);
        splitter.Active = false;
        Assert.Equal(2, commits);
    }

    [Fact]
    public void SessionScreenKeepsDraggedFilesWidthAcrossLayoutsAndHostResizes()
    {
        using IApplication app = Application.Create();
        using var screen = new SessionScreen(app);
        using var parent = new View { App = app, Width = 120, Height = 20 };
        parent.Add(screen.Sessions, screen.Content);
        parent.Layout();
        screen.ExecuteCommand("toggle-files");
        FrameView files = screen.Files;
        View terminal = screen.Terminal;
        int contentWidth = screen.Content.Viewport.Width;
        int initialFiles = files.Frame.Width;
        Assert.Equal(FilesSplitter.DefaultWidth, initialFiles);

        View border = files.Border.GetOrCreateView();
        Point start = border.ViewportToScreen(new Point(0, 5));
        Send(border, start, MouseFlags.LeftButtonPressed);
        Send(border, start with { X = start.X - 10 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
        Send(border, start with { X = start.X - 10 }, MouseFlags.LeftButtonReleased);

        int dragged = initialFiles + 10;
        Assert.Equal(dragged, files.Frame.Width);
        Assert.Equal(contentWidth - dragged, terminal.Frame.Width);
        Assert.Equal(terminal.Frame.Width, files.Frame.X);

        // Maximizing and restoring Files preserves the dragged width.
        PanelCaption caption = files.Border.GetOrCreateView().SubViews.OfType<PanelCaption>().Single();
        caption.Activate(0);
        Assert.Equal(screen.Content.Viewport.Width, files.Frame.Width);
        caption.Activate(0);
        Assert.Equal(dragged, files.Frame.Width);

        // Closing and reopening Files preserves the dragged width.
        screen.ExecuteCommand("toggle-files");
        Assert.False(files.Visible);
        screen.ExecuteCommand("toggle-files");
        Assert.Equal(dragged, files.Frame.Width);

        // Narrowing the host clamps Files; widening restores the dragged width.
        parent.Width = 70;
        parent.Layout();
        int narrowContent = screen.Content.Viewport.Width;
        Assert.Equal(FilesSplitter.ClampWidth(dragged, narrowContent), files.Frame.Width);
        parent.Width = 120;
        parent.Layout();
        Assert.Equal(dragged, files.Frame.Width);
    }

    [Fact]
    public void ThreePanelDraggingAndFilesMinimizePreserveOrder()
    {
        using IApplication app = Application.Create();
        using var screen = new SessionScreen(app);
        using var parent = new View { App = app, Width = 140, Height = 20 };
        parent.Add(screen.Sessions, screen.Content);
        parent.Layout();

        screen.ExecuteCommand("toggle-files");
        screen.ExecuteCommand("preview");
        View terminal = screen.Terminal;
        FrameView files = screen.Files;
        FrameView preview = screen.Preview;
        Assert.True(terminal.Visible);
        Assert.True(files.Visible);
        Assert.True(preview.Visible);
        Assert.Equal(terminal.Frame.Width, files.Frame.X);
        Assert.Equal(files.Frame.X + files.Frame.Width, preview.Frame.X);

        int previewBefore = preview.Frame.Width;
        int filesBefore = files.Frame.Width;

        // Dragging Files left widens Files, narrows Terminal, and leaves Preview untouched.
        View filesBorder = files.Border.GetOrCreateView();
        Point filesStart = filesBorder.ViewportToScreen(new Point(0, 5));
        Send(filesBorder, filesStart, MouseFlags.LeftButtonPressed);
        Send(filesBorder, filesStart with { X = filesStart.X - 6 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
        Send(filesBorder, filesStart with { X = filesStart.X - 6 }, MouseFlags.LeftButtonReleased);

        Assert.Equal(filesBefore + 6, files.Frame.Width);
        Assert.Equal(previewBefore, preview.Frame.Width);
        Assert.Equal(terminal.Frame.Width, files.Frame.X);
        Assert.Equal(files.Frame.X + files.Frame.Width, preview.Frame.X);

        // Dragging Preview left widens Preview and preserves Terminal -> Files -> Preview ordering.
        View previewBorder = preview.Border.GetOrCreateView();
        Point previewStart = previewBorder.ViewportToScreen(new Point(0, 5));
        Send(previewBorder, previewStart, MouseFlags.LeftButtonPressed);
        Send(previewBorder, previewStart with { X = previewStart.X - 5 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
        Send(previewBorder, previewStart with { X = previewStart.X - 5 }, MouseFlags.LeftButtonReleased);

        Assert.Equal(previewBefore + 5, preview.Frame.Width);
        Assert.Equal(terminal.Frame.Width, files.Frame.X);
        Assert.Equal(files.Frame.X + files.Frame.Width, preview.Frame.X);

        // Minimizing Files via its caption closes only Files; Terminal and Preview stay open.
        PanelCaption caption = files.Border.GetOrCreateView().SubViews.OfType<PanelCaption>().Single();
        caption.Activate(1);
        Assert.False(files.Visible);
        Assert.True(terminal.Visible);
        Assert.True(preview.Visible);
        Assert.Equal(terminal.Frame.Width, preview.Frame.X);
    }

    private static bool? Send(View view, Point position, MouseFlags flags) => view.NewMouseEvent(new Mouse
    {
        View = view,
        ScreenPosition = position,
        Position = view.ScreenToViewport(position),
        Flags = flags,
    });
}
