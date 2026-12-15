namespace FiFM.Core;

/// <summary>
/// Сохранение атрибутов и прав при копировании (OPS-13): переносит
/// FileAttributes (если обе ФС поддерживают атрибуты) и права Unix (если обе
/// поддерживают Unix-права) из источника в приёмник. Неподдерживаемые
/// категории молча пропускаются.
/// </summary>
public sealed class AttributePreserver
{
    /// <summary>Есть ли смысл сохранять атрибуты/права между данными ФС.
    /// Хотя бы одна из категорий должна поддерживаться обеими ФС.</summary>
    public bool SupportsPreservation(IFileSystem sourceFs, IFileSystem destFs)
        => (AttributeService.Supports(sourceFs) && AttributeService.Supports(destFs))
        || (PermissionsService.Supports(sourceFs) && PermissionsService.Supports(destFs));
    /// <summary>Сохраняет атрибуты и права одного элемента.</summary>
    /// <param name="sourceFs">Файловая система-источник.</param>
    /// <param name="destFs">Файловая система-приёмник.</param>
    /// <param name="sourcePath">Путь источника.</param>
    /// <param name="destPath">Путь приёмника.</param>
    /// <returns>Число перенесённых категорий (0..2).</returns>
    public int Preserve(IFileSystem sourceFs, IFileSystem destFs, string sourcePath, string destPath)
    {
        ArgumentNullException.ThrowIfNull(sourceFs);
        ArgumentNullException.ThrowIfNull(destFs);
        int transferred = 0;

        // Атрибуты (только если обе ФС их поддерживают)
        if (AttributeService.Supports(sourceFs) && AttributeService.Supports(destFs))
        {
            try
            {
                var attributes = AttributeService.Get(sourceFs, sourcePath);
                var result = AttributeService.Set(destFs, destPath, attributes);
                if (result.Succeeded) transferred++;
            }
            catch (Exception)
            {
                // Неподдерживаемый набор атрибутов на приёмнике — пропускаем
            }
        }

        // Права Unix (только если обе ФС их поддерживают)
        if (PermissionsService.Supports(sourceFs) && PermissionsService.Supports(destFs))
        {
            try
            {
                var mode = sourceFs.GetUnixMode(sourcePath);
                destFs.SetUnixMode(destPath, mode);
                transferred++;
            }
            catch (Exception)
            {
                // Неподдерживаемые права — пропускаем
            }
        }

        return transferred;
    }

    /// <summary>Рекурсивно сохраняет атрибуты и права каталога и его содержимого.</summary>
    public int PreserveDirectory(IFileSystem sourceFs, IFileSystem destFs, string sourceDir, string destDir)
    {
        int count = Preserve(sourceFs, destFs, sourceDir, destDir);

        foreach (var entry in sourceFs.ListDirectory(sourceDir, new DirectoryListOptions(true)))
        {
            var dest = FileOperations.Combine(destFs, destDir, entry.Name);
            count += entry.IsDirectory
                ? PreserveDirectory(sourceFs, destFs, entry.FullPath, dest)
                : Preserve(sourceFs, destFs, entry.FullPath, dest);
        }

        return count;
    }
}