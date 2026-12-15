using System.Text;

namespace FiFM.Core;

/// <summary>
/// Сохранённый профиль синхронизации (SYNC-03): имена каталогов,
/// направление и параметры сравнения — можно повторить одним кликом.
/// </summary>
public sealed class SyncProfile
{
    /// <summary>Отображаемое имя профиля.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Левый каталог.</summary>
    public string LeftPath { get; set; } = string.Empty;

    /// <summary>Правый каталог.</summary>
    public string RightPath { get; set; } = string.Empty;

    /// <summary>Индекс направления в списке диалога (0 — «Слева направо»).</summary>
    public int DirectionIndex { get; set; }

    /// <summary>Сравнивать содержимое файлов (SYNC-02).</summary>
    public bool CompareContent { get; set; }

    /// <summary>Копия профиля.</summary>
    public SyncProfile Clone() => new()
    {
        Name = Name,
        LeftPath = LeftPath,
        RightPath = RightPath,
        DirectionIndex = DirectionIndex,
        CompareContent = CompareContent,
    };

    /// <summary>Преобразует индекс направления в <see cref="SyncDirection"/>.</summary>
    public SyncDirection ToDirection() => DirectionIndex switch
    {
        1 => SyncDirection.RightToLeft,
        2 => SyncDirection.Both,
        3 => SyncDirection.MirrorLeftToRight,
        4 => SyncDirection.MirrorRightToLeft,
        _ => SyncDirection.LeftToRight,
    };
}

/// <summary>
/// Хранилище сохранённых профилей синхронизации (SYNC-03):
/// добавление/обновление/удаление с проверкой имён, JSON в AppConfig,
/// а также экспорт результатов сравнения в текстовый отчёт.
/// </summary>
public sealed class SyncProfileStore
{
    private readonly List<SyncProfile> _profiles = [];

    /// <summary>Сохранённые профили (копия списка).</summary>
    public IReadOnlyList<SyncProfile> Profiles => _profiles;

    /// <summary>Добавляет профиль; дубликат имени — ошибка.</summary>
    public OperationResult Add(SyncProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Name))
            return new OperationResult(false, 0, ["Имя профиля не может быть пустым"]);
        if (_profiles.Any(p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))
            return new OperationResult(false, 0, [$"Профиль «{profile.Name}» уже существует"]);

        _profiles.Add(profile.Clone());
        return new OperationResult(true, 1, []);
    }

    /// <summary>Обновляет существующий профиль (поиск по имени).</summary>
    public OperationResult Update(SyncProfile profile)
    {
        var existing = _profiles.FirstOrDefault(
            p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
            return new OperationResult(false, 0, [$"Профиль «{profile.Name}» не найден"]);

        var index = _profiles.IndexOf(existing);
        _profiles[index] = profile.Clone();
        return new OperationResult(true, 1, []);
    }

    /// <summary>Удаляет профиль по имени.</summary>
    public OperationResult Remove(string name)
    {
        var existing = _profiles.FirstOrDefault(
            p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
            return new OperationResult(false, 0, [$"Профиль «{name}» не найден"]);

        _profiles.Remove(existing);
        return new OperationResult(true, 1, []);
    }

    /// <summary>Загружает список профилей из JSON-строки (ошибки игнорируются — пустой список).</summary>
    public void LoadFromJson(string json)
    {
        _profiles.Clear();
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            var loaded = System.Text.Json.JsonSerializer.Deserialize<List<SyncProfile>>(json);
            if (loaded is not null)
                _profiles.AddRange(loaded.Where(p => !string.IsNullOrWhiteSpace(p.Name)).Select(p => p.Clone()));
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException)
        {
            // повреждённый JSON — начинаем с пустого списка;
            // ArgumentException — невалидный UTF-16 (неспаренные суррогаты) при транскодировании
        }
    }

    /// <summary>Сохраняет профили в JSON-строку.</summary>
    public string SaveToJson() =>
        System.Text.Json.JsonSerializer.Serialize(_profiles, new System.Text.Json.JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });

    /// <summary>
    /// Экспорт результатов сравнения в текстовый отчёт (SYNC-03): по строке
    /// на элемент (путь + состояние), затем сводка по состояниям.
    /// </summary>
    public static string ExportReport(
        IReadOnlyList<SyncDiffItem> items,
        string leftPath, string rightPath, string header)
    {
        var sb = new StringBuilder();
        sb.AppendLine(header);
        sb.AppendLine($"Левый каталог:  {leftPath}");
        sb.AppendLine($"Правый каталог: {rightPath}");
        sb.AppendLine(new string('-', 60));
        foreach (var item in items)
        {
            var state = item.State switch
            {
                SyncItemState.OnlyLeft => "[только слева]",
                SyncItemState.OnlyRight => "[только справа]",
                SyncItemState.Differs => "[отличается]",
                _ => "[идентичен]",
            };
            sb.Append(item.RelativePath).Append("  ").Append(state).AppendLine();
        }
        sb.AppendLine(new string('-', 60));
        sb.AppendLine($"Всего элементов: {items.Count}");
        sb.AppendLine($"Только слева: {items.Count(i => i.State == SyncItemState.OnlyLeft)}");
        sb.AppendLine($"Только справа: {items.Count(i => i.State == SyncItemState.OnlyRight)}");
        sb.AppendLine($"Отличаются: {items.Count(i => i.State == SyncItemState.Differs)}");
        sb.AppendLine($"Идентичны: {items.Count(i => i.State == SyncItemState.Identical)}");
        return sb.ToString();
    }
}