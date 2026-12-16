namespace FiFM.Core;

/// <summary>Категория иконки файла (UI-02): для выбора изображения из каталога иконок.</summary>
public enum IconCategory
{
    /// <summary>Каталог.</summary>
    Directory,
    /// <summary>Исполняемый файл (.exe, .bat, .cmd, .sh).</summary>
    Executable,
    /// <summary>Архив (.zip, .rar, .7z, …).</summary>
    Archive,
    /// <summary>Картинка (.png, .jpg, …).</summary>
    Image,
    /// <summary>Аудио (.mp3, .wav, …).</summary>
    Audio,
    /// <summary>Видео (.mp4, .mkv, …).</summary>
    Video,
    /// <summary>Текст и документы (.txt, .md, .doc, …).</summary>
    Text,
    /// <summary>Неизвестный тип (иконка по умолчанию).</summary>
    Unknown,
}

/// <summary>
/// Иконки файлов (UI-02): сопоставление имени файла с категорией иконки.
/// Чистая логика без обращения к ФС — тестируема и переиспользуема в UI.
/// </summary>
public static class FileIconResolver
{
    private static readonly HashSet<string> ExecutableExts =
        [".exe", ".bat", ".cmd", ".com", ".msi", ".sh"];

    private static readonly HashSet<string> ArchiveExts =
        [".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".cab", ".iso"];

    private static readonly HashSet<string> ImageExts =
        [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico", ".svg", ".tiff"];

    private static readonly HashSet<string> AudioExts =
        [".mp3", ".wav", ".flac", ".ogg", ".aac", ".m4a", ".wma"];

    private static readonly HashSet<string> VideoExts =
        [".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv"];

    private static readonly HashSet<string> TextExts =
        [".txt", ".md", ".doc", ".docx", ".odt", ".rtf", ".pdf", ".xml", ".json", ".csv"];

    /// <summary>Возвращает категорию иконки для элемента (каталог → Directory).</summary>
    public static IconCategory Resolve(FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.IsDirectory) return IconCategory.Directory;

        var ext = System.IO.Path.GetExtension(entry.Name).ToLowerInvariant();
        return ext switch
        {
            _ when ExecutableExts.Contains(ext) => IconCategory.Executable,
            _ when ArchiveExts.Contains(ext) => IconCategory.Archive,
            _ when ImageExts.Contains(ext) => IconCategory.Image,
            _ when AudioExts.Contains(ext) => IconCategory.Audio,
            _ when VideoExts.Contains(ext) => IconCategory.Video,
            _ when TextExts.Contains(ext) => IconCategory.Text,
            _ => IconCategory.Unknown,
        };
    }

    /// <summary>Ключевое имя иконки для ресурсов приложения (например «folder», «exe»).</summary>
    public static string IconKey(IconCategory category) => category switch
    {
        IconCategory.Directory => "folder",
        IconCategory.Executable => "executable",
        IconCategory.Archive => "archive",
        IconCategory.Image => "image",
        IconCategory.Audio => "audio",
        IconCategory.Video => "video",
        IconCategory.Text => "text",
        _ => "file",
    };

    /// <summary>
    /// Эмодзи-глиф категории для текстового отображения в панелях (UI-02).
    /// Используется как фолбэк, когда настоящая иконка недоступна
    /// (не-Windows, нет встроенной иконки у файла).
    /// </summary>
    public static string Glyph(IconCategory category) => category switch
    {
        IconCategory.Directory => "📁",
        IconCategory.Executable => "🚀",
        IconCategory.Archive => "📦",
        IconCategory.Image => "🖼",
        IconCategory.Audio => "🎵",
        IconCategory.Video => "🎬",
        IconCategory.Text => "📄",
        _ => "❓",
    };
}
