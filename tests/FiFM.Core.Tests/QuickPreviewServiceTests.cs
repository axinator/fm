using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты сервиса быстрого просмотра (PNL-01).</summary>
public sealed class QuickPreviewServiceTests : IDisposable
{
    private readonly string _dir;
    private readonly IFileSystem _fs = new RealFileSystem();

    public QuickPreviewServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "fifm-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* тест чистит сам */ }
    }

    private FileEntry WriteFile(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        _fs.WriteAllText(path, content);
        return _fs.GetFileInfo(path)!;
    }

    [Fact]
    public void BuildPreview_TextFile_ShowsSummaryAndContent()
    {
        var entry = WriteFile("текст.txt", "привет\nмир");
        var preview = new QuickPreviewService(_fs).BuildPreview(entry);
        Assert.Contains("текст.txt", preview);
        Assert.Contains("файл", preview);
        Assert.Contains("Содержимое (текст, начало):", preview);
        Assert.Contains("привет", preview);
    }

    [Fact]
    public void BuildPreview_BinaryFile_ShowsHexDump()
    {
        var path = Path.Combine(_dir, "данные.bin");
        _fs.WriteAllBytes(path, [0, 1, 2, 255, 128, 65, 66, 67]);
        var entry = _fs.GetFileInfo(path)!;
        var preview = new QuickPreviewService(_fs).BuildPreview(entry);
        Assert.Contains("hex", preview);
        Assert.Contains("00 01 02 FF", preview);
        Assert.Contains("ABC", preview); // печатаемые байты видны в ascii-части
    }

    [Fact]
    public void BuildPreview_Directory_ListsChildren()
    {
        _fs.CreateDirectory(Path.Combine(_dir, "кат"));
        _fs.WriteAllText(Path.Combine(_dir, "кат", "внутри.txt"), "");
        var entry = _fs.GetFileInfo(Path.Combine(_dir, "кат"))!;
        var preview = new QuickPreviewService(_fs).BuildPreview(entry);
        Assert.Contains("каталог", preview);
        Assert.Contains("внутри.txt", preview);
    }

    [Fact]
    public void BuildPreview_EmptyDirectory_MarksEmpty()
    {
        _fs.CreateDirectory(Path.Combine(_dir, "пусто"));
        var entry = _fs.GetFileInfo(Path.Combine(_dir, "пусто"))!;
        var preview = new QuickPreviewService(_fs).BuildPreview(entry);
        Assert.Contains("(пусто)", preview);
    }

    [Fact]
    public void BuildPreview_MissingFile_ReportsError()
    {
        var entry = new FileEntry { FullPath = Path.Combine(_dir, "нет.txt"), Name = "нет.txt" };
        var preview = new QuickPreviewService(_fs).BuildPreview(entry);
        Assert.Contains("предпросмотр недоступен", preview);
    }

    [Fact]
    public void BuildPreview_LargeFile_LimitsRead()
    {
        var path = Path.Combine(_dir, "большой.txt");
        var content = new string('x', QuickPreviewService.MaxPreviewBytes + 1024);
        _fs.WriteAllText(path, content);
        var entry = _fs.GetFileInfo(path)!;
        var preview = new QuickPreviewService(_fs).BuildPreview(entry);
        // превью ограничено: не весь текст попал в вывод
        Assert.True(preview.Length < content.Length);
    }

    [Fact]
    public void LooksLikeText_PlainText_True()
        => Assert.True(QuickPreviewService.LooksLikeText("обычный текст"u8.ToArray()));

    [Fact]
    public void LooksLikeText_BinaryWithControls_False()
        => Assert.False(QuickPreviewService.LooksLikeText([0, 1, 2, 3, 4, 5, 6, 7, 8]));

    [Fact]
    public void LooksLikeText_Empty_True()
        => Assert.True(QuickPreviewService.LooksLikeText([]));

    [Fact]
    public void BuildPreview_NullEntry_Throws()
        => Assert.Throws<ArgumentNullException>(() => new QuickPreviewService(_fs).BuildPreview(null!));
}