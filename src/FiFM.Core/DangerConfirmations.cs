namespace FiFM.Core;

/// <summary>
/// SEC-03: формулировки подтверждений опасных действий (чистые функции —
/// тестируются без UI). UI вызывает их из диалогов подтверждения.
/// </summary>
public static class DangerConfirmations
{
    /// <summary>
    /// Вопрос перед удалением (F8). <paramref name="hasDirectories"/> добавляет
    /// предупреждение о безвозвратном удалении содержимого каталогов.
    /// </summary>
    public static string DeleteQuestion(int count, bool toTrash, bool hasDirectories)
    {
        var target = toTrash
            ? $"Переместить {count} элемент(ов) в корзину?"
            : $"Удалить {count} элемент(ов) безвозвратно?";
        if (hasDirectories && !toTrash)
            target += "\nВнимание: содержимое каталогов будет удалено безвозвратно.";
        else if (hasDirectories)
            target += "\nВнимание: каталоги будут перемещены вместе с содержимым.";
        return target;
    }

    /// <summary>
    /// Предупреждение при отключении подтверждения удаления (F8) в настройках:
    /// пользователь осознаёт риск.
    /// </summary>
    public static string DisableDeleteConfirmWarning() =>
        "Без подтверждения удаление (F8) происходит сразу и безвозвратно " +
        "(если корзина отключена).\n\nОтключить подтверждение удаления?";
}