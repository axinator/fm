using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты модели возможностей провайдера ФС (VFS-02).
/// Проверяют матрицу capabilities всех встроенных провайдеров,
/// работу Has/алиасов и деградацию по флагам.
/// </summary>
public class FsCapabilitiesTests
{
    [Fact]
    public void Has_ТолькоОбъявленныеФлаги()
    {
        var caps = new FsCapabilities(FsCapabilityKind.Move | FsCapabilityKind.DeleteFile);

        Assert.True(caps.Has(FsCapabilityKind.Move));
        Assert.True(caps.Has(FsCapabilityKind.DeleteFile));
        Assert.False(caps.Has(FsCapabilityKind.PosixPaths));
        Assert.True(caps.HasAll(FsCapabilityKind.Move | FsCapabilityKind.DeleteFile));
        Assert.False(caps.HasAll(FsCapabilityKind.Move | FsCapabilityKind.PosixPaths));
    }

    [Fact]
    public void ЛокальныеВозможности_ВключаютБазовыйНабор()
    {
        var caps = FsCapabilities.Local(posix: false);

        Assert.True(caps.Has(FsCapabilityKind.Move));
        Assert.True(caps.Has(FsCapabilityKind.CreateDirectory));
        Assert.True(caps.Has(FsCapabilityKind.CreateFile));
        Assert.True(caps.Has(FsCapabilityKind.DeleteFile));
        Assert.True(caps.Has(FsCapabilityKind.DeleteDirectory));
        Assert.True(caps.Has(FsCapabilityKind.FreeSpace));
        Assert.True(caps.Has(FsCapabilityKind.CopyDirectory));
        Assert.True(caps.Has(FsCapabilityKind.Streaming));
        Assert.True(caps.Has(FsCapabilityKind.ReliableTransport));
        Assert.False(caps.Has(FsCapabilityKind.PosixPaths));
        Assert.False(caps.Has(FsCapabilityKind.UnixPermissions));
    }

    [Fact]
    public void ЛокальныеВозможности_PosixДобавляетPosixИПрава()
    {
        var caps = FsCapabilities.Local(posix: true);

        Assert.True(caps.Has(FsCapabilityKind.PosixPaths));
        Assert.True(caps.Has(FsCapabilityKind.UnixPermissions));
        Assert.True(caps.SupportsPosixPaths);
        Assert.True(caps.SupportsUnixPermissions);
    }

    [Fact]
    public void Инумерация_ФлагиУникальны()
    {
        // Флаги должны быть уникальными степенями двойки — иначе Has сломается.
        var values = Enum.GetValues<FsCapabilityKind>()
            .Where(k => k != FsCapabilityKind.None)
            .Select(k => (int)k)
            .ToArray();

        Assert.Equal(values.Length, values.Distinct().Count());
        foreach (var v in values)
            Assert.Equal(0, v & (v - 1)); // степень двойки
    }

    [Fact]
    public void RealFileSystem_CapabilitiesОтвечаютПлатформе()
    {
        var caps = new RealFileSystem().Capabilities;

        // Полный локальный набор на любой ОС.
        Assert.True(caps.Has(FsCapabilityKind.Move));
        Assert.True(caps.Has(FsCapabilityKind.FreeSpace));

        if (OperatingSystem.IsWindows())
        {
            Assert.False(caps.Has(FsCapabilityKind.PosixPaths));
            Assert.False(caps.Has(FsCapabilityKind.UnixPermissions));
        }
        else
        {
            Assert.True(caps.Has(FsCapabilityKind.PosixPaths));
            Assert.True(caps.Has(FsCapabilityKind.UnixPermissions));
        }
    }

    [Fact]
    public void InMemoryFileSystem_Capabilities_ПолныйНаборСPosix()
    {
        var caps = new InMemoryFileSystem().Capabilities;

        Assert.True(caps.SupportsPosixPaths);
        Assert.True(caps.SupportsUnixPermissions);
        Assert.True(caps.Has(FsCapabilityKind.ReliableTransport));
        // Базовый набор операций.
        Assert.True(caps.Has(FsCapabilityKind.Move));
        Assert.True(caps.Has(FsCapabilityKind.DeleteDirectory));
    }

    [Fact]
    public void УдалённыеФС_ПосixИПраваНоБезReliableTransport()
    {
        // Собираем capabilities без реального подключения:
        // проверяем выражения, используемые FtpFileSystem/SftpFileSystem.
        var remote = FsCapabilities.Local(true).Without(FsCapabilityKind.ReliableTransport);

        Assert.True(remote.SupportsPosixPaths);
        Assert.True(remote.SupportsUnixPermissions);
        Assert.False(remote.Has(FsCapabilityKind.ReliableTransport));
        Assert.True(remote.Has(FsCapabilityKind.Move));
    }

    [Fact]
    public void IFileSystem_ПоУмолчанию_MинимальныйЛокальныйНабор()
    {
        // Тестовая заглушка IFileSystem (только SupportsPosixPaths=false).
        var caps = ((IFileSystem)new StubFs()).Capabilities;

        Assert.False(caps.SupportsPosixPaths);
        Assert.True(caps.Has(FsCapabilityKind.Move));
        Assert.True(caps.Has(FsCapabilityKind.Streaming));
    }

    [Fact]
    public void ДеградацияUi_ПоФлагамПраваДоступныТолькоСПоддержкой()
    {
        // Сценарий из AGENTS.md: UI деградирует по флагам, а не падает.
        var local = FsCapabilities.Local(false);
        var remote = FsCapabilities.Local(true).Without(FsCapabilityKind.ReliableTransport);

        Assert.False(local.Has(FsCapabilityKind.UnixPermissions)); // chmod скрыт в UI
        Assert.True(remote.Has(FsCapabilityKind.UnixPermissions)); // chmod доступен
    }

    /// <summary>Минимальная заглушка IFileSystem без overrides.</summary>
    private sealed class StubFs : IFileSystem
    {
        public IReadOnlyList<string> GetRoots() => [];
        public bool Exists(string path) => false;
        public bool IsDirectory(string path) => false;
        public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options) => [];
        public void CreateDirectory(string path) { }
        public bool CreateFile(string path) => false;
        public void Move(string source, string dest) { }
        public void CopyFile(string sourceFile, string destFile, bool overwrite) { }
        public void CopyDirectory(string sourceDir, string destDir, bool overwrite) { }
        public void DeleteFile(string path) { }
        public void DeleteDirectory(string path) { }
        public long GetFreeSpace(string path) => 0;
        public string ReadAllText(string path) => "";
        public byte[] ReadAllBytes(string path) => [];
        public void WriteAllBytes(string path, byte[] data) { }
        public void WriteAllText(string path, string text) { }
    }
}