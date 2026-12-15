using System.Text;

namespace FiFM.Core.Archives;

/// <summary>
/// Кодировки имён внутри архивов (ARC-08). Legacy-ZIP часто хранит имена
/// в однобайтовых кодировках (CP866/CP1251) без флага UTF-8; при чтении
/// таким архивом имена превращаются в «кракозябры». Сервис:
/// 1) декодирует сырые байты имени (строго UTF-8, иначе заданная запасная
///    кодировка);
/// 2) чинит mojibake — текст, который был в CP1251/CP866, а прочитан как
///    Latin-1/UTF-8 с заменой символов.
/// </summary>
public static class ArchiveNameCodec
{
    static ArchiveNameCodec()
    {
        // CP866/CP1251 недоступны в .NET по умолчанию — регистрируем провайдер кодовых страниц
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    }

    /// <summary>Строгая UTF-8-декодер: при любой некорректной последовательности — исключение.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    /// <summary>Декодирует имя записи из сырых байтов заголовка ZIP.</summary>
    /// <param name="rawBytes">Байты имени из локального заголовка/центральной директории.</param>
    /// <param name="fallback">Кодировка, если байты не являются корректным UTF-8 (null — CP866,
    /// историческая DOS-кодировка ZIP по спецификации APPNOTE).</param>
    /// <returns>Декодированное имя.</returns>
    public static string Decode(ReadOnlySpan<byte> rawBytes, Encoding? fallback = null)
    {
        // Спецификация PKZIP: без флага язык 11 (UTF-8) имя хранится в CP437;
        // на практике — локальная однобайтовая кодировка. Пробуем строго UTF-8.
        try { return StrictUtf8.GetString(rawBytes); }
        catch (DecoderFallbackException) { /* не UTF-8 — используем запасную */ }

        var encoding = fallback ?? Encoding.GetEncoding(866); // CP866
        return encoding.GetString(rawBytes);
    }

    /// <summary>Кодирование имени в UTF-8 (флаг 11 ставится самой библиотекой ZIP).</summary>
    public static byte[] EncodeUtf8(string name) => Encoding.UTF8.GetBytes(name);

    /// <summary>
    /// Пытается починить «кракозябры»: строку, которая на самом деле является
    /// текстом в CP1251/CP866, но была декодирована как Latin-1 (каждая байтовая
    /// запись U+0080..U+00FF). Для каждой кодировки-кандидата проверяем, что
    /// перекодированный текст состоит из печатных символов (кириллицы/ASCII).
    /// </summary>
    /// <param name="mojibake">Испорченное имя.</param>
    /// <returns>Исправленное имя или null, если починка не подходит.</returns>
    public static string? TryRepairMojibake(string mojibake)
    {
        if (string.IsNullOrEmpty(mojibake)) return null;

        // Быстрая эвристика: в строке должны быть символы U+0080..U+00FF
        // (результат чтения однобайтовых байтов как Latin-1)
        bool hasSuspicious = false;
        foreach (var ch in mojibake)
            if (ch >= 0x80 && ch <= 0xFF) { hasSuspicious = true; break; }
        if (!hasSuspicious) return null;

        string? best = null;
        foreach (var codepage in new[] { 1251, 866 })
        {
            Encoding encoding;
            try { encoding = Encoding.GetEncoding(codepage); }
            catch (ArgumentException) { continue; }

            // Latin-1 (ошибка чтения) → байты → кодировка (истинная)
            byte[] bytes = Encoding.Latin1.GetBytes(mojibake);
            string candidate;
            try { candidate = encoding.GetString(bytes); }
            catch (ArgumentException) { continue; }

            if (IsPlausibleText(candidate))
            {
                // Предпочитаем результат, дающий больше кириллицы
                if (best is null || CyrillicCount(candidate) > CyrillicCount(best))
                    best = candidate;
            }
        }

        return best;
    }

    /// <summary>Текст правдоподобен, если не содержит управляющих/заменающих символов.</summary>
    private static bool IsPlausibleText(string text)
    {
        foreach (var ch in text)
        {
            if (char.IsControl(ch) && ch is not ('\t' or '\n' or '\r')) return false;
            if (ch == '\uFFFD') return false;
        }
        return true;
    }

    private static int CyrillicCount(string text)
    {
        int count = 0;
        foreach (var ch in text)
            if (ch is >= '\u0400' and <= '\u04FF') count++;
        return count;
    }
}