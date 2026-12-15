using System.Text;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// QA-03 (этап 27): фаззинг парсеров. Детерминированные псевдослучайные входные
/// данные (xorshift64 с фиксированным зерном) подаются в основные парсеры:
/// пути (FsPath, PathValidator), CLI (CliOptions), переводы строк (EolDetector),
/// план переименования (MultiRenamePlanner) и JSON-профили (Search/SyncProfileStore).
/// Парсеры не должны бросать неожиданные исключений и обязаны сохранять инварианты.
/// Зерно фиксировано — результаты воспроизводимы между прогонами.
/// </summary>
public class ParserFuzzTests
{
    private const int Iterations = 2000;

    /// <summary>Детерминированный генератор псевдослучайных чисел (xorshift64).</summary>
    private sealed class Rng
    {
        private ulong _state;

        public Rng(ulong seed)
        {
            _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
        }

        public ulong Next()
        {
            _state ^= _state << 13;
            _state ^= _state >> 7;
            _state ^= _state << 17;
            return _state;
        }

        public int NextInt(int maxExclusive) =>
            maxExclusive <= 0 ? 0 : (int)(Next() % (ulong)maxExclusive);
    }

    /// <summary>«Вредный» алфавит: управляющие символы, пути, Unicode, зарезервированные имена.</summary>
    private static readonly string Alphabet = BuildAlphabet();

    private static string BuildAlphabet()
    {
        var sb = new StringBuilder();
        for (var c = ' '; c <= '~'; c++) sb.Append(c);               // печатаемый ASCII
        sb.Append('\0').Append('\t').Append('\r').Append('\n');      // управляющие символы
        sb.Append("<>:\"|?*./\\");                                   // символы путей и NTFS
        for (var c = 'а'; c <= 'я'; c++) sb.Append(c);               // кириллица
        sb.Append('\u202E').Append('\u200B').Append('\uFEFF');       // bidi/zero-width/BOM
        sb.Append("中文🙂");                                         // CJK и эмодзи
        return sb.ToString();
    }

    /// <summary>«Ядовитые» токены: сегменты пути, флаги CLI, токены шаблона, невидимые символы.</summary>
    private static readonly string[] PoisonTokens =
    [
        "", ".", "..", "/", "\\", ":", "::", "CON", "NUL", "COM1", "LPT9",
        "C:\\", "\r\n", "\r", "\n", "--", "-", "--help", "--version", "--portable",
        "\u202E", "\u200B", "[N]", "[name]", "{n}", "{name}", "{ext}", "{", "}", "[", "]",
    ];

    /// <summary>Генерирует «вредную» строку: случайная длина + ядовитые вставки + редкая длинная вставка.</summary>
    private static string Nasty(Rng rng, int maxLen = 40)
    {
        var len = rng.NextInt(maxLen + 1);
        var sb = new StringBuilder(len);
        for (var i = 0; i < len; i++) sb.Append(Alphabet[rng.NextInt(Alphabet.Length)]);
        if (rng.NextInt(100) < 40) sb.Append(PoisonTokens[rng.NextInt(PoisonTokens.Length)]);
        if (rng.NextInt(100) < 10) sb.Append(new string(Alphabet[rng.NextInt(Alphabet.Length)], 500));
        return sb.ToString();
    }

    [Fact]
    public void Fuzz_PathValidator_Name_NeverThrows()
    {
        var rng = new Rng(1);
        for (var i = 0; i < Iterations; i++)
        {
            var name = Nasty(rng);
            var posix = rng.NextInt(2) == 0;
            var result = PathValidator.ValidateName(name, posix);
            // Инвариант: ошибка есть тогда и только тогда, когда имя невалидно
            Assert.Equal(result.Error is null, result.IsValid);
        }

        // Целевые случаи: зарезервированные имена, пробел/точка на конце, null/пустота
        Assert.False(PathValidator.ValidateName("CON").IsValid);
        Assert.False(PathValidator.ValidateName("nul.txt").IsValid);
        Assert.False(PathValidator.ValidateName("a.").IsValid);
        Assert.False(PathValidator.ValidateName("a ").IsValid);
        foreach (var s in new string?[] { null, "", " ", "\0" })
        {
            var r = PathValidator.ValidateName(s);
            Assert.False(r.IsValid);
            Assert.NotNull(r.Error);
        }
    }

    [Fact]
    public void Fuzz_PathValidator_Path_NeverThrows()
    {
        var rng = new Rng(2);
        for (var i = 0; i < Iterations; i++)
        {
            var path = Nasty(rng);
            var posix = rng.NextInt(2) == 0;
            var result = PathValidator.ValidatePath(path, posix);
            Assert.Equal(result.Error is null, result.IsValid);
        }

        // Целевые случаи: zip-slip («..»), управляющие символы, диск Windows
        Assert.False(PathValidator.ValidatePath("/a/../../etc/passwd").IsValid);
        Assert.False(PathValidator.ValidatePath("C:\\a\\..\\" ).IsValid);
        Assert.False(PathValidator.ValidatePath("a\0b").IsValid);
        Assert.True(PathValidator.ValidatePath("C:/Users/admin").IsValid);
        Assert.True(PathValidator.ValidatePath("/home/user/файл.txt").IsValid);
    }

    [Fact]
    public void Fuzz_FsPath_Members_NeverThrows()
    {
        var rng = new Rng(3);
        for (var i = 0; i < Iterations; i++)
        {
            var raw = rng.NextInt(20) == 0 ? null : Nasty(rng);
            var path = new FsPath(raw);
            Assert.NotNull(path.Value);
            Assert.Equal(string.IsNullOrWhiteSpace(raw), path.IsEmpty);

            // Члены не должны бросать на произвольном входе
            _ = path.IsAbsolute;
            _ = path.IsRelative;
            _ = path.Parent;
            _ = path.Name;
            _ = path.Extension;

            // Combine с непустым сегментом
            var segment = Nasty(rng);
            if (segment.Length > 0) _ = path.Combine(segment);

            // Normalize идемпотентна: повторная нормализация не меняет результат
            var once = path.Normalize();
            var twice = once.Normalize();
            Assert.Equal(once.Value, twice.Value);
        }

        // Целевые случаи
        Assert.Equal("/", new FsPath("/").Normalize().Value);
        Assert.Equal("C:/", new FsPath("C:\\").Normalize().Value);
        Assert.Equal("/", new FsPath("/a/..").Normalize().Value);
        Assert.Equal("file.txt", new FsPath("/dir/file.txt").Name);
        Assert.Equal(".txt", new FsPath("/dir/file.txt").Extension);
    }

    [Fact]
    public void Fuzz_CliOptions_Parse_NeverThrows()
    {
        var rng = new Rng(4);
        for (var i = 0; i < Iterations; i++)
        {
            var count = rng.NextInt(9);
            var args = new string[count];
            for (var j = 0; j < count; j++) args[j] = Nasty(rng, 20);
            var options = CliOptions.Parse(args);
            Assert.NotNull(options.Paths);
            Assert.NotNull(options.Errors);
            // Инвариант: каждая ошибка — аргумент с «-префиксом»
            foreach (var error in options.Errors)
                Assert.StartsWith("-", error, StringComparison.Ordinal);
        }

        // Целевые случаи
        var help = CliOptions.Parse(["--help"]);
        Assert.True(help.Help);
        Assert.Empty(help.Paths);
        var version = CliOptions.Parse(["--version", "--portable"]);
        Assert.True(version.Version);
        Assert.True(version.Portable);
        var unknown = CliOptions.Parse(["-x", "path"]);
        Assert.Single(unknown.Errors);
        Assert.Single(unknown.Paths);
    }

    [Fact]
    public void Fuzz_EolDetector_RoundTrip_PreservesTarget()
    {
        var rng = new Rng(5);
        var targets = new[] { EolKind.Crlf, EolKind.Lf, EolKind.Cr };
        for (var i = 0; i < Iterations; i++)
        {
            var text = Nasty(rng, 60);
            var kind = EolDetector.Detect(text);
            Assert.True(Enum.IsDefined(kind));

            foreach (var target in targets)
            {
                var converted = EolDetector.Convert(text, target);
                Assert.NotNull(converted);
                // Если в исходном тексте был хотя бы один перевод строки,
                // после конвертации он должен определяться как целевой
                if (text.Contains('\r') || text.Contains('\n'))
                    Assert.Equal(target, EolDetector.Detect(converted));
            }
        }

        // Целевые случаи
        Assert.Equal(EolKind.Crlf, EolDetector.Detect("a\r\nb"));
        Assert.Equal(EolKind.Lf, EolDetector.Detect("a\nb"));
        Assert.Equal(EolKind.Cr, EolDetector.Detect("a\rb"));
        Assert.Equal(EolKind.Mixed, EolDetector.Detect("a\r\nb\nc"));
        Assert.Equal("a\r\nb", EolDetector.Convert("a\nb", EolKind.Crlf));
        Assert.Equal("a\rb", EolDetector.Convert("a\r\nb", EolKind.Cr));
    }

    [Fact]
    public void Fuzz_MultiRenamePlanner_NeverThrows()
    {
        var rng = new Rng(6);
        var templates = new[] { "", "{n}", "{name}", "{n}_{name}.{ext}", "{ext}", "{n}.{n}", "[N].[ext]" };
        for (var i = 0; i < Iterations; i++)
        {
            var count = rng.NextInt(5);
            var files = new List<FileEntry>(count);
            for (var j = 0; j < count; j++)
            {
                var name = Nasty(rng, 20);
                files.Add(new FileEntry { FullPath = "/f/" + name, Name = name });
            }

            var template = rng.NextInt(2) == 0 ? Nasty(rng, 20) : templates[rng.NextInt(templates.Length)];
            var result = MultiRenamePlanner.Build(files, template);
            Assert.NotNull(result);
            Assert.NotNull(result.Plan);
            Assert.NotNull(result.Errors);
            foreach (var item in result.Plan)
            {
                Assert.NotNull(item.OldPath);
                Assert.NotNull(item.NewName);
            }
        }

        // Целевой случай: обычный шаблон с нумерацией (токены — в фигурных скобках)
        var files2 = new[]
        {
            new FileEntry { FullPath = "/f/a.txt", Name = "a.txt" },
            new FileEntry { FullPath = "/f/b.txt", Name = "b.txt" },
        };
        var plan = MultiRenamePlanner.Build(files2, "{n}.{ext}");
        Assert.Empty(plan.Errors);
        Assert.Equal(2, plan.Plan.Count);
        Assert.Equal("1.txt", plan.Plan[0].NewName);
    }

    [Fact]
    public void Fuzz_ProfileStores_GarbageJson_NeverThrows()
    {
        var rng = new Rng(7);
        var searchStore = new SearchProfileStore();
        var syncStore = new SyncProfileStore();
        var hotlist = new HotlistService();
        for (var i = 0; i < Iterations; i++)
        {
            var garbage = rng.NextInt(4) switch
            {
                0 => Nasty(rng, 80),
                1 => new string('[', rng.NextInt(200)),            // глубокая вложенность
                2 => Nasty(rng, 10) + Nasty(rng, 10),              // обрывки JSON
                _ => TruncateValidJson(rng),                       // обрезанный валидный JSON
            };

            searchStore.LoadFromJson(garbage);
            syncStore.LoadFromJson(garbage);
            hotlist.Load(garbage);
            Assert.NotNull(searchStore.Profiles);
            Assert.NotNull(syncStore.Profiles);
            Assert.NotNull(hotlist.Entries);

            // Сохранение после загрузки мусора должно давать валидный JSON,
            // который читается обратно с тем же количеством профилей
            var saved = searchStore.SaveToJson();
            var restored = new SearchProfileStore();
            restored.LoadFromJson(saved);
            Assert.Equal(searchStore.Profiles.Count, restored.Profiles.Count);
        }

        // Целевые случаи: null/пустота и валидный JSON
        searchStore.LoadFromJson(null!);
        Assert.Empty(searchStore.Profiles);
        searchStore.LoadFromJson("[]");
        Assert.Empty(searchStore.Profiles);
        searchStore.LoadFromJson("[{\"Name\":\"p\",\"Root\":\"/r\"}]");
        Assert.Single(searchStore.Profiles);
    }

    /// <summary>Обрезает валидный JSON-массив профилей на случайной позиции.</summary>
    private static string TruncateValidJson(Rng rng)
    {
        var full = "[{\"Name\":\"p1\",\"Root\":\"/root1\"},{\"Name\":\"p2\",\"Root\":\"/root2\"}]";
        return full[..rng.NextInt(full.Length + 1)];
    }
}