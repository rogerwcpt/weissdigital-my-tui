using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.UI;

/// <summary>Drag the vertical border between the main tabs and Preview without changing focus.</summary>
internal sealed class PreviewSplitter : IDisposable
{
    internal const int DefaultPercent = 40;
    internal const int MinimumTabsWidth = 20;
    internal const int MinimumPreviewWidth = 18;

    private readonly FrameView _preview;
    private readonly View _border;
    private readonly Action<int> _resize;
    private readonly Action? _commit;
    private bool _dragging;
    private int _startColumn;
    private int _startWidth;
    private bool _active;

    internal PreviewSplitter(FrameView preview, Action<int> resize, Action? commit = null)
    {
        _preview = preview;
        _resize = resize;
        _commit = commit;
        _border = preview.Border.GetOrCreateView();
        _border.MousePositionTracking = true;
        _border.MouseEvent += OnMouseEvent;
    }

    internal bool Active
    {
        get => _active;
        set
        {
            _active = value;
            if (!value)
            {
                EndDrag();
            }
        }
    }

    /// <summary>Default preview width (40% of the content viewport), clamped to keep both panes usable.</summary>
    internal static int DefaultWidth(int available) =>
        available <= 0 ? 0 : ClampWidth(available - (available * (100 - DefaultPercent) / 100), available);

    /// <summary>Keep both the tabs and Preview usable, sharing the space when the host is very narrow.</summary>
    internal static int ClampWidth(int preferred, int available)
    {
        if (available <= 0)
        {
            return 0;
        }

        int tabs = Math.Min(MinimumTabsWidth, (available + 1) / 2);
        int maximum = available - tabs;
        int minimum = Math.Min(MinimumPreviewWidth, maximum);
        return Math.Clamp(preferred, minimum, maximum);
    }

    /// <summary>Tabs width left beside the preview panel, using the saved width or the 40% default.</summary>
    internal static int TabsWidth(int? preferredPreviewWidth, int available)
    {
        if (available <= 0)
        {
            return 0;
        }

        int preview = preferredPreviewWidth is int width
            ? ClampWidth(width, available)
            : DefaultWidth(available);
        return Math.Max(0, available - preview);
    }

    private void OnMouseEvent(object? sender, Mouse mouse)
    {
        if (sender != _border || !Active)
        {
            return;
        }

        MouseFlags flags = mouse.Flags;
        if (_dragging)
        {
            if (flags.HasFlag(MouseFlags.PositionReport) || flags.HasFlag(MouseFlags.LeftButtonReleased))
            {
                // Dragging left widens Preview; dragging right narrows it.
                _resize(_startWidth - (mouse.ScreenPosition.X - _startColumn));
            }

            if (flags.HasFlag(MouseFlags.LeftButtonReleased))
            {
                EndDrag();
            }

            mouse.Handled = true;
            return;
        }

        if (!flags.HasFlag(MouseFlags.LeftButtonPressed))
        {
            return;
        }

        var position = _border.ScreenToViewport(mouse.ScreenPosition);
        // Leave the caption row and bottom corner alone.
        if (position.X != 0 || position.Y < 1 || position.Y >= _border.Viewport.Height - 1)
        {
            return;
        }

        _startColumn = mouse.ScreenPosition.X;
        _startWidth = _preview.Frame.Width;
        _dragging = true;
        _border.App?.Mouse.GrabMouse(_border);
        mouse.Handled = true;
    }

    private void EndDrag()
    {
        bool dragged = _dragging;
        if (_dragging && _border.App is { } app && app.Mouse.IsGrabbed(_border))
        {
            app.Mouse.UngrabMouse();
        }

        _dragging = false;
        if (dragged)
        {
            _commit?.Invoke();
        }
    }

    public void Dispose()
    {
        EndDrag();
        _border.MouseEvent -= OnMouseEvent;
    }
}
