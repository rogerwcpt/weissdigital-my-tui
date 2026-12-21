using System.Text;
using MyTui.Terminal;

namespace MyTui.Tests;

public class PtyAttentionScannerTests
{
    [Fact]
    public void StandaloneBelTriggersBell()
    {
        var scanner = new PtyAttentionScanner();
        Assert.Equal(PtySignal.Bell, scanner.Scan("\x07"u8));
        Assert.Equal(PtySignal.Bell, scanner.Scan("hello\x07world"u8));
    }

    [Theory]
    [InlineData("plain output with no escapes\r\n")]
    [InlineData("\x1b[1;31mcolored text\x1b[0m\r\n")]
    [InlineData("\x1b]0;Window Title\x07")]
    [InlineData("\x1b]2;Window Title\x1b\\")]
    [InlineData("\x1b]8;;https://example.com\x07link\x1b]8;;\x07")]
    [InlineData("\x1b]99;i=1;Kitty notification\x1b\\")]
    [InlineData("\x1b]777;other;foo;bar\x07")]
    [InlineData("\x1b]9;\x07")]
    [InlineData("\x1b]9;\x1b\\")]
    public void NonNotificationSequencesAndOscBelTerminatorsDoNotTrigger(string input)
    {
        var scanner = new PtyAttentionScanner();
        Assert.Equal(PtySignal.None, scanner.Scan(Encoding.UTF8.GetBytes(input)));
    }

    [Theory]
    [InlineData("\x1b]777;notify;Agent;Task finished\x07", PtySignal.Osc777Notify)]
    [InlineData("\x1b]777;notify;Agent;Task finished\x1b\\", PtySignal.Osc777Notify)]
    [InlineData("\x1b]777;notify;;Done\x07", PtySignal.Osc777Notify)]
    [InlineData("\x1b]9;Build complete\x07", PtySignal.Osc9Notify)]
    [InlineData("\x1b]9;Build complete\x1b\\", PtySignal.Osc9Notify)]
    [InlineData("\x1b]9;4 tests failed\x07", PtySignal.Osc9Notify)]
    [InlineData("\x1b]9;90% done\x1b\\", PtySignal.Osc9Notify)]
    [InlineData("\x1b]9;42\x07", PtySignal.Osc9Notify)]
    [InlineData("\x1b]9;99 bottles\x07", PtySignal.Osc9Notify)]
    public void OscNotificationsTriggerWithBelOrSt(string input, PtySignal expected)
    {
        var scanner = new PtyAttentionScanner();
        Assert.Equal(expected, scanner.Scan(Encoding.UTF8.GetBytes(input)));
    }

    [Theory]
    [InlineData("\x1b]9;4;1;50\x07")]
    [InlineData("\x1b]9;4;1;50\x1b\\")]
    [InlineData("\x1b]9;4;0;0\x07")]
    [InlineData("\x1b]9;4\x07")]
    [InlineData("\x1b]9;4\x1b\\")]
    [InlineData("\x1b]9;9;/Users/dev/project\x07")]
    [InlineData("\x1b]9;9;C:\\Users\\dev\\project\x1b\\")]
    [InlineData("\x1b]9;9\x07")]
    [InlineData("\x1b]9;9\x1b\\")]
    public void ConEmuProgressAndCwdSequencesAreIgnored(string input)
    {
        var scanner = new PtyAttentionScanner();
        Assert.Equal(PtySignal.None, scanner.Scan(Encoding.UTF8.GetBytes(input)));
    }

    [Theory]
    [InlineData("prefix\x07suffix", PtySignal.Bell)]
    [InlineData("prefix\x1b]9;Needs approval\x07suffix", PtySignal.Osc9Notify)]
    [InlineData("prefix\x1b]9;Needs approval\x1b\\suffix", PtySignal.Osc9Notify)]
    [InlineData("prefix\x1b]9;4 tests failed\x1b\\suffix", PtySignal.Osc9Notify)]
    [InlineData("prefix\x1b]777;notify;Claude;Ready\x07suffix", PtySignal.Osc777Notify)]
    [InlineData("prefix\x1b]777;notify;Claude;Ready\x1b\\suffix", PtySignal.Osc777Notify)]
    [InlineData("prefix\x1b]9;4;1;80\x07suffix", PtySignal.None)]
    [InlineData("prefix\x1b]9;9;/tmp\x1b\\suffix", PtySignal.None)]
    [InlineData("prefix\x1b]2;Title\x07suffix", PtySignal.None)]
    public void SequencesSplitByteByByteAcrossChunksMatchWholeBuffer(string input, PtySignal expected)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(input);
        var scanner = new PtyAttentionScanner();
        PtySignal combined = PtySignal.None;
        for (int i = 0; i < bytes.Length; i++)
        {
            combined |= scanner.Scan(bytes.AsSpan(i, 1));
        }

        Assert.Equal(expected, combined);
    }

    [Fact]
    public void SplitStTerminatorAcrossTwoChunksFiresOnlyOnBackslash()
    {
        var scanner = new PtyAttentionScanner();
        Assert.Equal(PtySignal.None, scanner.Scan("\x1b]777;notify;Title;Body\x1b"u8));
        Assert.Equal(PtySignal.Osc777Notify, scanner.Scan("\\"u8));
        Assert.Equal(PtySignal.None, scanner.Scan("trailing"u8));
    }

    [Fact]
    public void MultipleSignalsInOneChunkAreCombined()
    {
        var scanner = new PtyAttentionScanner();
        byte[] bytes = Encoding.UTF8.GetBytes(
            "a\u0007b\u001b]9;Hello\u0007c\u001b]777;notify;T;B\u001b\\d\u001b]9;4;1;50\u0007");

        Assert.Equal(
            PtySignal.Bell | PtySignal.Osc9Notify | PtySignal.Osc777Notify,
            scanner.Scan(bytes));
    }

    [Fact]
    public void CanAndSubAbortIncompleteOscAndRecoverForNextSignal()
    {
        var scanner = new PtyAttentionScanner();
        Assert.Equal(PtySignal.None, scanner.Scan("\x1b]9;unterminated\x18"u8));
        Assert.Equal(PtySignal.Bell, scanner.Scan("\x07"u8));

        Assert.Equal(PtySignal.None, scanner.Scan("\x1b]777;notify;T;B\x1a"u8));
        Assert.Equal(PtySignal.Osc9Notify, scanner.Scan("\x1b]9;after abort\x07"u8));
    }

    [Fact]
    public void NewOscInsideIncompleteOscAbortsPreviousAndParsesNew()
    {
        var scanner = new PtyAttentionScanner();
        Assert.Equal(PtySignal.Osc9Notify, scanner.Scan("\x1b]2;half-title\x1b]9;Real alert\x07"u8));
    }

    [Fact]
    public void MultibyteUtf8Containing0x9DByteDoesNotCorruptState()
    {
        // U+029D ('ʝ') encodes to UTF-8 bytes 0xCA 0x9D; U+1041D encodes to 0xF0 0x90 0x90 0x9D.
        byte[] utf8 = Encoding.UTF8.GetBytes("box ─── ʝ \U0001041D text");
        Assert.Contains((byte)0x9D, utf8);

        var scanner = new PtyAttentionScanner();
        Assert.Equal(PtySignal.None, scanner.Scan(utf8));
        Assert.Equal(PtySignal.Bell, scanner.Scan("\x07"u8));
    }

    [Fact]
    public void ResetClearsPartialOscState()
    {
        var scanner = new PtyAttentionScanner();
        Assert.Equal(PtySignal.None, scanner.Scan("\x1b]9;partial"u8));
        scanner.Reset();
        Assert.Equal(PtySignal.Bell, scanner.Scan("\x07"u8));
    }

    [Fact]
    public void AttentionThrottleLimitsPerSessionWithinCooldownWindow()
    {
        var throttle = new AttentionThrottle(cooldownMs: 1500);
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();

        Assert.True(throttle.TryAcquire(first, 1000));
        Assert.False(throttle.TryAcquire(first, 1000));
        Assert.False(throttle.TryAcquire(first, 2499));
        Assert.True(throttle.TryAcquire(second, 1200));
        Assert.False(throttle.TryAcquire(second, 2699));
        Assert.True(throttle.TryAcquire(first, 2500));
        Assert.True(throttle.TryAcquire(second, 2700));

        throttle.Forget(first);
        Assert.True(throttle.TryAcquire(first, 2501));
    }
}
