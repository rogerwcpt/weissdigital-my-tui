using System.Collections;
using System.Diagnostics;
using System.Text;
using MyTui.Sessions;
using MyTui.Terminal;
using MyTui.UI;

namespace MyTui.Tests;

public class WindowsCompatibilityTests
{
    [Fact]
    public void WindowsCommandLineQuotesSpacesQuotesAndTrailingBackslashes()
    {
        string formatted = WindowsCommandLine.Format([
            @"C:\Program Files\PowerShell\7\pwsh.exe",
            "-NoLogo",
            "hello world",
            "say \"hi\"",
            @"C:\path with spaces\",
            "",
        ]);

        Assert.Equal(
            "\"C:\\Program Files\\PowerShell\\7\\pwsh.exe\" -NoLogo \"hello world\" \"say \\\"hi\\\"\" \"C:\\path with spaces\\\\\" \"\"",
            formatted);
    }

    [Fact]
    public void WindowsCommandLineWrapsBatchShimsWithComSpec()
    {
        WindowsCommandLine.LaunchSpec spec = WindowsCommandLine.PrepareLaunch(
            @"C:\Users\dev\AppData\Roaming\npm\claude.cmd",
            [@"C:\Users\dev\AppData\Roaming\npm\claude.cmd", "--model", "opus"],
            name => name == "COMSPEC" ? @"C:\Windows\System32\cmd.exe" : null);

        Assert.Equal(@"C:\Windows\System32\cmd.exe", spec.ApplicationName);
        Assert.Equal(
            @"C:\Windows\System32\cmd.exe /d /s /c ""C:\Users\dev\AppData\Roaming\npm\claude.cmd --model opus""",
            spec.CommandLine);
    }

    [Fact]
    public void WindowsCommandLineLeavesExeDirect()
    {
        WindowsCommandLine.LaunchSpec spec = WindowsCommandLine.PrepareLaunch(
            @"C:\Tools\my agent.exe",
            [@"C:\Tools\my agent.exe", "--flag"],
            _ => null);

        Assert.Equal(@"C:\Tools\my agent.exe", spec.ApplicationName);
        Assert.Equal("\"C:\\Tools\\my agent.exe\" --flag", spec.CommandLine);
    }

    [Fact]
    public void WindowsEnvironmentBlockMergesCaseInsensitivelyAndSetsTerm()
    {
        var inherited = new Hashtable
        {
            ["Path"] = @"C:\Windows\System32",
            ["TERM"] = "dumb",
            ["MY_VAR"] = "old",
        };
        char[] block = WindowsCommandLine.BuildEnvironmentBlock(
            new Dictionary<string, string> { ["my_var"] = "new", ["EXTRA"] = "1" },
            inherited);

        string text = new(block);
        Assert.EndsWith("\0\0", text);
        string[] entries = text.TrimEnd('\0').Split('\0');
        Assert.Contains("TERM=xterm-256color", entries);
        Assert.Contains("EXTRA=1", entries);
        Assert.Single(entries, entry => entry.StartsWith("my_var=", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(entries, entry => string.Equals(entry, "MY_VAR=new", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CommandLineResolvesWindowsPathAndPrefersPathExtOverExtensionlessNpmShim()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\Users\dev\AppData\Roaming\npm\claude",
            @"C:\Users\dev\AppData\Roaming\npm\claude.cmd",
            @"C:\Program Files\PowerShell\7\pwsh.exe",
        };
        string? GetEnv(string key) => key switch
        {
            "PATH" => "\"C:\\Program Files\\PowerShell\\7\";C:\\Users\\dev\\AppData\\Roaming\\npm",
            "PATHEXT" => ".COM;.EXE;.BAT;.CMD",
            _ => null,
        };

        Assert.Equal(
            @"C:\Users\dev\AppData\Roaming\npm\claude.cmd",
            CommandLine.Resolve("claude", isWindows: true, GetEnv, existing.Contains));
        Assert.Equal(
            @"C:\Program Files\PowerShell\7\pwsh.exe",
            CommandLine.Resolve("pwsh", isWindows: true, GetEnv, existing.Contains));
        Assert.Equal(
            @"C:\Program Files\PowerShell\7\pwsh.exe",
            CommandLine.Resolve(@"C:\Program Files\PowerShell\7\pwsh", isWindows: true, GetEnv, existing.Contains));
    }

    [Fact]
    public void ShellLocatorWindowsFallsBackInExpectedOrder()
    {
        string? Env(string key) => key switch
        {
            "PATH" => @"C:\Program Files\PowerShell\7;C:\Windows\System32",
            "PATHEXT" => ".COM;.EXE;.BAT;.CMD",
            "SystemRoot" => @"C:\Windows",
            "COMSPEC" => @"C:\Windows\System32\cmd.exe",
            _ => null,
        };

        Assert.Equal(
            @"C:\Program Files\Git\bin\bash.exe",
            ShellLocator.Resolve(
                isWindows: true,
                key => key == "SHELL" ? @"C:\Program Files\Git\bin\bash.exe" : Env(key),
                path => path == @"C:\Program Files\Git\bin\bash.exe"));

        Assert.Equal(
            @"C:\Program Files\PowerShell\7\pwsh.exe",
            ShellLocator.Resolve(
                isWindows: true,
                Env,
                path => path is @"C:\Program Files\PowerShell\7\pwsh.exe" or @"C:\Windows\System32\cmd.exe"));

        Assert.Equal(
            @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
            ShellLocator.Resolve(
                isWindows: true,
                Env,
                path => path is @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe" or @"C:\Windows\System32\cmd.exe"));

        Assert.Equal(
            @"C:\Windows\System32\cmd.exe",
            ShellLocator.Resolve(
                isWindows: true,
                Env,
                path => path == @"C:\Windows\System32\cmd.exe"));
    }

    [Theory]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe", new string[0], false)]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe", new[] { "-NoLogo", "-ExecutionPolicy", "Bypass" }, false)]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe", new[] { "-Command", "Get-ChildItem" }, true)]
    [InlineData(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", new[] { "-File", "build.ps1" }, true)]
    [InlineData(@"C:\Windows\System32\cmd.exe", new string[0], false)]
    [InlineData(@"C:\Windows\System32\cmd.exe", new[] { "/c", "dir" }, true)]
    [InlineData(@"C:\Program Files\Git\bin\bash.exe", new[] { "-l" }, false)]
    [InlineData(@"C:\Program Files\Git\bin\bash.exe", new[] { "-c", "echo hi" }, true)]
    [InlineData(@"C:\Users\dev\AppData\Roaming\npm\claude.cmd", new string[0], true)]
    public void SessionBusyRecognizesWindowsShellsAndFlags(string command, string[] args, bool expectedBusy)
    {
        Assert.Equal(expectedBusy, Session.IsBusySession(command, args, running: true, foregroundWork: false));
    }

    [Theory]
    [InlineData("build.ps1", true, true)]
    [InlineData("deploy.cmd", true, true)]
    [InlineData("setup.bat", true, true)]
    [InlineData("check.sh", true, true)]
    [InlineData("notes.txt", true, false)]
    [InlineData("build.ps1", false, false)]
    [InlineData("deploy.cmd", false, false)]
    [InlineData("check.sh", false, true)]
    public void ScriptRunRecognizesPlatformScriptExtensions(string path, bool isWindows, bool expected)
    {
        Assert.Equal(expected, ScriptRun.IsRunnable(path, isWindows));
    }

    [Fact]
    public void LinkOpenUsesExplorerSelectForWindowsFilesAndFolders()
    {
        ProcessStartInfo? fileReveal = LinkOpen.StartInfo(
            @"C:\Projects\my app\README.md",
            reveal: true,
            isWindows: true,
            isMacOS: false,
            isLinux: false,
            _ => false);

        Assert.NotNull(fileReveal);
        Assert.Equal("explorer.exe", fileReveal.FileName);
        Assert.Equal(@"/select,""C:\Projects\my app\README.md""", fileReveal.Arguments);
        Assert.False(fileReveal.UseShellExecute);

        ProcessStartInfo? dirReveal = LinkOpen.StartInfo(
            @"C:\Projects\my app",
            reveal: true,
            isWindows: true,
            isMacOS: false,
            isLinux: false,
            _ => true);

        Assert.NotNull(dirReveal);
        Assert.Equal("explorer.exe", dirReveal.FileName);
        Assert.Equal(@"C:\Projects\my app", Assert.Single(dirReveal.ArgumentList));
        Assert.False(dirReveal.UseShellExecute);

        ProcessStartInfo? urlOpen = LinkOpen.StartInfo(
            "https://example.com",
            reveal: false,
            isWindows: true,
            isMacOS: false,
            isLinux: false,
            _ => false);

        Assert.NotNull(urlOpen);
        Assert.Equal("https://example.com", urlOpen.FileName);
        Assert.True(urlOpen.UseShellExecute);
    }

    [WindowsFact(Timeout = 15000)]
    public async Task ConPtyCapturesOutputExitCodeAndWorkingDirectory()
    {
        string directory = Directory.CreateTempSubdirectory("my-tui-win-pty").FullName;
        string comspec = Environment.GetEnvironmentVariable("COMSPEC") ?? @"C:\Windows\System32\cmd.exe";
        PtySession? session = null;
        try
        {
            session = PtySession.Start(
                comspec,
                [comspec, "/d", "/c", "cd & echo CONPTY_OK & exit 7"],
                80,
                24,
                workingDirectory: directory);
            string output = await CaptureAsync(session, text => text.Contains("CONPTY_OK", StringComparison.Ordinal), TimeSpan.FromSeconds(8));
            Assert.Contains("CONPTY_OK", output);
            Assert.Contains(Path.GetFileName(directory), output, StringComparison.OrdinalIgnoreCase);
            Assert.True(await WaitUntilAsync(() => session.PollExited(), TimeSpan.FromSeconds(5)));
            Assert.Equal(7, session.ExitCode);
        }
        finally
        {
            session?.Dispose();
            Directory.Delete(directory, recursive: true);
        }
    }

    [WindowsFact(Timeout = 15000)]
    public async Task ConPtyRunsBatchShimsAndRendersThroughGhosttyVt()
    {
        string directory = Directory.CreateTempSubdirectory("my-tui-win-cmd").FullName;
        string shim = Path.Combine(directory, "agent.cmd");
        File.WriteAllText(shim, "@echo off\r\necho SHIM_ARG:%1\r\n");
        TerminalSession? session = null;
        try
        {
            session = TerminalSession.Start(shim, [shim, "hello"], 80, 24, workingDirectory: directory);
            Assert.True(await WaitUntilAsync(
                () => session.Capture().PlainText.Contains("SHIM_ARG:hello", StringComparison.Ordinal),
                TimeSpan.FromSeconds(8)));
        }
        finally
        {
            session?.Dispose();
            Directory.Delete(directory, recursive: true);
        }
    }

    [WindowsFact(Timeout = 15000)]
    public async Task ConPtyTracksBusyChildrenInterruptsWithCtrlCAndCleansUpJobTree()
    {
        string comspec = Environment.GetEnvironmentVariable("COMSPEC") ?? @"C:\Windows\System32\cmd.exe";
        TerminalSession? session = null;
        int pid = 0;
        try
        {
            session = TerminalSession.Start(comspec, [comspec, "/d", "/q"], 80, 24);
            pid = session.Pid;
            session.Submit("echo PROMPT_READY");
            Assert.True(await WaitUntilAsync(
                () => session.Capture().PlainText.Contains("PROMPT_READY", StringComparison.Ordinal),
                TimeSpan.FromSeconds(8)));

            Assert.True(await WaitUntilAsync(() => !session.IsBusy, TimeSpan.FromSeconds(3)));

            // Launch a long-running child process inside the interactive shell.
            session.Submit("ping -n 30 127.0.0.1 > nul");
            Assert.True(await WaitUntilAsync(() => session.IsBusy, TimeSpan.FromSeconds(5)));

            // Ctrl+C (0x03) interrupts the child via ConPTY while keeping the shell alive.
            session.Write([0x03]);
            Assert.True(await WaitUntilAsync(() => !session.IsBusy, TimeSpan.FromSeconds(5)));
            Assert.True(session.IsRunning);

            // Resize exercises ResizePseudoConsole cleanly.
            session.Resize(100, 30);

            session.Dispose();
            session = null;
            Assert.True(await WaitUntilAsync(() => !PtySession.IsRunning(pid), TimeSpan.FromSeconds(5)));
        }
        finally
        {
            session?.Dispose();
        }
    }

    [WindowsFact(Timeout = 15000)]
    public async Task WindowsScriptRunExecutesCmdAndPowerShellScripts()
    {
        string directory = Directory.CreateTempSubdirectory("my-tui-win-script").FullName;
        try
        {
            string cmdScript = Path.Combine(directory, "hello.cmd");
            File.WriteAllText(cmdScript, "@echo off\r\necho cmd:%SCRIPT_TEST%\r\nexit /b 5\r\n");

            using (var run = ScriptRun.Start(directory, cmdScript, new Dictionary<string, string> { ["SCRIPT_TEST"] = "ok" }))
            {
                await run.Completion.WaitAsync(TimeSpan.FromSeconds(10));
                ScriptRun.Snapshot snap = run.Capture();
                Assert.Equal("exited 5", snap.Status);
                Assert.Contains("cmd:ok", snap.Text);
            }

            string psScript = Path.Combine(directory, "hello.ps1");
            File.WriteAllText(psScript, "Write-Output \"ps:$env:SCRIPT_TEST\"\r\nexit 3\r\n");

            using (var run = ScriptRun.Start(directory, psScript, new Dictionary<string, string> { ["SCRIPT_TEST"] = "ok" }))
            {
                await run.Completion.WaitAsync(TimeSpan.FromSeconds(15));
                ScriptRun.Snapshot snap = run.Capture();
                Assert.Equal("exited 3", snap.Status);
                Assert.Contains("ps:ok", snap.Text);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<string> CaptureAsync(PtySession session, Func<string, bool> ready, TimeSpan timeout)
    {
        var output = new StringBuilder();
        var gate = new object();
        session.Output += bytes =>
        {
            string chunk = Encoding.UTF8.GetString(bytes);
            lock (gate)
            {
                output.Append(chunk);
            }
        };
        session.StartReading();

        await WaitUntilAsync(() =>
        {
            lock (gate)
            {
                return ready(output.ToString());
            }
        }, timeout);

        lock (gate)
        {
            return output.ToString();
        }
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate())
            {
                return true;
            }

            await Task.Delay(25);
        }

        return predicate();
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "Requires Windows ConPTY.";
            }
        }
    }
}
