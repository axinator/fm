namespace FiFM.Core;

/// <summary>
/// Метки и рейтинг файлов (PNL-08): привязка тегов и оценки 1–5 к путям,
/// хранение в JSON-словаре «путь → метка». Пути хранятся как есть
/// (ordinal-сравнение); для относительных сценариев ответственность на вызывающем коде.
/// </summary>
public sealed class TagService
{
    /// <summary>Максимальный рейтинг (звёзд).</summary>
    public const int MaxRating = 5;

    /// <summary>Максимум тегов на один файл.</summary>
    public const int MaxTagsPerFile = 8;

    private readonly Dictionary<string, FileTag> _tags = new(StringComparer.Ordinal);

    /// <summary>Метка одного файла.</summary>
    /// <param name="Path">Путь файла.</param>
    /// <param name="Rating">Оценка 0–5 (0 — без оценки).</param>
    /// <param name="Tags">Тегов через запятую.</param>
    public sealed record FileTag(string Path, int Rating, IReadOnlyList<string> Tags)
    {
        /// <summary>Строка для отображения: «★★★☆☆ [работа, срочно]».</summary>
        public string Display
        {
            get
            {
                var stars = new string('\u2605', Rating) + new string('\u2606', MaxRating - Rating);
                return Tags.Count > 0 ? $"{stars} [{string.Join(", ", Tags)}]" : stars;
            }
        }
    }

    /// <summary>Загрузить метки из JSON-словаря (пустая строка — пусто).</summary>
    public static TagService FromJson(string json)
    {
        var service = new TagService();
        if (string.IsNullOrWhiteSpace(json)) return service;
        var map = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, TagJson>>(json);
        if (map is null) return service;
        foreach (var (path, value) in map)
            service.Set(path, value.Rating, value.Tags);
        return service;
    }

    /// <summary>JSON-представление метки (для сериализации).</summary>
    public sealed record TagJson(int Rating, string[] Tags)
    {
        public TagJson() : this(0, []) { }
    }

    /// <summary>Сериализовать метки в JSON-словарь.</summary>
    public string ToJson() =>
        System.Text.Json.JsonSerializer.Serialize(
            _tags.ToDictionary(kv => kv.Key, kv => new TagJson(kv.Value.Rating, [.. kv.Value.Tags])));

    /// <summary>Текущая метка файла или null.</summary>
    public FileTag? Get(string path) => _tags.TryGetValue(path, out var tag) ? tag : null;

    /// <summary>Все метки (копия).</summary>
    public IReadOnlyCollection<FileTag> All => _tags.Values.ToList();

    /// <summary>Установить метку. Пустые/null теги и рейтинг 0 удаляют запись.
    /// Тегов не более <see cref="MaxTagsPerFile"/>, рейтинг 0..<see cref="MaxRating"/>.
    /// </summary>
    public void Set(string path, int rating, IEnumerable<string>? tags)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (rating < 0 || rating > MaxRating) throw new ArgumentOutOfRangeException(nameof(rating));

        var normalized = new List<string>();
        foreach (var raw in tags ?? [])
        {
            var tag = raw.Trim().ToLowerInvariant();
            if (tag.Length == 0) continue;
            if (!normalized.Contains(tag, StringComparer.Ordinal)) normalized.Add(tag);
            if (normalized.Count == MaxTagsPerFile) break;
        }

        if (normalized.Count == 0 && rating == 0)
            _tags.Remove(path);
        else
            _tags[path] = new FileTag(path, rating, normalized);
    }

    /// <summary>Снять метку с файла; true — если метка существовала.</summary>
    public bool Remove(string path) => _tags.Remove(path);

    /// <summary>Отфильтровать пути по минимальному рейтингу и тегам (AND по тегам).</summary>
    public IReadOnlyList<string> Filter(IEnumerable<string> paths, int minRating = 0, IEnumerable<string>? requiredTags = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var wanted = (requiredTags ?? []).Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0).ToList();
        var result = new List<string>();
        foreach (var path in paths)
        {
            if (!_tags.TryGetValue(path, out var tag)) continue;
            if (tag.Rating < minRating) continue;
            if (wanted.Count > 0 && !wanted.All(w => tag.Tags.Contains(w, StringComparer.Ordinal))) continue;
            result.Add(path);
        }
        return result;
    }
}