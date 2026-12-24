namespace MyTui.UI;

internal enum MaximizedPanel
{
    None,
    Sessions,
    Content,
    Files,
    Preview,
}

/// <summary>
/// Which frames are on screen. Maximize hides the others. Hiding Sessions or all panels inside
/// the session frame leaves the remaining one full width. Inside Content, panels always appear
/// in order: Terminal(s), Files, Preview.
/// </summary>
internal readonly record struct WorkspaceLayout(
    bool SessionsVisible,
    bool SessionsFill,
    bool ContentVisible,
    bool TerminalVisible,
    bool FilesVisible,
    bool FilesFill,
    bool PreviewVisible,
    bool PreviewFill)
{
    internal static WorkspaceLayout Compute(
        bool sessionsHidden,
        bool contentHidden,
        bool terminalHidden,
        bool filesOpen,
        bool previewOpen,
        MaximizedPanel maximized)
    {
        if (maximized == MaximizedPanel.Sessions)
        {
            return new WorkspaceLayout(
                SessionsVisible: true,
                SessionsFill: true,
                ContentVisible: false,
                TerminalVisible: false,
                FilesVisible: false,
                FilesFill: false,
                PreviewVisible: false,
                PreviewFill: false);
        }

        if (maximized == MaximizedPanel.Content)
        {
            return new WorkspaceLayout(
                SessionsVisible: false,
                SessionsFill: false,
                ContentVisible: true,
                TerminalVisible: true,
                FilesVisible: false,
                FilesFill: false,
                PreviewVisible: false,
                PreviewFill: false);
        }

        if (maximized == MaximizedPanel.Files)
        {
            return new WorkspaceLayout(
                SessionsVisible: false,
                SessionsFill: false,
                ContentVisible: true,
                TerminalVisible: false,
                FilesVisible: true,
                FilesFill: true,
                PreviewVisible: false,
                PreviewFill: false);
        }

        if (maximized == MaximizedPanel.Preview)
        {
            return new WorkspaceLayout(
                SessionsVisible: false,
                SessionsFill: false,
                ContentVisible: true,
                TerminalVisible: false,
                FilesVisible: false,
                FilesFill: false,
                PreviewVisible: true,
                PreviewFill: true);
        }

        bool anyInner = !terminalHidden || filesOpen || previewOpen;
        bool contentVisible = !contentHidden && anyInner;
        bool sessionsVisible = !sessionsHidden || !contentVisible;
        bool sessionsFill = sessionsVisible && !contentVisible;

        bool terminalVisible = contentVisible && !terminalHidden;
        bool filesVisible = contentVisible && filesOpen;
        bool previewVisible = contentVisible && previewOpen;
        bool filesFill = filesVisible && !terminalVisible && !previewVisible;
        bool previewFill = previewVisible && !terminalVisible && !filesVisible;

        return new WorkspaceLayout(
            sessionsVisible,
            sessionsFill,
            contentVisible,
            terminalVisible,
            filesVisible,
            filesFill,
            previewVisible,
            previewFill);
    }
}

/// <summary>
/// Column widths for Terminal, Files, and Preview inside the Content viewport.
/// </summary>
internal readonly record struct ContentWidths(int Terminal, int Files, int Preview)
{
    internal static ContentWidths Compute(
        WorkspaceLayout layout,
        int available,
        int? preferredFilesWidth,
        int? preferredPreviewWidth)
    {
        if (available <= 0 || !layout.ContentVisible)
        {
            return new ContentWidths(0, 0, 0);
        }

        if (layout.TerminalVisible && !layout.FilesVisible && !layout.PreviewVisible)
        {
            return new ContentWidths(available, 0, 0);
        }

        if (!layout.TerminalVisible && layout.FilesVisible && !layout.PreviewVisible)
        {
            return new ContentWidths(0, available, 0);
        }

        if (!layout.TerminalVisible && !layout.FilesVisible && layout.PreviewVisible)
        {
            return new ContentWidths(0, 0, available);
        }

        if (layout.TerminalVisible && !layout.FilesVisible && layout.PreviewVisible)
        {
            int left = PreviewSplitter.TabsWidth(preferredPreviewWidth, available);
            return new ContentWidths(left, 0, available - left);
        }

        if (!layout.TerminalVisible && layout.FilesVisible && layout.PreviewVisible)
        {
            int left = PreviewSplitter.TabsWidth(preferredPreviewWidth, available);
            return new ContentWidths(0, left, available - left);
        }

        if (layout.TerminalVisible && layout.FilesVisible && !layout.PreviewVisible)
        {
            int files = FilesSplitter.ClampWidth(preferredFilesWidth ?? FilesSplitter.DefaultWidth, available);
            return new ContentWidths(Math.Max(0, available - files), files, 0);
        }

        if (!layout.TerminalVisible && !layout.FilesVisible && !layout.PreviewVisible)
        {
            return new ContentWidths(0, 0, 0);
        }

        int minTerminal = Math.Min(FilesSplitter.MinimumTerminalWidth, (available + 2) / 3);
        int minFiles = Math.Min(FilesSplitter.MinimumFilesWidth, (available - minTerminal + 1) / 2);
        int minPreview = Math.Min(PreviewSplitter.MinimumPreviewWidth, Math.Max(0, available - minTerminal - minFiles));

        int wantPreview = preferredPreviewWidth ?? PreviewSplitter.DefaultWidth(available);
        int maxPreview = Math.Max(minPreview, available - minTerminal - minFiles);
        int previewWidth = Math.Clamp(wantPreview, minPreview, maxPreview);

        int wantFiles = preferredFilesWidth ?? FilesSplitter.DefaultWidth;
        int maxFiles = Math.Max(minFiles, available - minTerminal - previewWidth);
        int filesWidth = Math.Clamp(wantFiles, minFiles, maxFiles);

        int terminalWidth = Math.Max(0, available - filesWidth - previewWidth);
        return new ContentWidths(terminalWidth, filesWidth, previewWidth);
    }
}
