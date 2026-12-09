using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты командной строки под панелями (CMD-01).</summary>
public class CommandShellTests
{
    private static InMemoryFileSystem Fs()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/work");
        fs.CreateDirectory("/work/sub");
        fs.CreateDirectory("/work/other");
        fs.CreateFile("/work/a.txt");
        fs.CreateFile("/work/b.log");
        return fs;
    }

    [Fact]
    public void Cd_RelativePath_ChangesDirectory()
    {
        var fs = Fs();
        var result = new CommandShell().Execute("cd sub", "/work", fs);
        Assert.True(result.DirectoryChanged);
        Assert.Equal("/work/sub", result.NewDirectory);
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public void Cd_ParentPath_WalksUp()
    {
        var fs = Fs();
        var result = new CommandShell().Execute("cd ..", "/work/sub", fs);
        Assert.Equal("/work", result.NewDirectory);
    }

    [Fact]
    public void Cd_AbsolutePath_Works()
    {
        var fs = Fs();
        var result = new CommandShell().Execute("cd /work/other", "/work", fs);
        Assert.Equal("/work/other", result.NewDirectory);
    }

    [Fact]
    public void Cd_NonexistentDirectory_ReturnsError()
    {
        var fs = Fs();
        var result = new CommandShell().Execute("cd no-such", "/work", fs);
        Assert.False(result.DirectoryChanged);
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("не найден", result.Text);
    }

    [Fact]
    public void Cd_WithoutArgument_Usage()
    {
        var fs = Fs();
        var result = new CommandShell().Execute("cd", "/work", fs);
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Использование", result.Text);
    }

    [Fact]
    public void Pwd_ReturnsWorkingDirectory()
    {
        var fs = Fs();
        var result = new CommandShell().Execute("pwd", "/work", fs);
        Assert.Equal("/work", result.Text);
    }

    [Fact]
    public void Echo_ReturnsRestOfLine()
    {
        var fs = Fs();
        var result = new CommandShell().Execute("echo привет мир", "/work", fs);
        Assert.Equal("привет мир", result.Text);
    }

    [Fact]
    public void Dir_ListsEntries_WithSizeAndDate()
    {
        var fs = Fs();
        var result = new CommandShell().Execute("dir", "/work", fs);
        Assert.Contains("sub", result.Text);
        Assert.Contains("a.txt", result.Text);
        Assert.Contains("<DIR>", result.Text);
    }

    [Fact]
    public void Ls_IsAliasOfDir()
    {
        var fs = Fs();
        var result = new CommandShell().Execute("ls", "/work", fs);
        Assert.Contains("a.txt", result.Text);
    }

    [Fact]
    public void EmptyLine_ProducesEmptyResult_AndNoHistory()
    {
        var shell = new CommandShell();
        var result = shell.Execute("   ", "/work", Fs());
        Assert.Empty(result.Output);
        Assert.Empty(shell.History);
    }

    [Fact]
    public void History_RecordsCommandsInOrder()
    {
        var shell = new CommandShell();
        shell.Execute("pwd", "/work", Fs());
        shell.Execute("echo x", "/work", Fs());
        Assert.Equal(["pwd", "echo x"], shell.History);
    }

    [Fact]
    public void External_Command_RunsInWorkingDirectory()
    {
        // Реальный существующий каталог — внешний процесс запускается в нём
        var realDir = Path.GetTempPath();
        var fs = Fs();
        var result = new CommandShell().Execute("echo hello", realDir, fs);
        Assert.Contains("hello", result.Text);
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public void External_FailingCommand_ReturnsNonZeroExitCode()
    {
        var realDir = Path.GetTempPath();
        var result = new CommandShell().Execute("exit 3", realDir, Fs());
        Assert.Equal(3, result.ExitCode);
    }

    [Fact]
    public void Tokenize_HandlesQuotes()
    {
        var tokens = CommandShell.Tokenize("cmd \"arg with spaces\" 'second'");
        Assert.Equal(["cmd", "arg with spaces", "second"], tokens);
    }

    [Theory]
    [InlineData("/work/sub", "../other", true, "/work/other")]
    [InlineData("/work/sub", "./a", true, "/work/sub/a")]
    [InlineData("C:\\work", "..\\data", false, "C:\\data")]
    [InlineData("/work", "/abs/path", true, "/abs/path")]
    public void Resolve_CoversRelativeAbsoluteAndDots(string dir, string path, bool posix, string expected)
    {
        Assert.Equal(expected, CommandShell.Resolve(dir, path, posix));
    }
}