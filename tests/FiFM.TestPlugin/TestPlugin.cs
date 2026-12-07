using System;
using System.Collections.Generic;
using FiFM.Core;
using FiFM.Core.Plugins;

namespace FiFM.TestPlugin;

/// <summary>
/// Плагин-заглушка для тестов загрузчика плагинов (этап 16):
/// реализует три плагиновых интерфейса, чтобы проверить
/// сканирование AssemblyLoadContext и создание экземпляров.
/// </summary>
public sealed class TestContentPlugin : IContentPlugin
{
    /// <inheritdoc/>
    public string Name => "TestContent";

    /// <inheritdoc/>
    public string Version => "1.0.0";

    /// <inheritdoc/>
    public string Description => "Тестовый плагин контента для тестов загрузчика";

    /// <inheritdoc/>
    public string ColumnName => "Тест-колонка";

    /// <inheritdoc/>
    public string GetValue(FileEntry entry) => "тест:" + entry.Name;
}

/// <summary>Плагин просмотра-заглушка (проверка CanShow/Show).</summary>
public sealed class TestListerPlugin : IListerPlugin
{
    /// <inheritdoc/>
    public string Name => "TestLister";

    /// <inheritdoc/>
    public string Version => "1.0.0";

    /// <inheritdoc/>
    public string Description => "Тестовый плагин просмотра";

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions => ["*.tlog"];

    /// <inheritdoc/>
    public bool CanShow(string path) => path.EndsWith(".tlog", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public string Show(string path, long maxBytes) => $"lister:{System.IO.Path.GetFileName(path)}";
}

/// <summary>Класс без плагиновых интерфейсов — не должен находиться загрузчиком.</summary>
public sealed class NotAPlugin
{
    /// <summary>Просто свойство.</summary>
    public string Value => "x";
}