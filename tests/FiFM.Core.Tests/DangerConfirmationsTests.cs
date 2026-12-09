using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты SEC-03: формулировки подтверждений опасных действий —
/// удаление (корзина/безвозвратное, с каталогами) и предупреждение
/// об отключении подтверждения удаления.
/// </summary>
public class DangerConfirmationsTests
{
    [Fact]
    public void DeleteQuestion_Files_Permanent_MentionsCount()
    {
        var q = DangerConfirmations.DeleteQuestion(3, toTrash: false, hasDirectories: false);
        Assert.Contains("3", q);
        Assert.Contains("безвозвратно", q);
        Assert.DoesNotContain("каталог", q, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DeleteQuestion_Files_ToTrash_MentionsTrash()
    {
        var q = DangerConfirmations.DeleteQuestion(1, toTrash: true, hasDirectories: false);
        Assert.Contains("корзину", q);
        Assert.DoesNotContain("безвозвратно", q);
    }

    [Fact]
    public void DeleteQuestion_Directories_Permanent_WarnsAboutContents()
    {
        var q = DangerConfirmations.DeleteQuestion(2, toTrash: false, hasDirectories: true);
        Assert.Contains("содержимое", q);
        Assert.Contains("безвозвратно", q);
    }

    [Fact]
    public void DeleteQuestion_Directories_ToTrash_WarnsAboutContentsMoved()
    {
        var q = DangerConfirmations.DeleteQuestion(2, toTrash: true, hasDirectories: true);
        Assert.Contains("содержимым", q);
        Assert.Contains("корзину", q);
    }

    [Fact]
    public void DisableDeleteConfirmWarning_MentionsF8AndRisk()
    {
        var w = DangerConfirmations.DisableDeleteConfirmWarning();
        Assert.Contains("F8", w);
        Assert.Contains("безвозвратно", w);
        Assert.NotEmpty(w);
    }
}