using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты осещения панели задач (OS-03): проверки входных данных и деградации.</summary>
public class TaskbarProgressTests
{
    [Fact]
    public void Flash_ZeroHandle_ReturnsFalse()
    {
        Assert.False(TaskbarProgress.Flash(IntPtr.Zero));
    }

    [Fact]
    public void Flash_NonPositiveTimes_ReturnsFalse()
    {
        // Любое ненулевое «значение» — но times <= 0 должно отклоняться
        Assert.False(TaskbarProgress.Flash(new IntPtr(12345), times: 0));
        Assert.False(TaskbarProgress.Flash(new IntPtr(12345), times: -1));
    }

    [Fact]
    public void SetProgress_ZeroHandle_ReturnsFalse()
    {
        Assert.False(TaskbarProgress.SetProgress(IntPtr.Zero, TaskbarProgress.ProgressState.Normal, 1, 10));
    }

    [Fact]
    public void ClearProgress_ZeroHandle_ReturnsFalse()
    {
        Assert.False(TaskbarProgress.ClearProgress(IntPtr.Zero));
    }

    [Fact]
    public void Supported_MatchesWindows()
    {
        Assert.Equal(OperatingSystem.IsWindows(), TaskbarProgress.Supported);
    }

    [Fact]
    public void SetProgress_BadHandle_DoesNotThrow()
    {
        if (!TaskbarProgress.Supported) return;
        // Недействительный дескриптор — COM вернёт ошибку, но исключение не должно покидать метод
        var result = TaskbarProgress.SetProgress(new IntPtr(99999), TaskbarProgress.ProgressState.Normal, 1, 2);
        Assert.False(result);
    }

    // ===== TrayNotifier (трей и уведомления) =====

    [Fact]
    public void TrayNotifier_ZeroHandle_NoOp()
    {
        using var tray = new TrayNotifier(IntPtr.Zero);
        Assert.False(tray.ShowNotification("Заголовок", "текст"));
    }

    [Fact]
    public void TrayNotifier_Dispose_Idempotent()
    {
        var tray = new TrayNotifier(IntPtr.Zero);
        tray.Dispose();
        tray.Dispose(); // повторный Dispose не бросает исключений
    }

    [Fact]
    public void TrayNotifier_Supported_MatchesWindows()
    {
        Assert.Equal(OperatingSystem.IsWindows(), TrayNotifier.Supported);
    }
}
