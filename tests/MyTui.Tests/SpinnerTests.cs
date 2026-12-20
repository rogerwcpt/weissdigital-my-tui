using MyTui.UI;

namespace MyTui.Tests;

public class SpinnerTests
{
    [Fact]
    public void QuietTextStaysPlain()
    {
        Assert.Equal("notes", Spinner.Mark("notes", busy: false, now: 0));
        Assert.Equal("notes", Spinner.Mark("notes", busy: false, now: Spinner.FrameMilliseconds));
    }

    [Fact]
    public void BusyTextCyclesThroughBrailleFrames()
    {
        for (int i = 0; i < Spinner.Frames.Length; i++)
        {
            long now = i * Spinner.FrameMilliseconds;
            Assert.Equal($"notes {Spinner.Frames[i]}", Spinner.Mark("notes", busy: true, now));
        }

        Assert.Equal($"notes {Spinner.Frames[0]}", Spinner.Mark("notes", busy: true, Spinner.Frames.Length * Spinner.FrameMilliseconds));
    }

    [Fact]
    public void GlyphHoldsForTheWholeFrame()
    {
        Assert.Equal('⠋', Spinner.Glyph(Spinner.FrameMilliseconds - 1));
        Assert.Equal('⠙', Spinner.Glyph(Spinner.FrameMilliseconds));
        Assert.Equal('⠙', Spinner.Glyph((2 * Spinner.FrameMilliseconds) - 1));
        Assert.Equal('⠹', Spinner.Glyph(2 * Spinner.FrameMilliseconds));
    }

    [Fact]
    public void NegativeTimeUsesTheFirstFrame()
    {
        Assert.Equal(Spinner.Frames[0], Spinner.Glyph(-1));
    }

    [Fact]
    public void AllFramesKeepTheSameLengthAndStayDistinctFromUnseenOutputDot()
    {
        string unseen = SessionScreen.ActivityLabel("notes", unseen: true, bell: false);
        int length = Spinner.Mark("notes", busy: true, now: 0).Length;
        for (int i = 0; i < Spinner.Frames.Length; i++)
        {
            char glyph = Spinner.Glyph(i * Spinner.FrameMilliseconds);
            Assert.Equal(length, Spinner.Mark("notes", busy: true, i * Spinner.FrameMilliseconds).Length);
            Assert.DoesNotContain(glyph, unseen);
        }
    }

    [Fact]
    public void SearchStillMatchesTheName()
    {
        string row = SessionScreen.Numbered(Spinner.Mark("notes", busy: true, now: 0), 0);

        Assert.StartsWith("notes", SessionScreen.SearchText(row));
    }
}
