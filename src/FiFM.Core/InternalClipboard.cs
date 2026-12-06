namespace FiFM.Core;

/// <summary>Тип операции внутреннего буфера обмена (в стиле Total Commander).</summary>
public enum ClipboardOperation
{
    /// <summary>Буфер пуст.</summary>
    None,
    /// <summary>Копирование (Ctrl+C).</summary>
    Copy,
    /// <summary>Вырезание (Ctrl+X).</summary>
    Cut,
}

/// <summary>
/// Внутренний буфер обмена файлового менеджера:
/// хранит пути выделенных элементов и режим (копирование/вырезание).
/// Вставка выполняет копирование или перемещение в текущий каталог.
/// </summary>
public sealed class InternalClipboard
{
    private readonly List<string> _paths = [];

    /// <summary>Режим текущей операции.</summary>
    public ClipboardOperation Operation { get; private set; } = ClipboardOperation.None;

    /// <summary>Пути в буфере.</summary>
    public IReadOnlyList<string> Paths => _paths;

    /// <summary>Есть ли содержимое, готовое к вставке.</summary>
    public bool HasContent => Operation != ClipboardOperation.None && _paths.Count > 0;

    /// <summary>Поместить пути в буфер в режиме копирования.</summary>
    public void SetCopy(IEnumerable<string> paths)
    {
        _paths.Clear();
        _paths.AddRange(paths);
        Operation = ClipboardOperation.Copy;
    }

    /// <summary>Поместить пути в буфер в режиме вырезания.</summary>
    public void SetCut(IEnumerable<string> paths)
    {
        _paths.Clear();
        _paths.AddRange(paths);
        Operation = ClipboardOperation.Cut;
    }

    /// <summary>Очистить буфер.</summary>
    public void Clear()
    {
        _paths.Clear();
        Operation = ClipboardOperation.None;
    }
}
