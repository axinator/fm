using FiFM.Core;

/// <summary>Запись внешнего инструмента (CMD-07): подпись и командный шаблон.</summary>
public sealed class ExternalToolEntry
{
    /// <summary>Подпись в меню «Открыть с помощью».</summary>
    public string Name { get; set; } = "";

    /// <summary>Шаблон запуска с плейсхолдерами %p, %f, %n, %e (CMD-06).</summary>
    public string Template { get; set; } = "";

    /// <summary>Независимая копия записи.</summary>
    public ExternalToolEntry Clone() => new() { Name = Name, Template = Template };
}

/// <summary>
/// Реестр внешних инструментов (CMD-07): список программ, запускаемых
/// поверх выделенного файла/каталога («Открыть с помощью»). Шаблон раскрывается
/// <see cref="CommandPlaceholders"/> и исполняется через <see cref="IProcessStarter"/>.
/// </summary>
public sealed class ExternalToolsService
{
    /// <summary>Максимальное число инструментов.</summary>
    public const int MaxTools = 30;

    private readonly List<ExternalToolEntry> _tools = [];
    private readonly IProcessStarter _starter;

    /// <summary>Создаёт реестр; начальные записи копируются.</summary>
    public ExternalToolsService(IProcessStarter starter, IEnumerable<ExternalToolEntry>? initial = null)
    {
        ArgumentNullException.ThrowIfNull(starter);
        _starter = starter;
        if (initial is not null) _tools.AddRange(initial.Select(t => t.Clone()));
    }

    /// <summary>Список инструментов.</summary>
    public IReadOnlyList<ExternalToolEntry> Tools => _tools;

    /// <summary>Число инструментов.</summary>
    public int Count => _tools.Count;

    /// <summary>Добавляет инструмент; бросает при пустых полях или переполнении.</summary>
    public void Add(string name, string template)
    {
        Validate(name, template);
        if (_tools.Count >= MaxTools)
            throw new InvalidOperationException($"Список инструментов заполнен (максимум {MaxTools}).");
        _tools.Add(new ExternalToolEntry { Name = name, Template = template });
    }

    /// <summary>Изменяет инструмент.</summary>
    public void Update(int index, string name, string template)
    {
        Validate(name, template);
        _tools[CheckIndex(index)] = new ExternalToolEntry { Name = name, Template = template };
    }

    /// <summary>Удаляет инструмент.</summary>
    public void RemoveAt(int index) => _tools.RemoveAt(CheckIndex(index));

    /// <summary>Перемещает инструмент на <paramref name="shift"/> позиций (с упором).</summary>
    public void Move(int index, int shift)
    {
        var i = CheckIndex(index);
        var target = Math.Clamp(i + shift, 0, _tools.Count - 1);
        if (target == i) return;
        (_tools[target], _tools[i]) = (_tools[i], _tools[target]);
    }

    /// <summary>
    /// Запускает инструмент номер <paramref name="index"/> для каталога
    /// <paramref name="directory"/> и выделенного файла <paramref name="selectedFile"/>.
    /// </summary>
    public void Launch(int index, string directory, string? selectedFile)
    {
        var tool = _tools[CheckIndex(index)];
        var line = CommandPlaceholders.Expand(tool.Template, directory, selectedFile);
        var tokens = CommandShell.Tokenize(line);
        if (tokens.Count == 0)
            throw new InvalidOperationException($"Инструмент «{tool.Name}» не содержит команды.");

        var fileName = tokens[0];
        var arguments = tokens.Count > 1 ? string.Join(' ', tokens.Skip(1).ToArray()) : null;
        _starter.Start(fileName, arguments, directory);
    }

    private static void Validate(string name, string template)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Подпись инструмента не может быть пустой.", nameof(name));
        if (string.IsNullOrWhiteSpace(template)) throw new ArgumentException("Шаблон команды не может быть пустым.", nameof(template));
    }

    private int CheckIndex(int index)
        => index >= 0 && index < _tools.Count
            ? index
            : throw new ArgumentOutOfRangeException(nameof(index), "Индекс инструмента вне диапазона.");
}