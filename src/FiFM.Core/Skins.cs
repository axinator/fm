using System.Text.RegularExpressions;

namespace FiFM.Core;

/// <summary>
/// Скины оформления (UI-01): именованный набор цветов интерфейса.
/// Базовая палитра берётся из темы (светлая/тёмная), скин переопределяет
/// акцентные цвета. Сохраняются в конфигурации (AppConfig.SkinsJson).
/// </summary>
public sealed record Skin
{
    /// <summary>Уникальное имя скина.</summary>
    public required string Name { get; init; }

    /// <summary>Основной акцент (выделение, кнопки по умолчанию), формат #RRGGBB.</summary>
    public required string AccentColor { get; init; }

    /// <summary>Цвет выделения строк, формат #RRGGBB.</summary>
    public string SelectionColor { get; init; } = "#3390FF40";

    /// <summary>Цвет панели (фон списка), формат #RRGGBB; пустой — из темы.</summary>
    public string PanelColor { get; init; } = "";

    /// <summary>Валидный ли скин (имя непустое, все цвета в формате #RRGGBB или #AARRGGBB).</summary>
    public bool IsValid =>
        !string.IsNullOrWhiteSpace(Name) &&
        IsColor(AccentColor) && IsColor(SelectionColor) &&
        (PanelColor.Length == 0 || IsColor(PanelColor));

    private static bool IsColor(string color) =>
        Regex.IsMatch(color, "^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$");

    /// <summary>Встроенные скины (доступны сразу после установки).</summary>
    public static IReadOnlyList<Skin> BuiltIn { get; } =
    [
        new Skin { Name = "Синий", AccentColor = "#3390FF" },
        new Skin { Name = "Зелёный", AccentColor = "#30A14B" },
        new Skin { Name = "Оранжевый", AccentColor = "#E8710A" },
        new Skin { Name = "Фиолетовый", AccentColor = "#8B5CF6" },
    ];
}

/// <summary>Хранилище скинов в конфигурации: имя активного + набор пользовательских.</summary>
public static class SkinStore
{
    /// <summary>Проверяет, существует ли скин с таким именем (встроенный или пользовательский).</summary>
    public static bool Exists(string name, IReadOnlyList<Skin> userSkins) =>
        Skin.BuiltIn.Any(s => string.Equals(s.Name, name, StringComparison.Ordinal)) ||
        userSkins.Any(s => string.Equals(s.Name, name, StringComparison.Ordinal));

    /// <summary>
    /// Добавляет или заменяет скин по имени; возвращает ошибку, если скин невалиден.
    /// </summary>
    public static OperationResult Upsert(IReadOnlyList<Skin> skins, Skin skin)
    {
        if (!skin.IsValid)
            return OperationResult.Fail(0, [
                $"Некорректный скин «{skin.Name}»: имена и цвета должны быть непустыми, " +
                "цвета в формате #RRGGBB"]);

        var list = skins.ToList();
        var index = list.FindIndex(s => string.Equals(s.Name, skin.Name, StringComparison.Ordinal));
        if (index >= 0) list[index] = skin;
        else list.Add(skin);
        return OperationResult.Ok(list.Count);
    }

    /// <summary>Удаляет скин по имени; встроенные скины удалить нельзя.</summary>
    public static OperationResult Remove(IReadOnlyList<Skin> skins, string name)
    {
        if (Skin.BuiltIn.Any(s => string.Equals(s.Name, name, StringComparison.Ordinal)))
            return OperationResult.Fail(0, ["Встроенный скин нельзя удалить"]);
        if (!skins.Any(s => string.Equals(s.Name, name, StringComparison.Ordinal)))
            return OperationResult.Fail(0, [$"Скин не найден: {name}"]);
        return OperationResult.Ok(skins.Count(s => !string.Equals(s.Name, name, StringComparison.Ordinal)));
    }
}
