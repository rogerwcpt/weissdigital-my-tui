using System.Text;
using MyTui.Sessions;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace MyTui.UI;

internal readonly record struct SessionDraft(string Name, string Cwd, string Command, string Args);

internal static class SessionDialog
{
    internal readonly record struct Elements(
        Dialog Dialog,
        TextField Name,
        TextField Cwd,
        Button Browse,
        TextField Command,
        TextField Args,
        Label Error)
    {
        internal SessionDraft? Draft() =>
            Dialog.Canceled || Dialog.Result != 1
                ? null
                : new SessionDraft(
                    Read(Name),
                    NormalizeCwd(Read(Cwd)),
                    Read(Command),
                    Read(Args));
    }

    internal static SessionDraft? Ask(
        IApplication app,
        string title,
        SessionDraft initial,
        string accept,
        bool mustResolve)
    {
        Elements elements = Create(
            app,
            title,
            initial,
            accept,
            mustResolve,
            start => FolderDialog.Ask(app, start, "Select folder"));

        try
        {
            app.Run(elements.Dialog);
            return elements.Draft();
        }
        finally
        {
            elements.Dialog.Dispose();
        }
    }

    internal static Elements Create(
        IApplication app,
        string title,
        SessionDraft initial,
        string accept,
        bool mustResolve,
        Func<string?, string?>? browseFolder = null)
    {
        var dialog = new Dialog
        {
            Title = title,
            Width = 72,
            Height = 14,
        };
        var name = Field(0, "Name", initial.Name);
        var browse = new Button
        {
            Text = "Browse",
            X = Pos.AnchorEnd(),
            Y = 2,
        };
        var cwd = Field(2, "Cwd", initial.Cwd, Dim.Fill(Dim.Width(browse) + 1));
        var command = Field(4, "Command", initial.Command);
        var args = Field(6, "Args", initial.Args);
        var error = new Label
        {
            X = 0,
            Y = 8,
            Width = Dim.Fill(),
            Height = 2,
            CanFocus = false,
            Text = "",
        };

        bool selectCwdOnFocus = true;
        cwd.Input.HasFocusChanged += (_, focusEvent) =>
        {
            if (focusEvent.NewValue && selectCwdOnFocus)
            {
                cwd.Input.SelectAll();
            }
        };

        browse.Accepting += (_, browseEvent) =>
        {
            browseEvent.Handled = true;
            Func<string?, string?> pick = browseFolder ?? (start => FolderDialog.Ask(app, start, "Select folder"));
            string? selected = pick(BrowseStart(Read(cwd.Input), initial.Cwd));
            if (!string.IsNullOrWhiteSpace(selected))
            {
                cwd.Input.Text = selected;
                error.Text = "";
            }

            selectCwdOnFocus = false;
            try
            {
                cwd.Input.SetFocus();
                cwd.Input.ClearAllSelection();
                cwd.Input.MoveEnd();
            }
            finally
            {
                selectCwdOnFocus = true;
            }
        };

        dialog.Add(
            name.Label, name.Input,
            cwd.Label, cwd.Input, browse,
            command.Label, command.Input,
            args.Label, args.Input,
            error);

        string? Problem()
        {
            if (Read(name.Input).Length == 0)
            {
                return "Name is empty.";
            }

            if (Read(command.Input).Length == 0)
            {
                return "Command is empty.";
            }

            if (!Directory.Exists(NormalizeCwd(Read(cwd.Input))))
            {
                return "cwd is not a directory.";
            }

            if (mustResolve && CommandLine.Resolve(Read(command.Input)) is null)
            {
                return "Command was not found.";
            }

            return null;
        }

        dialog.Accepting += (_, argsEvent) =>
        {
            if (dialog.Result == 0)
            {
                return;
            }

            string? problem = Problem();
            if (problem is null)
            {
                return;
            }

            error.Text = problem;
            dialog.Result = null;
            argsEvent.Handled = true;
        };

        dialog.AddButton(new Button { Text = "Cancel" });
        dialog.AddButton(new Button { Text = accept });
        CloseDialog.CancelOnEsc(dialog, app);
        dialog.Initialized += (_, _) =>
        {
            name.Input.SetFocus();
            name.Input.SelectAll();
        };

        return new Elements(dialog, name.Input, cwd.Input, browse, command.Input, args.Input, error);
    }

    internal static string? AskName(
        IApplication app,
        string initial,
        string title = "Rename session",
        Func<string, string?>? validate = null,
        string accept = "Rename")
    {
        var dialog = new Dialog
        {
            Title = title,
            Width = 52,
            Height = 7,
        };
        var name = Field(0, "Name", initial);
        var error = new Label
        {
            X = 0,
            Y = 2,
            Width = Dim.Fill(),
            Height = 1,
            CanFocus = false,
            Text = "",
        };
        dialog.Add(name.Label, name.Input, error);
        dialog.Accepting += (_, args) =>
        {
            string value = Read(name.Input);
            string? problem = value.Length == 0 ? "Name is empty." : validate?.Invoke(value);
            if (problem is null)
            {
                return;
            }

            error.Text = problem;
            args.Handled = true;
        };
        dialog.AddButton(new Button { Text = "Cancel" });
        dialog.AddButton(new Button { Text = accept });
        CloseDialog.CancelOnEsc(dialog, app);
        dialog.Initialized += (_, _) =>
        {
            name.Input.SetFocus();
            name.Input.SelectAll();
        };
        try
        {
            app.Run(dialog);
            return dialog.Result == 1 ? Read(name.Input) : null;
        }
        finally
        {
            dialog.Dispose();
        }
    }

    internal static string NormalizeCwd(string text)
    {
        string path = text.Trim();
        if (Directory.Exists(path))
        {
            return path;
        }

        if (path.Length >= 2 && path[0] is '"' or '\'' && path[^1] == path[0])
        {
            path = path[1..^1];
        }

        path = ExpandHome(path);
        if (OperatingSystem.IsWindows() || Directory.Exists(path))
        {
            return path;
        }

        var unescaped = new StringBuilder(path.Length);
        for (int index = 0; index < path.Length; index++)
        {
            if (path[index] == '\\' && index + 1 < path.Length)
            {
                index++;
            }

            unescaped.Append(path[index]);
        }

        return ExpandHome(unescaped.ToString());
    }

    internal static string? BrowseStart(string current, string? fallback)
    {
        string candidate = NormalizeCwd(current);
        while (!string.IsNullOrEmpty(candidate))
        {
            if (Directory.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }

            string? parent = Path.GetDirectoryName(
                candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, candidate, StringComparison.Ordinal))
            {
                break;
            }

            candidate = parent;
        }

        if (!string.IsNullOrWhiteSpace(fallback))
        {
            string normalizedFallback = NormalizeCwd(fallback);
            if (Directory.Exists(normalizedFallback))
            {
                return Path.GetFullPath(normalizedFallback);
            }
        }

        return null;
    }

    private static string ExpandHome(string path)
    {
        if (path.Length == 0 || path[0] != '~')
        {
            return path;
        }

        if (path.Length > 1 && path[1] != '/' && path[1] != '\\')
        {
            return path;
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home))
        {
            return path;
        }

        return path.Length == 1
            ? home
            : Path.Combine(home, path[2..]);
    }

    private static string Read(TextField field) => field.Text?.ToString()?.Trim() ?? "";

    private static (Label Label, TextField Input) Field(int y, string caption, string value, Dim? width = null)
    {
        var label = new Label
        {
            Text = caption,
            X = 0,
            Y = y,
            Width = 10,
            Height = 1,
            CanFocus = false,
        };
        var input = new TextField
        {
            Text = value,
            X = 11,
            Y = y,
            Width = width ?? Dim.Fill(),
            Height = 1,
        };
        return (label, input);
    }
}
