using System.Globalization;
using System.Text;

namespace FiFM.Core;

/// <summary>
/// Хекс-редактирование (VIEW-02): преобразование байтов в шестнадцатеричный
/// текст и обратно с контролем ошибок — для редактора бинарных файлов.
/// </summary>
public static class HexEdit
{
    /// <summary>Проверяет, является ли символ корректным hex-символом.</summary>
    public static bool IsHexDigit(char c) =>
        (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    /// <summary>
    /// Разбирает hex-строку в байты; пробелы, табуляции и переносы строк
    /// игнорируются. Нечётное количество hex-символов или не-hex символ —
    /// форматная ошибка.
    /// </summary>
    public static byte[] Parse(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        var buffer = new StringBuilder(hex.Length / 2);
        var count = 0;
        foreach (var c in hex)
        {
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n') continue;
            if (!IsHexDigit(c))
                throw new FormatException($"Не hex-символ: '{c}'.");
            buffer.Append(c);
            count++;
        }
        if (count % 2 != 0)
            throw new FormatException("Нечётное количество hex-символов.");

        var text = buffer.ToString();
        var digits = new byte[count / 2];
        for (var i = 0; i < text.Length; i += 2)
            digits[i / 2] = byte.Parse(text.Substring(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return digits;
    }

    /// <summary>Пытается разобрать hex-строку; ошибки возвращаются в <paramref name="error"/>.</summary>
    public static bool TryParse(string hex, out byte[] bytes, out string? error)
    {
        try
        {
            bytes = Parse(hex);
            error = null;
            return true;
        }
        catch (FormatException ex)
        {
            bytes = [];
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Форматирует байты в hex-строку (верхний регистр, разделитель — пробелы).</summary>
    public static string Format(ReadOnlySpan<byte> bytes, int perLine = 16, string separator = " ")
    {
        var sb = new StringBuilder(bytes.Length * 3);
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i > 0 && i % perLine == 0) sb.Append('\n');
            else if (i > 0) sb.Append(separator);
            sb.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Применяет правку байта: заменяет байт по смещению; за пределами
    /// массива — аргументная ошибка.
    /// </summary>
    public static void SetByte(byte[] data, long offset, byte value)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (offset < 0 || offset >= data.Length)
            throw new ArgumentOutOfRangeException(nameof(offset), $"Смещение {offset} вне массива (0..{data.Length - 1}).");
        data[offset] = value;
    }

    /// <summary>
    /// Вставляет байты в массив по смещению (сдвиг остатка); пустая
    /// вставка — no-op; выход за границы — аргументная ошибка.
    /// </summary>
    public static byte[] Insert(byte[] data, long offset, ReadOnlySpan<byte> bytes)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (offset < 0 || offset > data.Length)
            throw new ArgumentOutOfRangeException(nameof(offset), $"Смещение {offset} вне массива (0..{data.Length}).");
        if (bytes.Length == 0) return (byte[])data.Clone();

        var result = new byte[data.Length + bytes.Length];
        data.AsSpan(0, (int)offset).CopyTo(result);
        bytes.CopyTo(result.AsSpan((int)offset));
        data.AsSpan((int)offset).CopyTo(result.AsSpan((int)offset + bytes.Length));
        return result;
    }

    /// <summary>
    /// Удаляет байты из массива по смещению и длине; выход за границы —
    /// аргументная ошибка; пустое удаление — копия массива.
    /// </summary>
    public static byte[] Delete(byte[] data, long offset, int length)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (offset < 0 || length < 0 || offset + length > data.Length)
            throw new ArgumentOutOfRangeException(nameof(offset), $"Диапазон {offset}+{length} вне массива (0..{data.Length}).");
        if (length == 0) return (byte[])data.Clone();

        var result = new byte[data.Length - length];
        data.AsSpan(0, (int)offset).CopyTo(result);
        data.AsSpan((int)offset + length).CopyTo(result.AsSpan((int)offset));
        return result;
    }
}