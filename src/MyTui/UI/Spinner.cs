namespace MyTui.UI;

/// <summary>
/// One-cell braille spinner before the close column in the Sessions list.
/// Frames advance on wall time, so the spin stays calm regardless of the loop rate.
/// </summary>
internal static class Spinner
{
    /// <summary>Ten single-column braille frames, visually distinct from the solid unseen-output dot (●).</summary>
    internal const string Frames = "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏";

    internal const long FrameMilliseconds = 120;

    internal static char Glyph(long now)
    {
        long frame = now < 0 ? 0 : now / FrameMilliseconds;
        return Frames[(int)(frame % Frames.Length)];
    }

    internal static string Mark(string text, bool busy, long now) =>
        busy ? text + " " + Glyph(now) : text;
}
