using System.Text;
using MyTui.UI;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace MyTui.Tests;

public class WorkspaceLayoutTests
{
    [Fact]
    public void NormalLayoutShowsSessionsAndTheTabs()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, false, false, MaximizedPanel.None);

        Assert.True(layout.SessionsVisible);
        Assert.False(layout.SessionsFill);
        Assert.True(layout.ContentVisible);
        Assert.True(layout.TabsVisible);
        Assert.False(layout.PreviewVisible);
    }

    [Fact]
    public void HidingSessionsGivesTheContentTheFullWidth()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(true, false, true, MaximizedPanel.None);

        Assert.False(layout.SessionsVisible);
        Assert.True(layout.ContentVisible);
        Assert.True(layout.PreviewVisible);
        Assert.False(layout.PreviewFill);
    }

    [Fact]
    public void MaximizedContentHidesSessionsAndThePreview()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, false, true, MaximizedPanel.Content);

        Assert.False(layout.SessionsVisible);
        Assert.True(layout.ContentVisible);
        Assert.True(layout.TabsVisible);
        Assert.False(layout.PreviewVisible);
    }

    [Fact]
    public void MaximizedPreviewFillsTheContentAndHidesTheTabs()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, false, true, MaximizedPanel.Preview);

        Assert.False(layout.SessionsVisible);
        Assert.True(layout.ContentVisible);
        Assert.False(layout.TabsVisible);
        Assert.True(layout.PreviewVisible);
        Assert.True(layout.PreviewFill);
    }

    [Fact]
    public void MaximizedSessionsFillsAndHidesTheContent()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, false, true, MaximizedPanel.Sessions);

        Assert.True(layout.SessionsVisible);
        Assert.True(layout.SessionsFill);
        Assert.False(layout.ContentVisible);
        Assert.False(layout.PreviewVisible);
    }

    [Fact]
    public void HidingTheContentLeavesSessionsFullWidth()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, true, true, MaximizedPanel.None);

        Assert.True(layout.SessionsVisible);
        Assert.True(layout.SessionsFill);
        Assert.False(layout.ContentVisible);
    }
}

public class ActiveRowTests
{
    [Fact]
    public void CloseMarkSitsInTheLastColumn()
    {
        string row = SessionScreen.ActiveRow("shell · stopped", 26);

        Assert.Equal(26, row.EnumerateRunes().Count());
        Assert.EndsWith("\u00d7", row);
        Assert.StartsWith("shell · stopped", row);
    }

    [Theory]
    [InlineData("short", true)]
    [InlineData("a much longer session name", true)]
    [InlineData("short", false)]
    [InlineData("a much longer session name", false)]
    public void BusyIndicatorStaysBeforeTheCloseColumn(string label, bool active)
    {
        char glyph = Spinner.Glyph(0);
        string row = SessionScreen.SessionRow(label, 20, active, glyph);

        Assert.Equal(20, row.EnumerateRunes().Count());
        Assert.Equal(glyph, row[^3]);
        Assert.Equal(' ', row[^2]);
        Assert.Equal(active ? '×' : ' ', row[^1]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NarrowBusyRowsDoNotThrow(int width)
    {
        string row = SessionScreen.SessionRow("shell", width, active: true, busy: Spinner.Glyph(0));

        if (width >= 2)
        {
            Assert.Equal(width, row.Length);
            Assert.EndsWith("×", row);
        }
    }

    [Fact]
    public void QuietInactiveRowStaysPlain()
    {
        Assert.Equal("shell", SessionScreen.SessionRow("shell", 20, active: false));
    }

    [Fact]
    public void LongNameKeepsTheCloseMark()
    {
        string row = SessionScreen.ActiveRow(new string('n', 40), 10);

        Assert.Equal(10, row.EnumerateRunes().Count());
        Assert.EndsWith("\u00d7", row);
    }
}

public class PanelCaptionTests
{
    [Fact]
    public void IconsCallMaximizeAndHide()
    {
        var frame = new FrameView { Title = "Sessions", Width = 28, Height = 8 };
        int maximized = 0;
        int hidden = 0;
        PanelCaption caption = PanelCaption.Attach(frame, () => maximized++, () => hidden++);

        caption.Activate(0);
        caption.Activate(1);
        caption.Activate(3);

        Assert.Equal(1, maximized);
        Assert.Equal(1, hidden);
        Assert.Equal(PanelCaption.MaximizeGlyph, caption.Glyph);
        caption.Maximized = true;
        Assert.Equal(PanelCaption.RestoreGlyph, caption.Glyph);
        Assert.True(frame.Layout(new System.Drawing.Size(28, 8)));
        Assert.Equal(1, caption.Frame.X);
        Assert.Equal(0, caption.Frame.Y);
        Assert.True(caption.Frame.Width >= 2);
    }
}
