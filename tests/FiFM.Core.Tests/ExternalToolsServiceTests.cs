using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты реестра внешних инструментов (CMD-07).</summary>
public sealed class ExternalToolsServiceTests
{
    /// <summary>Ловит запущенные процессы.</summary>
    private sealed class FakeStarter : IProcessStarter
    {
        public List<(string FileName, string? Arguments, string WorkingDir)> Calls { get; } = [];
        public void Start(string fileName, string? arguments, string workingDirectory)
            => Calls.Add((fileName, arguments, workingDirectory));
    }

    [Fact]
    public void Add_AppendsTool()
    {
        var svc = new ExternalToolsService(new FakeStarter());
        svc.Add("Блокнот", "notepad %f");
        Assert.Equal(1, svc.Count);
        Assert.Equal("Блокнот", svc.Tools[0].Name);
    }

    [Fact]
    public void Add_EmptyNameOrTemplate_Throws()
    {
        var svc = new ExternalToolsService(new FakeStarter());
        Assert.Throws<ArgumentException>(() => svc.Add("", "cmd"));
        Assert.Throws<ArgumentException>(() => svc.Add("имя", ""));
    }

    [Fact]
    public void Add_MaxTools_Throws()
    {
        var svc = new ExternalToolsService(new FakeStarter());
        for (var i = 0; i < ExternalToolsService.MaxTools; i++) svc.Add($"т{i}", $"cmd {i}");
        Assert.Throws<InvalidOperationException>(() => svc.Add("лишний", "cmd"));
    }

    [Fact]
    public void Update_ChangesTool()
    {
        var svc = new ExternalToolsService(new FakeStarter());
        svc.Add("A", "a %f");
        svc.Update(0, "B", "b %p");
        Assert.Equal("B", svc.Tools[0].Name);
        Assert.Equal("b %p", svc.Tools[0].Template);
    }

    [Fact]
    public void Update_OutOfRange_Throws()
    {
        var svc = new ExternalToolsService(new FakeStarter());
        Assert.Throws<ArgumentOutOfRangeException>(() => svc.Update(0, "A", "a"));
    }

    [Fact]
    public void RemoveAt_DeletesTool()
    {
        var svc = new ExternalToolsService(new FakeStarter());
        svc.Add("A", "a");
        svc.Add("B", "b");
        svc.RemoveAt(0);
        Assert.Single(svc.Tools);
        Assert.Equal("B", svc.Tools[0].Name);
    }

    [Fact]
    public void Move_SwapsAndClamps()
    {
        var svc = new ExternalToolsService(new FakeStarter());
        svc.Add("A", "a");
        svc.Add("B", "b");
        svc.Move(0, 1);
        Assert.Equal("B", svc.Tools[0].Name);
        svc.Move(1, 5); // упор: остаётся на последнем месте
        Assert.Equal("B", svc.Tools[0].Name);
        Assert.Equal("A", svc.Tools[1].Name);
    }

    [Fact]
    public void Launch_ExpandsPlaceholdersAndStartsProcess()
    {
        var starter = new FakeStarter();
        var svc = new ExternalToolsService(starter);
        svc.Add("Блокнот", @"notepad.exe ""%f""");
        svc.Launch(0, @"C:\работа", @"C:\работа\отчёт.txt");

        var call = Assert.Single(starter.Calls);
        Assert.Equal("notepad.exe", call.FileName);
        Assert.Equal(@"C:\работа\отчёт.txt", call.Arguments); // Tokenize снимает кавычки
        Assert.Equal(@"C:\работа", call.WorkingDir);
    }

    [Fact]
    public void Launch_NoFile_SendsDirectoryOnly()
    {
        var starter = new FakeStarter();
        var svc = new ExternalToolsService(starter);
        svc.Add("Проводник", "explorer %p");
        svc.Launch(0, @"D:\данные", null);

        var call = Assert.Single(starter.Calls);
        Assert.Equal("explorer", call.FileName);
        Assert.Equal(@"D:\данные", call.Arguments);
    }

    [Fact]
    public void Constructor_CopiesInitialEntries()
    {
        var initial = new List<ExternalToolEntry> { new() { Name = "A", Template = "a" } };
        var svc = new ExternalToolsService(new FakeStarter(), initial);
        svc.Add("B", "b");
        Assert.Equal(2, svc.Count);
        Assert.Single(initial); // источник не мутируется
    }
}