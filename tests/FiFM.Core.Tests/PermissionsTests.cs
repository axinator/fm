using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты этапа 14 — права файлов и атрибуты (аналог chmod в Midnight Commander):
/// разбор/формат прав, PermissionsService через IFileSystem, распространение
/// прав при перемещении/копировании и ограничение для ФС без поддержки прав.
/// </summary>
public class PermissionsTests
{
    // ==================== Разбор и формат ====================

    [Fact]
    public void Parse_Octal_755()
    {
        var p = UnixPermissions.Parse("755");
        Assert.Equal(0b111101101, p.Mode);
        Assert.Equal("rwxr-xr-x", p.Symbolic);
        Assert.Equal("755", p.Octal);
    }

    [Fact]
    public void Parse_Octal_644_WithLeadingZero()
    {
        var p = UnixPermissions.Parse("0644");
        Assert.Equal("rw-r--r--", p.Symbolic);
        Assert.Equal("644", p.Octal);
    }

    [Theory]
    [InlineData("700", "rwx------")]
    [InlineData("600", "rw-------")]
    [InlineData("777", "rwxrwxrwx")]
    [InlineData("666", "rw-rw-rw-")]
    [InlineData("444", "r--r--r--")]
    [InlineData("000", "---------")]
    public void Parse_Octal_Matrix(string octal, string expectedSymbolic)
    {
        var p = UnixPermissions.Parse(octal);
        Assert.Equal(expectedSymbolic, p.Symbolic);
        Assert.Equal(octal, p.Octal);
    }

    [Theory]
    [InlineData("rwxr-xr--", 0b111101100)]
    [InlineData("rw-rw-rw-", 0b110110110)]
    [InlineData("r--r--r--", 0b100100100)]
    public void Parse_Symbolic(string symbolic, int expectedMode)
    {
        var p = UnixPermissions.Parse(symbolic);
        Assert.Equal(expectedMode, p.Mode);
        Assert.Equal(symbolic, p.Symbolic);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("888")]      // не восьмеричные цифры
    [InlineData("9999")]     // превышает 777
    [InlineData("rwx")]      // короткий символьный
    [InlineData("rwxr-xr-x+")] // 10 символов
    public void Parse_Invalid_ThrowsFormatException(string text)
    {
        Assert.Throws<FormatException>(() => UnixPermissions.Parse(text));
    }

    [Fact]
    public void TryParse_Invalid_ReturnsFalse()
    {
        Assert.False(UnixPermissions.TryParse("мусор", out _));
        Assert.True(UnixPermissions.TryParse("640", out var ok));
        Assert.Equal("rw-r-----", ok.Symbolic);
    }

    [Fact]
    public void FromMode_RoundTrip()
    {
        foreach (int mode in new[] { 0, 7, 64, 0b111101101, 0b110100100, 0b111111111 })
        {
            var p = UnixPermissions.FromMode(mode);
            Assert.Equal(mode, p.Mode);
            Assert.Equal(mode, UnixPermissions.Parse(p.Octal).Mode);
        }
    }

    [Fact]
    public void Defaults_File644_Directory755()
    {
        Assert.Equal("644", UnixPermissions.DefaultFile.Octal);
        Assert.Equal("rw-r--r--", UnixPermissions.DefaultFile.Symbolic);
        Assert.Equal("755", UnixPermissions.DefaultDirectory.Octal);
        Assert.Equal("rwxr-xr-x", UnixPermissions.DefaultDirectory.Symbolic);
    }

    [Fact]
    public void Octal_AlwaysThreeDigits()
    {
        // 064 → «064», а не «64»
        Assert.Equal("064", UnixPermissions.FromMode(0b000110100).Octal);
        Assert.Equal("000", UnixPermissions.FromMode(0).Octal);
    }

    // ==================== PermissionsService ====================

    [Fact]
    public void Service_GetDefaultModes_InMemory()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/srv");
        fs.CreateFile("/srv/app.sh");
        var service = new PermissionsService();

        // Новые элементы: каталог 755, файл 644
        Assert.Equal("755", service.GetPermissions(fs, "/srv").Octal);
        Assert.Equal("644", service.GetPermissions(fs, "/srv/app.sh").Octal);
    }

    [Fact]
    public void Service_SetAndGet_RoundTrip()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateFile("/data.txt");
        var service = new PermissionsService();

        service.SetPermissions(fs, "/data.txt", UnixPermissions.Parse("600"));
        Assert.Equal("rw-------", service.GetPermissions(fs, "/data.txt").Symbolic);

        service.SetPermissions(fs, "/data.txt", UnixPermissions.Parse("777"));
        Assert.Equal("rwxrwxrwx", service.GetPermissions(fs, "/data.txt").Symbolic);
    }

    [Fact]
    public void Service_MissingPath_Throws()
    {
        var fs = new InMemoryFileSystem();
        var service = new PermissionsService();

        Assert.Throws<FileNotFoundException>(() => service.GetPermissions(fs, "/nope"));
        Assert.Throws<FileNotFoundException>(() => service.SetPermissions(fs, "/nope", UnixPermissions.DefaultFile));
    }

    [Fact]
    public void Service_UnsupportedFs_ThrowsNotSupportedException()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm_perm_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "f.txt"), "x");
            var local = new RealFileSystem();
            var service = new PermissionsService();

            Assert.False(PermissionsService.Supports(local));
            Assert.Throws<NotSupportedException>(() => service.GetPermissions(local, Path.Combine(dir, "f.txt")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Service_Supports_InMemoryTrue()
    {
        Assert.True(PermissionsService.Supports(new InMemoryFileSystem()));
    }

    // ==================== Распространение прав ====================

    [Fact]
    public void Mode_SurvivesMove()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateFile("/a.txt");
        fs.SetUnixMode("/a.txt", 0b110000000); // 600
        fs.Move("/a.txt", "/b.txt");

        Assert.Equal("600", UnixPermissions.FromMode(fs.GetUnixMode("/b.txt")).Octal);
    }

    [Fact]
    public void Mode_SurvivesCopyFile()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateFile("/src.txt");
        fs.SetUnixMode("/src.txt", 0b100101101); // 455
        fs.CopyFile("/src.txt", "/dst.txt", overwrite: false);

        Assert.Equal("455", UnixPermissions.FromMode(fs.GetUnixMode("/dst.txt")).Octal);
    }

    [Fact]
    public void Mode_ClearedOnDelete()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/d");
        fs.CreateFile("/d/f.txt");
        fs.SetUnixMode("/d/f.txt", 0b111000000); // 700

        fs.DeleteDirectory("/d");

        // Элемент удалён — чтение прав impossible
        Assert.Throws<FileNotFoundException>(() => fs.GetUnixMode("/d/f.txt"));
    }

    [Fact]
    public void SetUnixMode_InvalidPath_Throws()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<FileNotFoundException>(() => fs.SetUnixMode("/ghost", 0b110100100));
    }

    [Fact]
    public void SetUnixMode_ClampsToNineBits()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateFile("/f.txt");
        fs.SetUnixMode("/f.txt", 0b1_111110101); // старшие биты отбрасываются

        var mode = fs.GetUnixMode("/f.txt");
        Assert.Equal(0b111110101, mode); // 0o765: режим обрезан до девяти бит
    }
}