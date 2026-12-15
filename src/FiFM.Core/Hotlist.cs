using System.Text.Json;
using System.Text.Json.Serialization;

namespace FiFM.Core;

/// <summary>Запись горячего списка (Hotlist) — быстрый доступ к каталогу.</summary>
public sealed record HotlistEntry
{
    /// <summary>Полный путь к каталогу.</summary>
    [JsonPropertyName("path")]
    public required string Path { get; init; }

    /// <summary>Отображаемое имя (по умолчанию — имя каталога).</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    /// <summary>Порядковый номер в списке.</summary>
    [JsonPropertyName("order")]
    public int Order { get; init; }
}

/// <summary>
/// Сервис горячего списка (аналог MC Hotlist / TC »Избранное»):
/// добавление, удаление и переключение на каталоги; хранится в JSON.
/// </summary>
public sealed class HotlistService
{
    private readonly List<HotlistEntry> _entries = [];

    /// <summary>Загружает hotlist из JSON-строки; пустая/некорректная строка — пустой список.</summary>
    public void Load(string json)
    {
        _entries.Clear();
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            var loaded = JsonSerializer.Deserialize<List<HotlistEntry>>(json);
            if (loaded is not null) _entries.AddRange(loaded);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Повреждённый конфиг — начинаем с пустого списка;
            // ArgumentException — невалидный UTF-16 (неспаренные суррогаты) при транскодировании
        }
    }

    /// <summary>Сохраняет hotlist в JSON-строку.</summary>
    public string Save() => JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Текущие записи (в порядке добавления).</summary>
    public IReadOnlyList<HotlistEntry> Entries => _entries;

    /// <summary>Добавляет каталог в hotlist; дубликаты игнорируются.</summary>
    /// <returns>true, если запись добавлена.</returns>
    public bool Add(string path, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (_entries.Any(e => string.Equals(e.Path, path, StringComparison.Ordinal))) return false;
        _entries.Add(new HotlistEntry
        {
            Path = path,
            Name = string.IsNullOrWhiteSpace(name) ? System.IO.Path.GetFileName(path) : name,
            Order = _entries.Count,
        });
        return true;
    }

    /// <summary>Удаляет каталог из hotlist.</summary>
    /// <returns>true, если запись удалена.</returns>
    public bool Remove(string path)
    {
        var removed = _entries.RemoveAll(e => string.Equals(e.Path, path, StringComparison.Ordinal)) > 0;
        if (removed) Renumber();
        return removed;
    }

    /// <summary>Перемещает запись на позицию index.</summary>
    public void Move(int from, int to)
    {
        if (from < 0 || from >= _entries.Count) return;
        if (to < 0 || to >= _entries.Count) return;
        var entry = _entries[from];
        _entries.RemoveAt(from);
        _entries.Insert(to, entry);
        Renumber();
    }

    /// <summary>Очищает список.</summary>
    public void Clear() => _entries.Clear();

    /// <summary>Пересчитывает порядок после изменений.</summary>
    private void Renumber()
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            // Order — вычисляемое поле, обновляем через замену записи
            _entries[i] = _entries[i] with { Order = i };
        }
    }
}