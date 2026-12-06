namespace FiFM.Core;

/// <summary>
/// Состояние одной панели файлового менеджера:
/// текущий каталог, список элементов, выбранное, опции отображения.
/// </summary>
public sealed class PanelModel
{
    private readonly IFileSystem _fs;
    private readonly NavigationHistory _history = new();

    /// <summary>Создаёт панель и сразу загружает указанный каталог.</summary>
    public PanelModel(IFileSystem fs, string initialPath)
    {
        _fs = fs;
        NavigateTo(initialPath);
    }

    /// <summary>Текущий каталог панели.</summary>
    public string CurrentPath => _history.Current!;

    /// <summary>История навигации панели.</summary>
    public NavigationHistory History => _history;

    /// <summary>Элементы текущего каталога (уже отсортированы).</summary>
    public IReadOnlyList<FileEntry> Entries { get; private set; } = [];

    /// <summary>Полные пути выбранных элементов.</summary>
    public HashSet<string> SelectedPaths { get; } = [];

    /// <summary>Показывать скрытые файлы.</summary>
    public bool ShowHidden { get; set; }

    /// <summary>Фильтр по маске имени; null — без фильтра.</summary>
    public string? FilterMask { get; set; }

    /// <summary>Событие: содержимое панели изменилось (после навигации/обновления).</summary>
    public event Action? Changed;

    /// <summary>Переход в каталог (проверяет существование).</summary>
    /// <exception cref="DirectoryNotFoundException">Каталог не существует.</exception>
    public void NavigateTo(string path)
    {
        var full = Path.GetFullPath(path);
        if (!_fs.IsDirectory(full))
            throw new DirectoryNotFoundException($"Каталог не найден: {full}");
        _history.Navigate(full);
        SelectedPaths.Clear();
        Refresh();
    }

    /// <summary>Есть ли у текущего каталога родитель (не корень диска).</summary>
    public bool HasParentDirectory
    {
        get
        {
            try
            {
                var full = Path.GetFullPath(CurrentPath);
                var root = Path.GetPathRoot(full);
                return root is not null && full.Length > root.Length;
            }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
        }
    }

    /// <summary>Переход в родительский каталог; у корня — к списку дисков.</summary>
    public void GoUp()
    {
        var parent = Path.GetDirectoryName(CurrentPath);
        if (parent is not null)
        {
            NavigateTo(parent);
        }
        else
        {
            // Уже корень — показываем корни дисков
            SelectedPaths.Clear();
            Entries = _fs.GetRoots()
                .Select(r => new FileEntry
                {
                    FullPath = r,
                    Name = r,
                    IsDirectory = true,
                    Modified = DateTime.MinValue,
                })
                .ToList();
            Changed?.Invoke();
        }
    }

    /// <summary>Переход в выбранный каталог (если выбран каталог).</summary>
    /// <returns>false, если выбран файл или ничего.</returns>
    public bool OpenSelection()
    {
        var selected = Entries.FirstOrDefault(e => SelectedPaths.Contains(e.FullPath));
        if (selected is null || !selected.IsDirectory) return false;
        NavigateTo(selected.FullPath);
        return true;
    }

    /// <summary>Повторное чтение текущего каталога (после внешних изменений).</summary>
    public void Refresh()
    {
        Entries = _fs.ListDirectory(CurrentPath, new DirectoryListOptions(ShowHidden, FilterMask));
        // Убираем из выбора элементы, которых больше нет
        SelectedPaths.RemoveWhere(p => !Entries.Any(e => e.FullPath == p));
        Changed?.Invoke();
    }

    /// <summary>Выделить всё.</summary>
    public void SelectAll()
    {
        foreach (var e in Entries) SelectedPaths.Add(e.FullPath);
    }

    /// <summary>Снять выделение.</summary>
    public void ClearSelection() => SelectedPaths.Clear();

    /// <summary>Инвертировать выделение.</summary>
    public void InvertSelection()
    {
        var all = Entries.Select(e => e.FullPath).ToHashSet();
        var inverted = all.Except(SelectedPaths).ToHashSet();
        SelectedPaths.Clear();
        foreach (var p in inverted) SelectedPaths.Add(p);
    }

    /// <summary>Выделить единственный элемент по пути.</summary>
    public void Select(string path)
    {
        SelectedPaths.Clear();
        SelectedPaths.Add(path);
    }

    /// <summary>Вычислить суммарный размер выбранных элементов (каталоги — рекурсивно).</summary>
    public long GetSelectionSize()
    {
        long total = 0;
        foreach (var e in Entries.Where(e => SelectedPaths.Contains(e.FullPath)))
            total += e.IsDirectory ? DirectorySize(e.FullPath) : e.Size;
        return total;
    }

    /// <summary>Рекурсивный размер каталога в байтах.</summary>
    private long DirectorySize(string path)
    {
        long size = 0;
        try
        {
            size += Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                .Sum(f => new FileInfo(f).Length);
        }
        catch (Exception)
        {
            // Недоступные вложенные каталоги пропускаем
        }
        return size;
    }
}
