using FiFM.Core.Archives;

namespace FiFM.Core;

/// <summary>
/// Состояние одной панели файлового менеджера:
/// текущий каталог, список элементов, выбранное, опции отображения.
/// Поддерживает просмотр архивов как каталогов (zip/gz/tar).
/// </summary>
public sealed class PanelModel
{
    private IFileSystem _fs;
    private readonly ArchiveService _archives;
    private readonly NavigationHistory _history = new();

    /// <summary>Создаёт панель и сразу загружает указанный каталог или архив.</summary>
    public PanelModel(IFileSystem fs, string initialPath, ArchiveService? archives = null)
    {
        _fs = fs;
        _archives = archives ?? new ArchiveService();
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

    /// <summary>Файловая система панели (может быть заменена через SwapFileSystem).</summary>
    public IFileSystem FileSystem => _fs;

    /// <summary>
    /// Заменяет файловую систему панели (например, подключение к FTP/SFTP).
    /// Состояние отображения (скрытые файлы, фильтр) сохраняется,
    /// панель переходит по пути <paramref name="initialPath"/> новой ФС;
    /// при недоступности пути — в корень новой ФС.
    /// </summary>
    public void SwapFileSystem(IFileSystem fs, string initialPath)
    {
        ArgumentNullException.ThrowIfNull(fs);
        _fs = fs;
        SelectedPaths.Clear();
        if (!string.IsNullOrEmpty(initialPath) && TryNavigate(initialPath)) return;
        foreach (var root in fs.GetRoots())
            if (TryNavigate(root)) return;
    }

    /// <summary>Пытается перейти по пути; false — путь не существует.</summary>
    private bool TryNavigate(string path)
    {
        try { NavigateTo(path); return true; }
        catch (DirectoryNotFoundException) { return false; }
    }

    /// <summary>Событие: содержимое панели изменилось (после навигации/обновления).</summary>
    public event Action? Changed;

    /// <summary>Переход в каталог или архив (архивы отображаются как каталоги).</summary>
    /// <exception cref="DirectoryNotFoundException">Каталог не существует.</exception>
    public void NavigateTo(string path)
    {
        // Путь к архиву — открываем его содержимое
        if (ArchivePath.IsArchive(path))
        {
            _history.Navigate(path);
            SelectedPaths.Clear();
            Refresh();
            return;
        }
        // Удалённые ФС (FTP/SFTP) используют POSIX-пути без нормализации ОС
        var full = _fs.SupportsPosixPaths ? path : Path.GetFullPath(path);
        if (!_fs.IsDirectory(full))
            throw new DirectoryNotFoundException($"Каталог не найден: {full}");
        _history.Navigate(full);
        SelectedPaths.Clear();
        Refresh();
    }

    /// <summary>Есть ли у текущего каталога/архива родитель.</summary>
    public bool HasParentDirectory
    {
        get
        {
            try
            {
                if (ArchivePath.IsArchive(CurrentPath)) return true;
                // У удалённых ФС родитель есть везде, кроме корня «/»
                if (_fs.SupportsPosixPaths) return CurrentPath != "/";
                var full = Path.GetFullPath(CurrentPath);
                var root = Path.GetPathRoot(full);
                return root is not null && full.Length > root.Length;
            }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
        }
    }

    /// <summary>Переход в родительский каталог; у корня — к списку дисков;
    /// из архива — в каталог, содержащий архив.</summary>
    public void GoUp()
    {
        // Из архива — в каталог с архивом
        if (ArchivePath.IsArchive(CurrentPath))
        {
            var archiveFile = ArchivePath.GetArchiveFile(CurrentPath)!;
            var dir = Path.GetDirectoryName(archiveFile);
            if (dir is not null) NavigateTo(dir);
            return;
        }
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

    /// <summary>Повторное чтение текущего каталога или архива.</summary>
    public void Refresh()
    {
        Entries = ArchivePath.IsArchive(CurrentPath)
            ? ListArchive(CurrentPath)
            : _fs.ListDirectory(CurrentPath, new DirectoryListOptions(ShowHidden, FilterMask));
        // Убираем из выбора элементы, которых больше нет
        SelectedPaths.RemoveWhere(p => !Entries.Any(e => e.FullPath == p));
        Changed?.Invoke();
    }

    /// <summary>Списывает содержимое архива как элементы панели.</summary>
    private IReadOnlyList<FileEntry> ListArchive(string archivePath)
    {
        var archiveFile = ArchivePath.GetArchiveFile(archivePath)!;
        IReadOnlyList<ArchiveEntry> items;
        try
        {
            items = _archives.List(archiveFile);
        }
        catch (Exception ex)
        {
            // Повреждённый архив — показываем пустую панель с ошибкой в логе
            System.Diagnostics.Debug.WriteLine($"Ошибка чтения архива: {ex.Message}");
            return [FileEntry.ParentEntry];
        }

        var result = new List<FileEntry> { FileEntry.ParentEntry };
        foreach (var item in items)
        {
            // Пропускаем вложенные пути: показываем только верхний уровень
            var name = item.Name.Replace('/', Path.DirectorySeparatorChar);
            var slash = name.LastIndexOfAny([Path.DirectorySeparatorChar, '/']);
            if (slash >= 0)
            {
                var topName = name[..(slash + 1)].TrimEnd(Path.DirectorySeparatorChar);
                if (result.All(e => e.Name != topName))
                    result.Add(new FileEntry
                    {
                        FullPath = archivePath + "/" + topName,
                        Name = topName,
                        IsDirectory = true,
                        Modified = item.Modified.LocalDateTime,
                    });
                continue;
            }
            result.Add(new FileEntry
            {
                FullPath = archivePath + "/" + name,
                Name = name,
                IsDirectory = item.IsDirectory,
                Size = item.Size,
                Modified = item.Modified.LocalDateTime,
            });
        }
        return result;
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

    /// <summary>Диапазонное выделение (PNL-10): Shift+клик / Shift+стрелки.</summary>
    public void SelectRange(int from, int to)
        => ExtendedSelection.ApplyRange(SelectedPaths, Entries.Select(e => e.FullPath).ToList(), from, to);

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
