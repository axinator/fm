using System.Text;
using FiFM.Core.Security;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты SEC-01: хранилище секретов — in-memory и AES-шифрованный файл,
/// формат ключа, устойчивость к чужому ключу и отсутствие открытого текста.
/// </summary>
public class SecretStoreTests
{
    private static byte[] Key() => Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

    // ==================== InMemorySecretStore ====================

    [Fact]
    public void InMemory_SetThenGet_RoundTrips()
    {
        var store = new InMemorySecretStore();
        store.Set("k", "v");
        Assert.True(store.TryGet("k", out var v));
        Assert.Equal("v", v);
    }

    [Fact]
    public void InMemory_MissingKey_ReturnsFalse()
    {
        var store = new InMemorySecretStore();
        Assert.False(store.TryGet("nope", out _));
    }

    [Fact]
    public void InMemory_Delete_Removes()
    {
        var store = new InMemorySecretStore();
        store.Set("k", "v");
        store.Delete("k");
        Assert.False(store.Contains("k"));
        Assert.False(store.TryGet("k", out _));
    }

    [Fact]
    public void InMemory_Keys_Enumerates()
    {
        var store = new InMemorySecretStore();
        store.Set("a", "1");
        store.Set("b", "2");
        Assert.Equal(2, store.Keys.Count);
        Assert.Contains("a", store.Keys);
        Assert.Contains("b", store.Keys);
    }

    [Fact]
    public void InMemory_Set_ReplacesExisting()
    {
        var store = new InMemorySecretStore();
        store.Set("k", "old");
        store.Set("k", "new");
        store.TryGet("k", out var v);
        Assert.Equal("new", v);
    }

    // ==================== SecretKey ====================

    [Fact]
    public void SecretKey_IncludesProtocolHostUser()
    {
        var conn = new FiFM.Core.Remote.FsConnection
        {
            Protocol = FiFM.Core.Remote.FsProtocol.Sftp,
            Host = "example.com",
            User = "alice",
            Password = "ignored",
        };
        var key = SecretKey.For(conn);
        Assert.Contains("Sftp", key);
        Assert.Contains("example.com", key);
        Assert.Contains("alice", key);
        Assert.DoesNotContain("ignored", key); // пароль не часть ключа
    }

    [Fact]
    public void SecretKey_StableForSameConnection()
    {
        var a = new FiFM.Core.Remote.FsConnection { Host = "h", User = "u" };
        var b = new FiFM.Core.Remote.FsConnection { Host = "h", User = "u" };
        Assert.Equal(SecretKey.For(a), SecretKey.For(b));
    }

    // ==================== AesSecretStore ====================

    [Fact]
    public void Aes_SetThenGet_RoundTrips()
    {
        var fs = new InMemoryFileSystem();
        var store = new AesSecretStore(fs, "/secrets.bin", Key());
        store.Set("k", "s3cret");
        Assert.True(store.TryGet("k", out var v));
        Assert.Equal("s3cret", v);
    }

    [Fact]
    public void Aes_PersistsAcrossInstances()
    {
        var fs = new InMemoryFileSystem();
        new AesSecretStore(fs, "/secrets.bin", Key()).Set("k", "v");

        var reopened = new AesSecretStore(fs, "/secrets.bin", Key());
        Assert.True(reopened.TryGet("k", out var v));
        Assert.Equal("v", v);
    }

    [Fact]
    public void Aes_WrongKey_CannotDecrypt()
    {
        var fs = new InMemoryFileSystem();
        new AesSecretStore(fs, "/secrets.bin", Key()).Set("k", "v");

        var wrongKey = Enumerable.Range(100, 32).Select(i => (byte)i).ToArray();
        var other = new AesSecretStore(fs, "/secrets.bin", wrongKey);
        Assert.False(other.TryGet("k", out _));
    }

    [Fact]
    public void Aes_StoredBytesAreNotPlaintext()
    {
        var fs = new InMemoryFileSystem();
        var store = new AesSecretStore(fs, "/secrets.bin", Key());
        store.Set("password", "supersecret-token");

        var blob = fs.ReadAllBytes("/secrets.bin");
        var needle = Encoding.UTF8.GetBytes("supersecret-token");
        // Открытый текст пароля в файле отсутствует
        Assert.DoesNotContain(needle, blob);
    }

    [Fact]
    public void Aes_Delete_RemovesAndPersists()
    {
        var fs = new InMemoryFileSystem();
        var store = new AesSecretStore(fs, "/secrets.bin", Key());
        store.Set("k", "v");
        store.Delete("k");

        var reopened = new AesSecretStore(fs, "/secrets.bin", Key());
        Assert.False(reopened.TryGet("k", out _));
    }

    [Fact]
    public void Aes_EmptyStore_GetReturnsFalse()
    {
        var fs = new InMemoryFileSystem();
        var store = new AesSecretStore(fs, "/secrets.bin", Key());
        Assert.False(store.TryGet("missing", out _));
        Assert.Empty(store.Keys);
    }

    [Fact]
    public void Aes_InvalidKeySize_Throws()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<ArgumentException>(() => new AesSecretStore(fs, "/s.bin", new byte[16]));
    }

    // ==================== DpapiSecretStore (Windows) ====================

    [Fact]
    public void Dpapi_SetThenGet_RoundTrips()
    {
        if (!OperatingSystem.IsWindows()) return; // DPAPI — только Windows
        var dir = Path.Combine(Path.GetTempPath(), "fifm-sec-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DpapiSecretStore(dir);
            store.Set("Sftp:host:alice", "пароль-юникод-123");
            Assert.True(store.TryGet("Sftp:host:alice", out var v));
            Assert.Equal("пароль-юникод-123", v);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Dpapi_BlobOnDiskIsNotPlaintext()
    {
        if (!OperatingSystem.IsWindows()) return;
        var dir = Path.Combine(Path.GetTempPath(), "fifm-sec-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DpapiSecretStore(dir);
            store.Set("k", "plaintext-secret-value");
            // Ни в одном файле каталога нет открытого текста секрета
            foreach (var file in Directory.GetFiles(dir))
                Assert.DoesNotContain(Encoding.UTF8.GetBytes("plaintext-secret-value"),
                    File.ReadAllBytes(file));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Dpapi_Delete_Removes()
    {
        if (!OperatingSystem.IsWindows()) return;
        var dir = Path.Combine(Path.GetTempPath(), "fifm-sec-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DpapiSecretStore(dir);
            store.Set("k", "v");
            store.Delete("k");
            Assert.False(store.Contains("k"));
            Assert.False(store.TryGet("k", out _));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Aes_MultipleSecrets_AllStored()
    {
        var fs = new InMemoryFileSystem();
        var store = new AesSecretStore(fs, "/secrets.bin", Key());
        store.Set("a", "1");
        store.Set("b", "2");
        store.Set("c", "3");

        Assert.Equal(3, store.Keys.Count);
        store.TryGet("b", out var v);
        Assert.Equal("2", v);
    }
}