using System.Text;
using FiFM.Core;
using FiFM.Core.Security;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты SEC-02: проверка подлинности сервера — хранилище отпечатков ключей хостов
/// (Verify/Trust/Remove, TOFU, персистентность через IFileSystem, устойчивость к
/// повреждённому файлу) и формат отпечатка «SHA256:&lt;base64&gt;».
/// </summary>
public class HostKeyStoreTests
{
    private const string FingerprintA = "SHA256:AAAA";
    private const string FingerprintB = "SHA256:BBBB";

    private static HostKeyStore Store(InMemoryFileSystem? fs = null, bool tofu = false)
        => new(fs ?? new InMemoryFileSystem(), "/fifm/hostkeys.json", tofu);

    // ==================== Verify/Trust ====================

    [Fact]
    public void Verify_UnknownHost_ReturnsUnknown()
    {
        var store = Store();
        Assert.Equal(HostKeyStatus.Unknown, store.Verify("server", 22, FingerprintA));
    }

    [Fact]
    public void Trust_ThenVerify_ReturnsMatch()
    {
        var store = Store();
        store.Trust("server", 22, FingerprintA);
        Assert.Equal(HostKeyStatus.Match, store.Verify("server", 22, FingerprintA));
    }

    [Fact]
    public void Verify_DifferentFingerprint_ReturnsMismatch()
    {
        var store = Store();
        store.Trust("server", 22, FingerprintA);
        Assert.Equal(HostKeyStatus.Mismatch, store.Verify("server", 22, FingerprintB));
    }

    [Fact]
    public void Verify_DifferentPort_IsSeparateEntry()
    {
        var store = Store();
        store.Trust("server", 22, FingerprintA);
        Assert.Equal(HostKeyStatus.Unknown, store.Verify("server", 2222, FingerprintA));
    }

    [Fact]
    public void Trust_ReplacesExistingFingerprint()
    {
        var store = Store();
        store.Trust("server", 22, FingerprintA);
        store.Trust("server", 22, FingerprintB);
        Assert.Equal(HostKeyStatus.Match, store.Verify("server", 22, FingerprintB));
        Assert.Equal(HostKeyStatus.Mismatch, store.Verify("server", 22, FingerprintA));
        Assert.Single(store.Entries);
    }

    [Fact]
    public void Remove_DeletesEntry()
    {
        var store = Store();
        store.Trust("server", 22, FingerprintA);
        store.Remove("server", 22);
        Assert.Equal(HostKeyStatus.Unknown, store.Verify("server", 22, FingerprintA));
        Assert.Empty(store.Entries);
    }

    [Fact]
    public void Remove_MissingHost_DoesNotThrow()
    {
        var store = Store();
        store.Remove("nope", 22); // не бросает
        Assert.Empty(store.Entries);
    }

    // ==================== TOFU ====================

    [Fact]
    public void VerifyOrTrust_UnknownWithoutTofu_StaysUnknown()
    {
        var store = Store(tofu: false);
        Assert.Equal(HostKeyStatus.Unknown, store.VerifyOrTrust("server", 22, FingerprintA));
        Assert.Empty(store.Entries);
    }

    [Fact]
    public void VerifyOrTrust_UnknownWithTofu_TrustsAndMatches()
    {
        var store = Store(tofu: true);
        Assert.Equal(HostKeyStatus.Match, store.VerifyOrTrust("server", 22, FingerprintA));
        Assert.Equal(HostKeyStatus.Match, store.Verify("server", 22, FingerprintA));
    }

    [Fact]
    public void VerifyOrTrust_MismatchWithTofu_StillMismatch()
    {
        // Изменение ключа не подменяется автоматическим доверием — только подтверждением
        var store = Store(tofu: true);
        store.Trust("server", 22, FingerprintA);
        Assert.Equal(HostKeyStatus.Mismatch, store.VerifyOrTrust("server", 22, FingerprintB));
    }

    // ==================== персистентность ====================

    [Fact]
    public void Entries_PersistAcrossInstances()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/fifm");
        Store(fs).Trust("server", 22, FingerprintA);

        var reopened = Store(fs);
        Assert.Equal(HostKeyStatus.Match, reopened.Verify("server", 22, FingerprintA));
    }

    [Fact]
    public void CorruptFile_StartsWithEmptyStore()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/fifm");
        fs.WriteAllBytes("/fifm/hostkeys.json", "не-json"u8.ToArray());

        var store = Store(fs);
        Assert.Empty(store.Entries);
        store.Trust("server", 22, FingerprintA); // дальше работает штатно
        Assert.Equal(HostKeyStatus.Match, store.Verify("server", 22, FingerprintA));
    }

    [Fact]
    public void Entries_DoesNotIncludeOtherHosts()
    {
        var store = Store();
        store.Trust("a", 22, FingerprintA);
        store.Trust("b", 22, FingerprintB);
        Assert.Equal(HostKeyStatus.Match, store.Verify("a", 22, FingerprintA));
        Assert.Equal(HostKeyStatus.Match, store.Verify("b", 22, FingerprintB));
        Assert.Equal(HostKeyStatus.Unknown, store.Verify("c", 22, FingerprintA));
    }

    // ==================== отпечаток и исключение ====================

    [Fact]
    public void Fingerprint_HasSha256PrefixAndIsStable()
    {
        var key = Encoding.UTF8.GetBytes("test-key-bytes");
        var fp1 = HostKeyFingerprint.FromKeyBytes(key);
        var fp2 = HostKeyFingerprint.FromKeyBytes(key);
        Assert.Equal(fp1, fp2);
        Assert.StartsWith("SHA256:", fp1, StringComparison.Ordinal);
        Assert.Equal("SHA256:" + Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(key)), fp1);
    }

    [Fact]
    public void Fingerprint_DifferentKeys_DifferentFingerprints()
    {
        Assert.NotEqual(
            HostKeyFingerprint.FromKeyBytes([1, 2, 3]),
            HostKeyFingerprint.FromKeyBytes([4, 5, 6]));
    }

    [Fact]
    public void HostKeyNotTrustedException_CarriesHostPortFingerprint()
    {
        var ex = new HostKeyNotTrustedException("server", 2222, FingerprintA);
        Assert.Equal("server", ex.Host);
        Assert.Equal(2222, ex.Port);
        Assert.Equal(FingerprintA, ex.Fingerprint);
        Assert.Contains("server", ex.Message);
        Assert.Contains(FingerprintA, ex.Message);
    }
}