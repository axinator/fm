namespace FiFM.Core.Tests;

/// <summary>
/// Тесты SEC-04: валидация имён и путей (недопустимые символы,
/// зарезервированные имена Windows, «..»-переходы, POSIX-режим).
/// </summary>
public class PathValidatorTests
{
    // ==================== Имена: Windows ====================

    [Theory]
    [InlineData("file.txt")]
    [InlineData("отчёт 2026.docx")]
    [InlineData("a-b_c (1)")]
    public void ValidateName_ValidWindows_Passes(string name)
    {
        Assert.True(PathValidator.ValidateName(name).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void ValidateName_Empty_Fails(string? name)
    {
        Assert.False(PathValidator.ValidateName(name).IsValid);
    }

    [Theory]
    [InlineData("a<b")]
    [InlineData("a>b")]
    [InlineData("a:b")]
    [InlineData("a\"b")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a|b")]
    [InlineData("a?b")]
    [InlineData("a*b")]
    [InlineData("a\bb")] // управляющий символ
    public void ValidateName_InvalidChars_Fails(string name)
    {
        var result = PathValidator.ValidateName(name);
        Assert.False(result.IsValid);
        Assert.NotNull(result.Error);
    }

    [Theory]
    [InlineData("name ")]
    [InlineData("name.")]
    public void ValidateName_TrailingSpaceOrDot_Fails(string name)
    {
        Assert.False(PathValidator.ValidateName(name).IsValid);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("con.txt")]
    [InlineData("NUL")]
    [InlineData("COM1")]
    [InlineData("LPT9.log")]
    [InlineData("PRN")]
    public void ValidateName_WindowsReserved_Fails(string name)
    {
        var result = PathValidator.ValidateName(name);
        Assert.False(result.IsValid);
        Assert.Contains("зарезервировано", result.Error!, StringComparison.Ordinal);
    }

    // ==================== Имена: POSIX ====================

    [Theory]
    [InlineData("file.txt")]
    [InlineData("отчёт")]
    [InlineData("a:b")]   // в POSIX «:» допустимо
    [InlineData("a*b")]
    public void ValidateName_Posix_Passes(string name)
    {
        Assert.True(PathValidator.ValidateName(name, posix: true).IsValid);
    }

    [Fact]
    public void ValidateName_Posix_SlashFails()
    {
        Assert.False(PathValidator.ValidateName("a/b", posix: true).IsValid);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public void ValidateName_DotSegments_Fail(string name)
    {
        Assert.False(PathValidator.ValidateName(name).IsValid);
        Assert.False(PathValidator.ValidateName(name, posix: true).IsValid);
    }

    // ==================== Пути ====================

    [Fact]
    public void ValidatePath_Normal_Passes()
    {
        Assert.True(PathValidator.ValidatePath("/home/user/docs").IsValid);
        Assert.True(PathValidator.ValidatePath(@"C:\Users\admin").IsValid);
        Assert.True(PathValidator.ValidatePath("relative/dir").IsValid);
    }

    [Theory]
    [InlineData("/home/../etc")]
    [InlineData("a/../../b")]
    [InlineData(@".\..\windows")]
    public void ValidatePath_DoubleDot_Blocked(string path)
    {
        var result = PathValidator.ValidatePath(path);
        Assert.False(result.IsValid);
        Assert.Contains("..", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidatePath_Empty_Fails()
    {
        Assert.False(PathValidator.ValidatePath("").IsValid);
        Assert.False(PathValidator.ValidatePath(null).IsValid);
    }

    [Fact]
    public void ValidatePath_DotsCollapsed_Allowed()
    {
        // «.»-сегменты допустимы (схлопываются нормализацией)
        Assert.True(PathValidator.ValidatePath("./a/./b").IsValid);
    }

    // ==================== Интеграция с FileOperations ====================
    // Интеграционные тесты — на RealFileSystem (правила имени зависят от ФС:
    // InMemoryFileSystem — POSIX, где «:» и «|» допустимы)

    [Fact]
    public void CreateFile_InvalidName_FailsWithReason()
    {
        if (!OperatingSystem.IsWindows()) return; // правила имён — ОС-зависимые
        var dir = TempDir();
        try
        {
            var ops = new FileOperations(new RealFileSystem());
            var result = ops.CreateFile(dir, "bad:name.txt");
            Assert.False(result.Succeeded);
            Assert.Contains("Недопустимый символ", result.Errors[0], StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(dir, "bad:name.txt")));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void CreateDirectory_ReservedName_Fails()
    {
        if (!OperatingSystem.IsWindows()) return;
        var dir = TempDir();
        try
        {
            var ops = new FileOperations(new RealFileSystem());
            var result = ops.CreateDirectory(dir, "CON");
            Assert.False(result.Succeeded);
            Assert.Contains("зарезервировано", result.Errors[0], StringComparison.Ordinal);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Rename_InvalidName_Fails()
    {
        if (!OperatingSystem.IsWindows()) return;
        var dir = TempDir();
        try
        {
            var file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");
            var ops = new FileOperations(new RealFileSystem());

            var result = ops.Rename(file, "b|c.txt");
            Assert.False(result.Succeeded);
            Assert.True(File.Exists(file)); // имя не изменено
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void CreateFile_PosixFs_AllowsColonInName()
    {
        var fs = new InMemoryFileSystem(); // POSIX-имена
        fs.CreateDirectory("/docs");
        var ops = new FileOperations(fs);

        var result = ops.CreateFile("/docs", "report:2026.txt");
        Assert.True(result.Succeeded);
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm_sec04_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}