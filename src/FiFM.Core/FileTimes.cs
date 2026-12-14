namespace FiFM.Core;

/// <summary>
/// Даты и время элемента файловой системы (META-01, этап 25).
/// Все значения — в UTC; провайдеры конвертируют в/из локального времени
/// на границе с UI. На платформах без даты создания (Unix) провайдер
/// может вернуть <see cref="DateTime.MinValue"/> в <see cref="Created"/>.
/// </summary>
/// <param name="Created">Дата и время создания.</param>
/// <param name="LastAccess">Дата и время последнего доступа.</param>
/// <param name="LastWrite">Дата и время последней записи.</param>
public readonly record struct FileTimes(DateTime Created, DateTime LastAccess, DateTime LastWrite)
{
    /// <summary>Минимально допустимый год DateTime в большинстве ФС — 1601.</summary>
    public const int MinYear = 1601;

    /// <summary>Максимально допустимый год DateTime.</summary>
    public const int MaxYear = 9999;

    /// <summary>true, если дата создания не поддерживается провайдером.</summary>
    public bool HasCreation => Created > DateTime.MinValue;

    /// <summary>Проверяет допустимость одного момента времени.</summary>
    public static bool IsValidYear(DateTime value) => value.Year is >= MinYear and <= MaxYear;

    /// <summary>
    /// Проверяет, что все три даты допустимы (год в диапазоне 1601..9999).
    /// </summary>
    public bool IsValid() =>
        IsValidYear(Created) && IsValidYear(LastAccess) && IsValidYear(LastWrite);
}

/// <summary>Результат пакетного применения дат к нескольким элементам.</summary>
/// <param name="Succeeded">Число успешно обработанных путей.</param>
/// <param name="Failed">Число путей с ошибками.</param>
/// <param name="Errors">Сообщения об ошибках по пути.</param>
public sealed record FileTimesBatchResult(int Succeeded, int Failed, IReadOnlyList<string> Errors)
{
    /// <summary>true — все элементы обработаны без ошибок.</summary>
    public bool AllOk => Failed == 0;
}
