using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.UI;

internal static class FolderDialog
{
    internal static OpenDialog Create(string? start, string? title = null)
    {
        var dialog = new OpenDialog
        {
            Title = string.IsNullOrEmpty(title) ? "Open Folder" : title,
            OpenMode = OpenMode.Directory,
            AllowsMultipleSelection = false,
            MustExist = true,
        };
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start))
        {
            dialog.Path = start;
        }

        var table = dialog.SubViews.SelectMany(view => view.SubViews).OfType<TableView>().Single();
        table.KeyDown += (_, key) => Navigate(table, key);
        Button? accept = dialog.Buttons.FirstOrDefault(button => button.IsDefault);
        var go = new Button { Text = "Goto folder" };
        go.Accepting += (_, args) =>
        {
            args.Handled = true;
            if (dialog.App is not { } app)
            {
                return;
            }

            using var prompt = CreateGotoDialog(dialog, app);
            app.Run(prompt);
            table.SetFocus();
        };
        dialog.AddButton(go);
        go.IsDefault = false;
        if (accept is not null)
        {
            accept.IsDefault = true;
            dialog.DefaultAcceptView = accept;
        }

        return dialog;
    }

    internal static Dialog CreateGotoDialog(OpenDialog browser, IApplication app)
    {
        var dialog = new Dialog
        {
            Title = "Goto folder",
            Width = 68,
            Height = 8,
        };
        var label = new Label { Text = "Path", X = 0, Y = 0, CanFocus = false };
        var path = new TextField
        {
            Text = browser.Path ?? "",
            X = 6,
            Y = 0,
            Width = Dim.Fill(),
        };
        var error = new Label
        {
            X = 0,
            Y = 2,
            Width = Dim.Fill(),
            Height = 2,
            CanFocus = false,
        };
        dialog.Add(label, path, error);
        dialog.Accepting += (_, args) =>
        {
            string directory = SessionDialog.NormalizeCwd(path.Text);
            if (!Directory.Exists(directory))
            {
                error.Text = "Path is not a directory.";
                args.Handled = true;
                dialog.Result = null;
                path.SetFocus();
                return;
            }

            browser.Path = Path.GetFullPath(directory);
        };
        dialog.AddButton(new Button { Text = "Cancel" });
        dialog.AddButton(new Button { Text = "Go", IsDefault = true });
        CloseDialog.CancelOnEsc(dialog, app);
        dialog.Initialized += (_, _) =>
        {
            path.SetFocus();
            path.SelectAll();
        };
        return dialog;
    }

    private static void Navigate(TableView table, Key key)
    {
        if (key != Key.CursorLeft && key != Key.CursorRight)
        {
            return;
        }

        key.Handled = true;
        if (table.Table is not { Rows: > 0 } source || table.Value is null)
        {
            return;
        }

        if (key == Key.CursorLeft)
        {
            // Use the dialog's parent entry, not Path (which can name the selected child).
            int parent = Enumerable.Range(0, source.Rows)
                .FirstOrDefault(row => source[row, 0]?.ToString() == "..", -1);
            if (parent < 0)
            {
                return;
            }

            table.SetSelection(0, parent, false);
        }

        // This dialog lists directories only; Accept navigates without closing it.
        table.InvokeCommand(Command.Accept);
    }

    internal static string? Ask(IApplication app, string? start, string? title = null)
    {
        var dialog = Create(start, title);
        dialog.KeyDown += (_, key) =>
        {
            if (key == Key.Esc)
            {
                app.RequestStop(dialog);
                key.Handled = true;
            }
        };
        try
        {
            app.Run(dialog);
            if (dialog.Canceled || string.IsNullOrEmpty(dialog.Path) || !Directory.Exists(dialog.Path))
            {
                return null;
            }

            return Path.GetFullPath(dialog.Path);
        }
        finally
        {
            dialog.Dispose();
        }
    }
}
