using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты отчётов о сбоях и проверки обновлений (OS-06).</summary>
public class UpdateAndCrashTests
{
    // ===== CrashReporter =====

    [Fact]
    public void ReportFileName_Format()
    {
        var name = CrashReporter.ReportFileName(new DateTime(2026, 5, 17, 14, 30, 5));
        Assert.Equal("crash-20260517-143005.log", name);
    }

    [Fact]
    public void BuildReport_ContainsAllFields()
    {
        var ex = new InvalidOperationException("тест");
        var report = CrashReporter.BuildReport(ex, "1.2.3", new DateTime(2026, 1, 2, 3, 4, 5));

        Assert.Contains("Отчёт о сбое FiFM", report);
        Assert.Contains("2026-01-02 03:04:05", report);
        Assert.Contains("1.2.3", report);
        Assert.Contains("InvalidOperationException", report);
        Assert.Contains("тест", report);
        Assert.Contains("Стек вызовов", report);
    }

    [Fact]
    public void Save_CreatesFileInCrashDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm-crash-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ex = new Exception(" Boom ");
            var path = CrashReporter.Save(dir, ex, "0.9", new DateTime(2026, 3, 4, 5, 6, 7));

            Assert.NotNull(path);
            Assert.True(File.Exists(path));
            Assert.EndsWith("crash-20260304-050607.log", path);
            Assert.Contains("Boom", File.ReadAllText(path));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    // ===== UpdateChecker.CompareVersions =====

    [Theory]
    [InlineData("1.0.0", "1.0.0", 0)]
    [InlineData("1.0.1", "1.0.0", 1)]
    [InlineData("1.0.0", "1.0.1", -1)]
    [InlineData("2.0", "1.99.99", 1)]
    [InlineData("1.2", "1.2.0", 0)]
    [InlineData("v1.5.0", "1.4.9", 1)]
    [InlineData("1.2.3-beta", "1.2.3", 0)]
    [InlineData("1.10.0", "1.9.0", 1)]
    public void CompareVersions_Cases(string a, string b, int expectedSign)
    {
        var result = UpdateChecker.CompareVersions(a, b);
        Assert.Equal(expectedSign, Math.Sign(result));
    }

    // ===== UpdateChecker.Check =====

    [Fact]
    public void Check_NewerVersionAvailable()
    {
        var result = UpdateChecker.Check("1.0.0", """{"version":"1.1.0","url":"https://example.com/fifm"}""");

        Assert.True(result.UpdateAvailable);
        Assert.Equal("1.1.0", result.LatestVersion);
        Assert.Equal("https://example.com/fifm", result.DownloadUrl);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Check_SameVersion_UpToDate()
    {
        var result = UpdateChecker.Check("1.1.0", """{"version":"1.1.0"}""");
        Assert.False(result.UpdateAvailable);
        Assert.Equal("1.1.0", result.LatestVersion);
    }

    [Fact]
    public void Check_OlderVersion_UpToDate()
    {
        var result = UpdateChecker.Check("2.0.0", """{"version":"1.0.0"}""");
        Assert.False(result.UpdateAvailable);
    }

    [Fact]
    public void Check_BrokenManifest_Failed()
    {
        var result = UpdateChecker.Check("1.0.0", "не json");
        Assert.False(result.UpdateAvailable);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void Check_MissingVersionField_Failed()
    {
        var result = UpdateChecker.Check("1.0.0", """{"url":"https://x"}""");
        Assert.False(result.UpdateAvailable);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void UpToDate_Factory()
    {
        var r = UpdateCheckResult.UpToDate("1.0");
        Assert.False(r.UpdateAvailable);
        Assert.Equal("1.0", r.LatestVersion);
    }
}
