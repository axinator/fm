namespace FiFM.Core;

/// <summary>Тип токена подсветки синтаксиса (VIEW-01).</summary>
public enum TokenType
{
    /// <summary>Ключевое слово языка.</summary>
    Keyword,

    /// <summary>Строковый литерал.</summary>
    String,

    /// <summary>Комментарий.</summary>
    Comment,

    /// <summary>Числовой литерал.</summary>
    Number,

    /// <summary>Прочий текст (идентификаторы, пробелы, пунктуация).</summary>
    Text,
}

/// <summary>
/// Токен исходного текста: тип, смещение и длина.
/// </summary>
/// <param name="Type">Тип токена.</param>
/// <param name="Start">Смещение начала в исходном тексте.</param>
/// <param name="Length">Длина токена в символах.</param>
public sealed record SyntaxToken(TokenType Type, int Start, int Length);

/// <summary>
/// Лёгкая подсветка синтаксиса (VIEW-01): токенизация «С-подобных» языков
/// (C#, Java, JS, PHP) и языков с «#»-комментариями (Python, Bash) на
/// ключевые слова, строковые литералы, комментарии и числа. Без внешних
/// зависимостей; для просмотра, не для компиляции.
/// </summary>
public static class SyntaxHighlighter
{
    /// <summary>Ключевые слова «С-подобных» языков (общий набор).</summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "abstract", "and", "as", "async", "base", "bool", "break", "byte", "case",
        "catch", "char", "class", "const", "continue", "decimal", "default",
        "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
        "false", "finally", "fixed", "float", "for", "foreach", "get", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "or", "out",
        "override", "params", "private", "protected", "public", "readonly",
        "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
        "static", "string", "struct", "switch", "this", "throw", "true", "try",
        "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using",
        "var", "virtual", "void", "volatile", "while", "elif", "def", "echo",
        "esac", "export", "fi", "function", "then", "done",
    };

    /// <summary>
    /// Разбивает текст на токены; покрывается весь текст подряд (пробелы и
    /// пунктуация попадают в <see cref="TokenType.Text"/>). Пустой текст —
    /// пустой список.
    /// </summary>
    public static IReadOnlyList<SyntaxToken> Tokenize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var tokens = new List<SyntaxToken>();
        if (text.Length == 0) return tokens;

        var i = 0;
        var textStart = 0;

        // Возвращает накопленный «обычный» текст одним токеном (если непустой)
        void FlushText()
        {
            if (i > textStart)
                tokens.Add(new SyntaxToken(TokenType.Text, textStart, i - textStart));
        }

        while (i < text.Length)
        {
            var c = text[i];

            // Комментарий «//…» до конца строки
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                FlushText();
                var start = i;
                while (i < text.Length && text[i] != '\n') i++;
                tokens.Add(new SyntaxToken(TokenType.Comment, start, i - start));
                textStart = i;
                continue;
            }

            // Комментарий «#…» до конца строки (Python/Bash)
            if (c == '#')
            {
                FlushText();
                var start = i;
                while (i < text.Length && text[i] != '\n') i++;
                tokens.Add(new SyntaxToken(TokenType.Comment, start, i - start));
                textStart = i;
                continue;
            }

            // Строковый литерал в кавычках (с поддержкой экранирования)
            if (c == '"' || c == '\'')
            {
                FlushText();
                var start = i;
                var quote = c;
                i++;
                while (i < text.Length)
                {
                    if (text[i] == '\\' && i + 1 < text.Length) { i += 2; continue; }
                    if (text[i] == '\n') break; // незакрытая строка — обрываем
                    i++;
                    if (text[i - 1] == quote) break;
                }
                tokens.Add(new SyntaxToken(TokenType.String, start, i - start));
                textStart = i;
                continue;
            }

            // Числовой литерал: цифры, точка, exponent, префиксы 0x
            if (char.IsDigit(c) ||
                (c == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
            {
                FlushText();
                var start = i;
                if (c == '0' && i + 1 < text.Length && (text[i + 1] == 'x' || text[i + 1] == 'X'))
                {
                    i += 2;
                    while (i < text.Length && Uri.IsHexDigit(text[i])) i++;
                }
                else
                {
                    while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.')) i++;
                    if (i < text.Length && (text[i] == 'e' || text[i] == 'E'))
                    {
                        i++;
                        if (i < text.Length && (text[i] == '+' || text[i] == '-')) i++;
                        while (i < text.Length && char.IsDigit(text[i])) i++;
                    }
                }
                tokens.Add(new SyntaxToken(TokenType.Number, start, i - start));
                textStart = i;
                continue;
            }

            // Идентификатор: буквы, цифры, «_»; ключевое слово или текст
            if (char.IsLetter(c) || c == '_' || c == '@')
            {
                FlushText();
                var start = i;
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                var word = text[start..i];
                var type = Keywords.Contains(word) ? TokenType.Keyword : TokenType.Text;
                tokens.Add(new SyntaxToken(type, start, i - start));
                textStart = i;
                continue;
            }

            i++; // прочий символ — часть «текста»
        }

        FlushText();
        return tokens;
    }
}