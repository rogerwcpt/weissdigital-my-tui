namespace MyTui.Sessions;

internal static class CommandLine
{
    private const string DefaultWindowsPathExt = ".COM;.EXE;.BAT;.CMD";

    internal static IReadOnlyList<string> Split(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>
    /// Splits a command line such as <c>claude --resume</c> into executable and arguments,
    /// supporting single and double quotes without stripping Windows path backslashes.
    /// </summary>
    internal static IReadOnlyList<string> SplitCommandLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        bool inSingle = false;
        bool inDouble = false;
        bool hasToken = false;

        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (inSingle)
            {
                if (ch == '\'')
                {
                    inSingle = false;
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (inDouble)
            {
                if (ch == '"')
                {
                    inDouble = false;
                }
                else if (ch == '\\' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }

                continue;
            }

            if (ch == '\'')
            {
                inSingle = true;
                hasToken = true;
                continue;
            }

            if (ch == '"')
            {
                inDouble = true;
                hasToken = true;
                continue;
            }

            current.Append(ch);
            hasToken = true;
        }

        if (hasToken)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    internal static string? Resolve(string command) =>
        Resolve(command, OperatingSystem.IsWindows(), Environment.GetEnvironmentVariable, File.Exists);

    internal static string? Resolve(
        string command,
        bool isWindows,
        Func<string, string?> getVariable,
        Func<string, bool> exists)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        string trimmed = command.Trim();
        if (isWindows && trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            trimmed = trimmed[1..^1];
        }

        if (trimmed.Length == 0)
        {
            return null;
        }

        string[] pathExts = isWindows ? ParsePathExt(getVariable("PATHEXT")) : [];

        if (IsExplicitPath(trimmed, isWindows))
        {
            string full = isWindows == OperatingSystem.IsWindows() ? Path.GetFullPath(trimmed) : trimmed;
            return MatchCandidate(full, isWindows, pathExts, exists);
        }

        string? path = getVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        char separator = isWindows ? ';' : ':';
        foreach (string rawDirectory in path.Split(separator, StringSplitOptions.RemoveEmptyEntries))
        {
            string directory = isWindows ? rawDirectory.Trim().Trim('"') : rawDirectory;
            if (directory.Length == 0)
            {
                continue;
            }

            string candidate = JoinPath(directory, trimmed, isWindows);
            string? resolved = MatchCandidate(candidate, isWindows, pathExts, exists);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        return null;
    }

    private static bool IsExplicitPath(string command, bool isWindows)
    {
        if (command.Contains('/') || command.Contains(Path.DirectorySeparatorChar))
        {
            return true;
        }

        return isWindows && (command.Contains('\\') || command.Contains(':'));
    }

    private static string? MatchCandidate(
        string candidate,
        bool isWindows,
        string[] pathExts,
        Func<string, bool> exists)
    {
        if (!isWindows)
        {
            return exists(candidate) ? candidate : null;
        }

        // On Windows, npm and similar tools place extensionless POSIX shims (e.g. "claude")
        // right next to "claude.cmd". When the command has no extension, try PATHEXT first
        // so CreateProcessW gets a runnable .exe/.cmd/.bat instead of an unexecutable shell script.
        bool hasExtension = HasExtension(candidate);
        if (hasExtension && exists(candidate))
        {
            return candidate;
        }

        foreach (string ext in pathExts)
        {
            string withExt = candidate + ext;
            if (exists(withExt))
            {
                return withExt;
            }
        }

        return null;
    }

    private static bool HasExtension(string path)
    {
        int lastSep = path.LastIndexOfAny(['/', '\\', ':']);
        int lastDot = path.LastIndexOf('.');
        return lastDot > lastSep + 1 && lastDot < path.Length - 1;
    }

    private static string JoinPath(string directory, string name, bool isWindows)
    {
        char sep = isWindows ? '\\' : '/';
        if (directory.EndsWith('/') || directory.EndsWith('\\'))
        {
            return directory + name;
        }

        return directory + sep + name;
    }

    private static string[] ParsePathExt(string? raw)
    {
        string source = string.IsNullOrWhiteSpace(raw) ? DefaultWindowsPathExt : raw;
        var list = new List<string>();
        foreach (string entry in source.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string ext = (entry.StartsWith('.') ? entry : "." + entry).ToLowerInvariant();
            if (!list.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(ext);
            }
        }

        return list.Count > 0 ? [.. list] : [".com", ".exe", ".bat", ".cmd"];
    }
}
