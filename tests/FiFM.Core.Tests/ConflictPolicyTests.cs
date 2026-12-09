namespace FiFM.Core.Tests;

/// <summary>
/// Тесты OPS-03: разрешение конфликтов имён — уникальные имена,
/// правила Overwrite/Skip/Rename, интеграция с Copy/Move через renameMap.
/// </summary>
public class ConflictPolicyTests
{
    // ==================== GenerateUniqueName ====================

    [Fact]
    public void UniqueName_NoConflict_ReturnsOriginal()
    {
        var result = ConflictPolicy.GenerateUniqueName("file.txt", _ => false);
        Assert.Equal("file.txt", result);
    }

    [Fact]
    public void UniqueName_IncrementsUntilFree()
    {
        // Заняты: file.txt, file (1).txt, file (2).txt → ждём file (3).txt
        var taken = new HashSet<string> { "file.txt", "file (1).txt", "file (2).txt" };
        var result = ConflictPolicy.GenerateUniqueName("file.txt", taken.Contains);
        Assert.Equal("file (3).txt", result);
    }

    [Fact]
    public void UniqueName_NoExtension_HandlesDotfiles()
    {
        // «.gitignore» — точка в начале часть имени, расширение отсутствует
        var taken = new HashSet<string> { ".gitignore", ".gitignore (1)" };
        var result = ConflictPolicy.GenerateUniqueName(".gitignore", taken.Contains);
        Assert.Equal(".gitignore (2)", result);
    }

    [Fact]
    public void UniqueName_MultipleDots_ExtensionLastSegment()
    {
        // «a.b.txt» и «a.b (1).txt» заняты → следующее свободное «a.b (2).txt»
        var taken = new HashSet<string> { "a.b.txt", "a.b (1).txt" };
        var result = ConflictPolicy.GenerateUniqueName("a.b.txt", taken.Contains);
        Assert.Equal("a.b (2).txt", result);
    }

    [Fact]
    public void ConflictingNames_ListsOnlyExisting()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/a.txt");
        fs.CreateFile("/src/b.txt");
        fs.CreateFile("/dst/b.txt");

        var names = ConflictPolicy.ConflictingNames(
            fs.ListDirectory("/src", new DirectoryListOptions()), "/dst", fs);

        Assert.Equal(["b.txt"], names);
    }

    // ==================== Resolve: правила ====================

    [Fact]
    public void Resolve_NoConflicts_PassesThrough()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/a.txt");

        var resolution = ConflictPolicy.Resolve(
            fs.ListDirectory("/src", new DirectoryListOptions()), "/dst", fs, ConflictRule.Skip);

        Assert.False(resolution.HasConflicts);
        Assert.Single(resolution.Items);
        Assert.Empty(resolution.RenameMap);
        Assert.Empty(resolution.SkippedNames);
    }

    [Fact]
    public void Resolve_Overwrite_KeepsAll()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/a.txt");
        fs.CreateFile("/dst/a.txt");

        var resolution = ConflictPolicy.Resolve(
            fs.ListDirectory("/src", new DirectoryListOptions()), "/dst", fs, ConflictRule.Overwrite);

        Assert.True(resolution.HasConflicts);
        Assert.Single(resolution.Items); // элемент остаётся, перезапись — штатный путь
        Assert.Empty(resolution.RenameMap);
    }

    [Fact]
    public void Resolve_Skip_RemovesConflicting()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/a.txt");
        fs.CreateFile("/src/b.txt");
        fs.CreateFile("/dst/a.txt");

        var resolution = ConflictPolicy.Resolve(
            fs.ListDirectory("/src", new DirectoryListOptions()), "/dst", fs, ConflictRule.Skip);

        Assert.True(resolution.HasConflicts);
        Assert.Single(resolution.Items); // только b.txt
        Assert.Equal("b.txt", resolution.Items[0].Name);
        Assert.Equal(["a.txt"], resolution.SkippedNames);
    }

    [Fact]
    public void Resolve_Rename_BuildsRenameMap()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/a.txt");
        fs.CreateFile("/dst/a.txt");
        fs.CreateFile("/dst/a (1).txt");

        var resolution = ConflictPolicy.Resolve(
            fs.ListDirectory("/src", new DirectoryListOptions()), "/dst", fs, ConflictRule.Rename);

        Assert.True(resolution.HasConflicts);
        Assert.Single(resolution.RenameMap);
        Assert.Equal("a (2).txt", resolution.RenameMap["/src/a.txt"]);
    }

    // ==================== Интеграция с Copy/Move ====================

    [Fact]
    public void Copy_WithRenameMap_UsesNewNames()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/a.txt");
        fs.CreateFile("/dst/a.txt");
        fs.WriteAllBytes("/dst/a.txt", [0]);
        var ops = new FileOperations(fs);

        var result = ops.Copy(fs.ListDirectory("/src", new DirectoryListOptions()), "/dst",
            overwrite: false,
            renameMap: new Dictionary<string, string> { ["/src/a.txt"] = "a (1).txt" });

        Assert.True(result.Succeeded);
        Assert.Equal([0], fs.ReadAllBytes("/dst/a.txt"));       // оригинал не тронут
        Assert.True(fs.Exists("/dst/a (1).txt"));               // копия под новым именем
    }

    [Fact]
    public void Move_WithRenameMap_UsesNewNames()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/a.txt");
        fs.CreateFile("/dst/a.txt");
        fs.WriteAllBytes("/dst/a.txt", [0]);
        var ops = new FileOperations(fs);

        var result = ops.Move(fs.ListDirectory("/src", new DirectoryListOptions()), "/dst",
            overwrite: false,
            renameMap: new Dictionary<string, string> { ["/src/a.txt"] = "a (1).txt" });

        Assert.True(result.Succeeded);
        Assert.Equal([0], fs.ReadAllBytes("/dst/a.txt"));
        Assert.True(fs.Exists("/dst/a (1).txt"));
        Assert.False(fs.Exists("/src/a.txt")); // источник перемещён
    }
}