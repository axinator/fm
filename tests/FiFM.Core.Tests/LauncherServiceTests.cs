using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Фиктивный стартер процессов: вместо реального запуска запоминает вызовы.
/// </summary>
public sealed class FakeProcessStarter : IProcessStarter
{
    /// <summary>Последний выполненный вызов запуска.</summary>
    public (string FileName, string? Arguments, string WorkingDir)? LastCall { get; private set; }

    /// <summary>Число запусков.</summary>
    public int StartCount { get; private set; }

    /// <inheritdoc />
    public void Start(string fileName, string? arguments, string workingDirectory)
    {
        LastCall = (fileName, arguments, workingDirectory);
        StartCount++;
    }
}

/// <summary>
/// Тесты LauncherService: открытие файла и терминала
/// на разных платформах проверяется через FakeProcessStarter.
/// </summary>
public class LauncherServiceTests
{
    /// <summary>OpenFile запускает процесс с путём файла в аргументах.</summary>
    [Fact]
    public void OpenFile_StartsProcessWithPath()
    {
        var starter = new FakeProcessStarter();
        var service = new LauncherService(starter);

        service.OpenFile("/tmp/test.txt");

        Assert.Equal(1, starter.StartCount);
        Assert.NotNull(starter.LastCall);
        // На любой поддерживаемой ОС путь должен присутствовать в аргументах
        var (_, args, _) = starter.LastCall!.Value;
        Assert.Contains("test.txt", args ?? string.Empty);
    }

    /// <summary>OpenFile использует правильное базовое имя по ОС.</summary>
    [Fact]
    public void OpenFile_CorrectPlatformCommand()
    {
        var starter = new FakeProcessStarter();
        var service = new LauncherService(starter);

        service.OpenFile("/x/y.txt");

        var expected = OperatingSystem.IsWindows() ? "cmd"
            : OperatingSystem.IsLinux() ? "xdg-open"
            : "open";
        Assert.Equal(expected, starter.LastCall!.Value.FileName);
    }

    /// <summary>OpenTerminal запускает терминал в указанном каталоге.</summary>
    [Fact]
    public void OpenTerminal_StartsInDirectory()
    {
        var starter = new FakeProcessStarter();
        var service = new LauncherService(starter);

        service.OpenTerminal("/tmp");

        Assert.Equal(1, starter.StartCount);
        // На Linux первый терминал может отсутствовать; Fake всегда «успешен»,
        // поэтому вызов гарантированно происходит
        Assert.Equal("/tmp", starter.LastCall!.Value.WorkingDir);
    }

    /// <summary>OpenTerminal на Windows предпочитает Windows Terminal (CMD-02).</summary>
    [Fact]
    public void OpenTerminal_Windows_PrefersWindowsTerminal()
    {
        if (!OperatingSystem.IsWindows()) return;
        var starter = new FakeProcessStarter();
        new LauncherService(starter).OpenTerminal("C:\\work");
        Assert.Equal("wt", starter.LastCall!.Value.FileName);
        Assert.Contains("C:\\work", starter.LastCall!.Value.Arguments);
        Assert.Equal(1, starter.StartCount);
    }

    /// <summary>Если Windows Terminal недоступен — откат на cmd (CMD-02).</summary>
    [Fact]
    public void OpenTerminal_Windows_FallsBackToCmd_WhenWtMissing()
    {
        if (!OperatingSystem.IsWindows()) return;
        var starter = new FailingFirstProcessStarter();
        new LauncherService(starter).OpenTerminal("C:\\work");
        Assert.Equal("cmd", starter.LastCall!.Value.FileName);
    }
}

/// <summary>
/// Стартер, который «не находит» первый запуск (имитация отсутствия
/// Windows Terminal) и успешен для последующих — для проверки отката на cmd.
/// </summary>
public sealed class FailingFirstProcessStarter : IProcessStarter
{
    /// <summary>Последний выполненный вызов запуска.</summary>
    public (string FileName, string? Arguments, string WorkingDir)? LastCall { get; private set; }

    /// <inheritdoc />
    public void Start(string fileName, string? arguments, string workingDirectory)
    {
        if (fileName == "wt")
            throw new InvalidOperationException("wt не установлен");
        LastCall = (fileName, arguments, workingDirectory);
    }
}
