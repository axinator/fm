using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты атрибутов элементов (META-02): чтение/установка атрибутов
/// через IFileSystem, флаг возможностей, массовые операции и описание.
/// </summary>
public class AttributeTests
{
    [Fact]
    public void LocalFileSystem_SupportsAttributes()
    {
        // Локальная ФС и виртуальная ФС объявляют поддержку атрибутов
        Assert.True(new InMemoryFileSystem().Capabilities.SupportsAttributes);
        Assert.True(new RealFileSystem().Capabilities.SupportsAttributes);
    }

    [Fact]
    public void GetAttributes_Default_Normal()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/d");
        fs.SeedFile("/d/a.txt", "data");

        // По умолчанию атрибуты — Normal
        Assert.Equal(FileAttributes.Normal, fs.GetAttributes("/d/a.txt"));
    }

    [Fact]
    public void SetAttributes_ReadOnly_IsVisible()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/d");
        fs.SeedFile("/d/a.txt", "data");

        fs.SetAttributes("/d/a.txt", FileAttributes.ReadOnly);
        Assert.Equal(FileAttributes.ReadOnly, fs.GetAttributes("/d/a.txt"));
    }

    [Fact]
    public void Toggle_AddAndRemove_HiddenFlag()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/d");
        fs.SeedFile("/d/a.txt", "data");

        var add = AttributeService.Toggle(fs, "/d/a.txt", FileAttributes.Hidden, add: true);
        Assert.True(add.Succeeded);
        // Флаг Hidden обязателен; Normal может не нулироваться — сравниваем флаг
        Assert.True((fs.GetAttributes("/d/a.txt") & FileAttributes.Hidden) != 0);

        var remove = AttributeService.Toggle(fs, "/d/a.txt", FileAttributes.Hidden, add: false);
        Assert.True(remove.Succeeded);
        // Normal = 0, поэтому проверять отсутствие флага
        Assert.Equal(0, (int)(fs.GetAttributes("/d/a.txt") & FileAttributes.Hidden));
    }

    [Fact]
    public void Toggle_AlreadyInTargetState_NoChange()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/d");
        fs.SeedFile("/d/a.txt", "data");

        // Флаг уже установлен — повторная установка не требует изменений
        AttributeService.Toggle(fs, "/d/a.txt", FileAttributes.ReadOnly, add: true);
        var repeat = AttributeService.Toggle(fs, "/d/a.txt", FileAttributes.ReadOnly, add: true);
        Assert.True(repeat.Succeeded);
        Assert.Equal(0, repeat.ProcessedCount);
    }

    [Fact]
    public void Describe_RussianNames()
    {
        Assert.Equal("обычный", AttributeService.Describe(FileAttributes.Normal));
        var desc = AttributeService.Describe(
            FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive);
        Assert.Contains("только чтение", desc);
        Assert.Contains("скрытый", desc);
        Assert.Contains("системный", desc);
        Assert.Contains("архивный", desc);
    }

    [Fact]
    public void AttributeService_Set_MissingElement_Fail()
    {
        var fs = new InMemoryFileSystem();
        var result = AttributeService.Set(fs, "/d/nope.txt", FileAttributes.Hidden);
        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void BatchApply_ToManyFiles_AllSet()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/d");
        fs.SeedFile("/d/a.txt", "a");
        fs.SeedFile("/d/b.txt", "bb");
        fs.SeedFile("/d/c.txt", "ccc");

        // Массовая установка «скрытый + только чтение» для всех файлов каталога
        foreach (var e in fs.ListDirectory("/d", new DirectoryListOptions()).Where(e => !e.IsDirectory))
            AttributeService.Set(fs, e.FullPath, FileAttributes.Hidden | FileAttributes.ReadOnly);

        var hidden = fs.ListDirectory("/d", new DirectoryListOptions(ShowHidden: true))
            .Where(e => (e.Attributes & FileAttributes.Hidden) != 0)
            .Count();
        Assert.Equal(3, hidden);
    }

    [Fact]
    public void FileSystem_WithoutAttributesSupport_DefaultThrows()
    {
        // ФС без поддержки атрибутов: методы интерфейса бросают NotSupportedException
        // (вызов через ссылку на интерфейс — члену по умолчанию нужен интерфейс)
        IFileSystem fs = new NoAttrFileSystem();
        Assert.False(fs.Capabilities.SupportsAttributes);
        Assert.False(AttributeService.Supports(fs));
        Assert.Throws<NotSupportedException>(() => fs.GetAttributes("/x"));
        Assert.Throws<NotSupportedException>(() => fs.SetAttributes("/x", FileAttributes.Hidden));
    }

    [Fact]
    public void AttributeService_OnUnsupportedFs_NoOpSuccess()
    {
        // На ФС без поддержки атрибутов установка — успешный no-op
        var fs = new NoAttrFileSystem();
        var result = AttributeService.Set(fs, "/x", FileAttributes.Hidden);
        Assert.True(result.Succeeded);
        Assert.Equal(0, result.ProcessedCount);
    }

    /// <summary>Минимальная ФС без поддержки атрибутов и дат.</summary>
    private sealed class NoAttrFileSystem : IFileSystem
    {
        public bool SupportsPosixPaths => true;
        public FsCapabilities Capabilities => new(FsCapabilityKind.PosixPaths);
        public IReadOnlyList<string> GetRoots() => ["/x"];
        public bool Exists(string path) => false;
        public bool IsDirectory(string path) => false;
        public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options) => [];
        public void CreateDirectory(string path) { }
        public bool CreateFile(string path) => false;
        public void Move(string source, string dest) { }
        public void CopyFile(string sourceFile, string destFile, bool overwrite) { }
        public void DeleteFile(string path) { }
        public void DeleteDirectory(string path) { }
        public long GetFreeSpace(string path) => -1;
        public void CopyDirectory(string sourceDir, string destDir, bool overwrite) { }
        public string ReadAllText(string path) => "";
        public byte[] ReadAllBytes(string path) => [];
        public void WriteAllBytes(string path, byte[] content) { }
        public void WriteAllText(string path, string text) { }
        public FileTimes GetFileTimes(string path) => new();
        public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite) { }
    }
}
