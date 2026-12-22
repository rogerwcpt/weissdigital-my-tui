using System.Text;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.UI;

/// <summary>
/// Column math for side-by-side terminal panes separated by 1-column draggable dividers.
/// </summary>
internal static class TerminalSplitter
{
    internal const int MinimumPaneWidth = 12;

    /// <summary>Whether there is room to add one more side-by-side pane.</summary>
    internal static bool CanSplit(int currentPaneCount, int availableWidth)
    {
        if (currentPaneCount < 1)
        {
            return false;
        }

        int nextCount = currentPaneCount + 1;
        int dividers = nextCount - 1;
        return availableWidth >= (nextCount * MinimumPaneWidth) + dividers;
    }

    /// <summary>
    /// Computes exact integer pane widths that sum to <c>totalWidth - (n - 1)</c> while honoring
    /// <see cref="MinimumPaneWidth"/> (or an even share when the host is very narrow).
    /// </summary>
    internal static int[] ComputeWidths(IReadOnlyList<double> weights, int totalWidth)
    {
        int count = weights.Count;
        if (count == 0)
        {
            return [];
        }

        if (count == 1)
        {
            return [Math.Max(0, totalWidth)];
        }

        int dividers = count - 1;
        int space = Math.Max(0, totalWidth - dividers);
        if (space == 0)
        {
            return new int[count];
        }

        int minWidth = Math.Min(MinimumPaneWidth, space / count);
        var clamped = new double[count];
        var fixedPane = new bool[count];
        double remainingSpace = space;

        // Normalize positive weights locally so callers do not need exact sums.
        var normalized = new double[count];
        double weightSum = 0;
        for (int i = 0; i < count; i++)
        {
            double w = weights[i] > 0 && !double.IsNaN(weights[i]) && !double.IsInfinity(weights[i]) ? weights[i] : 1.0;
            normalized[i] = w;
            weightSum += w;
        }

        for (int i = 0; i < count; i++)
        {
            normalized[i] = weightSum > 0 ? normalized[i] / weightSum : 1.0 / count;
        }

        // Water-filling clamp so panes below minimum stay at minWidth and the rest share remaining space.
        for (int pass = 0; pass < count; pass++)
        {
            double freeWeight = 0;
            for (int i = 0; i < count; i++)
            {
                if (!fixedPane[i])
                {
                    freeWeight += normalized[i];
                }
            }

            bool newlyFixed = false;
            for (int i = 0; i < count; i++)
            {
                if (fixedPane[i])
                {
                    continue;
                }

                double target = freeWeight > 0
                    ? remainingSpace * (normalized[i] / freeWeight)
                    : remainingSpace / count;
                if (target < minWidth)
                {
                    clamped[i] = minWidth;
                    fixedPane[i] = true;
                    remainingSpace -= minWidth;
                    newlyFixed = true;
                }
                else
                {
                    clamped[i] = target;
                }
            }

            if (!newlyFixed)
            {
                break;
            }
        }

        var widths = new int[count];
        var remainders = new (double Fraction, int Index)[count];
        int allocated = 0;
        for (int i = 0; i < count; i++)
        {
            int floored = Math.Max(minWidth, (int)Math.Floor(clamped[i]));
            widths[i] = floored;
            allocated += floored;
            remainders[i] = (clamped[i] - floored, i);
        }

        int leftover = space - allocated;
        if (leftover > 0)
        {
            Array.Sort(remainders, (a, b) =>
            {
                int cmp = b.Fraction.CompareTo(a.Fraction);
                return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
            });
            for (int i = 0; i < leftover; i++)
            {
                widths[remainders[i % count].Index]++;
            }
        }
        else if (leftover < 0)
        {
            for (int i = count - 1; i >= 0 && leftover < 0; i--)
            {
                int take = Math.Min(-leftover, Math.Max(0, widths[i] - minWidth));
                widths[i] -= take;
                leftover += take;
            }
        }

        return widths;
    }

    /// <summary>
    /// Computes updated weights for two adjacent panes after dragging their divider by <paramref name="deltaColumns"/>.
    /// </summary>
    internal static (double LeftWeight, double RightWeight) DragWeights(
        int leftStartWidth,
        int rightStartWidth,
        double pairWeight,
        int deltaColumns)
    {
        int pairWidth = leftStartWidth + rightStartWidth;
        if (pairWidth <= 0 || pairWeight <= 0)
        {
            return (0.5, 0.5);
        }

        int minWidth = Math.Min(MinimumPaneWidth, pairWidth / 2);
        int newLeft = Math.Clamp(leftStartWidth + deltaColumns, minWidth, pairWidth - minWidth);
        double leftWeight = pairWeight * ((double)newLeft / pairWidth);
        double rightWeight = Math.Max(0.001, pairWeight - leftWeight);
        return (Math.Max(0.001, leftWeight), rightWeight);
    }
}

/// <summary>
/// Draggable 1-column vertical divider between two adjacent split terminal panes.
/// </summary>
internal sealed class TerminalDivider : View
{
    private const char IdleGlyph = '\u2502';
    private const char DragGlyph = '\u2503';

    private readonly Func<int, (int LeftWidth, int RightWidth, double PairWeight)> _start;
    private readonly Action<int, int, int, double, int> _drag;
    private bool _dragging;
    private int _startColumn;
    private int _startLeftWidth;
    private int _startRightWidth;
    private double _startPairWeight;

    internal TerminalDivider(
        int dividerIndex,
        Func<int, (int LeftWidth, int RightWidth, double PairWeight)> start,
        Action<int, int, int, double, int> drag)
    {
        DividerIndex = dividerIndex;
        _start = start;
        _drag = drag;
        CanFocus = false;
        MousePositionTracking = true;
        Y = 0;
        Width = 1;
        Height = Dim.Fill();
    }

    internal int DividerIndex { get; set; }

    internal bool IsDragging => _dragging;

    protected override bool OnDrawingContent(DrawContext? context)
    {
        int height = Viewport.Height;
        if (height < 1 || Viewport.Width < 1)
        {
            return true;
        }

        SetAttribute(GetAttributeForRole(_dragging ? VisualRole.Highlight : VisualRole.Normal));
        var rune = new Rune(_dragging ? DragGlyph : IdleGlyph);
        for (int row = 0; row < height; row++)
        {
            AddRune(0, row, rune);
        }

        return true;
    }

    protected override bool OnMouseEvent(Mouse mouse)
    {
        MouseFlags flags = mouse.Flags;
        if (_dragging)
        {
            if (flags.HasFlag(MouseFlags.PositionReport) || flags.HasFlag(MouseFlags.LeftButtonReleased))
            {
                int delta = mouse.ScreenPosition.X - _startColumn;
                _drag(DividerIndex, _startLeftWidth, _startRightWidth, _startPairWeight, delta);
            }

            if (flags.HasFlag(MouseFlags.LeftButtonReleased))
            {
                EndDrag();
            }

            return true;
        }

        if (!flags.HasFlag(MouseFlags.LeftButtonPressed))
        {
            return false;
        }

        (_startLeftWidth, _startRightWidth, _startPairWeight) = _start(DividerIndex);
        _startColumn = mouse.ScreenPosition.X;
        _dragging = true;
        App?.Mouse.GrabMouse(this);
        SetNeedsDraw();
        return true;
    }

    internal void CancelDrag() => EndDrag();

    private void EndDrag()
    {
        if (!_dragging)
        {
            return;
        }

        if (App is { } app && app.Mouse.IsGrabbed(this))
        {
            app.Mouse.UngrabMouse();
        }

        _dragging = false;
        SetNeedsDraw();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            EndDrag();
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// Slim 1-row header shown above each split terminal pane, displaying focus state and a close button.
/// </summary>
internal sealed class TerminalPaneHeader : View
{
    internal const char CloseGlyph = '\u00D7';
    internal const char ActiveGlyph = '\u25CF';

    private readonly Action<int> _focus;
    private readonly Action<int> _close;
    private string _label = "";
    private bool _active;

    internal TerminalPaneHeader(int paneIndex, Action<int> focus, Action<int> close)
    {
        PaneIndex = paneIndex;
        _focus = focus;
        _close = close;
        CanFocus = false;
        Y = 0;
        Height = 1;
    }

    internal int PaneIndex { get; set; }

    internal string Label
    {
        get => _label;
        set
        {
            if (_label == value)
            {
                return;
            }

            _label = value;
            SetNeedsDraw();
        }
    }

    internal bool Active
    {
        get => _active;
        set
        {
            if (_active == value)
            {
                return;
            }

            _active = value;
            SetNeedsDraw();
        }
    }

    internal static string Format(string label, int width, bool active)
    {
        if (width <= 0)
        {
            return "";
        }

        if (width == 1)
        {
            return CloseGlyph.ToString();
        }

        if (width == 2)
        {
            return " " + CloseGlyph;
        }

        string prefix = active ? "\u2500 " + ActiveGlyph + " " : "\u2500   ";
        string suffix = " " + CloseGlyph;
        int room = width - prefix.Length - suffix.Length;
        if (room <= 0)
        {
            return (active ? ActiveGlyph.ToString() : " ").PadRight(width - 1) + CloseGlyph;
        }

        var runes = label.EnumerateRunes().Take(room).ToList();
        int remaining = room - runes.Count;
        string fill = remaining switch
        {
            <= 0 => "",
            1 => " ",
            _ => " " + new string('\u2500', remaining - 1),
        };
        return prefix + string.Concat(runes) + fill + suffix;
    }

    internal void ActivateClose() => _close(PaneIndex);

    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        if (width < 1)
        {
            return true;
        }

        SetAttribute(GetAttributeForRole(_active ? VisualRole.Normal : VisualRole.Disabled));
        string line = Format(_label, width, _active);
        int column = 0;
        foreach (Rune rune in line.EnumerateRunes())
        {
            if (column >= width)
            {
                break;
            }

            AddRune(column, 0, rune);
            column++;
        }

        return true;
    }

    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (mouse.Position is not { } position || !mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            return false;
        }

        if (Viewport.Width >= 1 && (int)position.X >= Viewport.Width - 1)
        {
            _close(PaneIndex);
            return true;
        }

        _focus(PaneIndex);
        return true;
    }
}

/// <summary>
/// Split ([◫]) and close ([×]) icons on the top-right border of the Content frame.
/// The close icon is only shown when more than one terminal pane is open, so the last terminal cannot be closed.
/// </summary>
internal sealed class TerminalSplitControls : View
{
    internal const char SplitGlyph = '\u25EB';
    internal const char CloseGlyph = '\u00D7';

    private readonly Action _split;
    private readonly Action _close;
    private bool _canClose;

    private TerminalSplitControls(Action split, Action close)
    {
        _split = split;
        _close = close;
        CanFocus = false;
        Y = 0;
        Height = 1;
        UpdateGeometry();
    }

    internal static TerminalSplitControls Attach(FrameView frame, Action split, Action close)
    {
        var controls = new TerminalSplitControls(split, close);
        frame.Border.GetOrCreateView().Add(controls);
        return controls;
    }

    internal bool CanClose
    {
        get => _canClose;
        set
        {
            if (_canClose == value)
            {
                return;
            }

            _canClose = value;
            UpdateGeometry();
            SuperView?.SetNeedsLayout();
            SuperView?.SetNeedsDraw();
            SetNeedsDraw();
        }
    }

    internal void Activate(int column)
    {
        if (column is >= 0 and <= 2)
        {
            _split();
        }
        else if (_canClose && column is >= 3 and <= 5)
        {
            _close();
        }
    }

    internal void ActivateSplit() => _split();

    internal void ActivateClose()
    {
        if (_canClose)
        {
            _close();
        }
    }

    private void UpdateGeometry()
    {
        int width = _canClose ? 6 : 3;
        Width = width;
        X = Pos.AnchorEnd(width + 1);
    }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        if (width < 3)
        {
            return true;
        }

        SetAttribute(GetAttributeForRole(VisualRole.Normal));
        AddRune(0, 0, new Rune('['));
        AddRune(1, 0, new Rune(SplitGlyph));
        AddRune(2, 0, new Rune(']'));
        if (_canClose && width >= 6)
        {
            AddRune(3, 0, new Rune('['));
            AddRune(4, 0, new Rune(CloseGlyph));
            AddRune(5, 0, new Rune(']'));
        }

        return true;
    }

    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (mouse.Position is not { } position || !mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            return false;
        }

        int column = (int)position.X;
        if (column is >= 0 and <= 2)
        {
            _split();
            return true;
        }

        if (_canClose && column is >= 3 and <= 5)
        {
            _close();
            return true;
        }

        return false;
    }
}
