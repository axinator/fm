using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты CLI-аргументов и единственного экземпляра (CMD-08):
/// разбор аргументов, мьютекс, передача аргументов через именованный канал.
/// </summary>
public class CliOptionsTests
{
    [Fact]
    public void Parse_NoArgs_EmptyOptions()
    {
        var options = CliOptions.Parse([]);
        Assert.Empty(options.Paths);
        Assert.False(options.Help);
        Assert.False(options.Version);
        Assert.Empty(options.Errors);
    }

    [Fact]
    public void Parse_Paths_CollectedInOrder()
    {
        var options = CliOptions.Parse(["C:\\work", "/home/user", "relative"]);
        Assert.Equal(["C:\\work", "/home/user", "relative"], options.Paths);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-?")]
    [InlineData("/?")]
    public void Parse_HelpVariants(string arg)
    {
        var options = CliOptions.Parse([arg]);
        Assert.True(options.Help);
        Assert.Empty(options.Paths);
    }

    [Fact]
    public void Parse_Version_Flag()
    {
        var options = CliOptions.Parse(["--version"]);
        Assert.True(options.Version);
        Assert.Empty(options.Paths);
    }

    [Fact]
    public void Parse_UnknownKey_GoesToErrors()
    {
        var options = CliOptions.Parse(["--unknown", "C:\\work"]);
        Assert.Equal(["--unknown"], options.Errors);
        Assert.Equal(["C:\\work"], options.Paths);
    }

    [Fact]
    public void Parse_DashAlone_IsPath()
    {
        var options = CliOptions.Parse(["-"]);
        Assert.Equal(["-"], options.Paths);
        Assert.Empty(options.Errors);
    }

    [Fact]
    public void Parse_UnixPaths_AreNotKeys()
    {
        var options = CliOptions.Parse(["/home/user/docs"]);
        Assert.Equal(["/home/user/docs"], options.Paths);
        Assert.Empty(options.Errors);
    }

    [Fact]
    public void Parse_MixedArgs()
    {
        var options = CliOptions.Parse(["--help", "C:\\a", "--bogus", "D:\\b"]);
        Assert.True(options.Help);
        Assert.Equal(["C:\\a", "D:\\b"], options.Paths);
        Assert.Equal(["--bogus"], options.Errors);
    }
}

/// <summary>Тесты шлюза единственного экземпляра (CMD-08).</summary>
public class SingleInstanceGateTests
{
    [Fact]
    public void FirstGate_IsPrimary()
    {
        using var gate = new SingleInstanceGate("FiFM.Test.Primary");
        Assert.True(gate.IsPrimary);
    }

    [Fact]
    public void SecondGate_IsSecondary()
    {
        using var first = new SingleInstanceGate("FiFM.Test.Secondary");
        Assert.True(first.IsPrimary);
        using var second = new SingleInstanceGate("FiFM.Test.Secondary");
        Assert.False(second.IsPrimary);
    }

    [Fact]
    public async Task Secondary_SendsArguments_PrimaryReceives()
    {
        using var primary = new SingleInstanceGate("FiFM.Test.Send");
        Assert.True(primary.IsPrimary);

        var received = new TaskCompletionSource<IReadOnlyList<string>>();
        primary.ArgumentsReceived += args => received.TrySetResult(args);

        using var secondary = new SingleInstanceGate("FiFM.Test.Send");
        Assert.True(secondary.TrySendArguments(["C:\\work", "--flag"]));

        var args = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["C:\\work", "--flag"], args);
    }

    [Fact]
    public void Send_AfterDispose_ReturnsFalse()
    {
        var gate = new SingleInstanceGate("FiFM.Test.NoListener");
        gate.Dispose(); // остановили прослушивание и освободили мьютекс

        // Канал закрыт — отправка аргументов невозможна, метод не бросает исключение
        Assert.False(gate.TrySendArguments(["x"]));
    }
}