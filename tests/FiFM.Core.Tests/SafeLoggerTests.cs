using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class SafeLoggerTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "fifm-log-" + Guid.NewGuid().ToString("N")[..8]);

    public SafeLoggerTests() => Directory.CreateDirectory(_temp);

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch (Exception) { /* best effort */ }
    }

    [Fact]
    public void Redact_PasswordEquals()
    {
        var text = "connect password=supersecret123 done";
        var result = SafeLogger.Redact(text);
        Assert.DoesNotContain("supersecret123", result);
        Assert.Contains("password=***", result);
    }

    [Fact]
    public void Redact_TokenColon()
    {
        var result = SafeLogger.Redact("token: abcdef123456");
        Assert.DoesNotContain("abcdef123456", result);
        Assert.Contains("token: ***", result);
    }

    [Fact]
    public void Redact_ApiKey()
    {
        var result = SafeLogger.Redact("api_key = AKIA1234567890");
        Assert.DoesNotContain("AKIA1234567890", result);
        Assert.Contains("***", result);
    }

    [Fact]
    public void Redact_AuthorizationHeader()
    {
        var result = SafeLogger.Redact("Authorization: Bearer eyJhbGciOi.secret.sig");
        Assert.DoesNotContain("eyJhbGciOi", result);
        Assert.Contains("Authorization: ***", result);
    }

    [Fact]
    public void Redact_BasicAuth()
    {
        var result = SafeLogger.Redact("Authorization: Basic YWxhZGRpbjpvcGVuIHNlc2FtZQ==");
        Assert.DoesNotContain("YWxhZGRpbjp", result);
    }

    [Fact]
    public void Redact_UrlCredentials()
    {
        var result = SafeLogger.Redact("ftp://user:secretpass@host.example/path");
        Assert.DoesNotContain("secretpass", result);
        Assert.Contains("ftp://user:***@host.example/path", result);
    }

    [Fact]
    public void Redact_NormalTextUnchanged()
    {
        var text = "Копирование завершено: 10 файлов, 0 ошибок";
        Assert.Equal(text, SafeLogger.Redact(text));
    }

    [Fact]
    public void Write_RespectsMinLevel()
    {
        using var log = new SafeLogger(LogLevel.Warning);
        log.Debug("debug");
        log.Info("info");
        log.Warning("warn");
        log.Error("err");
        var records = log.Records;
        Assert.Equal(2, records.Count);
        Assert.Equal(LogLevel.Warning, records[0].Level);
        Assert.Equal(LogLevel.Error, records[1].Level);
    }

    [Fact]
    public void Write_RingBufferCapacity()
    {
        using var log = new SafeLogger(LogLevel.Debug, capacity: 3);
        for (int i = 0; i < 10; i++) log.Info($"msg{i}");
        var records = log.Records;
        Assert.Equal(3, records.Count);
        Assert.Equal("msg7", records[0].Message);
        Assert.Equal("msg9", records[2].Message);
    }

    [Fact]
    public void Write_RedactsSecretsInMessages()
    {
        using var log = new SafeLogger();
        log.Info("Подключение ftp user=admin password=hunter2 ok");
        Assert.DoesNotContain("hunter2", log.Records[0].Message);
        Assert.Contains("password=***", log.Records[0].Message);
    }

    [Fact]
    public void Write_CategoryIncluded()
    {
        using var log = new SafeLogger();
        log.Write(LogLevel.Info, "test", "FTP");
        var r = log.Records[0];
        Assert.Equal("FTP", r.Category);
        Assert.Contains("[FTP]", r.ToString());
    }

    [Fact]
    public void OpenFile_AppendsRecords()
    {
        var path = Path.Combine(_temp, "log.txt");
        using (var log = new SafeLogger())
        {
            log.OpenFile(path);
            log.Info("первая");
            log.Error("вторая");
        }
        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);
        Assert.Contains("первая", lines[0]);
        Assert.Contains("[Error]", lines[1]);
    }

    [Fact]
    public void OpenFile_AppendMode()
    {
        var path = Path.Combine(_temp, "append.txt");
        using (var log = new SafeLogger()) { log.OpenFile(path); log.Info("a"); }
        using (var log = new SafeLogger()) { log.OpenFile(path, append: true); log.Info("b"); }
        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);
    }

    [Fact]
    public void Records_EmptyInitially()
    {
        using var log = new SafeLogger();
        Assert.Empty(log.Records);
    }

    [Fact]
    public void Redact_NullOrEmpty()
    {
        Assert.Equal("", SafeLogger.Redact(""));
    }
}