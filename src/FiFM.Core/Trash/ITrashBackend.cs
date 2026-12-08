namespace FiFM.Core.Trash;

/// <summary>
/// Бэкенд корзины (OPS-04). Реализации переносят файлы/каталоги
/// в корзину ОС либо в резервное хранилище.
/// </summary>
public interface ITrashBackend
{
    /// <summary>true — бэкенд поддерживает корзину (шлется для конкретной ОС/пути).</summary>
    bool IsSupported { get; }

    /// <summary>Помещает путь (файл или каталог) в корзину.</summary>
    /// <exception cref="NotSupportedException">Корзина недоступна для этого пути.</exception>
    void SendToTrash(string path);
}