using System.Text.Json;

namespace FiFM.Core;

/// <summary>
/// Контент-плагин колонки (PNL-07): вычисляет значение произвольной колонки
/// из данных элемента списка. Плагин регистрируется в раскладке и отображается
/// как обычный столбец с собственным заголовком.
/// </summary>
public interface IContentColumnPlugin
{
    /// <summary>Заголовок колонки плагина (по умолчанию).</summary>
    string Name { get; }

    /// <summary>Пытается вычислить значение для элемента.</summary>
    bool TryGetValue(FileEntry entry, out string value);
}

/// <summary>Встроенный плагин: расширение имени файла.</summary>
public sealed class ExtensionColumnPlugin : IContentColumnPlugin
{
    /// <inheritdoc/>
    public string Name => "Расширение";

    /// <inheritdoc/>
    public bool TryGetValue(FileEntry entry, out string value)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var ext = System.IO.Path.GetExtension(entry.Name);
        value = ext.Length == 0 ? "—" : ext;
        return true;
    }
}

/// <summary>Встроенный плагин: атрибуты файла (скрытый, только чтение, системный…).</summary>
public sealed class AttributesColumnPlugin : IContentColumnPlugin
{
    /// <inheritdoc/>
    public string Name => "Атрибуты";

    /// <inheritdoc/>
    public bool TryGetValue(FileEntry entry, out string value)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var flags = new List<string>(4);
        if (entry.IsHidden) flags.Add("скрытый");
        if (entry.IsReadOnly) flags.Add("RO");
        if ((entry.Attributes & FileAttributes.System) != 0) flags.Add("системный");
        value = flags.Count == 0 ? "—" : string.Join(", ", flags);
        return true;
    }
}

/// <summary>
/// Хранилище пользовательских раскладок колонок per-folder (PNL-07):
/// для каждого каталога можно запомнить собственный набор столбцов
/// (порядок, заголовки, видимости, ширины). При навигации в каталог
/// сохранённая раскладка применяется вместо общей.
/// </summary>
public sealed class ColumnPresetStore
{
    private readonly Dictionary<string, List<ColumnModel>> _presets = new(StringComparer.Ordinal);

    /// <summary>JSON-представление одной сохранённой раскладки.</summary>
    public sealed record PresetJson(string Path, List<ColumnModel> Columns);

    /// <summary>Число сохранённых раскладок.</summary>
    public int Count => _presets.Count;

    /// <summary>Каталоги с сохранёнными раскладками.</summary>
    public IEnumerable<string> Paths => _presets.Keys.OrderBy(p => p, StringComparer.Ordinal);

    /// <summary>
    /// Нормализует путь к ключу: обратные разделители приводятся к «/», завершающие
    /// разделители убираются; регистр сохраняется (пути чувствительны к регистру по договору).
    /// </summary>
    public static string NormalizePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var normalized = path.Replace('\\', '/').TrimEnd('/');
        return normalized.Length == 0 ? "/" : normalized;
    }

    /// <summary>Сохраняет раскладку колонок для каталога (заменяет прежнюю).</summary>
    public void Set(string path, IEnumerable<ColumnModel> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        var key = NormalizePath(path);
        _presets[key] = columns.Select(c => c.Clone()).ToList();
    }

    /// <summary>Возвращает сохранённую раскладку каталога или null.</summary>
    public IReadOnlyList<ColumnModel>? Get(string path)
    {
        var key = NormalizePath(path);
        return _presets.TryGetValue(key, out var columns) ? columns : null;
    }

    /// <summary>Удаляет сохранённую раскладку каталога; возвращает признак удаления.</summary>
    public bool Remove(string path) => _presets.Remove(NormalizePath(path));

    /// <summary>
    /// Раскладка для каталога: сохранённая персональная или переданная
    /// раскладка по умолчанию.
    /// </summary>
    public IReadOnlyList<ColumnModel> Resolve(string path, IEnumerable<ColumnModel> defaultColumns)
    {
        ArgumentNullException.ThrowIfNull(defaultColumns);
        return Get(path) ?? defaultColumns.ToList();
    }

    /// <summary>Сериализует все раскладки в JSON (для AppConfig).</summary>
    public string ToJson() => JsonSerializer.Serialize(_presets.Select(kv => new PresetJson(kv.Key, kv.Value)));

    /// <summary>Загружает раскладки из JSON; пустой/некорректный JSON — пустое хранилище.</summary>
    public void FromJson(string json)
    {
        _presets.Clear();
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            var items = JsonSerializer.Deserialize<List<PresetJson>>(json);
            if (items is null) return;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Path) || item.Columns is null) continue;
                _presets[item.Path] = item.Columns.Select(c => c.Clone()).ToList();
            }
        }
        catch (JsonException)
        {
            // Повреждённые данные игнорируем: раскладки — удобство, не состояние
        }
    }
}