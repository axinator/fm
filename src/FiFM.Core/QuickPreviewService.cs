using System.Text;

namespace FiFM.Core;

/// <summary>
/// Сервис быстрого просмотра (PNL-01, Quick view): готовит текстовое
/// представление выбранного файла для боковой панели — текст, начало
/// hex-дампа или список содержимого каталога, плюс сводка свойств.
/// Работает через <see cref="IFileSystem"/>, читает ограниченное число байт.
/// </summary>
public sealed class QuickPreviewService
{
    /// <summary>Сколько байт файла читать для предпросмотра.</summary>
    public const int MaxPreviewBytes = 64 * 1024;

    /// <summary>Сколько байт показывать hex-дамп-строками.</summary>
    private const int MaxHexLines = 64;

    private readonly IFileSystem _fs;

    public QuickPreviewService(IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
        _fs = fs;
    }

    /// <summary>
    /// Строит предпросмотр файла или каталога: заголовок-сводку и содержимое.
    /// При ошибке чтения возвращает сводку и сообщение об ошибке.
    /// </summary>
    public string BuildPreview(FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var summary = new StringBuilder();
        summary.AppendLine($"Имя:       {entry.Name}");
        summary.AppendLine($"Тип:       {(entry.IsDirectory ? "каталог" : "файл")}");
        if (!entry.IsDirectory)
        {
            summary.AppendLine($"Размер:     {entry.SizeText}");
            summary.AppendLine($"Изменён:    {entry.Modified:yyyy-MM-dd HH:mm:ss}");
            summary.AppendLine($"Атрибуты:   {FormatAttributes(entry.Attributes)}");
        }
        summary.AppendLine();

        try
        {
            if (entry.IsDirectory)
                AppendDirectoryListing(summary, entry.FullPath);
            else
                AppendFileContent(summary, entry);
        }
        catch (Exception ex)
        {
            summary.AppendLine($"[предпросмотр недоступен: {ex.Message}]");
        }

        return summary.ToString();
    }

    private void AppendDirectoryListing(StringBuilder sb, string path)
    {
        var entries = _fs.ListDirectory(path, new DirectoryListOptions(ShowHidden: false)).ToList();
        if (entries.Count == 0) { sb.AppendLine("(пусто)"); return; }
        sb.AppendLine($"Содержимое ({entries.Count}):");
        foreach (var e in entries.Take(200))
            sb.AppendLine(e.IsDirectory ? $"  <DIR>  {e.Name}" : $"         {e.Name}");
        if (entries.Count > 200) sb.AppendLine($"  … и ещё {entries.Count - 200}");
    }

    private void AppendFileContent(StringBuilder sb, FileEntry entry)
    {
        // Пытаемся прочитать как текст: если байты не похоже на текст — hex-дамп.
        byte[] bytes;
        using (var stream = _fs.OpenRead(entry.FullPath))
        using (var ms = new MemoryStream())
        {
            var buffer = new byte[8192];
            int read;
            while (ms.Length < MaxPreviewBytes && (read = stream.Read(buffer, 0, buffer.Length)) > 0)
                ms.Write(buffer, 0, read);
            bytes = ms.ToArray();
        }

        if (LooksLikeText(bytes))
        {
            var text = Encoding.UTF8.GetString(bytes);
            sb.AppendLine("Содержимое (текст, начало):");
            sb.AppendLine(TruncateLines(text));
        }
        else
        {
            sb.AppendLine($"Содержимое (hex, первые {bytes.Length} байт):");
            AppendHexDump(sb, bytes);
        }
    }

    /// <summary>
    /// Эвристика «текст»: в первых байтах нет управления (кроме tab/LF/CR/FF)
    /// и доля печатаемых символов высока.
    /// </summary>
    public static bool LooksLikeText(byte[] bytes)
    {
        if (bytes.Length == 0) return true;
        var limit = Math.Min(bytes.Length, 512);
        var control = 0;
        var printable = 0;
        for (var i = 0; i < limit; i++)
        {
            var b = bytes[i];
            if (b == 9 || b == 10 || b == 13 || b == 12) continue;
            if (b < 32 || b == 127) control++;
            else printable++;
        }
        return control == 0 || printable > control * 4;
    }

    private static string TruncateLines(string text)
    {
        var lines = text.Split('\n');
        var take = Math.Min(lines.Length, 300);
        var result = string.Join("\n", lines.Take(take));
        if (lines.Length > take) result += $"\n… (всего строк: {lines.Length})";
        return result;
    }

    private static void AppendHexDump(StringBuilder sb, byte[] bytes)
    {
        var limit = Math.Min(bytes.Length, MaxHexLines * 16);
        for (var offset = 0; offset < limit; offset += 16)
        {
            var end = Math.Min(offset + 16, limit);
            var hex = new StringBuilder();
            var ascii = new StringBuilder();
            for (var i = offset; i < end; i++)
            {
                hex.Append(bytes[i].ToString("X2")).Append(' ');
                ascii.Append(bytes[i] is >= 32 and < 127 ? (char)bytes[i] : '.');
            }
            sb.AppendLine($"{offset:X8}  {hex,-48} {ascii}");
        }
        if (bytes.Length > limit) sb.AppendLine("…");
    }

    private static string FormatAttributes(FileAttributes attrs)
    {
        var parts = new List<string>();
        if ((attrs & FileAttributes.ReadOnly) != 0) parts.Add("r");
        if ((attrs & FileAttributes.Hidden) != 0) parts.Add("h");
        if ((attrs & FileAttributes.System) != 0) parts.Add("s");
        if ((attrs & FileAttributes.Archive) != 0) parts.Add("a");
        return parts.Count > 0 ? string.Concat(parts) : "—";
    }
}