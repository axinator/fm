using System.IO.Compression;
using System.Text;

namespace FiFM.Core.Archives;

/// <summary>
/// ARC-09: комментарий ZIP-архива и самораспаковывающийся архив (SFX).
/// Комментарий хранится в полеEOCD ZIP-контейнера (System.IO.Compression
/// поддерживает его чтение/запись). SFX — .bat-скрипт с вложенным ZIP после
/// строки-маркера: скрипт находит маркер, извлекает архив PowerShell'ом
/// (Expand-Archive) во временный каталог и запускает указанный файл.
/// </summary>
public static class ArchiveExtrasService
{
    /// <summary>Маркер начала ZIP-данных внутри SFX-скрипта.</summary>
    public const string SfxMarker = "@rem FiFM-SFX-ZIP-BELOW:";

    /// <summary>Читает комментарий ZIP-архива (пустая строка, если не задан).</summary>
    public static string GetComment(string archiveFile)
    {
        ArgumentException.ThrowIfNullOrEmpty(archiveFile);
        if (!File.Exists(archiveFile))
            throw new FileNotFoundException($"Архив не найден: {archiveFile}", archiveFile);

        using var stream = File.OpenRead(archiveFile);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        return zip.Comment ?? string.Empty;
    }

    /// <summary>Записывает (или заменяет) комментарий ZIP-архива.</summary>
    /// <param name="archiveFile">Существующий ZIP-архив.</param>
    /// <param name="comment">Текст комментария (пустая строка — удалить).</param>
    public static void SetComment(string archiveFile, string comment)
    {
        ArgumentException.ThrowIfNullOrEmpty(archiveFile);
        ArgumentNullException.ThrowIfNull(comment);
        if (!File.Exists(archiveFile))
            throw new FileNotFoundException($"Архив не найден: {archiveFile}", archiveFile);

        using var stream = File.Open(archiveFile, FileMode.Open, FileAccess.ReadWrite);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: false);
        zip.Comment = comment;
        // В режиме Update пустой комментарий записывается как null — нормализуем
        if (string.IsNullOrEmpty(comment) && zip.Comment is not null)
            zip.Comment = string.Empty;
    }

    /// <summary>
    /// Создаёт самораспаковывающийся SFX-файл (.bat) из ZIP-архива.
    /// Структура: батник + маркер + бинарные данные ZIP.
    /// </summary>
    /// <param name="archiveFile">Исходный ZIP-архив.</param>
    /// <param name="destSfxPath">Путь создаваемого .bat-файла.</param>
    /// <param name="runAfterExtract">Файл для запуска после распаковки (необязательно).</param>
    /// <param name="overwrite">Разрешить перезапись существующего SFX.</param>
    /// <returns>Путь созданного SFX-файла.</returns>
    /// <exception cref="FileNotFoundException">Архив не найден.</exception>
    /// <exception cref="IOException">SFX уже существует без overwrite.</exception>
    public static string CreateSfx(string archiveFile, string destSfxPath,
        string? runAfterExtract = null, bool overwrite = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(archiveFile);
        ArgumentException.ThrowIfNullOrEmpty(destSfxPath);
        if (!File.Exists(archiveFile))
            throw new FileNotFoundException($"Архив не найден: {archiveFile}", archiveFile);
        if (!overwrite && File.Exists(destSfxPath))
            throw new IOException($"SFX-файл уже существует: {destSfxPath}");

        var zipBytes = File.ReadAllBytes(archiveFile);

        // Bat-часть: ищет строку-маркер, извлекает ZIP после неё через PowerShell
        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("setlocal");
        sb.AppendLine("set \"SFX_TMP=%TEMP%\\fifm-sfx-%RANDOM%\"");
        sb.AppendLine("mkdir \"%SFX_TMP%\" 2>nul");
        sb.AppendLine("set \"SFX_ZIP=%SFX_TMP%\\archive.zip\"");
        sb.AppendLine($"findstr /b /c:\"{SfxMarker}\" \"%~f0\" >nul 2>&1");
        sb.AppendLine("if errorlevel 1 (echo SFX повреждён & goto :cleanup)");
        sb.AppendLine("powershell -NoProfile -Command \"$b=[IO.File]::ReadAllBytes('%~f0'); $m=[Text.Encoding]::Default.GetBytes('" + SfxMarker + "'); $i=-1; for($j=0;$j -le $b.Length-$m.Length;$j++){ if([Linq.Enumerable]::SequenceEqual($b[$j..($j+$m.Length-1)],$m)){$i=$j} }; if($i -lt 0){exit 1}; while($i -lt $b.Length -and $b[$i] -ne 10){$i++}; [IO.File]::WriteAllBytes($env:SFX_ZIP,$b[($i+1)..($b.Length-1)])\"");
        sb.AppendLine("if not exist \"%SFX_ZIP%\" (echo Не удалось извлечь архив & goto :cleanup)");
        sb.AppendLine("powershell -NoProfile -Command \"Expand-Archive -LiteralPath $env:SFX_ZIP -DestinationPath $env:SFX_TMP\\out -Force\"");
        sb.AppendLine("if errorlevel 1 (echo Ошибка распаковки & goto :cleanup)");
        if (!string.IsNullOrWhiteSpace(runAfterExtract))
            sb.AppendLine($"start \"\" \"%SFX_TMP%\\out\\{runAfterExtract}\"");
        sb.AppendLine($"echo Файлы распакованы в %SFX_TMP%\\out");
        sb.AppendLine(":cleanup");
        sb.AppendLine("endlocal");
        sb.AppendLine($"goto :eof_{SfxMarker.Replace("@", "").Replace("-", "_")}");
        sb.AppendLine(SfxMarker);

        var header = Encoding.Default.GetBytes(sb.ToString());

        using var fs = File.Create(destSfxPath);
        fs.Write(header, 0, header.Length);
        fs.Write(zipBytes, 0, zipBytes.Length);
        return destSfxPath;
    }

    /// <summary>Извлекает ZIP из SFX-файла в каталог (для тестов и «встроенного» извлечения).</summary>
    /// <param name="sfxPath">Путь SFX-файла (.bat с ZIP после маркера).</param>
    /// <param name="destinationDir">Каталог распаковки.</param>
    /// <param name="overwrite">Перезаписывать существующие файлы.</param>
    /// <returns>Число распакованных записей.</returns>
    /// <exception cref="InvalidDataException">Маркер не найден.</exception>
    public static int ExtractSfx(string sfxPath, string destinationDir, bool overwrite = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(sfxPath);
        ArgumentException.ThrowIfNullOrEmpty(destinationDir);
        if (!File.Exists(sfxPath))
            throw new FileNotFoundException($"SFX-файл не найден: {sfxPath}", sfxPath);

        var bytes = File.ReadAllBytes(sfxPath);
        var text = Encoding.Default.GetString(bytes);
        // Маркер встречается и внутри команд bat — ищем последнее (автономное) вхождение
        var markerIndex = text.LastIndexOf(SfxMarker, StringComparison.Ordinal);
        if (markerIndex < 0)
            throw new InvalidDataException("SFX: маркер ZIP-данных не найден");

        // Данные ZIP идут после строки с маркером (начало строки + длина + CRLF)
        var lineEnd = text.IndexOf('\n', markerIndex);
        if (lineEnd < 0) lineEnd = text.Length;
        var zipOffset = Encoding.Default.GetByteCount(text[..(lineEnd + 1)]);

        if (!Directory.Exists(destinationDir)) Directory.CreateDirectory(destinationDir);
        var tempZip = Path.Combine(Path.GetTempPath(), "fifm-sfx-" + Guid.NewGuid().ToString("N")[..8] + ".zip");
        try
        {
            File.WriteAllBytes(tempZip, bytes[zipOffset..]);
            using var zipStream = File.OpenRead(tempZip);
            using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read);
            int extracted = 0;
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // каталог
                if (!ArchiveSafety.IsSafeEntryName(entry.FullName))
                    throw new InvalidDataException($"Небезопасное имя записи: {entry.FullName}");
                var target = Path.Combine(destinationDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var src = entry.Open();
                using var dst = File.Create(target);
                src.CopyTo(dst);
                extracted++;
            }
            return extracted;
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* не критично */ }
        }
    }
}