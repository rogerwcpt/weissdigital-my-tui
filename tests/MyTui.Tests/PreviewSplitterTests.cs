using System.Drawing;
using MyTui.UI;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.Tests;

public class PreviewSplitterTests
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
        Assert.Equal(expected, PreviewSplitter.ClampWidth(preferred, available));
    }

    [Theory]
    [InlineData(null, 100, 60)]
    [InlineData(null, 70, 42)]
    [InlineData(null, 0, 0)]
    [InlineData(30, 100, 70)]
    [InlineData(90, 100, 20)]
    [InlineData(5, 100, 82)]
    public void TabsWidthLeavesSpaceForPreview(int? preferredPreview, int available, int expectedTabs)
    {
        Assert.Equal(expectedTabs, PreviewSplitter.TabsWidth(preferredPreview, available));
    }

    [Fact]
    public void LeftBorderDragsAndReleaseStopsResizing()
    {
        using IApplication app = Application.Create();
        using var parent = new View { App = app, Width = 100, Height = 20 };
        var tabs = new View { Width = 60, Height = Dim.Fill() };
        var preview = new FrameView { X = Pos.Right(tabs), Width = Dim.Fill(), Height = Dim.Fill() };
        parent.Add(tabs, preview);
        parent.Layout();
        int width = 40;
        using var splitter = new PreviewSplitter(preview, value =>
        {
            width = value;
            tabs.Width = 100 - value;
            parent.Layout();
        }) { Active = true };
        View border = preview.Border.GetOrCreateView();
        Point start = border.ViewportToScreen(new Point(0, 5));

        Assert.True(Send(border, start, MouseFlags.LeftButtonPressed));
        Assert.True(app.Mouse.IsGrabbed(border));
        // Dragging left widens Preview; dragging right narrows it.
        Assert.True(Send(border, start with { X = start.X - 10 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport));
        Assert.Equal(50, width);
        Assert.True(Send(border, start with { X = start.X + 8 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport));
        Assert.Equal(32, width);
        Assert.True(Send(border, start with { X = start.X + 8 }, MouseFlags.LeftButtonReleased));
        Assert.False(app.Mouse.IsGrabbed());
        Send(border, start with { X = start.X - 20 }, MouseFlags.PositionReport);
        Assert.Equal(32, width);
    }

    [Fact]
    public void CaptionsRightEdgeAndInteriorDoNotStartADrag()
    {
        using var preview = new FrameView { Width = 40, Height = 20 };
        preview.Layout();
        int calls = 0;
        using var splitter = new PreviewSplitter(preview, _ => calls++) { Active = true };
        View border = preview.Border.GetOrCreateView();
        foreach (Point position in new[] { new Point(0, 0), new Point(0, 19), new Point(39, 5), new Point(10, 5) })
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
        using var preview = new FrameView { Width = 40, Height = 20 };
        preview.Layout();
        int commits = 0;
        using var splitter = new PreviewSplitter(preview, _ => { }, () => commits++) { Active = true };
        View border = preview.Border.GetOrCreateView();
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
    public void DeactivatingCancelsAnInProgressDrag()
    {
        using var preview = new FrameView { Width = 40, Height = 20 };
        preview.Layout();
        int calls = 0;
        using var splitter = new PreviewSplitter(preview, _ => calls++) { Active = true };
        View border = preview.Border.GetOrCreateView();
        Point start = border.ViewportToScreen(new Point(0, 5));
        Send(border, start, MouseFlags.LeftButtonPressed);
        splitter.Active = false;
        splitter.Active = true;
        Send(border, start with { X = start.X - 5 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void SessionScreenKeepsDraggedPreviewWidthAcrossLayoutsAndHostResizes()
    {
        using IApplication app = Application.Create();
        using var screen = new SessionScreen(app);
        using var parent = new View { App = app, Width = 120, Height = 20 };
        parent.Add(screen.Sessions, screen.Content);
        parent.Layout();
        screen.ExecuteCommand("preview");
        FrameView preview = screen.Content.SubViews.OfType<FrameView>().Single();
        Tabs tabs = screen.Content.SubViews.OfType<Tabs>().Single();
        int contentWidth = screen.Content.Viewport.Width;
        int initialPreview = preview.Frame.Width;

        View border = preview.Border.GetOrCreateView();
        Point start = border.ViewportToScreen(new Point(0, 5));
        Send(border, start, MouseFlags.LeftButtonPressed);
        Send(border, start with { X = start.X - 10 }, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport);
        Send(border, start with { X = start.X - 10 }, MouseFlags.LeftButtonReleased);

        int dragged = initialPreview + 10;
        Assert.Equal(dragged, preview.Frame.Width);
        Assert.Equal(contentWidth - dragged, tabs.Frame.Width);

        // Maximizing and restoring Preview preserves the dragged width.
        PanelCaption caption = preview.Border.GetOrCreateView().SubViews.OfType<PanelCaption>().Single();
        caption.Activate(0);
        Assert.Equal(screen.Content.Viewport.Width, preview.Frame.Width);
        caption.Activate(0);
        Assert.Equal(dragged, preview.Frame.Width);

        // Closing and reopening Preview preserves the dragged width.
        screen.ExecuteCommand("preview");
        Assert.False(preview.Visible);
        screen.ExecuteCommand("preview");
        Assert.Equal(dragged, preview.Frame.Width);

        // Narrowing the host clamps Preview; widening restores the dragged width.
        parent.Width = 70;
        parent.Layout();
        int narrowContent = screen.Content.Viewport.Width;
        Assert.Equal(PreviewSplitter.ClampWidth(dragged, narrowContent), preview.Frame.Width);
        parent.Width = 120;
        parent.Layout();
        Assert.Equal(dragged, preview.Frame.Width);
    }

    private static bool? Send(View view, Point position, MouseFlags flags) => view.NewMouseEvent(new Mouse
    {
        View = view,
        ScreenPosition = position,
        Position = view.ScreenToViewport(position),
        Flags = flags,
    });
}
