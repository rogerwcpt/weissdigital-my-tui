using System.Text;
using MyTui.UI;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace MyTui.Tests;

public class WorkspaceLayoutTests
{
    [Fact]
    public void NormalLayoutShowsSessionsAndTerminalWithFilesAndPreviewClosed()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, false, false, false, false, MaximizedPanel.None);

        Assert.True(layout.SessionsVisible);
        Assert.False(layout.SessionsFill);
        Assert.True(layout.ContentVisible);
        Assert.True(layout.TerminalVisible);
        Assert.False(layout.FilesVisible);
        Assert.False(layout.FilesFill);
        Assert.False(layout.PreviewVisible);
        Assert.False(layout.PreviewFill);
    }

    [Fact]
    public void HidingSessionsGivesTheContentTheFullWidth()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(true, false, false, true, true, MaximizedPanel.None);

        Assert.False(layout.SessionsVisible);
        Assert.True(layout.ContentVisible);
        Assert.True(layout.TerminalVisible);
        Assert.True(layout.FilesVisible);
        Assert.False(layout.FilesFill);
        Assert.True(layout.PreviewVisible);
        Assert.False(layout.PreviewFill);
    }

    [Fact]
    public void MaximizedContentHidesSessionsFilesAndPreview()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, false, false, true, true, MaximizedPanel.Content);

        Assert.False(layout.SessionsVisible);
        Assert.True(layout.ContentVisible);
        Assert.True(layout.TerminalVisible);
        Assert.False(layout.FilesVisible);
        Assert.False(layout.PreviewVisible);
    }

    [Fact]
    public void MaximizedFilesFillsTheContentAndHidesSessionsTerminalAndPreview()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, false, false, true, true, MaximizedPanel.Files);

        Assert.False(layout.SessionsVisible);
        Assert.True(layout.ContentVisible);
        Assert.False(layout.TerminalVisible);
        Assert.True(layout.FilesVisible);
        Assert.True(layout.FilesFill);
        Assert.False(layout.PreviewVisible);
        Assert.False(layout.PreviewFill);
    }

    [Fact]
    public void MaximizedPreviewFillsTheContentAndHidesTerminalAndFiles()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, false, false, true, true, MaximizedPanel.Preview);

        Assert.False(layout.SessionsVisible);
        Assert.True(layout.ContentVisible);
        Assert.False(layout.TerminalVisible);
        Assert.False(layout.FilesVisible);
        Assert.True(layout.PreviewVisible);
        Assert.True(layout.PreviewFill);
    }

    [Fact]
    public void MaximizedSessionsFillsAndHidesTheContent()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, false, false, true, true, MaximizedPanel.Sessions);

        Assert.True(layout.SessionsVisible);
        Assert.True(layout.SessionsFill);
        Assert.False(layout.ContentVisible);
        Assert.False(layout.TerminalVisible);
        Assert.False(layout.FilesVisible);
        Assert.False(layout.PreviewVisible);
    }

    [Fact]
    public void HidingTheContentLeavesSessionsFullWidth()
    {
        WorkspaceLayout layout = WorkspaceLayout.Compute(false, true, false, true, true, MaximizedPanel.None);

        Assert.True(layout.SessionsVisible);
        Assert.True(layout.SessionsFill);
        Assert.False(layout.ContentVisible);
    }

    [Fact]
    public void HidingTerminalLeavesFilesOrPreviewFillingContentOrRevealsSessionsWhenAllClosed()
    {
        WorkspaceLayout filesOnly = WorkspaceLayout.Compute(false, false, true, true, false, MaximizedPanel.None);
        Assert.True(filesOnly.ContentVisible);
        Assert.False(filesOnly.TerminalVisible);
        Assert.True(filesOnly.FilesVisible);
        Assert.True(filesOnly.FilesFill);
        Assert.False(filesOnly.PreviewVisible);

        WorkspaceLayout filesAndPreview = WorkspaceLayout.Compute(false, false, true, true, true, MaximizedPanel.None);
        Assert.True(filesAndPreview.ContentVisible);
        Assert.False(filesAndPreview.TerminalVisible);
        Assert.True(filesAndPreview.FilesVisible);
        Assert.False(filesAndPreview.FilesFill);
        Assert.True(filesAndPreview.PreviewVisible);
        Assert.False(filesAndPreview.PreviewFill);

        WorkspaceLayout noneOpen = WorkspaceLayout.Compute(true, false, true, false, false, MaximizedPanel.None);
        Assert.True(noneOpen.SessionsVisible);
        Assert.True(noneOpen.SessionsFill);
        Assert.False(noneOpen.ContentVisible);
    }

    [Theory]
    [InlineData(100, null, null, 32, 28, 40)]
    [InlineData(120, 30, 36, 54, 30, 36)]
    [InlineData(72, null, null, 20, 23, 29)]
    [InlineData(30, null, null, 10, 10, 10)]
    public void ContentWidthsDivideTerminalFilesAndPreviewWithoutGaps(
        int available, int? filesPref, int? previewPref,
        int expectedTerminal, int expectedFiles, int expectedPreview)
    {
        WorkspaceLayout allThree = WorkspaceLayout.Compute(false, false, false, true, true, MaximizedPanel.None);
        ContentWidths widths = ContentWidths.Compute(allThree, available, filesPref, previewPref);

        Assert.Equal(expectedTerminal, widths.Terminal);
        Assert.Equal(expectedFiles, widths.Files);
        Assert.Equal(expectedPreview, widths.Preview);
        Assert.Equal(available, widths.Terminal + widths.Files + widths.Preview);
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
