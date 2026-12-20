using MyTui.UI;

namespace MyTui.Tests;

public class SpinnerTests
{
    [Fact]
    public void QuietTextStaysPlain()
    {
        Assert.Equal("notes", Spinner.Mark("notes", busy: false));
    }

    [Fact]
    public void BusyTextUsesStaticRingedDot()
    {
        Assert.Equal("notes ◉", Spinner.Mark("notes", busy: true));
    }

    [Fact]
    public void BusyGlyphIsDistinctFromUnseenOutputDot()
    {
        string unseen = SessionScreen.ActivityLabel("notes", unseen: true, bell: false);

        Assert.DoesNotContain(Spinner.BusyGlyph, unseen);
    }

    [Fact]
    public void SearchStillMatchesTheName()
    {
        string row = SessionScreen.Numbered(Spinner.Mark("notes", busy: true), 0);

        Assert.StartsWith("notes", SessionScreen.SearchText(row));
    }
}
