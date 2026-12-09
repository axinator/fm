using System.Text;

namespace FiFM.Core;

/// <summary>Вид перевода строки в тексте.</summary>
public enum EolKind
{
    /// <summary>Нет переводов строк.</summary>
    None,

    /// <summary>CRLF (\r\n) — стиль Windows.</summary>
    Crlf,

    /// <summary>LF (\n) — стиль Unix.</summary>
    Lf,

    /// <summary>CR (\r) — старый стиль Mac.</summary>
    Cr,

    /// <summary>Смешанные переводы строк.</summary>
    Mixed,
}

/// <summary>
/// VIEW-03 (этап 23): детекция и преобразование переводов строк.
/// Редактор сохраняет исходный EOL файла; конвертация нормализует
/// все варианты переводов (CRLF/CR/LF) к целевому.
/// </summary>
public static class EolDetector
{
    /// <summary>
    /// Определяет вид переводов строк: если присутствует более одного вида
    /// (или смешаны CRLF и одиночные LF/CR) — <see cref="EolKind.Mixed"/>.
    /// </summary>
    public static EolKind Detect(string text)
    {
        var hasCrlf = false;
        var hasLf = false;
        var hasCr = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\r' && text[i] != '\n') continue;
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    hasCrlf = true;
                    i++; // пропускаем LF пары
                }
                else
                {
                    hasCr = true;
                }
            }
            else
            {
                // LF: пара CRLF уже обработана выше; одиночный LF
                hasLf = true;
            }
        }

        var kinds = (hasCrlf ? 1 : 0) + (hasLf ? 1 : 0) + (hasCr ? 1 : 0);
        if (kinds == 0) return EolKind.None;
        if (kinds > 1) return EolKind.Mixed;
        if (hasCrlf) return EolKind.Crlf;
        if (hasLf) return EolKind.Lf;
        return EolKind.Cr;
    }

    /// <summary>
    /// Преобразует все переводы строк текста к целевому виду
    /// (CRLF/CR/LF нормализуются, затем расставляются целевые).
    /// </summary>
    public static string Convert(string text, EolKind target)
    {
        // Нормализация к LF: CRLF -> LF, одиночный CR -> LF
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return target switch
        {
            EolKind.Crlf => normalized.Replace("\n", "\r\n"),
            EolKind.Cr => normalized.Replace("\n", "\r"),
            _ => normalized, // Lf и None — LF
        };
    }

    /// <summary>Человекочитаемое описание вида EOL для строки состояния.</summary>
    public static string Describe(EolKind kind) => kind switch
    {
        EolKind.Crlf => "CRLF (Windows)",
        EolKind.Lf => "LF (Unix)",
        EolKind.Cr => "CR (Mac)",
        EolKind.Mixed => "смешанные",
        _ => "нет",
    };
}