namespace MyTui.UI;

/// <summary>
/// Static one-cell busy indicator placed before the close column in the Sessions list.
/// </summary>
internal static class Spinner
{
    /// <summary>Ringed dot (fisheye), visually distinct from the solid unseen-output dot (●).</summary>
    internal const char BusyGlyph = '◉';

    internal static string Mark(string text, bool busy) =>
        busy ? text + " " + BusyGlyph : text;
}
