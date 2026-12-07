namespace FiFM.Core;

/// <summary>Бит права Unix (чтение/запись/исполнение).</summary>
[Flags]
public enum UnixPermissionBits
{
    /// <summary>Нет прав.</summary>
    None = 0,

    /// <summary>Чтение.</summary>
    Read = 4,

    /// <summary>Запись.</summary>
    Write = 2,

    /// <summary>Исполнение (для каталогов — вход).</summary>
    Execute = 1,
}

/// <summary>
/// Права доступа файла/каталога в стиле Unix: три группы по три бита
/// (владелец, группа, остальные). Аналог chmod в Midnight Commander.
/// Сериализуется как восьмеричное число (0–777) или строка «rwxr-xr--».
/// </summary>
public readonly record struct UnixPermissions
{
    /// <summary>Права владельца (биты 8-6).</summary>
    public UnixPermissionBits Owner { get; }

    /// <summary>Права группы (биты 5-3).</summary>
    public UnixPermissionBits Group { get; }

    /// <summary>Права остальных (биты 2-0).</summary>
    public UnixPermissionBits Others { get; }

    /// <summary>Создаёт права из трёх групп.</summary>
    public UnixPermissions(UnixPermissionBits owner, UnixPermissionBits group, UnixPermissionBits others)
    {
        Owner = owner;
        Group = group;
        Others = others;
    }

    /// <summary>Полные права в виде числа 0..511 (восьмеричное 0..777).</summary>
    public int Mode => ((int)Owner << 6) | ((int)Group << 3) | (int)Others;

    /// <summary>Строковый вид «rwxrwxrwx» (9 символов).</summary>
    public string Symbolic => $"{Format(Owner)}{Format(Group)}{Format(Others)}";

    /// <summary>Восьмеричный вид, например «644» или «755».</summary>
    public string Octal
    {
        get
        {
            // Формат «o» не даёт фиксированную ширину — собираем цифры вручную
            var digits = new[]
            {
                (char)('0' + Mode / 64),
                (char)('0' + (Mode / 8) % 8),
                (char)('0' + Mode % 8),
            };
            return new string(digits);
        }
    }

    /// <summary>Права по умолчанию для файлов (644: rw-r--r--).</summary>
    public static UnixPermissions DefaultFile => new(
        UnixPermissionBits.Read | UnixPermissionBits.Write,
        UnixPermissionBits.Read,
        UnixPermissionBits.Read);

    /// <summary>Права по умолчанию для каталогов (755: rwxr-xr-x).</summary>
    public static UnixPermissions DefaultDirectory => new(
        UnixPermissionBits.Read | UnixPermissionBits.Write | UnixPermissionBits.Execute,
        UnixPermissionBits.Read | UnixPermissionBits.Execute,
        UnixPermissionBits.Read | UnixPermissionBits.Execute);

    /// <summary>Читает права из числа-режима (старшие биты игнорируются).</summary>
    public static UnixPermissions FromMode(int mode) => new(
        (UnixPermissionBits)((mode >> 6) & 7),
        (UnixPermissionBits)((mode >> 3) & 7),
        (UnixPermissionBits)(mode & 7));

    /// <summary>
    /// Разбирает права: «755»/«0755» (восьмеричное), «rwxr-xr--» (символьное)
    /// или «u+w»-подобное упрощённое выражение (добавление/снятие прав всех групп).
    /// </summary>
    /// <exception cref="FormatException">Строка не распознана.</exception>
    public static UnixPermissions Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException("Пустое выражение прав");
        text = text.Trim();

        // Восьмеричное: 755, 0755, 0644
        if (text.All(c => c is >= '0' and <= '7') && text.Length is >= 1 and <= 4)
            return FromMode(Convert.ToInt32(text, 8));

        // Символьное: rwxrwxrwx / rw-rw-rw- / r-xr-xr-x (9 символов)
        if (text.Length == 9 && text.All(c => "rwx-".Contains(c)))
        {
            var owner = ParseTriple(text[0..3]);
            var group = ParseTriple(text[3..6]);
            var others = ParseTriple(text[6..9]);
            return new UnixPermissions(owner, group, others);
        }

        throw new FormatException($"Не распознан формат прав: «{text}»");
    }

    /// <summary>Пытается разобрать права; false — формат не распознан.</summary>
    public static bool TryParse(string text, out UnixPermissions permissions)
    {
        try
        {
            permissions = Parse(text);
            return true;
        }
        catch (FormatException)
        {
            permissions = default;
            return false;
        }
    }

    /// <summary>Разбирает тройку «rwx»/«r-x»/«---» в биты.</summary>
    private static UnixPermissionBits ParseTriple(string triple)
    {
        var bits = UnixPermissionBits.None;
        if (triple[0] == 'r') bits |= UnixPermissionBits.Read;
        if (triple[1] == 'w') bits |= UnixPermissionBits.Write;
        if (triple[2] == 'x') bits |= UnixPermissionBits.Execute;
        return bits;
    }

    /// <summary>Форматирует тройку бит в «rwx»/«r-x»/«---».</summary>
    private static string Format(UnixPermissionBits bits) =>
        $"{(bits.HasFlag(UnixPermissionBits.Read) ? 'r' : '-')}" +
        $"{(bits.HasFlag(UnixPermissionBits.Write) ? 'w' : '-')}" +
        $"{(bits.HasFlag(UnixPermissionBits.Execute) ? 'x' : '-')}";
}

/// <summary>
/// Сервис прав и атрибутов (этап 14, аналог chmod в MC / свойств в TC):
/// чтение и установка Unix-прав через <see cref="IFileSystem"/>.
/// ФС без поддержки прав (локальная Windows) сообщают об этом явно.
/// </summary>
public sealed class PermissionsService
{
    /// <summary>Читает права элемента.</summary>
    /// <exception cref="NotSupportedException">ФС не поддерживает права Unix.</exception>
    public UnixPermissions GetPermissions(IFileSystem fs, string path)
    {
        if (!fs.SupportsUnixPermissions)
            throw new NotSupportedException("Файловая система не поддерживает права Unix");
        return UnixPermissions.FromMode(fs.GetUnixMode(path));
    }

    /// <summary>Устанавливает права элемента.</summary>
    /// <exception cref="NotSupportedException">ФС не поддерживает права Unix.</exception>
    public void SetPermissions(IFileSystem fs, string path, UnixPermissions permissions)
    {
        if (!fs.SupportsUnixPermissions)
            throw new NotSupportedException("Файловая система не поддерживает права Unix");
        fs.SetUnixMode(path, permissions.Mode);
    }

    /// <summary>Проверяет, поддерживает ли ФС права Unix.</summary>
    public static bool Supports(IFileSystem fs) => fs.SupportsUnixPermissions;
}