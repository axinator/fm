using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты панели кнопок пользователя (<see cref="ButtonBarService"/>, CMD-04).</summary>
public sealed class ButtonBarServiceTests
{
    [Fact]
    public void Add_AppendsEntry()
    {
        var bar = new ButtonBarService();
        bar.Add("Копия пути", "echo %f");
        Assert.Single(bar.Entries);
        Assert.Equal("Копия пути", bar.Entries[0].Name);
        Assert.Equal("echo %f", bar.Entries[0].Template);
    }

    [Fact]
    public void Add_EmptyNameOrTemplate_Throws()
    {
        var bar = new ButtonBarService();
        Assert.Throws<ArgumentException>(() => bar.Add("", "echo"));
        Assert.Throws<ArgumentException>(() => bar.Add("x", "  "));
    }

    [Fact]
    public void Add_MaxButtons_Throws()
    {
        var bar = new ButtonBarService();
        for (var i = 0; i < ButtonBarService.MaxButtons; i++) bar.Add($"b{i}", "cmd");
        Assert.Throws<InvalidOperationException>(() => bar.Add("overflow", "cmd"));
    }

    [Fact]
    public void Update_ChangesEntry()
    {
        var bar = new ButtonBarService();
        bar.Add("старое", "a");
        bar.Update(0, "новое", "b", "подсказка");
        Assert.Equal("новое", bar.Entries[0].Name);
        Assert.Equal("b", bar.Entries[0].Template);
        Assert.Equal("подсказка", bar.Entries[0].ToolTip);
    }

    [Fact]
    public void Update_OutOfRange_Throws()
    {
        var bar = new ButtonBarService();
        Assert.Throws<ArgumentOutOfRangeException>(() => bar.Update(0, "x", "y"));
    }

    [Fact]
    public void RemoveAt_DeletesEntry()
    {
        var bar = new ButtonBarService();
        bar.Add("a", "1");
        bar.Add("b", "2");
        bar.RemoveAt(0);
        Assert.Single(bar.Entries);
        Assert.Equal("b", bar.Entries[0].Name);
        Assert.Throws<ArgumentOutOfRangeException>(() => bar.RemoveAt(5));
    }

    [Fact]
    public void Move_SwapsPositions()
    {
        var bar = new ButtonBarService();
        bar.Add("a", "1");
        bar.Add("b", "2");
        bar.Add("c", "3");
        bar.Move(0, 1);
        Assert.Equal(["b", "a", "c"], bar.Entries.Select(e => e.Name));
        bar.Move(2, -1);
        Assert.Equal(["b", "c", "a"], bar.Entries.Select(e => e.Name));
    }

    [Fact]
    public void Move_Boundary_NoChange()
    {
        var bar = new ButtonBarService();
        bar.Add("a", "1");
        bar.Move(0, -1); // упор сверху
        Assert.Equal("a", bar.Entries[0].Name);
        bar.Move(0, 1);  // упор снизу (единственная кнопка)
        Assert.Equal("a", bar.Entries[0].Name);
    }

    [Fact]
    public void BuildCommand_ExpandsPlaceholders()
    {
        var bar = new ButtonBarService();
        bar.Add("x", "echo %p %f %n %e");
        var command = bar.BuildCommand(bar.Entries[0], @"C:\work", @"C:\work\отчёт.txt");
        Assert.Equal(@"echo C:\work C:\work\отчёт.txt отчёт txt", command);
    }

    [Fact]
    public void Constructor_CopiesInitialEntries()
    {
        var initial = new List<ButtonBarEntry> { new() { Name = "a", Template = "1" } };
        var bar = new ButtonBarService(initial);
        initial[0].Name = "изменено";
        Assert.Equal("a", bar.Entries[0].Name); // копия, не ссылка
        Assert.NotSame(initial[0], bar.Entries[0]);
    }
}