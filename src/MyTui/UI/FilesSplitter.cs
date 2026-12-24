using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.UI;

/// <summary>Drag the vertical border between Terminal and Files without changing focus.</summary>
internal sealed class FilesSplitter : IDisposable
{
    internal const int DefaultWidth = 28;
    internal const int MinimumTerminalWidth = 20;
    internal const int MinimumFilesWidth = 18;

    private readonly FrameView _files;
    private readonly View _border;
    private readonly Action<int> _resize;
    private readonly Action? _commit;
    private bool _dragging;
    private int _startColumn;
    private int _startWidth;
    private bool _active;

    internal FilesSplitter(FrameView files, Action<int> resize, Action? commit = null)
    {
        _files = files;
        _resize = resize;
        _commit = commit;
        _border = files.Border.GetOrCreateView();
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

    /// <summary>Keep both Terminal and Files usable, sharing the space when the host is very narrow.</summary>
    internal static int ClampWidth(int preferred, int available)
    {
        if (available <= 0)
        {
            return 0;
        }

        int terminal = Math.Min(MinimumTerminalWidth, (available + 1) / 2);
        int maximum = available - terminal;
        int minimum = Math.Min(MinimumFilesWidth, maximum);
        return Math.Clamp(preferred, minimum, maximum);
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
                // Dragging left widens Files; dragging right narrows it.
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
        _startWidth = _files.Frame.Width;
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
