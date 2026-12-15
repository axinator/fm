using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты скриптового движка FiFM (CMD-05).</summary>
public sealed class ScriptEngineTests : IDisposable
{
    private readonly string _dir;
    private readonly RealFileSystem _fs = new();

    public ScriptEngineTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "fifm-script-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* тест чистит сам */ }
    }

    [Fact]
    public void Run_EchoAndPwd_ProducesOutput()
    {
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("echo привет\npwd", _dir);
        Assert.True(result.Succeeded);
        Assert.Equal(["привет", _dir], result.Output);
    }

    [Fact]
    public void Run_CommentsAndEmptyLines_Skipped()
    {
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("# комментарий\n\n  \necho ок", _dir);
        Assert.True(result.Succeeded);
        Assert.Equal(["ок"], result.Output);
    }

    [Fact]
    public void Run_MkdirAndTouch_CreatesFiles()
    {
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("mkdir подкаталог\ntouch подкаталог\\файл.txt", _dir);
        Assert.True(result.Succeeded);
        Assert.True(_fs.IsDirectory(Path.Combine(_dir, "подкаталог")));
        Assert.True(_fs.Exists(Path.Combine(_dir, "подкаталог", "файл.txt")));
    }

    [Fact]
    public void Run_CopyFile_DuplicatesContent()
    {
        _fs.WriteAllText(Path.Combine(_dir, "исход.txt"), "данные");
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("copy исход.txt копия.txt", _dir);
        Assert.True(result.Succeeded);
        Assert.Equal("данные", _fs.ReadAllText(Path.Combine(_dir, "копия.txt")));
    }

    [Fact]
    public void Run_MoveFile_Relocates()
    {
        _fs.WriteAllText(Path.Combine(_dir, "было.txt"), "х");
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("move было.txt стало.txt", _dir);
        Assert.True(result.Succeeded);
        Assert.False(_fs.Exists(Path.Combine(_dir, "было.txt")));
        Assert.Equal("х", _fs.ReadAllText(Path.Combine(_dir, "стало.txt")));
    }

    [Fact]
    public void Run_RmAndRmdir_Deletes()
    {
        _fs.CreateDirectory(Path.Combine(_dir, "кат"));
        _fs.WriteAllText(Path.Combine(_dir, "кат", "файл.txt"), "");
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("rm кат\\файл.txt\nrmdir кат", _dir);
        Assert.True(result.Succeeded);
        Assert.False(_fs.Exists(Path.Combine(_dir, "кат", "файл.txt")));
        Assert.False(_fs.IsDirectory(Path.Combine(_dir, "кат")));
    }

    [Fact]
    public void Run_Cd_ChangesWorkingDirectory()
    {
        _fs.CreateDirectory(Path.Combine(_dir, "вложенный"));
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("cd вложенный\npwd", _dir);
        Assert.True(result.Succeeded);
        Assert.Equal(Path.Combine(_dir, "вложенный"), result.Output[^1]);
    }

    [Fact]
    public void Run_CdMissing_ReturnsErrorLine()
    {
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("echo до\ncd нет\n", _dir);
        Assert.False(result.Succeeded);
        Assert.Equal(2, result.ErrorLine);
        Assert.Contains("Ошибка (строка 2)", result.Text);
    }

    [Fact]
    public void Run_UnknownCommand_ReturnsErrorLine()
    {
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("fdf", _dir);
        Assert.False(result.Succeeded);
        Assert.Equal(1, result.ErrorLine);
        Assert.Contains("неизвестная команда", result.Text);
    }

    [Fact]
    public void Run_SetAndExpand_SubstitutesVariables()
    {
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("set ИМЯ=мир\necho %ИМЯ%, %НЕИЗВЕСТНО%", _dir);
        Assert.True(result.Succeeded);
        Assert.Equal(["мир, %НЕИЗВЕСТНО%"], result.Output);
        Assert.Equal("мир", engine.Variables["имя"]);
    }

    [Fact]
    public void Run_List_OutputsEntries()
    {
        _fs.WriteAllText(Path.Combine(_dir, "a.txt"), "");
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("list", _dir);
        Assert.True(result.Succeeded);
        Assert.Contains(result.Output, l => l.Contains("a.txt"));
    }

    [Fact]
    public void Run_MissingFile_RmReturnsError()
    {
        var engine = new ScriptEngine(_fs);
        var result = engine.Run("rm несуществую.txt", _dir);
        Assert.False(result.Succeeded);
        Assert.Contains("не найден", result.Text);
    }
}