using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Базовый класс тестов с изолированным временным каталогом:
/// каждый тест получает собственный tmp-каталог, удаляемый после теста.
/// </summary>
public abstract class TempDirFixture : IDisposable
{
    /// <summary>Корневой временный каталог текущего теста.</summary>
    protected string Root { get; }

    protected RealFileSystem Fs { get; } = new();

    protected TempDirFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "fifm-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    /// <summary>Создаёт подкаталог внутри Root и возвращает его путь.</summary>
    protected string MakeDir(string name)
    {
        var path = Path.GetFullPath(Path.Combine(Root, name));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Создаёт файл с заданным содержимым и возвращает его путь.
    /// Промежуточные каталоги создаются автоматически.</summary>
    protected string MakeFile(string name, string content = "x")
    {
        var path = Path.GetFullPath(Path.Combine(Root, name));
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, content);
        return path;
    }

    /// <inheritdoc />
    public virtual void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); }
        catch { /* временный каталог мог остаться — не критично */ }
    }
}
