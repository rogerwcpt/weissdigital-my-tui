using MyTui.UI;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace MyTui.Tests;

public class FolderDialogTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("my-tui-folder").FullName;

    public FolderDialogTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "alpha", "nested"));
        Directory.CreateDirectory(Path.Combine(_root, "beta"));
    }

    [Fact]
    public void RightEntersTheSelectedFolderWithoutAcceptingTheDialog()
    {
        using var dialog = Create(_root);
        var table = Table(dialog);
        Select(table, "alpha");

        Assert.True(table.NewKeyDownEvent(Key.CursorRight));

        Assert.Equal(Path.Combine(_root, "alpha"), dialog.Path);
        Assert.True(HasRow(table, "nested"));
        Assert.True(dialog.Canceled);
        Assert.True(table.HasFocus);
    }

    [Fact]
    public void LeftGoesUpFromTheCurrentFolderNotTheSelectedChild()
    {
        using var dialog = Create(Path.Combine(_root, "alpha"));
        var table = Table(dialog);
        Select(table, "nested");
        Assert.Equal(Path.Combine(_root, "alpha", "nested"), dialog.Path);

        Assert.True(table.NewKeyDownEvent(Key.CursorLeft));

        Assert.Equal(_root, dialog.Path);
        Assert.True(HasRow(table, "beta"));
        Assert.True(dialog.Canceled);
        Assert.True(table.HasFocus);
    }

    [Fact]
    public void LeftAtTheFilesystemRootDoesNothing()
    {
        string root = Path.GetPathRoot(_root)!;
        using var dialog = Create(root);
        var table = Table(dialog);

        Assert.True(table.NewKeyDownEvent(Key.CursorLeft));

        Assert.Equal(root, dialog.Path);
        Assert.True(dialog.Canceled);
    }

    [Fact]
    public void RightOnTheParentEntryNavigatesWithoutAcceptingTheDialog()
    {
        using var dialog = Create(Path.Combine(_root, "beta"));
        var table = Table(dialog);
        Assert.True(table.NewKeyDownEvent(Key.CursorRight));

        // The only entry is "..", so Right follows it just like Enter.
        Assert.Equal(_root, dialog.Path);
        Assert.True(dialog.Canceled);
    }

    [Fact]
    public void UpAndDownStillChangeTheSelectedRow()
    {
        using var dialog = Create(_root);
        var table = Table(dialog);
        Select(table, "alpha");
        int row = table.Value!.SelectedCell.Y;

        Assert.True(table.NewKeyDownEvent(Key.CursorDown));
        Assert.Equal(row + 1, table.Value!.SelectedCell.Y);
        Assert.True(table.NewKeyDownEvent(Key.CursorUp));
        Assert.Equal(row, table.Value!.SelectedCell.Y);
    }

    [Fact]
    public void LeftAndRightInThePathFieldStillMoveTheCursor()
    {
        using var dialog = Create(_root);
        var path = dialog.SubViews.OfType<TextField>().Single(field => field.Text == _root);
        path.SetFocus();
        path.MoveEnd();
        int end = path.InsertionPoint;

        Assert.True(path.NewKeyDownEvent(Key.CursorLeft));
        Assert.Equal(end - 1, path.InsertionPoint);
        Assert.True(path.NewKeyDownEvent(Key.CursorRight));
        Assert.Equal(end, path.InsertionPoint);
        Assert.Equal(_root, dialog.Path);
    }

    [Fact]
    public void GotoButtonDoesNotAcceptTheFolderBrowser()
    {
        using var dialog = Create(_root);
        Button go = Assert.Single(dialog.Buttons, button => button.Text == "Goto folder");
        Assert.False(go.IsDefault);
        Assert.NotSame(go, dialog.DefaultAcceptView);
        Assert.Single(dialog.Buttons, button => button.IsDefault);

        go.InvokeCommand(Command.Accept);

        Assert.True(dialog.Canceled);
        Assert.Equal(_root, dialog.Path);
    }

    [Fact]
    public void OriginalOpenButtonStillAcceptsTheFolderBrowser()
    {
        using var dialog = Create(_root);

        dialog.DefaultAcceptView!.InvokeCommand(Command.Accept);

        Assert.False(dialog.Canceled);
        Assert.Equal(_root, dialog.Path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GotoNavigatesToAPastedPathWithoutAcceptingTheBrowser(bool escaped)
    {
        if (escaped && OperatingSystem.IsWindows())
        {
            return;
        }

        string target = Directory.CreateDirectory(Path.Combine(_root, "Mobile Documents", "com~apple~CloudDocs")).FullName;
        Directory.CreateDirectory(Path.Combine(target, "Victoria"));
        using var browser = Create(_root);
        using IApplication app = Application.Create();
        using var prompt = FolderDialog.CreateGotoDialog(browser, app);
        prompt.BeginInit();
        prompt.EndInit();
        TextField path = Assert.Single(prompt.SubViews.OfType<TextField>());
        path.Text = escaped ? $"\"{target.Replace(" ", "\\ ").Replace("~", "\\~")}\"" : target;

        Assert.True(path.NewKeyDownEvent(Key.Enter));

        Assert.Equal(target, browser.Path);
        Assert.True(HasRow(Table(browser), "Victoria"));
        Assert.True(browser.Canceled);
    }

    [Fact]
    public void GotoCanRecoverFromAnInvalidPath()
    {
        using var browser = Create(_root);
        using IApplication app = Application.Create();
        using var prompt = FolderDialog.CreateGotoDialog(browser, app);
        prompt.BeginInit();
        prompt.EndInit();
        TextField path = Assert.Single(prompt.SubViews.OfType<TextField>());
        Button go = prompt.Buttons.Single(button => button.Text == "Go");
        path.Text = Path.Combine(_root, "missing");
        go.InvokeCommand(Command.Accept);
        Assert.True(prompt.Canceled);

        path.Text = Path.Combine(_root, "alpha");
        go.InvokeCommand(Command.Accept);

        Assert.Equal(Path.Combine(_root, "alpha"), browser.Path);
        Assert.False(prompt.Canceled);
        Assert.True(HasRow(Table(browser), "nested"));
        Assert.True(browser.Canceled);
    }

    [Theory]
    [InlineData("")]
    [InlineData("missing")]
    [InlineData("file.txt")]
    public void GotoRejectsInvalidPathsAndKeepsTheCurrentFolder(string name)
    {
        File.WriteAllText(Path.Combine(_root, "file.txt"), "");
        using var browser = Create(_root);
        using IApplication app = Application.Create();
        using var prompt = FolderDialog.CreateGotoDialog(browser, app);
        prompt.BeginInit();
        prompt.EndInit();
        TextField path = Assert.Single(prompt.SubViews.OfType<TextField>());
        path.Text = name.Length == 0 ? "" : Path.Combine(_root, name);

        prompt.Buttons.Single(button => button.Text == "Go").InvokeCommand(Command.Accept);

        Assert.Equal(_root, browser.Path);
        Assert.Contains(prompt.SubViews.OfType<Label>(), label => label.Text == "Path is not a directory.");
        Assert.True(path.HasFocus);
        Assert.True(prompt.Canceled);
        Assert.True(browser.Canceled);
    }

    [Fact]
    public void CancelingGotoLeavesTheBrowserUnchanged()
    {
        using var browser = Create(_root);
        using IApplication app = Application.Create();
        using var prompt = FolderDialog.CreateGotoDialog(browser, app);
        prompt.BeginInit();
        prompt.EndInit();
        Assert.Single(prompt.SubViews.OfType<TextField>()).Text = Path.Combine(_root, "beta");

        prompt.Buttons.Single(button => button.Text == "Cancel").InvokeCommand(Command.Accept);

        Assert.Equal(_root, browser.Path);
        Assert.True(browser.Canceled);
    }

    private static OpenDialog Create(string start)
    {
        var dialog = FolderDialog.Create(start);
        dialog.BeginInit();
        dialog.EndInit();
        Table(dialog).SetFocus();
        return dialog;
    }

    private static TableView Table(OpenDialog dialog) =>
        dialog.SubViews.SelectMany(view => view.SubViews).OfType<TableView>().Single();

    private static bool HasRow(TableView table, string name) =>
        Enumerable.Range(0, table.Table!.Rows)
            .Any(row => table.Table[row, 0].ToString()!.EndsWith(name, StringComparison.Ordinal));

    private static void Select(TableView table, string name)
    {
        int row = Enumerable.Range(0, table.Table!.Rows)
            .Single(row => table.Table[row, 0].ToString()!.EndsWith(name, StringComparison.Ordinal));
        table.SetSelection(0, row, false);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
