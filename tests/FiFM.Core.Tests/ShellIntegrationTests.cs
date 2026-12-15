using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты интеграции с оболочкой Windows (OS-01) на FakeRegistry:
/// регистрация/снятие команд контекстного меню, значения command.
/// </summary>
public class WindowsShellIntegrationTests
{
    private const string Exe = @"C:\Tools\fiFM.exe";

    [Fact]
    public void Register_CreatesAllKeys()
    {
        var reg = new FakeRegistry();
        var integration = new WindowsShellIntegration(reg, Exe);

        var result = integration.Register();

        Assert.True(result.Succeeded);
        Assert.Equal(5, result.KeysAffected);
        Assert.True(reg.KeyExists(@"HKCU\Software\Classes\Directory\shell\FiFM"));
        Assert.True(reg.KeyExists(@"HKCU\Software\Classes\Directory\shell\FiFM\command"));
        Assert.True(reg.KeyExists(@"HKCU\Software\Classes\Directory\background\shell\FiFM"));
        Assert.True(reg.KeyExists(@"HKCU\Software\Classes\Directory\background\shell\FiFM\command"));
        Assert.True(reg.KeyExists(@"HKCU\Software\Classes\Applications\FiFM.exe\shell\open\command"));
    }

    [Fact]
    public void Register_CommandValue_QuotesExeAndPlaceholder()
    {
        var integration = new WindowsShellIntegration(new FakeRegistry(), Exe);
        var value = integration.CommandValue("%V");
        Assert.Equal($@"""{Exe}"" ""%V""", value);
    }

    [Fact]
    public void Register_SetsCommandValues()
    {
        var reg = new FakeRegistry();
        new WindowsShellIntegration(reg, Exe).Register();

        var dirCmd = reg.ValuesOf(@"HKCU\Software\Classes\Directory\shell\FiFM\command");
        Assert.Equal($@"""{Exe}"" ""%V""", dirCmd[""]);
        var appCmd = reg.ValuesOf(@"HKCU\Software\Classes\Applications\FiFM.exe\shell\open\command");
        Assert.Equal($@"""{Exe}"" ""%1""", appCmd[""]);
    }

    [Fact]
    public void Unregister_RemovesAllKeys()
    {
        var reg = new FakeRegistry();
        var integration = new WindowsShellIntegration(reg, Exe);
        integration.Register();

        var result = integration.Unregister();

        Assert.True(result.Succeeded);
        Assert.False(reg.KeyExists(@"HKCU\Software\Classes\Directory\shell\FiFM"));
        Assert.False(reg.KeyExists(@"HKCU\Software\Classes\Directory\background\shell\FiFM"));
        Assert.False(reg.KeyExists(@"HKCU\Software\Classes\Applications\FiFM.exe\shell\open\command"));
    }

    [Fact]
    public void Unregister_WithoutRegistration_Succeeds()
    {
        var reg = new FakeRegistry();
        var result = new WindowsShellIntegration(reg, Exe).Unregister();
        Assert.True(result.Succeeded);
        Assert.Empty(reg.Keys);
    }

    [Fact]
    public void Register_RegistryFailure_ReturnsFailWithMessage()
    {
        var reg = new ThrowingRegistry();
        var result = new WindowsShellIntegration(reg, Exe).Register();
        Assert.False(result.Succeeded);
        Assert.Contains("реестр недоступен", result.Errors[0], StringComparison.Ordinal);
    }

    /// <summary>Реестр, всегда падающий (имитация заблокированной ветки).</summary>
    private sealed class ThrowingRegistry : IRegistryStore
    {
        public void SetStringValue(string keyPath, string valueName, string value) =>
            throw new UnauthorizedAccessException("реестр недоступен");
        public void CreateKey(string keyPath) => throw new UnauthorizedAccessException("реестр недоступен");
        public void DeleteKeyTree(string keyPath) => throw new UnauthorizedAccessException("реестр недоступен");
        public bool KeyExists(string keyPath) => false;
    }
}

/// <summary>
/// Тесты портативного режима (OS-05): маркер рядом с exe, ключ --portable,
/// выбор каталога конфигурации.
/// </summary>
public class PortableConfigLocatorTests
{
    [Fact]
    public void Resolve_NoMarker_UsesDefaultDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm-portable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var result = PortableConfigLocator.Resolve([], dir, "/default");
            Assert.False(result.Portable);
            Assert.Equal("/default", result.ConfigDirectory);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Resolve_MarkerPresent_UsesPortableDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm-portable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, PortableConfigLocator.MarkerFileName), "");
        try
        {
            var result = PortableConfigLocator.Resolve([], dir, "/default");
            Assert.True(result.Portable);
            Assert.Equal(Path.Combine(dir, PortableConfigLocator.PortableDirName), result.ConfigDirectory);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Resolve_PortableFlag_UsesPortableDirectoryWithoutMarker()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm-portable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var result = PortableConfigLocator.Resolve(["--portable"], dir, "/default");
            Assert.True(result.Portable);
            Assert.Equal(Path.Combine(dir, PortableConfigLocator.PortableDirName), result.ConfigDirectory);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CliOptions_PortableKey_ParsedAsFlag()
    {
        var options = CliOptions.Parse(["--portable", "C:\\work"]);
        Assert.True(options.Portable);
        Assert.Single(options.Paths);
        Assert.Empty(options.Errors);
    }

    [Fact]
    public void CliOptions_WithoutPortableFlag_FlagFalse()
    {
        var options = CliOptions.Parse(["C:\\work"]);
        Assert.False(options.Portable);
    }
}
