using System.Collections.ObjectModel;
using System.Text;
using MyTui.Persistence;
using MyTui.Sessions;
using MyTui.Terminal;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using TuiAttribute = Terminal.Gui.Drawing.Attribute;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.UI;

/// <summary>
/// Session list, Terminal pane(s), dedicated Files panel, and a preview panel on the right.
/// Inside Content, panels always appear in order: Terminal(s), Files, Preview.
/// Other processes keep their PTY.
/// </summary>
internal sealed class SessionScreen : IDisposable
{
    private readonly IApplication _app;
    private readonly ObservableCollection<string> _labels = [];
    private readonly SessionList _list;
    private readonly CellGridView _grid;
    private readonly List<CellGridView> _paneGrids = [];
    private readonly List<TerminalPaneHeader> _paneHeaders = [];
    private readonly List<TerminalDivider> _paneDividers = [];
    private readonly TerminalSplitControls _splitControls;
    private readonly FileTree _tree;
    private readonly Label _filesNote;
    private readonly View _terminal;
    private readonly FrameView _files;
    private readonly FrameView _preview;
    private readonly PanelCaption _sessionsCaption;
    private readonly PanelCaption _contentCaption;
    private readonly PanelCaption _filesCaption;
    private readonly PanelCaption _previewCaption;
    private readonly SessionSplitter _sessionSplitter;
    private int _sessionsWidth = SessionSplitter.DefaultWidth;
    private readonly FilesSplitter _filesSplitter;
    private int? _filesWidth;
    private readonly PreviewSplitter _previewSplitter;
    private int? _previewWidth;
    private readonly PreviewMarkdown _markdown;
    private readonly PreviewTextView _text;
    private readonly Label _note;
    private readonly Label _copyToast;
    private readonly Label _hint;
    private readonly Label _resumePrompt;
    private bool _resumePromptShown;
    private readonly Label _commands;
    private readonly FramePacer _pacer = new();
    private long _fastUntil;
    private readonly HashSet<Session> _unseen = [];
    private readonly AttentionThrottle _bellThrottle = new();
    private readonly Action? _forwardBell;
    private readonly Dictionary<Session, long> _quietUntil = [];
    private SessionManager? _manager;
    private string _root = "";
    private object? _timeout;
    private int _blinkPhase = -1;
    private bool _filesOpen;
    private bool _previewOpen;
    private bool _sessionsHidden;
    private bool _contentHidden;
    private bool _terminalHidden;
    private MaximizedPanel _maximized;
    private bool _updating;
    private bool _layingOutPanes;
    private bool _modal;
    private bool _disposed;
    private Window? _window;
    private string _statusNote = "";
    private long _statusUntil;
    private ScriptRun? _shownScript;
    private int _scriptVersion;
    private FileInfo? _previewFile;
    private (DateTime Written, DateTime Created, long Length)? _previewVersion;
    private long _nextPreviewCheck;

    /// <summary>Selected session row, with a close mark in the last column.</summary>
    internal static string ActiveRow(string label, int width) => SessionRow(label, width, active: true);

    /// <summary>Keep the busy indicator aligned just before the reserved close column.</summary>
    internal static string SessionRow(string label, int width, bool active, char? busy = null)
    {
        if (width < 2 || (!active && busy is null))
        {
            return label;
        }

        string suffix = active ? "\u00d7" : " ";
        if (busy is { } glyph && width >= 3)
        {
            suffix = glyph + " " + suffix;
        }

        var runes = label.EnumerateRunes().Take(width - suffix.Length).ToList();
        int spaces = width - suffix.Length - runes.Count;
        return string.Concat(runes) + new string(' ', spaces) + suffix;
    }

    /// <summary>Session list text, with a 1-based number in front of the name.</summary>
    internal static string Numbered(string label, int index) =>
        (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "  " + label;

    /// <summary>The session name after its list number, so type-ahead can match the name.</summary>
    internal static string SearchText(string label)
    {
        int i = 0;
        while (i < label.Length && label[i] is >= '0' and <= '9')
        {
            i++;
        }

        if (i == 0 || i >= label.Length || label[i] != ' ')
        {
            return label;
        }

        while (i < label.Length && label[i] == ' ')
        {
            i++;
        }

        return label[i..];
    }

    internal static string ActivityLabel(string label, bool unseen, bool bell)
    {
        if (bell)
        {
            return label + " !";
        }

        return unseen ? label + " ●" : label;
    }

    internal static string StatusRow(string details, string hint, int width)
    {
        if (width < 1 || string.IsNullOrEmpty(hint) || width < hint.Length + 12)
        {
            return FitWidth(details, Math.Max(width, 0));
        }

        int room = width - hint.Length;
        string left = details.Length < room ? details : FitWidth(details, room - 1);
        return left.PadRight(room) + hint;
    }

    private static string FitWidth(string text, int width)
    {
        if (width <= 0)
        {
            return "";
        }

        if (text.Length <= width)
        {
            return text;
        }

        return width == 1 ? "…" : text[..(width - 1)] + "…";
    }

    internal static string ResumePromptText(string resumeCommand) =>
        $"[Enter] Resume: {resumeCommand}  [n] Fresh shell";

    internal static bool IsFreshShellKey(Key key)
    {
        if (key == Key.Esc && !key.IsCtrl && !key.IsAlt && !key.IsShift)
        {
            return true;
        }

        if (key.IsCtrl || key.IsAlt)
        {
            return false;
        }

        return key == Key.N || key == Key.N.WithShift || key.AsRune.Value is 'n' or 'N';
    }

    internal SessionScreen(IApplication app, Action? forwardBell = null)
    {
        _app = app;
        _forwardBell = forwardBell;
        // Cmd+K is handled here, before a focused text field can treat it as the letter k.
        _app.Keyboard.KeyDown += (_, key) => OnCommandChord(key);
        _app.Keyboard.KeyUp += (_, key) =>
        {
            if (!key.Handled && AppKeys.IsCommandChord(key))
            {
                key.Handled = true;
            }
        };
        // Mouse is installed by Init, which runs before this screen is created.
        if (_app.Mouse is { } mouse)
        {
            mouse.MouseEvent += OnAppMouse;
        }
        _grid = new CellGridView(HandleChord, StartFromGridEnter, CopyText, OpenLink, HandleIdleGridKey);
        _paneGrids.Add(_grid);
        _grid.HasFocusChanged += (_, args) => OnGridFocusChanged(_grid, args.NewValue);
        _hint = new Label
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = 1,
            CanFocus = false,
            Text = "F9 opens commands, including New session.",
        };
        _resumePrompt = new Label
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = 1,
            CanFocus = false,
            Visible = false,
            Text = "",
        };
        _tree = new FileTree(this, new DelegateTreeBuilder<FileNode>(
            node => Workspace.Children(_root, node.Path),
            node => node.Directory))
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            CanFocus = true,
        };
        _tree.SelectionChanged += (_, args) =>
        {
            if (_updating || _manager?.Focused is not Session session)
            {
                return;
            }

            string? previous = session.SelectedPath;
            session.SelectedPath = args.NewValue?.Path;
            if (!string.Equals(previous, session.SelectedPath, StringComparison.Ordinal))
            {
                session.ShowingScriptOutput = false;
            }

            if (args.NewValue is { Directory: false }
                && !string.Equals(previous, session.SelectedPath, StringComparison.Ordinal))
            {
                _previewOpen = true;
                if (_maximized is MaximizedPanel.Content or MaximizedPanel.Files)
                {
                    _maximized = MaximizedPanel.None;
                }

                ApplyLayout();
            }

            ShowPreview(session);
        };
        _markdown = new PreviewMarkdown
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            Visible = false,
            CanFocus = true,
            HotKeySpecifier = new Rune('\uE000'),
        };
        _markdown.SetScheme(HostTheme.Preview());
        _markdown.Selected = CopyText;
        _text = new PreviewTextView { Visible = false, Selected = CopyText };
        _text.SetScheme(HostTheme.Preview());
        _note = new Label
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            CanFocus = false,
            Visible = true,
            Text = "Select a file.",
        };
        _note.Padding.Thickness = new Thickness(PreviewMarkdown.Inset);
        _copyToast = new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(1),
            Width = 8,
            Height = 1,
            CanFocus = false,
            Visible = false,
            Text = " Copied ",
        };
        ApplyCopyToastScheme();
        _filesNote = new Label
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            CanFocus = false,
            Visible = false,
            Text = "Empty directory.",
        };
        _terminal = new View
        {
            Title = "Terminal",
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            CanFocus = true,
        };
        _files = new FrameView
        {
            Title = "Files",
            X = 0,
            Y = 0,
            Width = 0,
            Height = Dim.Fill(),
            Visible = false,
            CanFocus = true,
        };
        _preview = new FrameView
        {
            Title = "Preview",
            X = 0,
            Y = 0,
            Width = 0,
            Height = Dim.Fill(),
            Visible = false,
            CanFocus = true,
        };
        _terminal.Add(_grid, _hint, _resumePrompt);
        // A click redraws a frame and clears the area under it. The grid would then skip
        // cells it still has cached. A parent clear has to schedule a full paint first.
        _terminal.ClearingViewport += (_, _) => RepaintGrids();
        _terminal.ViewportChanged += (_, _) => LayoutTerminalPanes();
        _files.Add(_tree, _filesNote);
        _preview.Add(_markdown, _text, _note, _copyToast);
        Wire(_markdown);
        Wire(_text);
        Wire(_preview);
        Wire(_terminal);
        Wire(_files);
        _list = new SessionList(this)
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(2),
        };
        _list.SetSource(_labels);
        // The row starts with its session number. Search still matches the name after that number.
        if (_list.KeystrokeNavigator is { } navigator)
        {
            navigator.Matcher = new SessionNameMatcher();
        }
        _list.ValueChanged += (_, args) =>
        {
            if (_updating || args.NewValue is not int index)
            {
                return;
            }

            ShowSession(index);
        };

        Sessions = new FrameView
        {
            Title = "Sessions",
            X = 0,
            Y = 0,
            Width = SessionSplitter.DefaultWidth,
            Height = Dim.Fill(),
        };
        _commands = new Label
        {
            X = 0,
            Y = Pos.AnchorEnd(1),
            Width = Dim.Fill(),
            Height = 1,
            CanFocus = false,
            Text = CommandPalette.Footer,
        };
        _commands.ViewportChanged += (_, _) => PaintFooter();
        Sessions.Add(_list, new PaletteRule(), _commands);
        Content = new FrameView
        {
            Title = "Session",
            X = Pos.Right(Sessions),
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        Content.Add(_terminal, _files, _preview);
        Content.ClearingViewport += (_, _) => RepaintGrids();
        _sessionsCaption = PanelCaption.Attach(Sessions, () => ToggleMaximize(MaximizedPanel.Sessions), ToggleSessions);
        BorderGlyph.Place(Sessions, '+', atEnd: true, NewSession, boxed: true);
        _contentCaption = PanelCaption.Attach(Content, () => ToggleMaximize(MaximizedPanel.Content), MinimizeContent);
        _splitControls = TerminalSplitControls.Attach(Content, SplitTerminal, CloseActiveSplit);
        _filesCaption = PanelCaption.Attach(_files, () => ToggleMaximize(MaximizedPanel.Files), MinimizeFiles);
        _previewCaption = PanelCaption.Attach(_preview, () => ToggleMaximize(MaximizedPanel.Preview), MinimizePreview);
        _sessionSplitter = new SessionSplitter(Sessions, Content, ResizeSessions, CommitSessionsWidth);
        _filesSplitter = new FilesSplitter(_files, ResizeFiles, CommitFilesWidth);
        _previewSplitter = new PreviewSplitter(_preview, ResizePreview, CommitPreviewWidth);
        ApplyLayout();
    }

    internal void AttachTitle(Window window)
    {
        _window = window;
        TitleBar.Attach(window, ShowPalette);
        window.ClearingViewport += (_, _) => RepaintGrids();
        window.KeyDown += (_, key) =>
        {
            // Terminal.Gui's quit key would stop the app without asking. Use F10 or the palette.
            if (!key.Handled && key == Key.Q.WithCtrl && !key.IsAlt && !key.IsShift)
            {
                key.Handled = true;
            }
        };
    }

    internal FrameView Sessions { get; }

    internal FrameView Content { get; }

    internal View Terminal => _terminal;

    internal FrameView Files => _files;

    internal FrameView Preview => _preview;

    internal void Start(string? statePath = null)
    {
        if (_timeout is not null)
        {
            return;
        }

        _manager = SessionManager.Load(statePath ?? StateStore.DefaultPath());
        bool customWidth = false;
        if (_manager.SessionsWidth is int width)
        {
            _sessionsWidth = width;
            customWidth = true;
        }

        if (_manager.FilesWidth is int filesWidth)
        {
            _filesWidth = filesWidth;
            customWidth = true;
        }

        if (_manager.PreviewWidth is int previewWidth)
        {
            _previewWidth = previewWidth;
            customWidth = true;
        }

        RefreshLabels();
        if (_manager.Sessions.Count > 0)
        {
            ShowSession(_manager.FocusedIndex);
        }
        else
        {
            SyncTerminalPanes();
            UpdateStatus();
        }

        _list.SetFocus();
        if (customWidth)
        {
            ApplyLayout();
        }

        _timeout = _app.AddTimeout(TimeSpan.FromMilliseconds(30), Tick);
        _app.Iteration += OnIteration;
    }

    internal bool HandleChord(Key key) => HandleChord(key, inTerminal: false);

    internal bool HandleChord(Key key, bool inTerminal)
    {
        if (_modal)
        {
            return false;
        }

        if (AppKeys.TrySession(key, out int sessionIndex))
        {
            SwitchSession(sessionIndex);
            UpdateStatus();
            return true;
        }

        if (!AppKeys.TryRoute(key, out AppCommand command))
        {
            return false;
        }

        switch (command)
        {
            case AppCommand.Menu:
                ShowPalette();
                break;
            case AppCommand.Sessions:
                ToggleSessions();
                break;
            case AppCommand.Terminal:
                ToggleTerminal();
                break;
            case AppCommand.Files:
                ToggleFiles();
                break;
            case AppCommand.Preview:
                TogglePreview();
                break;
            case AppCommand.Duplicate:
                // F5 duplicates the focused session, or copies a file while Files has focus.
                if (inTerminal)
                {
                    return false;
                }

                if (_list.HasFocus)
                {
                    DuplicateSession();
                }
                else if (FilesActive && FilesHasFocus())
                {
                    PlaceSelected(move: false);
                }
                else
                {
                    return false;
                }

                break;
            case AppCommand.Move:
                if (inTerminal || !FilesActive || !FilesHasFocus())
                {
                    return false;
                }

                PlaceSelected(move: true);
                break;
            case AppCommand.CreateFolder:
                // F7 makes a folder only while Files has focus, as in Norton Commander.
                if (inTerminal || !FilesActive || !FilesHasFocus())
                {
                    return false;
                }

                CreateSelectedFolder();
                break;
            case AppCommand.Delete:
                // Do not steal this key from terminal programs or act on a panel behind Preview.
                if (inTerminal)
                {
                    return false;
                }

                if (_list.HasFocus)
                {
                    CloseSelected();
                }
                else if (FilesActive && FilesHasFocus())
                {
                    DeleteSelectedFile();
                }
                else
                {
                    return false;
                }

                break;
            case AppCommand.Quit:
                RequestQuit();
                break;
            case AppCommand.Maximize:
                ToggleMaximize(PanelUnderFocus());
                break;
            case AppCommand.Restore:
                RestoreLayout();
                break;
            case AppCommand.Copy:
                CopyVisible();
                break;
            case AppCommand.Paste:
                PasteClipboard();
                break;
            case AppCommand.NextAttention:
                FocusNextAttention();
                break;
            case AppCommand.PreviousSplit:
                MoveSplitFocus(-1);
                break;
            case AppCommand.NextSplit:
                MoveSplitFocus(1);
                break;
        }

        UpdateStatus();
        return true;
    }

    private void RequestQuit()
    {
        if (_modal || _manager is null)
        {
            return;
        }

        int running = _manager.Sessions.Count(session => session.IsRunning || session.Script?.IsRunning == true);
        if (running > 0)
        {
            string detail = CloseDialog.BusyQuitText(
                _manager.Sessions.Where(session => session.IsBusy).Select(session => session.Name).ToList());
            HoldModal();
            bool quit;
            try
            {
                quit = CloseDialog.ConfirmQuit(_app, running, detail);
            }
            finally
            {
                ReleaseModal();
            }

            if (!quit)
            {
                return;
            }
        }

        _app.RequestStop();
    }

    internal void NewSession() => BeginNew(null);

    internal void DuplicateSession()
    {
        if (_modal || _manager?.Focused is not Session source)
        {
            return;
        }

        _manager.Duplicate(source);
        RefreshLabels();
        ShowSession(_manager.FocusedIndex);
        OpenFocused(resume: false);
    }

    /// <summary>Starts a copy of the focused session and sends the current selection to it as a command.</summary>
    private void RunSelectionInDuplicate()
    {
        if (_modal || _manager?.Focused is not Session source)
        {
            return;
        }

        // Read the selection before the new session replaces the preview and the terminal.
        string? selected = SelectedRunText();
        if (TerminalSession.SubmittedText(selected) is null)
        {
            Note("Select text to run");
            return;
        }

        Session copy = _manager.Duplicate(source);
        RefreshLabels();
        ShowSession(_manager.FocusedIndex);
        OpenFocused(resume: false);
        if (copy.Terminal is not { } terminal || !copy.IsRunning)
        {
            Note(string.IsNullOrEmpty(copy.StartError) ? "Could not start the session" : copy.StartError);
            return;
        }

        terminal.Submit(selected);
        Note("Running in " + copy.Name);
    }

    /// <summary>Selected text from the focused view, or from the terminal or preview if focus is elsewhere.</summary>
    private string? SelectedRunText()
    {
        string? preview = null;
        if (_text.Visible && _text.SelectedText.Length > 0)
        {
            preview = _text.SelectedText;
        }
        else if (_markdown.Visible && _markdown.SelectedText is { Length: > 0 } markdown)
        {
            preview = markdown;
        }

        string? terminal = ActiveGrid().SelectionText();
        if (string.IsNullOrWhiteSpace(terminal))
        {
            foreach (CellGridView grid in _paneGrids)
            {
                if (grid.SelectionText() is { Length: > 0 } other)
                {
                    terminal = other;
                    break;
                }
            }
        }

        if (PreviewHasFocus())
        {
            return FirstText(preview, terminal);
        }

        if (AnyGridHasFocus())
        {
            return FirstText(terminal, preview);
        }

        return FirstText(terminal, preview);
    }

    private static string? FirstText(string? preferred, string? other) =>
        !string.IsNullOrWhiteSpace(preferred) ? preferred : !string.IsNullOrWhiteSpace(other) ? other : null;

    internal void OpenFolder()
    {
        if (_manager is null || _modal)
        {
            return;
        }

        string shell;
        try
        {
            shell = ShellLocator.Resolve();
        }
        catch (InvalidOperationException ex)
        {
            _commands.Text = ex.Message;
            return;
        }

        HoldModal();
        string? folder;
        try
        {
            folder = FolderDialog.Ask(_app, _manager.Focused?.Cwd);
        }
        finally
        {
            ReleaseModal();
        }

        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            return;
        }

        string leaf = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var session = _manager.Create(
            SuggestName(string.IsNullOrEmpty(leaf) ? "folder" : leaf),
            Path.GetFullPath(folder),
            shell,
            [],
            null);
        try
        {
            session.Start(Columns(), Rows());
            NoteStarted(session);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            session.StartError = ex.Message;
        }

        RefreshLabels();
        ShowSession(_manager.FocusedIndex);
        if (session.IsRunning)
        {
            FocusPane();
        }
    }

    private void BeginNew(SessionTemplate? template)
    {
        if (_manager is null || _modal)
        {
            return;
        }

        SessionDraft initial;
        IReadOnlyDictionary<string, string>? env = null;
        if (template is null)
        {
            string shell;
            try
            {
                shell = ShellLocator.Resolve();
            }
            catch (InvalidOperationException ex)
            {
                _commands.Text = ex.Message;
                return;
            }

            initial = new SessionDraft(SuggestName(Path.GetFileName(shell)), Directory.GetCurrentDirectory(), shell, "");
        }
        else
        {
            string cwd = string.IsNullOrWhiteSpace(template.Cwd) ? Directory.GetCurrentDirectory() : template.Cwd;
            initial = new SessionDraft(
                SuggestName(template.Name),
                cwd,
                template.Command,
                string.Join(' ', template.Args));
            env = template.Env;
        }

        SessionDraft? draft = Ask("New session", initial, "Start", mustResolve: true);
        if (draft is null)
        {
            return;
        }

        var session = _manager.Create(
            draft.Value.Name,
            Path.GetFullPath(draft.Value.Cwd),
            draft.Value.Command,
            CommandLine.Split(draft.Value.Args),
            env);
        try
        {
            session.Start(Columns(), Rows());
            NoteStarted(session);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            session.StartError = ex.Message;
        }

        RefreshLabels();
        ShowSession(_manager.FocusedIndex);
        if (session.IsRunning)
        {
            FocusPane();
        }
    }

    internal void EditSession()
    {
        if (_modal || _manager?.Focused is not Session session)
        {
            return;
        }

        var initial = new SessionDraft(session.Name, session.Cwd, session.Command, string.Join(' ', session.Args));
        SessionDraft? draft = Ask("Edit session", initial, "Save", mustResolve: false);
        if (draft is null)
        {
            return;
        }

        _manager.Update(
            session,
            draft.Value.Name,
            Path.GetFullPath(draft.Value.Cwd),
            draft.Value.Command,
            CommandLine.Split(draft.Value.Args));
        session.StartError = null;
        RefreshWindowTitle();
        RefreshPaneHeaders(session);
        RefreshFiles();
        SyncLabel(_manager.FocusedIndex);
        UpdateStatus();
    }

    internal void RenameSession()
    {
        if (_modal || _manager?.Focused is not Session session)
        {
            return;
        }

        HoldModal();
        string? name;
        try
        {
            name = SessionDialog.AskName(_app, session.Name);
        }
        finally
        {
            ReleaseModal();
        }

        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        _manager.Rename(session, name);
        RefreshWindowTitle();
        RefreshPaneHeaders(session);
        SyncLabel(_manager.FocusedIndex);
        UpdateStatus();
    }

    internal void CloseSelected()
    {
        if (_modal || _manager?.Focused is not Session session)
        {
            return;
        }

        if (!ConfirmClose(session))
        {
            return;
        }

        foreach (CellGridView grid in _paneGrids)
        {
            if (session.Panes.Any(pane => ReferenceEquals(pane.Terminal, grid.Session)))
            {
                grid.Session = null;
            }
        }

        _manager.Close(session);
        Forget(session);
        RefreshLabels();
        if (_manager.Sessions.Count == 0)
        {
            SyncTerminalPanes();
            UpdateResumePrompt();
            RefreshWindowTitle();
            ClearTree();
            ShowPreview(null);
            UpdateStatus();
            _list.SetFocus();
            return;
        }

        ShowSession(_manager.FocusedIndex);
    }

    internal void MoveFocused(int delta)
    {
        if (_manager is null || !_manager.MoveFocused(delta))
        {
            return;
        }

        RefreshLabels();
    }

    private void SortSessions()
    {
        if (_modal || _manager is null)
        {
            return;
        }

        _manager.SortByName();
        RefreshLabels();
    }

    private void ForceStopTerminal()
    {
        if (_modal || _manager?.Focused is not Session session || !session.ActivePane.IsRunning)
        {
            return;
        }

        HoldModal();
        bool stop;
        try
        {
            stop = CloseDialog.ConfirmStop(_app, session.Name);
        }
        finally
        {
            ReleaseModal();
        }

        if (!stop)
        {
            return;
        }

        CellGridView grid = ActiveGrid();
        grid.Session = null;
        session.StopPane(session.ActivePane, force: true);
        if (!session.IsRunning)
        {
            Forget(session);
        }

        UpdateResumePrompt();
        SyncLabel(_manager.FocusedIndex);
        UpdateStatus();
        grid.Repaint();
        Note("Terminal stopped. Enter starts it again.");
    }

    internal void RefreshFiles()
    {
        Session? session = _manager?.Focused;
        _root = session?.Cwd ?? "";
        string? keep = session?.SelectedPath;
        _updating = true;
        _tree.ClearObjects();
        IReadOnlyList<FileNode> children = [];
        if (session is not null && Directory.Exists(session.Cwd))
        {
            children = Workspace.Children(session.Cwd, session.Cwd);
            _tree.AddObjects(children);
        }

        _tree.Visible = children.Count > 0;
        _filesNote.Visible = !_tree.Visible;
        _filesNote.Text = session is not null && Directory.Exists(session.Cwd)
            ? "Empty directory."
            : "Directory not found.";
        _updating = false;
        if (keep is not null)
        {
            RestoreFileSelection(keep);
        }

        ShowPreview(session);
    }

    private void RestoreFileSelection(string path)
    {
        if (!Workspace.IsInside(_root, path))
        {
            return;
        }

        string directory = _root;
        string[] parts = Path.GetRelativePath(_root, path).Split(Path.DirectorySeparatorChar);
        for (int i = 0; i < parts.Length; i++)
        {
            FileNode? node = Workspace.Children(_root, directory)
                .FirstOrDefault(child => child.Name == parts[i]);
            if (node is null)
            {
                return;
            }

            if (i == parts.Length - 1)
            {
                _tree.GoTo(node);
            }
            else
            {
                _tree.Expand(node);
                directory = node.Path;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (TerminalDivider divider in _paneDividers)
        {
            divider.CancelDrag();
        }

        _sessionSplitter.Dispose();
        _filesSplitter.Dispose();
        _previewSplitter.Dispose();
        if (_app.Mouse is { } mouse)
        {
            mouse.MouseEvent -= OnAppMouse;
        }

        _app.Iteration -= OnIteration;
        if (_timeout is not null)
        {
            _app.RemoveTimeout(_timeout);
        }

        if (_manager is null)
        {
            return;
        }

        foreach (Session session in _manager.Sessions)
        {
            session.Stop();
            session.StopScript();
        }
    }

    private void ChooseTheme()
    {
        if (_modal)
        {
            return;
        }

        string previous = HostTheme.Current;
        HoldModal();
        string? chosen;
        try
        {
            chosen = ThemeDialog.Ask(_app, previous, PreviewTheme);
        }
        finally
        {
            ReleaseModal();
        }

        if (chosen is null)
        {
            if (HostTheme.Current != previous)
            {
                HostTheme.Apply(previous);
                Restyle();
            }

            return;
        }

        if (HostTheme.Current != chosen)
        {
            HostTheme.Apply(chosen);
        }

        if (HostTheme.Current == previous)
        {
            return;
        }

        HostTheme.Save();
        Restyle();
    }

    private void PreviewTheme(string name)
    {
        HostTheme.Apply(name);
        Restyle();
    }

    private void Restyle()
    {
        if (_window is not null)
        {
            ApplyScheme(_window, HostTheme.Scheme());
        }

        ApplyScheme(_markdown, HostTheme.Preview());
        ApplyScheme(_text, HostTheme.Preview());
        ApplyCopyToastScheme();
        _window?.SetNeedsDraw();
        RepaintGrids();
    }

    /// <summary>
    /// Paints <paramref name="scheme"/> onto <paramref name="view"/> and the views already in its tree.
    /// A border is included only when it already exists. Creating one here never finishes: the new
    /// border is a view, and its own border creates another, until the stack overflows and the
    /// terminal is left in mouse-tracking mode.
    /// </summary>
    internal static void ApplyScheme(View view, Scheme scheme)
    {
        var seen = new HashSet<View>();
        var pending = new Stack<View>();
        pending.Push(view);
        while (pending.Count > 0)
        {
            View current = pending.Pop();
            if (!seen.Add(current))
            {
                continue;
            }

            current.SetScheme(scheme);
            foreach (View child in current.SubViews.ToArray())
            {
                pending.Push(child);
            }

            Push(current.Margin.View);
            Push(current.Border.View);
            Push(current.Padding.View);
        }

        void Push(View? existing)
        {
            if (existing is not null)
            {
                pending.Push(existing);
            }
        }
    }

    private void ShowAbout()
    {
        if (_modal)
        {
            return;
        }

        HoldModal();
        try
        {
            AboutDialog.Show(_app);
        }
        finally
        {
            ReleaseModal();
        }
    }

    private void OnCommandChord(Key key)
    {
        if (key.Handled || !AppKeys.IsCommandChord(key))
        {
            return;
        }

        key.Handled = true;
        if (key.EventType == KeyEventType.Press)
        {
            ShowPalette();
        }
    }

    private void ShowPalette()
    {
        if (_modal)
        {
            return;
        }

        PaintFooter(force: true);
        HoldModal();
        string? id;
        try
        {
            IReadOnlyList<string> sessions = _manager is null
                ? []
                : _manager.Sessions.Select(session => session.Name).ToList();
            id = CommandPalette.Ask(_app, FilesActive, sessions);
        }
        finally
        {
            ReleaseModal();
        }

        ExecuteCommand(id);
    }

    internal void ExecuteCommand(string? id)
    {
        if (CommandPalette.TryGoto(id, out int sessionIndex))
        {
            SwitchSession(sessionIndex);
            return;
        }

        switch (id)
        {
            case "new":
                NewSession();
                break;
            case "next-attention":
                FocusNextAttention();
                break;
            case "duplicate":
                DuplicateSession();
                break;
            case "run-selection":
                RunSelectionInDuplicate();
                break;
            case "start":
                OpenFocused();
                break;
            case "open":
                OpenFolder();
                break;
            case "open-file":
                OpenSelectedFile();
                break;
            case "rename-file":
                RenameSelectedFile();
                break;
            case "create-folder":
                CreateSelectedFolder();
                break;
            case "delete-file":
                DeleteSelectedFile();
                break;
            case "run-script":
                RunSelectedScript();
                break;
            case "script-output":
                ShowScriptOutput();
                break;
            case "stop-script":
                StopScript();
                break;
            case "reveal":
                RevealInFileManager();
                break;
            case "sort":
                SortSessions();
                break;
            case "stop":
                ForceStopTerminal();
                break;
            case "center":
                ToggleContent();
                break;
            case "toggle-terminal":
                ToggleTerminal();
                break;
            case "toggle-files":
                ToggleFiles();
                break;
            case "copy-file":
                PlaceSelected(move: false);
                break;
            case "move-file":
                PlaceSelected(move: true);
                break;
            case "restore":
                RestoreLayout();
                break;
            case "terminal":
                ShowTerminal();
                break;
            case "files":
                ShowFiles();
                break;
            case "split-terminal":
                SplitTerminal();
                break;
            case "close-split":
                CloseActiveSplit();
                break;
            case "previous-split":
                MoveSplitFocus(-1);
                break;
            case "next-split":
                MoveSplitFocus(1);
                break;
            case "hide":
                ToggleSessions();
                break;
            case "maximize":
                ToggleMaximize(PanelUnderFocus());
                break;
            case "preview":
                TogglePreview();
                break;
            case "edit":
                EditSession();
                break;
            case "rename":
                RenameSession();
                break;
            case "refresh":
                RefreshFiles();
                break;
            case "refresh-terminal":
                RefreshTerminal();
                break;
            case "templates":
                Templates();
                break;
            case "close":
                CloseSelected();
                break;
            case "copy":
                CopyVisible();
                break;
            case "paste":
                PasteClipboard();
                break;
            case "theme":
                ChooseTheme();
                break;
            case "about":
                ShowAbout();
                break;
            case "quit":
                RequestQuit();
                break;
        }
    }

    private void Templates()
    {
        if (_manager is null || _modal)
        {
            return;
        }

        var store = new TemplateStore(TemplateStore.DefaultPath());
        while (true)
        {
            IReadOnlyList<SessionTemplate> templates = store.Load();
            HoldModal();
            TemplateAction action;
            int index;
            try
            {
                action = TemplateDialog.Ask(_app, templates, out index);
            }
            finally
            {
                ReleaseModal();
            }

            if (action == TemplateAction.Cancel)
            {
                return;
            }

            if (action == TemplateAction.Save)
            {
                if (_manager.Focused is not Session session)
                {
                    _commands.Text = "No session to save.";
                    return;
                }

                store.Upsert(new SessionTemplate
                {
                    Name = session.Name,
                    Cwd = session.Cwd,
                    Command = session.Command,
                    Args = session.Args,
                    Env = new Dictionary<string, string>(session.Env),
                });
                continue;
            }

            if (action == TemplateAction.Remove)
            {
                store.RemoveAt(index);
                continue;
            }

            if (action == TemplateAction.Apply && index >= 0 && index < templates.Count)
            {
                BeginNew(templates[index]);
            }

            return;
        }
    }

    private bool ConfirmClose(Session session)
    {
        HoldModal();
        try
        {
            return CloseDialog.Confirm(_app, session.Name, session.IsRunning || session.Script?.IsRunning == true);
        }
        finally
        {
            ReleaseModal();
        }
    }

    private void CopyVisible()
    {
        if (PreviewHasFocus())
        {
            if (_text.Visible)
            {
                CopyText(string.IsNullOrEmpty(_text.SelectedText) ? _text.Content : _text.SelectedText);
            }
            else if (_markdown.Visible)
            {
                CopyText(string.IsNullOrEmpty(_markdown.SelectedText) ? _markdown.Text : _markdown.SelectedText);
            }

            return;
        }

        CellGridView grid = ActiveGrid();
        string? text = grid.SelectionText();
        if (string.IsNullOrEmpty(text))
        {
            text = grid.Session?.Capture().PlainText;
        }

        CopyText(text ?? "");
    }

    private void CopyText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        if (_app.Clipboard?.TrySetClipboardData(text) == true)
        {
            Note("Copied", previewToast: PreviewHasFocus());
        }
        else
        {
            Note("Could not access the clipboard");
        }
    }

    /// <summary>
    /// The code-block copy mark copies on its own and does not come through <see cref="CopyText"/>.
    /// Leave the click unhandled so the block still performs the copy.
    /// </summary>
    private void OnAppMouse(object? sender, Mouse mouse)
    {
        if (!mouse.Handled && PreviewMarkdown.IsCodeCopyClick(mouse))
        {
            Note("Copied", previewToast: true);
        }
    }

    private bool FilesHasFocus() =>
        _files.HasFocus || _tree.HasFocus;

    private bool FilesActive =>
        Content.Visible && _files.Visible && (FilesHasFocus() || PreviewHasFocus());

    private void OpenSelectedFile()
    {
        if (!FilesActive || _modal || _manager?.Focused is not Session session)
        {
            return;
        }

        if (_tree.SelectedObject is not { Directory: false } selected)
        {
            Note("Select a file to open");
            return;
        }

        if (!Workspace.IsInside(session.Cwd, selected.Path) || !LinkOpen.TryOpenFile(selected.Path))
        {
            Note("Could not open the file");
            return;
        }

        Note("Opened " + selected.Name);
    }

    private void SwitchSession(int index)
    {
        if (_manager is null || index < 0 || index >= _manager.Sessions.Count)
        {
            Note("No session " + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return;
        }

        bool listHadFocus = _list.HasFocus;
        bool filesHadFocus = FilesHasFocus();
        bool previewHadFocus = PreviewHasFocus();
        if (_list.SelectedItem != index)
        {
            _list.SelectedItem = index;
        }

        // The list keeps focus when the chord is pressed there. From Files, Preview, or
        // Terminal, keep focus in that visible panel for the newly selected session.
        if (listHadFocus)
        {
            return;
        }

        if (filesHadFocus && _files.Visible)
        {
            FocusFiles();
        }
        else if (previewHadFocus && _preview.Visible)
        {
            FocusPreview();
        }
        else
        {
            FocusPane();
        }
    }

    private void FocusNextAttention()
    {
        if (_manager is null)
        {
            return;
        }

        int next = _manager.NextAttentionIndex();
        if (next < 0)
        {
            return;
        }

        SwitchSession(next);
        if (_manager.Focused is { HasAttention: true } current)
        {
            current.HasAttention = false;
            SyncLabel(_manager.FocusedIndex);
        }
    }

    private void CreateSelectedFolder()
    {
        if (!FilesActive || _modal || _manager?.Focused is not Session session)
        {
            return;
        }

        string parent = session.Cwd;
        if (_tree.SelectedObject is FileNode selected)
        {
            parent = selected.Directory
                ? selected.Path
                : Path.GetDirectoryName(selected.Path) ?? session.Cwd;
        }

        HoldModal();
        string? name;
        try
        {
            name = SessionDialog.AskName(
                _app, "", "Create folder", WorkspaceFiles.NameProblem, "Create");
        }
        finally
        {
            ReleaseModal();
        }

        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        try
        {
            session.SelectedPath = WorkspaceFiles.CreateDirectory(session.Cwd, parent, name);
            session.ShowingScriptOutput = false;
            RefreshFiles();
            FocusFiles();
            Note("Created " + name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Note("Could not create folder: " + ex.Message);
        }
    }

    private void RenameSelectedFile()
    {
        if (!FilesActive || _modal || _manager?.Focused is not Session session
            || _tree.SelectedObject is not FileNode selected)
        {
            return;
        }

        HoldModal();
        string? name;
        try
        {
            name = SessionDialog.AskName(_app, selected.Name,
                selected.Directory ? "Rename folder" : "Rename file", WorkspaceFiles.NameProblem);
        }
        finally
        {
            ReleaseModal();
        }

        if (name is null)
        {
            return;
        }

        try
        {
            session.SelectedPath = WorkspaceFiles.Rename(session.Cwd, selected.Path, name);
            session.ShowingScriptOutput = false;
            RefreshFiles();
            FocusFiles();
            Note("Renamed to " + name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Note("Could not rename: " + ex.Message);
        }
    }

    private void DeleteSelectedFile()
    {
        if (!FilesActive || _modal || _manager?.Focused is not Session session
            || _tree.SelectedObject is not FileNode selected)
        {
            return;
        }

        HoldModal();
        bool delete;
        try
        {
            delete = CloseDialog.ConfirmDelete(_app, selected.Name, selected.Directory);
        }
        finally
        {
            ReleaseModal();
        }

        if (!delete)
        {
            return;
        }

        try
        {
            WorkspaceFiles.Delete(session.Cwd, selected.Path);
            session.SelectedPath = null;
            session.ShowingScriptOutput = false;
            RefreshFiles();
            FocusFiles();
            Note("Deleted " + selected.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Note("Could not delete: " + ex.Message);
        }
    }

    private void PlaceSelected(bool move)
    {
        if (!FilesActive || _modal || _manager?.Focused is not Session session
            || _tree.SelectedObject is not FileNode selected)
        {
            Note("Select a file or folder.");
            return;
        }

        string start = Path.GetDirectoryName(selected.Path) ?? session.Cwd;
        if (!Workspace.IsInside(session.Cwd, start) || !Directory.Exists(start))
        {
            start = session.Cwd;
        }

        HoldModal();
        string? destination;
        try
        {
            destination = FolderDialog.Ask(_app, start, move ? "Move to" : "Copy to");
        }
        finally
        {
            ReleaseModal();
        }

        if (string.IsNullOrEmpty(destination))
        {
            return;
        }

        try
        {
            string target = move
                ? WorkspaceFiles.Move(session.Cwd, selected.Path, destination)
                : WorkspaceFiles.Copy(session.Cwd, selected.Path, destination);
            session.SelectedPath = target;
            session.ShowingScriptOutput = false;
            RefreshFiles();
            FocusFiles();
            string where = Path.GetFileName(destination.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            Note((move ? "Moved into " : "Copied into ") + (string.IsNullOrEmpty(where) ? "the session folder" : where));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Note((move ? "Could not move: " : "Could not copy: ") + ex.Message);
        }
    }

    private void RunSelectedScript()
    {
        if (!FilesActive || _modal || _manager?.Focused is not Session session)
        {
            return;
        }

        if (_tree.SelectedObject is not { Directory: false } selected
            || !ScriptRun.IsRunnable(selected.Path))
        {
            Note($"Select {ScriptRun.RunnableHint} to run");
            return;
        }

        try
        {
            session.RunScript(selected.Path);
            ShowScriptOutput();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            Note("Could not run script: " + ex.Message);
        }
    }

    private void ShowScriptOutput()
    {
        if (_modal || _manager?.Focused is not Session session)
        {
            return;
        }

        if (session.Script is null)
        {
            Note($"No script output yet. Select {ScriptRun.RunnableHint} and choose Run selected script.");
            return;
        }

        session.ShowingScriptOutput = true;
        _previewOpen = true;
        _contentHidden = false;
        if (_maximized is MaximizedPanel.Content or MaximizedPanel.Sessions or MaximizedPanel.Files)
        {
            _maximized = MaximizedPanel.None;
        }

        ApplyLayout();
        ShowPreview(session);
        FocusPreview();
    }

    private void StopScript()
    {
        if (_modal || _manager?.Focused is not Session session || session.Script?.IsRunning != true)
        {
            return;
        }

        session.StopScript();
        ShowScriptOutput();
    }

    private void RevealInFileManager()
    {
        if (_modal || _manager?.Focused is not Session session)
        {
            return;
        }

        FileNode? selected = FilesActive ? _tree.SelectedObject : null;
        string path = selected?.Path ?? session.Cwd;
        if (!Workspace.IsInside(session.Cwd, path) || !LinkOpen.TryReveal(path, select: selected is not null))
        {
            Note("Could not reveal the path");
            return;
        }

        Note("Revealed " + (selected?.Name ?? session.Name));
    }

    private void OpenLink(string url)
    {
        if (LinkOpen.TryOpen(url))
        {
            Note("Opened link");
            return;
        }

        Note("Could not open the link");
    }

    private void Note(string text, bool previewToast = false)
    {
        _statusNote = text;
        _statusUntil = Environment.TickCount64 + 2500;
        _commands.Text = text;
        _copyToast.Visible = previewToast && _preview.Visible;
    }

    private void ApplyCopyToastScheme()
    {
        TuiAttribute ink = HostTheme.Preview().Highlight;
        _copyToast.SetScheme(new Scheme
        {
            Normal = ink,
            HotNormal = ink,
            Focus = ink,
            HotFocus = ink,
            Active = ink,
            HotActive = ink,
            Highlight = ink,
            Disabled = ink,
        });
    }

    private void PaintFooter(bool force = false)
    {
        if (!force && _statusUntil != 0 && Environment.TickCount64 < _statusUntil)
        {
            return;
        }

        if (force)
        {
            _statusUntil = 0;
        }

        string bar = CommandPalette.FormatFooter(_commands.Viewport.Width);
        if (!string.Equals(_commands.Text?.ToString(), bar, StringComparison.Ordinal))
        {
            _commands.Text = bar;
        }
    }

    private void PasteClipboard()
    {
        if (ActiveGrid().Session is not TerminalSession session || session.HasExited || !session.IsRunning)
        {
            return;
        }

        if (_app.Clipboard?.TryGetClipboardData(out string text) == true && !string.IsNullOrEmpty(text))
        {
            session.Paste(text);
        }
    }

    private SessionDraft? Ask(string title, SessionDraft initial, string accept, bool mustResolve)
    {
        HoldModal();
        try
        {
            return SessionDialog.Ask(_app, title, initial, accept, mustResolve);
        }
        finally
        {
            ReleaseModal();
        }
    }

    /// <summary>
    /// Enter, a double-click in the session list, or the palette. A stopped session starts
    /// (using <see cref="Session.ResumeCommand"/> when defined and <paramref name="resume"/> is not false).
    /// A running one takes focus in its visible panel.
    /// </summary>
    private void OpenFocused(bool? resume = null)
    {
        if (_modal || _manager?.Focused is not Session session)
        {
            return;
        }

        if (!session.ActivePane.IsRunning)
        {
            // The new process is sized from the terminal pane. Reveal it before starting.
            if (_contentHidden || _terminalHidden || _maximized is MaximizedPanel.Sessions or MaximizedPanel.Files or MaximizedPanel.Preview)
            {
                _contentHidden = false;
                _terminalHidden = false;
                if (_maximized is MaximizedPanel.Sessions or MaximizedPanel.Files or MaximizedPanel.Preview)
                {
                    _maximized = MaximizedPanel.None;
                }

                ApplyLayout();
                SyncTerminalPanes();
            }

            StartFocused(resume ?? session.HasResumePrompt);
            FocusTerminal();
            return;
        }

        FocusPane();
    }

    private bool HasActiveResumePrompt => _manager?.Focused?.HasResumePrompt == true;

    private void StartFromGridEnter() => StartFocused(resume: HasActiveResumePrompt);

    private bool HandleIdleGridKey(Key key)
    {
        if (!HasActiveResumePrompt || !IsFreshShellKey(key))
        {
            return false;
        }

        StartFocused(resume: false);
        return true;
    }

    private void StartFocused(bool resume = false)
    {
        if (_manager?.Focused is not Session session || session.ActivePane.IsRunning)
        {
            return;
        }

        // Reclaim row 0 from the resume prompt before measuring PTY rows.
        SetResumePromptVisible(false, "");

        TerminalPane pane = session.ActivePane;
        CellGridView grid = ActiveGrid();
        try
        {
            int columns = grid.Viewport.Width > 1 ? grid.Viewport.Width : Columns();
            int rows = grid.Viewport.Height > 1 ? grid.Viewport.Height : Rows();
            session.StartPane(pane, columns, rows, resume);
            NoteStarted(session, pane);
            grid.Session = pane.Terminal;
            grid.Live = Content.Visible && _terminal.Visible;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            pane.StartError = ex.Message;
            Note(ex.Message);
        }

        UpdateResumePrompt();
        SyncLabel(_manager.FocusedIndex);
        UpdateStatus();
        ResizeActive();
    }

    private void UpdateResumePrompt()
    {
        Session? session = _manager?.Focused;
        bool show = session is not null && session.HasResumePrompt;
        SetResumePromptVisible(show, show ? ResumePromptText(session!.ResumeCommand!) : "");
    }

    private void SetResumePromptVisible(bool visible, string text)
    {
        _resumePrompt.Visible = visible;
        _resumePrompt.Text = text;
        if (visible != _resumePromptShown)
        {
            _resumePromptShown = visible;
            if (_paneGrids.Count <= 1)
            {
                _grid.Y = visible ? 1 : 0;
                _terminal.SetNeedsLayout();
                _terminal.Layout();
                _grid.Repaint();
            }
        }
    }

    internal void SplitTerminal()
    {
        if (_modal || _manager?.Focused is not Session session)
        {
            return;
        }

        if (_contentHidden || _terminalHidden || _maximized is MaximizedPanel.Sessions or MaximizedPanel.Files or MaximizedPanel.Preview)
        {
            _contentHidden = false;
            _terminalHidden = false;
            if (_maximized is MaximizedPanel.Sessions or MaximizedPanel.Files or MaximizedPanel.Preview)
            {
                _maximized = MaximizedPanel.None;
            }

            ApplyLayout();
        }

        int availableWidth = _terminal.Viewport.Width > 0 ? _terminal.Viewport.Width : Columns();
        if (!TerminalSplitter.CanSplit(session.Panes.Count, availableWidth))
        {
            Note("Not enough room to split");
            return;
        }

        TerminalPane newPane;
        try
        {
            newPane = session.AddSplitPane();
        }
        catch (InvalidOperationException ex)
        {
            Note(ex.Message);
            return;
        }

        UpdateResumePrompt();
        SyncTerminalPanes();

        int index = session.ActivePaneIndex;
        CellGridView grid = index < _paneGrids.Count ? _paneGrids[index] : _grid;
        int columns = grid.Viewport.Width > 1
            ? grid.Viewport.Width
            : Math.Max(TerminalSplitter.MinimumPaneWidth, availableWidth / session.Panes.Count);
        int rows = grid.Viewport.Height > 1
            ? grid.Viewport.Height
            : Math.Max(1, Rows() - 1);
        try
        {
            session.StartPane(newPane, columns, rows);
            NoteStarted(session, newPane);
            grid.Session = newPane.Terminal;
            grid.Live = Content.Visible && _terminal.Visible;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            newPane.StartError = ex.Message;
            Note(ex.Message);
        }

        SyncLabel(_manager.FocusedIndex);
        UpdateStatus();
        ResizeActive();
        FocusTerminal();
    }

    internal void CloseActiveSplit()
    {
        if (_modal || _manager?.Focused is not Session session)
        {
            return;
        }

        CloseSplitPane(session.ActivePaneIndex);
    }

    internal void MoveSplitFocus(int delta)
    {
        if (_modal || _manager?.Focused is not Session session || session.Panes.Count < 2)
        {
            return;
        }

        if (_contentHidden || _terminalHidden || _maximized is MaximizedPanel.Sessions or MaximizedPanel.Files or MaximizedPanel.Preview)
        {
            ShowTerminal();
        }

        int count = session.Panes.Count;
        int next = (((session.ActivePaneIndex + delta) % count) + count) % count;
        FocusSplitPane(next);
    }

    internal void CloseSplitPane(int index)
    {
        if (_modal || _manager?.Focused is not Session session)
        {
            return;
        }

        if (session.Panes.Count <= 1)
        {
            Note("Cannot close the last terminal");
            return;
        }

        if (index < 0 || index >= session.Panes.Count)
        {
            return;
        }

        if (index < _paneGrids.Count)
        {
            _paneGrids[index].Session = null;
        }

        if (!session.ClosePaneAt(index))
        {
            return;
        }

        SyncTerminalPanes();
        UpdateResumePrompt();
        SyncLabel(_manager.FocusedIndex);
        UpdateStatus();
        ResizeActive();
        FocusTerminal();
    }

    private void ShowSession(int index)
    {
        if (_manager is null || index < 0 || index >= _manager.Sessions.Count)
        {
            SyncTerminalPanes();
            UpdateResumePrompt();
            UpdateStatus();
            return;
        }

        bool listHadFocus = _list.HasFocus;
        _manager.Focus(index);
        Session session = _manager.Sessions[index];
        _unseen.Remove(session);
        session.HasAttention = false;
        if (session.Tab == SessionTab.Preview)
        {
            _previewOpen = true;
            ApplyLayout();
            _manager.SetTab(session, SessionTab.Terminal);
        }
        else if (session.Tab == SessionTab.Files)
        {
            _filesOpen = true;
            ApplyLayout();
            _manager.SetTab(session, SessionTab.Terminal);
        }

        SyncTerminalPanes();
        UpdateResumePrompt();
        RefreshWindowTitle();
        RefreshFiles();

        ResizeActive();
        UpdateStatus();
        for (int i = 0; i < _labels.Count; i++)
        {
            SyncLabel(i);
        }

        if (listHadFocus)
        {
            _list.SetFocus();
        }
    }

    private WorkspaceLayout CurrentLayout() =>
        WorkspaceLayout.Compute(_sessionsHidden, _contentHidden, _terminalHidden, _filesOpen, _previewOpen, _maximized);

    private void TogglePreview()
    {
        bool previewFocused = PreviewHasFocus();
        WorkspaceLayout layout = CurrentLayout();
        if (layout.PreviewVisible)
        {
            _previewOpen = false;
            if (_maximized == MaximizedPanel.Preview)
            {
                _maximized = MaximizedPanel.None;
            }

            if (_terminalHidden && !_filesOpen)
            {
                _sessionsHidden = false;
            }

            ApplyLayout();
            if (previewFocused || !Content.Visible)
            {
                FocusPane();
            }

            ResizeActive();
            return;
        }

        _previewOpen = true;
        _contentHidden = false;
        if (_maximized != MaximizedPanel.None)
        {
            _maximized = MaximizedPanel.None;
        }

        ApplyLayout();
        FocusPreview();
        ResizeActive();
    }

    private void ToggleFiles()
    {
        bool filesFocused = FilesHasFocus();
        WorkspaceLayout layout = CurrentLayout();
        if (layout.FilesVisible)
        {
            _filesOpen = false;
            if (_maximized == MaximizedPanel.Files)
            {
                _maximized = MaximizedPanel.None;
            }

            if (_terminalHidden && !_previewOpen)
            {
                _sessionsHidden = false;
            }

            ApplyLayout();
            if (filesFocused || !Content.Visible)
            {
                FocusPane();
            }

            ResizeActive();
            return;
        }

        _filesOpen = true;
        _contentHidden = false;
        if (_maximized != MaximizedPanel.None)
        {
            _maximized = MaximizedPanel.None;
        }

        ApplyLayout();
        RefreshFiles();
        FocusFiles();
        ResizeActive();
    }

    private void ToggleTerminal()
    {
        bool terminalFocused = AnyGridHasFocus() || _terminal.HasFocus;
        WorkspaceLayout layout = CurrentLayout();
        if (layout.TerminalVisible)
        {
            _terminalHidden = true;
            if (_maximized == MaximizedPanel.Content)
            {
                _maximized = MaximizedPanel.None;
            }

            if (!_filesOpen && !_previewOpen)
            {
                _sessionsHidden = false;
            }

            ApplyLayout();
            if (terminalFocused || !Content.Visible)
            {
                FocusPane();
            }

            ResizeActive();
            return;
        }

        _terminalHidden = false;
        _contentHidden = false;
        if (_maximized != MaximizedPanel.None)
        {
            _maximized = MaximizedPanel.None;
        }

        ApplyLayout();
        RepaintGrids();
        FocusTerminal();
        ResizeActive();
    }

    private void RestoreLayout()
    {
        _sessionsHidden = false;
        _contentHidden = false;
        _terminalHidden = false;
        _filesOpen = false;
        _previewOpen = false;
        _maximized = MaximizedPanel.None;
        _sessionsWidth = SessionSplitter.DefaultWidth;
        _manager?.SetSessionsWidth(null);
        _filesWidth = null;
        _manager?.SetFilesWidth(null);
        _previewWidth = null;
        _manager?.SetPreviewWidth(null);
        _manager?.Focused?.ResetPaneWeights();
        // Hiding Preview can transfer focus into Files and select its first row.
        // Do not let that implicit selection reopen the panel we just closed.
        bool updating = _updating;
        _updating = true;
        try
        {
            ApplyLayout();
            FocusPane();
        }
        finally
        {
            _updating = updating;
        }
    }

    private void ToggleContent()
    {
        WorkspaceLayout layout = CurrentLayout();
        if (layout.TerminalVisible || (layout.ContentVisible && _maximized == MaximizedPanel.None))
        {
            MinimizeContent();
            return;
        }

        _contentHidden = false;
        _maximized = MaximizedPanel.None;
        if (_terminalHidden && !_filesOpen && !_previewOpen)
        {
            _terminalHidden = false;
        }

        ApplyLayout();
        FocusPane();
    }

    /// <summary>
    /// Redraw the terminal my-tui already has. An idle program sends nothing new, so the
    /// grid has to be asked. Hidden output is brought back on screen first.
    /// </summary>
    private void RefreshTerminal()
    {
        WorkspaceLayout layout = CurrentLayout();
        if (layout.TerminalVisible)
        {
            RepaintGrids();
            return;
        }

        ShowTerminal();
    }

    private void ShowTerminal()
    {
        if (_maximized is MaximizedPanel.Sessions or MaximizedPanel.Preview)
        {
            RestoreLayout();
        }
        else if (_maximized == MaximizedPanel.Files)
        {
            _maximized = MaximizedPanel.None;
        }

        _contentHidden = false;
        _terminalHidden = false;
        ApplyLayout();
        RepaintGrids();
        FocusTerminal();
        ResizeActive();
    }

    private void ShowFiles()
    {
        if (_maximized is MaximizedPanel.Sessions or MaximizedPanel.Preview)
        {
            RestoreLayout();
        }
        else if (_maximized == MaximizedPanel.Content)
        {
            _maximized = MaximizedPanel.None;
        }

        _contentHidden = false;
        _filesOpen = true;
        ApplyLayout();
        RefreshFiles();
        FocusFiles();
        ResizeActive();
    }

    private void ToggleSessions()
    {
        WorkspaceLayout layout = CurrentLayout();
        if (layout.SessionsVisible)
        {
            _sessionsHidden = true;
            _contentHidden = false;
            if (_terminalHidden && !_filesOpen && !_previewOpen)
            {
                _terminalHidden = false;
            }

            if (_maximized == MaximizedPanel.Sessions)
            {
                _maximized = MaximizedPanel.None;
            }

            ApplyLayout();
            if (_list.HasFocus)
            {
                FocusPane();
            }

            return;
        }

        _sessionsHidden = false;
        if (_maximized is MaximizedPanel.Content or MaximizedPanel.Files or MaximizedPanel.Preview)
        {
            _maximized = MaximizedPanel.None;
        }

        ApplyLayout();
        _list.SetFocus();
    }

    private void MinimizeContent()
    {
        _contentHidden = true;
        _sessionsHidden = false;
        if (_maximized is MaximizedPanel.Content or MaximizedPanel.Files or MaximizedPanel.Preview)
        {
            _maximized = MaximizedPanel.None;
        }

        ApplyLayout();
        _list.SetFocus();
    }

    private void MinimizeFiles()
    {
        bool filesFocused = FilesHasFocus();
        _filesOpen = false;
        if (_maximized == MaximizedPanel.Files)
        {
            _maximized = MaximizedPanel.None;
        }

        if (_terminalHidden && !_previewOpen)
        {
            _sessionsHidden = false;
        }

        ApplyLayout();
        if (filesFocused || !Content.Visible)
        {
            FocusPane();
        }

        ResizeActive();
    }

    private void MinimizePreview()
    {
        bool previewFocused = PreviewHasFocus();
        _previewOpen = false;
        if (_maximized == MaximizedPanel.Preview)
        {
            _maximized = MaximizedPanel.None;
        }

        if (_terminalHidden && !_filesOpen)
        {
            _sessionsHidden = false;
        }

        ApplyLayout();
        if (previewFocused || !Content.Visible)
        {
            FocusPane();
        }

        ResizeActive();
    }

    private void ToggleMaximize(MaximizedPanel panel)
    {
        if (_maximized == panel)
        {
            _maximized = MaximizedPanel.None;
        }
        else
        {
            _maximized = panel;
            switch (panel)
            {
                case MaximizedPanel.Sessions:
                    _sessionsHidden = false;
                    break;
                case MaximizedPanel.Content:
                    _contentHidden = false;
                    _terminalHidden = false;
                    break;
                case MaximizedPanel.Files:
                    _filesOpen = true;
                    _contentHidden = false;
                    break;
                case MaximizedPanel.Preview:
                    _previewOpen = true;
                    _contentHidden = false;
                    break;
            }
        }

        ApplyLayout();
        switch (panel)
        {
            case MaximizedPanel.Sessions:
                _list.SetFocus();
                break;
            case MaximizedPanel.Files:
                if (_files.Visible)
                {
                    FocusFiles();
                }
                else
                {
                    FocusPane();
                }

                break;
            case MaximizedPanel.Preview:
                if (_preview.Visible)
                {
                    FocusPreview();
                }
                else
                {
                    FocusPane();
                }

                break;
            default:
                FocusPane();
                break;
        }
    }

    private MaximizedPanel PanelUnderFocus()
    {
        if (_list.HasFocus)
        {
            return MaximizedPanel.Sessions;
        }

        if (PreviewHasFocus())
        {
            return MaximizedPanel.Preview;
        }

        if (FilesHasFocus())
        {
            return MaximizedPanel.Files;
        }

        return MaximizedPanel.Content;
    }

    private void ResizeSessions(int width)
    {
        if (_modal || _disposed)
        {
            return;
        }

        _sessionsWidth = SessionSplitter.ClampWidth(width, Sessions.SuperView?.Viewport.Width ?? 80);
        ApplyLayout();
        RepaintGrids();
    }

    private void CommitSessionsWidth()
    {
        if (_manager is null)
        {
            return;
        }

        try
        {
            int? width = _sessionsWidth == SessionSplitter.DefaultWidth ? null : _sessionsWidth;
            _manager.SetSessionsWidth(width);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void ResizeFiles(int width)
    {
        if (_modal || _disposed)
        {
            return;
        }

        int available = Content.Viewport.Width > 0 ? Content.Viewport.Width : 80;
        WorkspaceLayout layout = CurrentLayout();
        if (layout.PreviewVisible)
        {
            int currentPreview = ContentWidths.Compute(layout, available, _filesWidth, _previewWidth).Preview;
            int minTerminal = Math.Min(FilesSplitter.MinimumTerminalWidth, (available + 2) / 3);
            int minFiles = Math.Min(FilesSplitter.MinimumFilesWidth, (available - minTerminal + 1) / 2);
            int maxFiles = Math.Max(minFiles, available - minTerminal - currentPreview);
            _filesWidth = Math.Clamp(width, minFiles, maxFiles);
        }
        else
        {
            _filesWidth = FilesSplitter.ClampWidth(width, available);
        }

        ApplyLayout();
        RepaintGrids();
    }

    private void CommitFilesWidth()
    {
        if (_manager is null)
        {
            return;
        }

        try
        {
            int? width = _filesWidth == FilesSplitter.DefaultWidth ? null : _filesWidth;
            _manager.SetFilesWidth(width);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void ResizePreview(int width)
    {
        if (_modal || _disposed)
        {
            return;
        }

        int available = Content.Viewport.Width > 0 ? Content.Viewport.Width : 80;
        WorkspaceLayout layout = CurrentLayout();
        if (layout.TerminalVisible && layout.FilesVisible)
        {
            int minTerminal = Math.Min(FilesSplitter.MinimumTerminalWidth, (available + 2) / 3);
            int minFiles = Math.Min(FilesSplitter.MinimumFilesWidth, (available - minTerminal + 1) / 2);
            int minPreview = Math.Min(PreviewSplitter.MinimumPreviewWidth, Math.Max(0, available - minTerminal - minFiles));
            int maxPreview = Math.Max(minPreview, available - minTerminal - minFiles);
            _previewWidth = Math.Clamp(width, minPreview, maxPreview);
        }
        else
        {
            _previewWidth = PreviewSplitter.ClampWidth(width, available);
        }

        ApplyLayout();
        RepaintGrids();
    }

    private void CommitPreviewWidth()
    {
        if (_manager is null)
        {
            return;
        }

        try
        {
            _manager.SetPreviewWidth(_previewWidth);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void ApplyLayout()
    {
        WorkspaceLayout layout = CurrentLayout();
        _sessionSplitter.Active = layout.SessionsVisible && layout.ContentVisible;
        _filesSplitter.Active = layout.TerminalVisible && layout.FilesVisible;
        _previewSplitter.Active = (layout.TerminalVisible || layout.FilesVisible) && layout.PreviewVisible;

        Sessions.Visible = layout.SessionsVisible;
        Sessions.X = 0;
        Sessions.Y = 0;
        Sessions.Width = layout.SessionsFill ? Dim.Fill() : layout.SessionsVisible
            ? Dim.Func(_ => SessionSplitter.ClampWidth(_sessionsWidth, Sessions.SuperView?.Viewport.Width ?? 80))
            : 0;
        Sessions.Height = Dim.Fill();

        Content.Visible = layout.ContentVisible;
        Content.X = layout.SessionsVisible && !layout.SessionsFill ? Pos.Right(Sessions) : 0;
        Content.Y = 0;
        Content.Width = layout.ContentVisible ? Dim.Fill() : 0;
        Content.Height = Dim.Fill();

        _terminal.Visible = layout.TerminalVisible;
        if (layout.TerminalVisible)
        {
            _terminal.X = 0;
            _terminal.Y = 0;
            _terminal.Width = !layout.FilesVisible && !layout.PreviewVisible
                ? Dim.Fill()
                : Dim.Func(_ => ContentWidths.Compute(layout, Content.Viewport.Width, _filesWidth, _previewWidth).Terminal);
            _terminal.Height = Dim.Fill();
        }
        else
        {
            _terminal.Width = 0;
        }

        _files.Visible = layout.FilesVisible;
        if (layout.FilesFill)
        {
            _files.X = 0;
            _files.Y = 0;
            _files.Width = Dim.Fill();
            _files.Height = Dim.Fill();
        }
        else if (layout.FilesVisible)
        {
            _files.X = layout.TerminalVisible ? Pos.Right(_terminal) : 0;
            _files.Y = 0;
            _files.Width = layout.PreviewVisible
                ? Dim.Func(_ => ContentWidths.Compute(layout, Content.Viewport.Width, _filesWidth, _previewWidth).Files)
                : Dim.Fill();
            _files.Height = Dim.Fill();
        }
        else
        {
            _files.Width = 0;
        }

        _preview.Visible = layout.PreviewVisible;
        if (layout.PreviewFill)
        {
            _preview.X = 0;
            _preview.Y = 0;
            _preview.Width = Dim.Fill();
            _preview.Height = Dim.Fill();
        }
        else if (layout.PreviewVisible)
        {
            _preview.X = layout.FilesVisible ? Pos.Right(_files) : Pos.Right(_terminal);
            _preview.Y = 0;
            _preview.Width = Dim.Fill();
            _preview.Height = Dim.Fill();
        }
        else
        {
            _preview.Width = 0;
        }

        _sessionsCaption.Maximized = _maximized == MaximizedPanel.Sessions;
        _contentCaption.Maximized = _maximized == MaximizedPanel.Content;
        _filesCaption.Maximized = _maximized == MaximizedPanel.Files;
        _previewCaption.Maximized = _maximized == MaximizedPanel.Preview;
        SetGridsLive(layout.TerminalVisible && _manager?.Focused is not null);
        UpdateSplitControls();

        if (Sessions.SuperView is { } parent)
        {
            parent.SetNeedsLayout();
            parent.Layout();
        }

        LayoutTerminalPanes();
        ResizeActive();
        if (layout.TerminalVisible)
        {
            RepaintGrids();
        }
    }

    private bool PreviewHasFocus() =>
        _preview.HasFocus || _markdown.HasFocus || _text.HasFocus;

    private void FocusPreview()
    {
        if (_markdown.Visible)
        {
            _markdown.SetFocus();
        }
        else if (_text.Visible)
        {
            _text.SetFocus();
        }
        else
        {
            _preview.SetFocus();
        }
    }

    private void FocusFiles()
    {
        // Focusing Files may select its first row. That is not a user request to
        // open Preview, especially just after toggling or restoring the layout.
        bool updating = _updating;
        _updating = true;
        try
        {
            if (_tree.Visible)
            {
                _tree.SetFocus();
            }
            else
            {
                _files.SetFocus();
            }
        }
        finally
        {
            _updating = updating;
        }
    }

    private void FocusTerminal()
    {
        CellGridView grid = ActiveGrid();
        if (grid.Visible)
        {
            grid.SetFocus();
        }
        else
        {
            _terminal.SetFocus();
        }
    }

    private void FocusPane()
    {
        if (Content.Visible)
        {
            if (_terminal.Visible)
            {
                FocusTerminal();
                return;
            }

            if (_files.Visible)
            {
                FocusFiles();
                return;
            }

            if (_preview.Visible)
            {
                FocusPreview();
                return;
            }
        }

        if (Sessions.Visible)
        {
            _list.SetFocus();
        }
    }

    private void ShowPreview(Session? session)
    {
        _shownScript = null;
        _previewFile = null;
        _previewVersion = null;
        if (session?.ShowingScriptOutput == true && session.Script is { } script)
        {
            _shownScript = script;
            UpdateScriptPreview(script, reset: true);
            return;
        }

        if (session is null)
        {
            _preview.Title = "Preview";
            ApplyPreview(new PreviewText.Content(PreviewText.Kind.None, "Select a file."));
            return;
        }

        _preview.Title = session.SelectedPath is { Length: > 0 } path
            ? "Preview  " + Path.GetFileName(path)
            : "Preview";

        if (session.SelectedPath is not null && !Workspace.IsInside(session.Cwd, session.SelectedPath))
        {
            ApplyPreview(new PreviewText.Content(PreviewText.Kind.None, "Outside the session directory."));
            return;
        }

        if (string.IsNullOrWhiteSpace(session.SelectedPath))
        {
            ApplyPreview(PreviewText.Read(session.SelectedPath));
            return;
        }

        _previewFile = new FileInfo(session.SelectedPath);
        UpdateFilePreview(session, reset: true);
    }

    private void UpdateFilePreview(Session session, bool reset = false)
    {
        if (_previewFile is not { } file)
        {
            return;
        }

        long now = Environment.TickCount64;
        if (!reset && now < _nextPreviewCheck)
        {
            return;
        }

        _nextPreviewCheck = now + 500;
        if (!Workspace.IsInside(session.Cwd, file.FullName))
        {
            _previewVersion = null;
            ApplyPreview(new PreviewText.Content(PreviewText.Kind.None, "Outside the session directory."), reset);
            return;
        }

        (DateTime Written, DateTime Created, long Length)? version;
        try
        {
            file.Refresh();
            version = file.Exists ? (file.LastWriteTimeUtc, file.CreationTimeUtc, file.Length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _previewVersion = null;
            ApplyPreview(new PreviewText.Content(PreviewText.Kind.None,
                ex is UnauthorizedAccessException ? "Cannot read this file." : ex.Message), reset);
            return;
        }

        if (!reset && version is not null && version == _previewVersion)
        {
            return;
        }

        PreviewText.Content content = PreviewText.Read(file.FullName);
        _previewVersion = content.Kind == PreviewText.Kind.None ? null : version;
        ApplyPreview(content, reset);
    }

    private void UpdateScriptPreview(ScriptRun script, bool reset = false)
    {
        if (!reset && _scriptVersion == script.Version)
        {
            return;
        }

        ScriptRun.Snapshot snapshot = script.Capture();
        _scriptVersion = snapshot.Version;
        _preview.Title = $"Output  {Path.GetFileName(script.Path)} · {snapshot.Status}";
        _markdown.Visible = false;
        _note.Visible = false;
        _text.Visible = true;
        _text.UpdateOutput(snapshot.Text, reset);
    }

    private void ApplyPreview(PreviewText.Content content, bool reset = true)
    {
        _markdown.Visible = content.Kind == PreviewText.Kind.Markdown;
        _text.Visible = content.Kind == PreviewText.Kind.Text;
        _note.Visible = !_markdown.Visible && !_text.Visible;
        if (_markdown.Visible)
        {
            _markdown.UpdateContent(content.Text, reset);
        }

        if (_text.Visible)
        {
            _text.UpdateContent(content.Text, reset);
        }

        if (_note.Visible)
        {
            _note.Text = content.Text;
        }
    }

    private void ClearTree()
    {
        _updating = true;
        _root = "";
        _tree.ClearObjects();
        _updating = false;
        _tree.Visible = true;
        _filesNote.Visible = false;
    }

    private void RefreshLabels()
    {
        if (_manager is null)
        {
            return;
        }

        _updating = true;
        while (_labels.Count > 0)
        {
            _labels.RemoveAt(_labels.Count - 1);
        }

        for (int i = 0; i < _manager.Sessions.Count; i++)
        {
            _labels.Add(RowText(_manager.Sessions[i], i));
        }

        if (_manager.Sessions.Count > 0)
        {
            _list.SelectedItem = _manager.FocusedIndex;
        }

        _updating = false;
    }

    private string RowText(Session session, int index)
    {
        string label = Numbered(session.ListLabel, index);
        bool active = _manager is not null && index == _manager.FocusedIndex;
        if (!active)
        {
            label = ActivityLabel(label, _unseen.Contains(session), session.HasAttention);
        }

        return SessionRow(label, _list.Viewport.Width, active,
            session.IsBusy ? Spinner.Glyph(Environment.TickCount64) : null);
    }

    private void SyncLabel(int index)
    {
        if (_manager is null || index < 0 || index >= _labels.Count)
        {
            return;
        }

        string label = RowText(_manager.Sessions[index], index);
        if (_labels[index] != label)
        {
            _labels[index] = label;
        }
    }

    /// <summary>
    /// The content frame title is the session name. Keep the busy indicator on the session row
    /// so border title changes do not redraw the session panels on every tick.
    /// </summary>
    private void RefreshWindowTitle()
    {
        string title = _manager?.Focused is Session session ? session.WindowTitle : "Session";
        if (Content.Title != title)
        {
            Content.Title = title;
        }
    }

    private void UpdateStatus()
    {
    }

    private void HoldModal()
    {
        _modal = true;
        foreach (CellGridView grid in _paneGrids)
        {
            grid.Covered = true;
            grid.Repaint();
        }
    }

    private void ReleaseModal()
    {
        _modal = false;
        foreach (CellGridView grid in _paneGrids)
        {
            grid.Covered = false;
            grid.Repaint();
        }
    }

    private void ResizeActive()
    {
        foreach (CellGridView grid in _paneGrids)
        {
            if (grid.Live && grid.Session is TerminalSession session && grid.Viewport.Width > 1 && grid.Viewport.Height > 1)
            {
                session.Resize(grid.Viewport.Width, grid.Viewport.Height);
            }
        }
    }

    private void RepaintGrids()
    {
        foreach (CellGridView grid in _paneGrids)
        {
            grid.Repaint();
        }
    }

    private void SetGridsLive(bool live)
    {
        foreach (CellGridView grid in _paneGrids)
        {
            grid.Live = live;
        }
    }

    private CellGridView ActiveGrid()
    {
        foreach (CellGridView grid in _paneGrids)
        {
            if (grid.HasFocus)
            {
                return grid;
            }
        }

        if (_manager?.Focused is Session session
            && session.ActivePaneIndex >= 0
            && session.ActivePaneIndex < _paneGrids.Count)
        {
            return _paneGrids[session.ActivePaneIndex];
        }

        return _grid;
    }

    private bool AnyGridHasFocus()
    {
        foreach (CellGridView grid in _paneGrids)
        {
            if (grid.HasFocus)
            {
                return true;
            }
        }

        return false;
    }

    private void OnGridFocusChanged(CellGridView grid, bool hasFocus)
    {
        if (!hasFocus || _manager?.Focused is not Session session)
        {
            return;
        }

        int index = _paneGrids.IndexOf(grid);
        if (index < 0 || index >= session.Panes.Count)
        {
            return;
        }

        session.SetActivePane(index);
        RefreshPaneHeaders(session);
    }

    private void FocusSplitPane(int index)
    {
        if (_manager?.Focused is not Session session || index < 0 || index >= session.Panes.Count)
        {
            return;
        }

        session.SetActivePane(index);
        RefreshPaneHeaders(session);
        if (index < _paneGrids.Count && _paneGrids[index].Visible)
        {
            _paneGrids[index].SetFocus();
        }
    }

    private void SyncTerminalPanes()
    {
        Session? session = _manager?.Focused;
        int targetCount = session?.Panes.Count ?? 0;

        // Tear down extra grids, headers, and dividers cleanly when shrinking or clearing.
        for (int i = _paneGrids.Count - 1; i >= Math.Max(1, targetCount); i--)
        {
            CellGridView extra = _paneGrids[i];
            extra.Session = null;
            _terminal.Remove(extra);
            extra.Dispose();
            _paneGrids.RemoveAt(i);
        }

        int targetHeaders = targetCount > 1 ? targetCount : 0;
        for (int i = _paneHeaders.Count - 1; i >= targetHeaders; i--)
        {
            TerminalPaneHeader header = _paneHeaders[i];
            _terminal.Remove(header);
            header.Dispose();
            _paneHeaders.RemoveAt(i);
        }

        int targetDividers = Math.Max(0, targetCount - 1);
        for (int i = _paneDividers.Count - 1; i >= targetDividers; i--)
        {
            TerminalDivider divider = _paneDividers[i];
            divider.CancelDrag();
            _terminal.Remove(divider);
            divider.Dispose();
            _paneDividers.RemoveAt(i);
        }

        if (session is null || targetCount == 0)
        {
            _grid.Session = null;
            _grid.Live = false;
            _grid.Visible = false;
            _grid.X = 0;
            _grid.Y = 0;
            _grid.Width = Dim.Fill();
            _grid.Height = Dim.Fill();
            _hint.Visible = true;
            UpdateSplitControls();
            return;
        }

        Scheme chrome = HostTheme.Scheme();
        while (_paneGrids.Count < targetCount)
        {
            var extra = new CellGridView(HandleChord, StartFromGridEnter, CopyText, OpenLink, HandleIdleGridKey);
            extra.HasFocusChanged += (_, args) => OnGridFocusChanged(extra, args.NewValue);
            ApplyScheme(extra, chrome);
            _paneGrids.Add(extra);
            _terminal.Add(extra);
        }

        while (_paneHeaders.Count < targetHeaders)
        {
            int paneIndex = _paneHeaders.Count;
            var header = new TerminalPaneHeader(paneIndex, FocusSplitPane, CloseSplitPane);
            ApplyScheme(header, chrome);
            _paneHeaders.Add(header);
            _terminal.Add(header);
        }

        while (_paneDividers.Count < targetDividers)
        {
            int dividerIndex = _paneDividers.Count;
            var divider = new TerminalDivider(dividerIndex, BeginSplitDrag, DragSplitDivider);
            ApplyScheme(divider, chrome);
            _paneDividers.Add(divider);
            _terminal.Add(divider);
        }

        _hint.Visible = false;
        bool live = Content.Visible && _terminal.Visible;
        for (int i = 0; i < targetCount; i++)
        {
            _paneGrids[i].Visible = true;
            _paneGrids[i].Session = session.Panes[i].Terminal;
            _paneGrids[i].Live = live;
            _paneGrids[i].Covered = _modal;
        }

        for (int i = 0; i < _paneHeaders.Count; i++)
        {
            _paneHeaders[i].PaneIndex = i;
        }

        for (int i = 0; i < _paneDividers.Count; i++)
        {
            _paneDividers[i].DividerIndex = i;
        }

        RefreshPaneHeaders(session);
        UpdateSplitControls();
        LayoutTerminalPanes();
    }

    private void RefreshPaneHeaders(Session session)
    {
        for (int i = 0; i < _paneHeaders.Count && i < session.Panes.Count; i++)
        {
            string label = $"{i + 1}  {session.Panes[i].DisplayName(session.Name)}";
            _paneHeaders[i].Label = label;
            _paneHeaders[i].Active = i == session.ActivePaneIndex;
        }
    }

    private void UpdateSplitControls()
    {
        Session? session = _manager?.Focused;
        bool show = session is not null
            && Content.Visible
            && _terminal.Visible;
        bool visibilityChanged = _splitControls.Visible != show;
        _splitControls.Visible = show;
        _splitControls.CanClose = session is { IsSplit: true };
        if (visibilityChanged)
        {
            _splitControls.SuperView?.SetNeedsDraw();
        }
    }

    private void LayoutTerminalPanes()
    {
        if (_layingOutPanes)
        {
            return;
        }

        _layingOutPanes = true;
        try
        {
            Session? session = _manager?.Focused;
            if (session is null || session.Panes.Count <= 1 || _paneGrids.Count <= 1)
            {
                _grid.X = 0;
                _grid.Y = _resumePromptShown ? 1 : 0;
                _grid.Width = Dim.Fill();
                _grid.Height = Dim.Fill();
                if (_terminal.Viewport.Width > 0)
                {
                    _terminal.SetNeedsLayout();
                    _terminal.Layout();
                }

                return;
            }

            int count = Math.Min(session.Panes.Count, _paneGrids.Count);
            int totalWidth = _terminal.Viewport.Width;
            if (totalWidth <= 0)
            {
                totalWidth = Math.Max(80, (count * TerminalSplitter.MinimumPaneWidth) + count - 1);
            }

            int[] widths = TerminalSplitter.ComputeWidths(session.PaneWeights, totalWidth);
            int x = 0;
            for (int i = 0; i < count; i++)
            {
                int width = widths[i];
                if (i < _paneHeaders.Count)
                {
                    _paneHeaders[i].X = x;
                    _paneHeaders[i].Y = 0;
                    _paneHeaders[i].Width = width;
                    _paneHeaders[i].Height = 1;
                }

                _paneGrids[i].X = x;
                _paneGrids[i].Y = 1;
                _paneGrids[i].Width = width;
                _paneGrids[i].Height = Dim.Fill();
                x += width;

                if (i < count - 1 && i < _paneDividers.Count)
                {
                    _paneDividers[i].X = x;
                    _paneDividers[i].Y = 0;
                    _paneDividers[i].Width = 1;
                    _paneDividers[i].Height = Dim.Fill();
                    x += 1;
                }
            }

            _terminal.SetNeedsLayout();
            _terminal.Layout();
        }
        finally
        {
            _layingOutPanes = false;
        }
    }

    private (int LeftWidth, int RightWidth, double PairWeight) BeginSplitDrag(int dividerIndex)
    {
        if (_manager?.Focused is not Session session || dividerIndex < 0 || dividerIndex + 1 >= session.Panes.Count)
        {
            return (0, 0, 0);
        }

        int totalWidth = _terminal.Viewport.Width > 0 ? _terminal.Viewport.Width : 80;
        int[] widths = TerminalSplitter.ComputeWidths(session.PaneWeights, totalWidth);
        double pairWeight = session.PaneWeights[dividerIndex] + session.PaneWeights[dividerIndex + 1];
        return (widths[dividerIndex], widths[dividerIndex + 1], pairWeight);
    }

    private void DragSplitDivider(int dividerIndex, int leftStartWidth, int rightStartWidth, double pairWeight, int deltaColumns)
    {
        if (_modal || _disposed || _manager?.Focused is not Session session)
        {
            return;
        }

        if (dividerIndex < 0 || dividerIndex + 1 >= session.Panes.Count)
        {
            return;
        }

        (double leftWeight, double rightWeight) = TerminalSplitter.DragWeights(
            leftStartWidth, rightStartWidth, pairWeight, deltaColumns);
        session.SetAdjacentWeights(dividerIndex, leftWeight, rightWeight);
        LayoutTerminalPanes();
        ResizeActive();
        RepaintGrids();
    }

    private int Columns() => _grid.Viewport.Width > 1 ? _grid.Viewport.Width : 80;

    private int Rows() => _grid.Viewport.Height > 1 ? _grid.Viewport.Height : 24;

    private string SuggestName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            name = "session";
        }

        var taken = _manager!.Sessions.Select(session => session.Name).ToHashSet(StringComparer.Ordinal);
        if (!taken.Contains(name))
        {
            return name;
        }

        for (int i = 2; ; i++)
        {
            string candidate = name + " " + i;
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private bool Tick()
    {
        if (_disposed)
        {
            return false;
        }

        if (_modal || _manager is null)
        {
            return true;
        }

        if (_statusUntil != 0 && Environment.TickCount64 >= _statusUntil)
        {
            _statusUntil = 0;
            _copyToast.Visible = false;
            if (_commands.Text == _statusNote)
            {
                PaintFooter();
            }
        }

        PollActivity();

        if (_manager.Focused is { ShowingScriptOutput: true, Script: { } script }
            && ReferenceEquals(script, _shownScript) && _preview.Visible)
        {
            UpdateScriptPreview(script);
        }
        else if (_manager.Focused is { ShowingScriptOutput: false } session && _preview.Visible)
        {
            UpdateFilePreview(session);
        }

        UpdateStatus();
        ResizeActive();
        bool anyTerminal = _paneGrids.Any(grid => grid.Session is not null);
        if (!anyTerminal)
        {
            return true;
        }

        int phase = (int)(Environment.TickCount64 / 500);
        if (phase != _blinkPhase)
        {
            _blinkPhase = phase;
            bool cursorOn = phase % 2 == 0;
            foreach (CellGridView grid in _paneGrids)
            {
                grid.Blink(cursorOn);
            }
        }

        return true;
    }

    internal void PollActivity()
    {
        if (_manager is null)
        {
            return;
        }

        NoteActivity();
        for (int i = 0; i < _manager.Sessions.Count && i < _labels.Count; i++)
        {
            SyncLabel(i);
        }
    }

    private void NoteStarted(Session session, TerminalPane? pane = null)
    {
        TerminalSession? terminal = pane is not null ? pane.Terminal : session.Terminal;
        if (terminal is not null)
        {
            terminal.ConsumeDirty();
            terminal.ConsumeAttention();
        }

        _unseen.Remove(session);
        session.HasAttention = false;
        _bellThrottle.Forget(session.Id);
        _quietUntil[session] = Environment.TickCount64 + 1000;
    }

    private void Forget(Session session)
    {
        _unseen.Remove(session);
        session.HasAttention = false;
        _bellThrottle.Forget(session.Id);
        _quietUntil.Remove(session);
    }

    private void NoteActivity()
    {
        if (_manager is null)
        {
            return;
        }

        Session? focused = _manager.Focused;
        long now = Environment.TickCount64;
        foreach (Session session in _manager.Sessions)
        {
            bool quiet = _quietUntil.TryGetValue(session, out long until) && now < until;
            foreach (TerminalPane pane in session.Panes)
            {
                if (pane.Terminal is not TerminalSession terminal)
                {
                    continue;
                }

                PtySignal signals = terminal.ConsumeAttention();
                if (ReferenceEquals(session, focused))
                {
                    continue;
                }

                if (signals != PtySignal.None)
                {
                    session.HasAttention = true;
                    if (_bellThrottle.TryAcquire(session.Id, now))
                    {
                        ForwardBellToHost();
                    }
                }

                if (quiet)
                {
                    terminal.ConsumeDirty();
                    continue;
                }

                if (terminal.IsDirty)
                {
                    _unseen.Add(session);
                    terminal.ConsumeDirty();
                }
            }
        }
    }

    private void ForwardBellToHost()
    {
        if (_forwardBell is not null)
        {
            _forwardBell();
            return;
        }

        if (Console.IsOutputRedirected)
        {
            return;
        }

        try
        {
            _app.Driver?.WriteRaw("\a");
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// Runs before Terminal.Gui reads <see cref="Application.MaximumIterationsPerSecond"/> and
    /// before it draws. The cap chosen here is the sleep after this iteration. A queued key or
    /// fresh output on the visible terminal selects the fast cap, so the echo is not left behind
    /// an idle sleep. A hidden or covered terminal does not keep the loop awake.
    /// </summary>
    private void OnIteration(object? sender, EventArgs<IApplication?> args)
    {
        if (_disposed)
        {
            return;
        }

        long now = Environment.TickCount64;
        bool showOutput = !_modal
            && Content.Visible
            && _terminal.Visible;
        bool anyDirty = false;
        bool anySynchronized = false;
        if (showOutput)
        {
            foreach (CellGridView grid in _paneGrids)
            {
                if (grid.Visible && grid.Live && grid.Session is { IsDirty: true } active)
                {
                    anyDirty = true;
                    if (active.InSynchronizedUpdate)
                    {
                        anySynchronized = true;
                    }
                }
            }
        }

        bool busy = anyDirty || PendingInput.Any(_app);
        WakeDecision pace = WakePace.Choose(now, busy, _fastUntil);
        _fastUntil = pace.FastUntil;
        if (Application.MaximumIterationsPerSecond != pace.PerSecond)
        {
            Application.MaximumIterationsPerSecond = pace.PerSecond;
        }

        if (!anyDirty)
        {
            return;
        }

        if (_pacer.ShouldPaint(now, anySynchronized))
        {
            foreach (CellGridView grid in _paneGrids)
            {
                if (grid.Visible && grid.Live && grid.Session is { IsDirty: true } active)
                {
                    active.ConsumeDirty();
                    grid.SetNeedsDraw();
                }
            }
        }
    }

    private void Wire(View view)
    {
        view.KeyDown += (_, key) =>
        {
            if (HandleChord(key))
            {
                key.Handled = true;
                return;
            }
        };
    }

    /// <summary>Matches a typed name, or the leading session number, against a numbered row.</summary>
    private sealed class SessionNameMatcher : ICollectionNavigatorMatcher
    {
        public bool IsCompatibleKey(Key key)
        {
            Rune rune = key.AsRune;
            return rune != default && !Rune.IsControl(rune) && !key.IsAlt && !key.IsCtrl;
        }

        public bool IsMatch(string search, object value)
        {
            string full = value?.ToString() ?? "";
            return full.StartsWith(search, StringComparison.OrdinalIgnoreCase)
                || SearchText(full).StartsWith(search, StringComparison.OrdinalIgnoreCase);
        }
    }

    private sealed class SessionList : ListView
    {
        private readonly SessionScreen _screen;

        internal SessionList(SessionScreen screen) => _screen = screen;

        protected override bool OnKeyDown(Key key)
        {
            if (_screen.HandleChord(key))
            {
                key.Handled = true;
                return true;
            }

            if (key == Key.Enter)
            {
                _screen.OpenFocused();
                key.Handled = true;
                return true;
            }

            if (_screen.HasActiveResumePrompt && IsFreshShellKey(key))
            {
                _screen.OpenFocused(resume: false);
                key.Handled = true;
                return true;
            }

            if (key == Key.CursorUp.WithAlt && !key.IsCtrl && !key.IsShift)
            {
                _screen.MoveFocused(-1);
                key.Handled = true;
                return true;
            }

            if (key == Key.CursorDown.WithAlt && !key.IsCtrl && !key.IsShift)
            {
                _screen.MoveFocused(1);
                key.Handled = true;
                return true;
            }

            return base.OnKeyDown(key);
        }

        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)
                && mouse.Position is { } position
                && Viewport.Width > 1
                && (int)position.X >= Viewport.Width - 1)
            {
                int row = Viewport.Y + (int)position.Y;
                if (SelectedItem == row)
                {
                    _screen.CloseSelected();
                    return true;
                }
            }

            bool handled = base.OnMouseEvent(mouse);
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked)
                && mouse.Position is { } click
                && (Viewport.Width <= 1 || (int)click.X < Viewport.Width - 1))
            {
                int row = Viewport.Y + (int)click.Y;
                if (SelectedItem == row)
                {
                    _screen.OpenFocused();
                    return true;
                }
            }

            return handled;
        }
    }

    private sealed class FileTree : TreeView<FileNode>
    {
        private readonly SessionScreen _screen;

        internal FileTree(SessionScreen screen, ITreeBuilder<FileNode> builder)
            : base(builder) => _screen = screen;

        protected override bool OnKeyDown(Key key)
        {
            if (_screen.HandleChord(key))
            {
                key.Handled = true;
                return true;
            }

            return base.OnKeyDown(key);
        }
    }
}
