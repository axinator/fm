using System.Text;
using System.Text.Json.Serialization;

namespace FiFM.Core;

/// <summary>
/// Сохранённый запрос поиска (SRCH-02): имя профиля и параметры поиска,
/// которые можно повторить одним кликом или импортировать в другой установке.
/// </summary>
public sealed class SearchProfile
{
    /// <summary>Отображаемое имя профиля.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Корневой каталог поиска (сохраняется для предпросмотра).</summary>
    public string Root { get; set; } = string.Empty;

    /// <summary>Режим поиска.</summary>
    public SearchMode Mode { get; set; } = SearchMode.ByName;

    /// <summary>Маска имени (или регулярное выражение).</summary>
    public string Mask { get; set; } = "*";

    /// <summary>Считать маску регулярным выражением.</summary>
    public bool UseRegex { get; set; }

    /// <summary>Искать рекурсивно в подкаталогах.</summary>
    public bool Subdirectories { get; set; } = true;

    /// <summary>Включать скрытые файлы.</summary>
    public bool ShowHidden { get; set; }

    /// <summary>Минимальный размер в байтах.</summary>
    public long MinSize { get; set; }

    /// <summary>Текст поиска по содержимому.</summary>
    public string? ContentText { get; set; }

    /// <summary>Учитывать регистр.</summary>
    public bool CaseSensitive { get; set; }

    /// <summary>Кодировка чтения файлов (имя, например «utf-8»); null — автоопределение.</summary>
    public string? EncodingName { get; set; }

    /// <summary>Нижняя граница даты изменения (ISO-8601); null — без ограничения (SRCH-04).</summary>
    public string? ModifiedAfter { get; set; }

    /// <summary>Верхняя граница даты изменения (ISO-8601); null — без ограничения (SRCH-04).</summary>
    public string? ModifiedBefore { get; set; }

    /// <summary>Копия профиля.</summary>
    public SearchProfile Clone() => new()
    {
        Name = Name,
        Root = Root,
        Mode = Mode,
        Mask = Mask,
        UseRegex = UseRegex,
        Subdirectories = Subdirectories,
        ShowHidden = ShowHidden,
        MinSize = MinSize,
        ContentText = ContentText,
        CaseSensitive = CaseSensitive,
        EncodingName = EncodingName,
        ModifiedAfter = ModifiedAfter,
        ModifiedBefore = ModifiedBefore,
    };

    /// <summary>Создаёт параметры поиска из профиля.</summary>
    public AdvancedSearchOptions ToOptions() => new()
    {
        Mode = Mode,
        Mask = Mask,
        UseRegex = UseRegex,
        Subdirectories = Subdirectories,
        ShowHidden = ShowHidden,
        MinSize = MinSize,
        ContentText = ContentText,
        CaseSensitive = CaseSensitive,
        Encoding = EncodingName is null ? null : SafeEncoding(EncodingName),
        ModifiedAfter = ParseDate(ModifiedAfter),
        ModifiedBefore = ParseDate(ModifiedBefore),
    };

    /// <summary>Создаёт профиль из параметров поиска и корня.</summary>
    public static SearchProfile FromOptions(string name, string root, AdvancedSearchOptions options) => new()
    {
        Name = name,
        Root = root,
        Mode = options.Mode,
        Mask = options.Mask,
        UseRegex = options.UseRegex,
        Subdirectories = options.Subdirectories,
        ShowHidden = options.ShowHidden,
        MinSize = options.MinSize,
        ContentText = options.ContentText,
        CaseSensitive = options.CaseSensitive,
        EncodingName = options.Encoding?.WebName,
        ModifiedAfter = options.ModifiedAfter?.ToString("O"),
        ModifiedBefore = options.ModifiedBefore?.ToString("O"),
    };

    private static DateTimeOffset? ParseDate(string? text)
        => string.IsNullOrWhiteSpace(text) ? null
            : DateTimeOffset.TryParse(text, out var d) ? d : null;

    private static Encoding? SafeEncoding(string name)
    {
        try
        {
            return System.Text.Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>
/// Хранилище сохранённых запросов поиска (SRCH-02):
/// добавление/удаление/перечисление профилей с проверкой имён.
/// </summary>
public sealed class SearchProfileStore
{
    private readonly List<SearchProfile> _profiles = [];

    /// <summary>Сохранённые профили (копия списка).</summary>
    public IReadOnlyList<SearchProfile> Profiles => _profiles;

    /// <summary>Добавляет профиль; дубликат имени — ошибка.</summary>
    public OperationResult Add(SearchProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Name))
            return new OperationResult(false, 0, ["Имя профиля не может быть пустым"]);
        if (_profiles.Any(p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))
            return new OperationResult(false, 0, [$"Профиль «{profile.Name}» уже существует"]);

        _profiles.Add(profile.Clone());
        return new OperationResult(true, 1, []);
    }

    /// <summary>Обновляет существующий профиль (поиск по имени).</summary>
    public OperationResult Update(SearchProfile profile)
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
            var loaded = System.Text.Json.JsonSerializer.Deserialize<List<SearchProfile>>(json);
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
    /// Экспорт результатов поиска в текстовый отчёт: по строке на совпадение
    /// (путь + дополнительная информация), затем сводка.
    /// </summary>
    public static string ExportReport(IReadOnlyList<AdvancedSearchHit> hits, string header)
    {
        var sb = new StringBuilder();
        sb.AppendLine(header);
        sb.AppendLine(new string('-', 60));
        foreach (var hit in hits)
        {
            sb.Append(hit.FullPath);
            if (!string.IsNullOrEmpty(hit.MatchInfo))
                sb.Append("  [").Append(hit.MatchInfo).Append(']');
            sb.AppendLine();
        }
        sb.AppendLine(new string('-', 60));
        sb.AppendLine($"Всего найдено: {hits.Count}");
        return sb.ToString();
    }
}
