using System.Collections;
using System.Text;

namespace MyTui.Terminal;

/// <summary>
/// Pure-managed Win32 command-line formatting, batch shim wrapping, and Unicode environment
/// block construction for <see cref="WindowsPtyBackend"/>.
/// </summary>
internal static class WindowsCommandLine
{
    internal readonly record struct LaunchSpec(string? ApplicationName, string CommandLine);

    internal static LaunchSpec PrepareLaunch(
        string file,
        IReadOnlyList<string> arguments,
        Func<string, string?>? getEnv = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        IReadOnlyList<string> argv = arguments.Count == 0 ? [file] : arguments;

        if (IsBatchFile(file))
        {
            string comspec = ResolveComSpec(getEnv);
            string inner = Format(argv);
            // cmd /d /s /c "..." strips the outer pair of quotes when /s is set,
            // preserving any embedded quotes around the batch path and its arguments.
            return new LaunchSpec(comspec, $"{Quote(comspec)} /d /s /c \"{inner}\"");
        }

        return new LaunchSpec(file, Format(argv));
    }

    internal static bool IsBatchFile(string path) =>
        path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

    internal static string Format(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0)
        {
            return "";
        }

        var builder = new StringBuilder();
        for (int i = 0; i < arguments.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            AppendQuoted(builder, arguments[i]);
        }

        return builder.ToString();
    }

    internal static string Quote(string argument)
    {
        var builder = new StringBuilder(argument.Length + 2);
        AppendQuoted(builder, argument);
        return builder.ToString();
    }

    internal static char[] BuildEnvironmentBlock(
        IReadOnlyDictionary<string, string>? overrides,
        IDictionary? inherited = null)
    {
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        IDictionary source = inherited ?? Environment.GetEnvironmentVariables();
        foreach (DictionaryEntry entry in source)
        {
            if (entry.Key is string key && entry.Value is string value && Accept(key, value))
            {
                environment[key] = value;
            }
        }

        environment["TERM"] = "xterm-256color";
        if (overrides is not null)
        {
            foreach ((string key, string value) in overrides)
            {
                if (Accept(key, value))
                {
                    environment[key] = value;
                }
            }
        }

        var ordered = environment.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase);
        var builder = new StringBuilder();
        foreach ((string key, string value) in ordered)
        {
            builder.Append(key);
            builder.Append('=');
            builder.Append(value);
            builder.Append('\0');
        }

        if (builder.Length == 0)
        {
            builder.Append('\0');
        }

        builder.Append('\0');
        char[] block = new char[builder.Length];
        builder.CopyTo(0, block, 0, block.Length);
        return block;
    }

    private static string ResolveComSpec(Func<string, string?> getEnv)
    {
        string? comspec = getEnv("COMSPEC");
        if (!string.IsNullOrWhiteSpace(comspec))
        {
            return comspec;
        }

        string? root = getEnv("SystemRoot");
        if (!string.IsNullOrWhiteSpace(root))
        {
            return Path.Combine(root, "System32", "cmd.exe");
        }

        return "cmd.exe";
    }

    private static void AppendQuoted(StringBuilder builder, string argument)
    {
        if (argument.Length > 0 && !NeedsQuotes(argument))
        {
            builder.Append(argument);
            return;
        }

        builder.Append('"');
        int backslashes = 0;
        foreach (char ch in argument)
        {
            if (ch == '\\')
            {
                backslashes++;
                continue;
            }

            if (ch == '"')
            {
                builder.Append('\\', (backslashes * 2) + 1);
                builder.Append('"');
                backslashes = 0;
                continue;
            }

            if (backslashes > 0)
            {
                builder.Append('\\', backslashes);
                backslashes = 0;
            }

            builder.Append(ch);
        }

        if (backslashes > 0)
        {
            builder.Append('\\', backslashes * 2);
        }

        builder.Append('"');
    }

    private static bool NeedsQuotes(string argument)
    {
        foreach (char ch in argument)
        {
            if (ch is ' ' or '\t' or '\n' or '\v' or '"')
            {
                return true;
            }
        }

        return false;
    }

    private static bool Accept(string key, string value) =>
        key.Length > 0 && !key.Contains('=') && !key.Contains('\0') && !value.Contains('\0');
}
