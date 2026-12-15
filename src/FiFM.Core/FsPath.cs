namespace FiFM.Core;

/// <summary>
/// Тип пути файловой системы (VFS-04): обёртка над строкой пути с
/// безопасными операциями вместо ручного склеивания строк.
/// Правила проекта: пути не склеиваются строками — только через FsPath.
/// Структура неизменяема, сравнение — по нормализованному значению.
/// </summary>
public readonly struct FsPath : IEquatable<FsPath>, IComparable<FsPath>
{
    /// <summary>Исходная строка пути (как получен/передан).</summary>
    public string Value { get; }

    /// <summary>Создаёт путь из строки; пустая строка или null — пустой путь.</summary>
    public FsPath(string? path)
    {
        Value = path ?? string.Empty;
    }

    /// <summary>true — путь пуст (пустая строка или null).</summary>
    public bool IsEmpty => string.IsNullOrWhiteSpace(Value);

    /// <summary>true — путь относительный (не начинается с «/» и не «C:\»).</summary>
    public bool IsRelative
    {
        get
        {
            if (IsEmpty) return true;
            if (Value[0] is '/' or '\\') return false;
            // «C:\» / «C:/» — корень диска, не относительный
            return !(Value.Length >= 3 && Value[1] == ':' && Value[2] is '\\' or '/');
        }
    }

    /// <summary>Корневой каталог: «/» для POSIX, «C:\» для диска Windows.</summary>
    public static FsPath Root => new("/");

    /// <summary>Объединяет каталог и имя (один или несколько сегментов).</summary>
    public FsPath Combine(string segment)
    {
        ArgumentException.ThrowIfNullOrEmpty(segment);
        return CombineRaw(Value.TrimEnd('/', '\\'), segment.Replace('\\', '/'));
    }

    /// <summary>Объединяет два пути; абсолютный <paramref name="other"/> заменяет этот.</summary>
    public FsPath Combine(FsPath other)
    {
        if (other.IsRelative) return Combine(other.Value);
        return other; // абсолютный путь перекрывает базовый (семантика Path.Combine)
    }

    /// <summary>Родительский каталог; для корня — корень, для имени без сегментов — корень.</summary>
    public FsPath Parent
    {
        get
        {
            if (IsEmpty) return Root;
            var trimmed = Value.TrimEnd('/', '\\');
            if (trimmed.Length == 0) return Root;                 // «/»
            if (trimmed.Length == 3 && trimmed[1] == ':') return new FsPath(trimmed + "/"); // «C:»
            var idx = trimmed.LastIndexOf('/');
            // «/home» → «/», «/a/b» → «/a»
            return idx <= 0 ? Root : new FsPath(trimmed[..idx]);
        }
    }

    /// <summary>Имя файла/каталога (последний сегмент); для корня — корень.</summary>
    public string Name
    {
        get
        {
            if (IsEmpty) return string.Empty;
            var trimmed = Value.TrimEnd('/', '\\');
            if (trimmed.Length == 0) return "/";
            var idx = trimmed.LastIndexOf('/');
            return idx < 0 ? trimmed : trimmed[(idx + 1)..];
        }
    }

    /// <summary>Расширение файла вместе с точкой («.txt»); без точки — пустая строка.</summary>
    public string Extension
    {
        get
        {
            var name = Name;
            var idx = name.LastIndexOf('.');
            return idx > 0 ? name[idx..] : string.Empty;
        }
    }

    /// <summary>true — путь начинается с «/» (POSIX) или «C:\»/«C:/» (диск Windows).</summary>
    public bool IsAbsolute =>
        !IsEmpty && (Value[0] is '/' or '\\' ||
                     (Value.Length >= 3 && Value[1] == ':' && Value[2] is '\\' or '/'));

    /// <summary>Нормализация: схлопывает «..»/«.» и множественные слэши (лексическая, без ФС).</summary>
    public FsPath Normalize()
    {
        if (IsEmpty) return this;
        var absolute = IsAbsolute;
        var segments = Value.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .ToList();
        var stack = new List<string>(segments.Count);
        // Диск Windows: префикс «C:/», сегмент «C:» в стек не попадает
        var driveRoot = absolute && Value.Length >= 3 && Value[1] == ':' && Value[2] is '\\' or '/';
        var prefix = driveRoot ? Value[..3].Replace('\\', '/') : (absolute ? "/" : string.Empty);
        var start = driveRoot ? 1 : 0; // пропускаем сегмент диска
        for (var i = start; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg == ".") continue;
            if (seg == "..")
            {
                if (stack.Count > 0 && stack[^1] != "..")
                {
                    stack.RemoveAt(stack.Count - 1);
                }
                else if (!absolute)
                {
                    stack.Add(".."); // относительный путь: «..» сохраняется
                }
                // абсолютный: «..» выше корня игнорируется (защита от zip-slip)
                continue;
            }
            stack.Add(seg);
        }
        var joined = string.Join("/", stack);
        return new FsPath(prefix + joined);
    }

    /// <summary>Строковое представление пути.</summary>
    public override string ToString() => Value;

    /// <summary>Сравнение по строковому значению (учитывает регистр — как в TC).</summary>
    public bool Equals(FsPath other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is FsPath other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => Value.GetHashCode(StringComparison.Ordinal);

    /// <summary>Порядковое сравнение путей по алфавиту (Ordinal).</summary>
    public int CompareTo(FsPath other) => string.CompareOrdinal(Value, other.Value);

    /// <summary>Оператор неявного приведения к строке (удобство UI-слоя).</summary>
    public static implicit operator string(FsPath path) => path.Value;

    /// <summary>Проверяет, что <paramref name="candidate"/> находится внутри <paramref name="dir"/>
    /// (или совпадает с ним). Лексическая проверка без обращения к ФС.</summary>
    public static bool IsUnder(FsPath candidate, FsPath dir)
    {
        var c = candidate.Normalize();
        var d = dir.Normalize();
        if (d.Value == "/") return true; // корень содержит всё
        return c.Equals(d) || c.Value.StartsWith(d.Value + "/", StringComparison.Ordinal);
    }

    /// <summary>Склеивание сегментов с унификацией слэшей.</summary>
    private static FsPath CombineRaw(string left, string segment)
    {
        if (left.Length == 0) return new FsPath("/" + segment);
        return new FsPath(left + "/" + segment);
    }
}