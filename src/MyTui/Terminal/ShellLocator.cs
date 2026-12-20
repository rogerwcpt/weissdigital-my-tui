using MyTui.Sessions;

namespace MyTui.Terminal;

internal static class ShellLocator
{
    internal static string Resolve() =>
        Resolve(OperatingSystem.IsWindows(), Environment.GetEnvironmentVariable, File.Exists);

    internal static string Resolve(Func<string, string?> getVariable, Func<string, bool> exists) =>
        Resolve(isWindows: false, getVariable, exists);

    internal static string Resolve(bool isWindows, Func<string, string?> getVariable, Func<string, bool> exists)
    {
        string? shell = getVariable("SHELL");
        if (!string.IsNullOrWhiteSpace(shell) && exists(shell))
        {
            return shell;
        }

        if (isWindows)
        {
            return ResolveWindows(getVariable, exists);
        }

        if (exists("/bin/zsh"))
        {
            return "/bin/zsh";
        }

        if (exists("/bin/bash"))
        {
            return "/bin/bash";
        }

        throw new InvalidOperationException("No shell found. Set SHELL, or install zsh or bash.");
    }

    private static string ResolveWindows(Func<string, string?> getVariable, Func<string, bool> exists)
    {
        if (CommandLine.Resolve("pwsh.exe", isWindows: true, getVariable, exists) is { } pwsh)
        {
            return pwsh;
        }

        if (CommandLine.Resolve("powershell.exe", isWindows: true, getVariable, exists) is { } powershell)
        {
            return powershell;
        }

        string? systemRoot = getVariable("SystemRoot");
        if (!string.IsNullOrWhiteSpace(systemRoot))
        {
            string systemPowerShell = systemRoot.TrimEnd('\\', '/') + @"\System32\WindowsPowerShell\v1.0\powershell.exe";
            if (exists(systemPowerShell))
            {
                return systemPowerShell;
            }
        }

        string? comspec = getVariable("COMSPEC");
        if (!string.IsNullOrWhiteSpace(comspec) && exists(comspec))
        {
            return comspec;
        }

        if (!string.IsNullOrWhiteSpace(systemRoot))
        {
            string systemCmd = systemRoot.TrimEnd('\\', '/') + @"\System32\cmd.exe";
            if (exists(systemCmd))
            {
                return systemCmd;
            }
        }

        if (CommandLine.Resolve("cmd.exe", isWindows: true, getVariable, exists) is { } cmd)
        {
            return cmd;
        }

        throw new InvalidOperationException("No shell found. Install PowerShell (pwsh.exe) or ensure COMSPEC points to cmd.exe.");
    }
}
