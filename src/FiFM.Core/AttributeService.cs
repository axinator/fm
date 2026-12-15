namespace FiFM.Core;

/// <summary>
/// Сервис атрибутов элементов (META-02): чтение/установка атрибутов
/// через <see cref="IFileSystem"/> с проверкой возможностей ФС
/// (<see cref="FsCapabilityKind.Attributes"/>) и русское описание набора.
/// </summary>
public static class AttributeService
{
    /// <summary>Поддерживает ли ФС операции с атрибутами.</summary>
    public static bool Supports(IFileSystem fs) => fs.Capabilities.SupportsAttributes;

    /// <summary>Читает атрибуты элемента; при неподдержке — Normal.</summary>
    public static FileAttributes Get(IFileSystem fs, string path) =>
        Supports(fs) ? fs.GetAttributes(path) : FileAttributes.Normal;

    /// <summary>
    /// Устанавливает атрибуты элемента (полная замена набора).
    /// При неподдержке ФС возвращает успех без действий.
    /// </summary>
    public static OperationResult Set(IFileSystem fs, string path, FileAttributes attributes)
    {
        if (!Supports(fs))
            return OperationResult.Ok(0);
        try
        {
            fs.SetAttributes(path, attributes);
            return OperationResult.Ok(1);
        }
        catch (Exception e)
        {
            return OperationResult.Fail(0, [e.Message]);
        }
    }

    /// <summary>
    /// Меняет один флаг атрибута: add — установить, remove — снять.
    /// Остальные флаги сохраняются.
    /// </summary>
    public static OperationResult Toggle(IFileSystem fs, string path, FileAttributes flag, bool add)
    {
        var current = Get(fs, path);
        var updated = add ? current | flag : current & ~flag;
        if (updated == current)
            return OperationResult.Ok(0); // флаг уже в нужном состоянии
        return Set(fs, path, updated);
    }

    /// <summary>Человекочитаемое описание атрибутов на русском.</summary>
    public static string Describe(FileAttributes attributes)
    {
        var parts = new List<string>();
        if ((attributes & FileAttributes.ReadOnly) != 0) parts.Add("только чтение");
        if ((attributes & FileAttributes.Hidden) != 0) parts.Add("скрытый");
        if ((attributes & FileAttributes.System) != 0) parts.Add("системный");
        if ((attributes & FileAttributes.Archive) != 0) parts.Add("архивный");
        if ((attributes & FileAttributes.NotContentIndexed) != 0) parts.Add("не индексируется");
        if ((attributes & FileAttributes.Temporary) != 0) parts.Add("временный");
        if ((attributes & FileAttributes.ReparsePoint) != 0) parts.Add("переоткрытая точка");
        if (parts.Count == 0) parts.Add("обычный");
        return string.Join(", ", parts);
    }
}
