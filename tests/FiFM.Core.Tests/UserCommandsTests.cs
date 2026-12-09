using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты пользовательских команд и плейсхолдеров (CMD-03/CMD-06):
/// раскрытие %p/%f/%n/%e/%%, хранение в конфигурации.
/// </summary>
public class UserCommandsTests : TempDirFixture
{
    private string ConfigPath(string name = "config.json") => Path.Combine(Root, name);

    // ===== Плейсхолдеры (CMD-06) =====

    [Fact]
    public void Expand_DirectoryPlaceholder_ReplacesPercentP()
    {
        var result = CommandPlaceholders.Expand("notepad %p\\readme.txt", @"C:\work", null);
        Assert.Equal(@"notepad C:\work\readme.txt", result);
    }

    [Fact]
    public void Expand_FilePlaceholder_ReplacesPercentF()
    {
        var result = CommandPlaceholders.Expand("git log %f", @"C:\repo", @"C:\repo\main.cs");
        Assert.Equal(@"git log C:\repo\main.cs", result);
    }

    [Fact]
    public void Expand_NameAndExtensionPlaceholders()
    {
        var result = CommandPlaceholders.Expand("%n_%e", @"C:\docs", @"C:\docs\report.docx");
        Assert.Equal("report_docx", result);
    }

    [Fact]
    public void Expand_NoSelection_EmptyFilePlaceholders()
    {
        var result = CommandPlaceholders.Expand("[%f][%n][%e]", @"C:\work", null);
        Assert.Equal("[][][]", result);
    }

    [Fact]
    public void Expand_PercentPercent_IsLiteralPercent()
    {
        var result = CommandPlaceholders.Expand("100%% done %p", @"C:\work", null);
        Assert.Equal(@"100% done C:\work", result);
    }

    [Fact]
    public void Expand_UnknownPlaceholder_LeftAsIs()
    {
        var result = CommandPlaceholders.Expand("%x %p", @"C:\work", null);
        Assert.Equal(@"%x C:\work", result);
    }

    [Fact]
    public void Expand_TrailingPercent_LeftAsIs()
    {
        var result = CommandPlaceholders.Expand("50%", @"C:\work", null);
        Assert.Equal("50%", result);
    }

    [Fact]
    public void Expand_MultipleOccurrences()
    {
        var result = CommandPlaceholders.Expand("%f -> %f", @"C:\", @"C:\a.txt");
        Assert.Equal(@"C:\a.txt -> C:\a.txt", result);
    }

    // ===== Хранение в конфигурации (CMD-03) =====

    [Fact]
    public void UserCommands_DefaultToEmpty()
    {
        var config = new AppConfig();
        Assert.Empty(config.UserCommands);
    }

    [Fact]
    public void UserCommands_RoundTrip_ThroughJsonStore()
    {
        var store = new JsonConfigStore(ConfigPath());
        var config = new AppConfig
        {
            UserCommands =
            [
                new UserCommandEntry { Name = "Блокнот", Template = "notepad %f" },
                new UserCommandEntry { Name = "Проводник", Template = "explorer %p" },
            ],
        };

        store.Save(config);
        var loaded = store.Load();

        Assert.Equal(2, loaded.UserCommands.Count);
        Assert.Equal("Блокнот", loaded.UserCommands[0].Name);
        Assert.Equal("notepad %f", loaded.UserCommands[0].Template);
        Assert.Equal("Проводник", loaded.UserCommands[1].Name);
    }

    [Fact]
    public void UserCommands_OldConfigWithoutField_LoadsWithEmptyList()
    {
        // Конфигурация старого формата (без UserCommands) — не ломает загрузку
        File.WriteAllText(ConfigPath(), """{"ShowHidden": true}""");
        var store = new JsonConfigStore(ConfigPath());

        var config = store.Load();

        Assert.True(config.ShowHidden);
        Assert.Empty(config.UserCommands);
    }

    // ===== Выполнение как внешней команды (CMD-03) =====

    [Fact]
    public void ExecuteExternal_UnknownCommand_ReturnsError()
    {
        var realDir = Path.GetTempPath();
        var result = CommandShell.ExecuteExternal("this-command-does-not-exist-xyz", realDir);
        Assert.NotEqual(0, result.ExitCode);
        Assert.NotEmpty(result.Output);
    }

    [Fact]
    public void ExecuteExternal_RunsCommand_InWorkingDirectory()
    {
        var realDir = Path.GetTempPath();
        var result = CommandShell.ExecuteExternal("echo palette-test", realDir);
        Assert.Contains("palette-test", result.Text);
        Assert.Equal(0, result.ExitCode);
    }
}