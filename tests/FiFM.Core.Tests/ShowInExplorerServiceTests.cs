using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты «показать в проводнике» (OS-04): построение команды оболочки
/// и запуск через подменяемый <see cref="IProcessStarter"/>.
/// </summary>
public class ShowInExplorerServiceTests
{
    /// <summary>Ловит вызовы запуска процесса.</summary>
    private sealed class RecordingStarter : IProcessStarter
    {
        public string? FileName { get; private set; }
        public string? Arguments { get; private set; }
        public int Calls { get; private set; }
        public Exception? Throw { get; set; }

        public void Start(string fileName, string? arguments, string workingDirectory)
        {
            Calls++;
            FileName = fileName;
            Arguments = arguments;
            if (Throw is not null) throw Throw;
        }
    }

    [Fact]
    public void BuildCommand_Windows_SelectsFile()
    {
        // Формат команды проверяется по текущей ОС (CI может быть не-Windows)
        var service = new ShowInExplorerService(new RecordingStarter());
        var command = service.BuildCommand("/tmp/x.txt");
        if (OperatingSystem.IsWindows())
            Assert.Equal("explorer /select,/tmp/x.txt", command);
        else
            Assert.False(string.IsNullOrEmpty(command));
    }

    [Fact]
    public void BuildCommand_EmptyPath_Throws()
    {
        var service = new ShowInExplorerService(new RecordingStarter());
        Assert.Throws<ArgumentException>(() => service.BuildCommand(""));
    }

    [Fact]
    public void Show_ExistingDirectory_StartsProcess()
    {
        var root = Path.Combine(Path.GetTempPath(), "fifm-shell-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var starter = new RecordingStarter();
            var result = new ShowInExplorerService(starter).Show(root);
            Assert.True(result.Succeeded);
            Assert.Equal(1, starter.Calls);
            if (OperatingSystem.IsWindows())
                Assert.Equal(root, starter.Arguments);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Show_ProcessFailure_ReturnsFailWithMessage()
    {
        var starter = new RecordingStarter { Throw = new InvalidOperationException("нет проводника") };
        // На Windows путь не существует — вернётся ошибка «не найден» до запуска;
        // на других ОС команда всё равно строится и запуск падает.
        var result = new ShowInExplorerService(starter).Show("/nonexistent-dir-xyz/file.txt");
        if (OperatingSystem.IsWindows())
        {
            Assert.False(result.Succeeded);
            Assert.Contains("не найден", result.Errors[0], StringComparison.Ordinal);
        }
        else
        {
            Assert.False(result.Succeeded);
            Assert.Contains("нет проводника", result.Errors[0], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Show_NullPath_Throws()
    {
        var service = new ShowInExplorerService(new RecordingStarter());
        Assert.Throws<ArgumentException>(() => service.Show(""));
    }
}
