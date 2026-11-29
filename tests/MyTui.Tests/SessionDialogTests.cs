using MyTui.Sessions;
using MyTui.UI;

namespace MyTui.Tests;

public class SessionDialogTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("my-tui-session-dialog").FullName;

    [Theory]
    [InlineData("")]
    [InlineData("\"")]
    [InlineData("'")]
    public void ShellEscapedCloudDirectoryResolvesToAnExistingDirectory(string quote)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = Directory.CreateDirectory(
            Path.Combine(_root, "Library", "Mobile Documents", "com~apple~CloudDocs", "Documents", "Johanna", "Victoria")).FullName;
        string escaped = directory.Replace(" ", "\\ ").Replace("~", "\\~");

        string cwd = SessionDialog.NormalizeCwd($"  {quote}{escaped}{quote}  ");

        Assert.Equal(directory, cwd);
        Assert.True(Directory.Exists(cwd));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"")]
    [InlineData("'")]
    public void UnescapedPathsWithSpacesAndShellCharactersArePreserved(string quote)
    {
        string directory = Directory.CreateDirectory(Path.Combine(_root, "notes ~ $HOME")).FullName;

        Assert.Equal(directory, SessionDialog.NormalizeCwd($"{quote}{directory}{quote}"));
    }

    [Fact]
    public void ExistingLiteralBackslashesTakePrecedenceOverShellEscaping()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string directory = Directory.CreateDirectory(Path.Combine(_root, "notes\\ archive")).FullName;
        Directory.CreateDirectory(Path.Combine(_root, "notes archive"));

        Assert.Equal(directory, SessionDialog.NormalizeCwd(directory));
        Assert.Equal(directory, SessionDialog.NormalizeCwd($"\"{directory}\""));
    }

    [Fact]
    public void MissingDirectoriesRemainInvalid()
    {
        string directory = Path.Combine(_root, "missing folder");
        string input = OperatingSystem.IsWindows() ? directory : directory.Replace(" ", "\\ ");

        Assert.False(Directory.Exists(SessionDialog.NormalizeCwd(input)));
    }

    [UnixFact(Timeout = 15000)]
    public async Task SessionStartsAndPersistsTheNormalizedWorkingDirectory()
    {
        string directory = Directory.CreateDirectory(Path.Combine(_root, "Mobile Documents", "com~apple~CloudDocs")).FullName;
        string input = $"\"{directory.Replace(" ", "\\ ").Replace("~", "\\~")}\"";
        string state = Path.Combine(_root, "state.json");
        var manager = SessionManager.Load(state);
        Session session = manager.Create(
            "cloud", SessionDialog.NormalizeCwd(input), "/bin/sh", ["-c", "printf ready > started.txt"]);
        try
        {
            session.Start(80, 24);
            string marker = Path.Combine(directory, "started.txt");
            for (int attempt = 0; attempt < 100 && (!File.Exists(marker) || File.ReadAllText(marker) != "ready"); attempt++)
            {
                await Task.Delay(30);
            }

            Assert.True(File.Exists(marker));
            Assert.Equal("ready", File.ReadAllText(marker));
            Assert.Equal(directory, SessionManager.Load(state).Focused!.Cwd);
        }
        finally
        {
            session.Stop();
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class UnixFactAttribute : FactAttribute
    {
        public UnixFactAttribute()
        {
            if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
            {
                Skip = "The PTY host is macOS and Linux only.";
            }
            else if (!File.Exists("/bin/sh"))
            {
                Skip = "Requires /bin/sh.";
            }
        }
    }
}
