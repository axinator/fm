using System.Text.Json;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты сервиса горячего списка: добавление, удаление, перемещение,
/// сериализация/десериализация, защита от повреждённого JSON.
/// </summary>
public class HotlistTests
{
    /// <summary>Добавление записей и запрет дубликатов.</summary>
    [Fact]
    public void Add_AddsAndRejectsDuplicates()
    {
        var service = new HotlistService();
        Assert.True(service.Add("/tmp/a"));
        Assert.False(service.Add("/tmp/a")); // дубликат
        Assert.True(service.Add("/tmp/b", "Буква Б"));
        Assert.Equal(2, service.Entries.Count);
        Assert.Equal("Буква Б", service.Entries[1].Name);
        Assert.Equal("a", service.Entries[0].Name); // имя по умолчанию — имя каталога
    }

    /// <summary>Пустой путь не добавляется.</summary>
    [Fact]
    public void Add_EmptyPath_Rejected()
    {
        var service = new HotlistService();
        Assert.False(service.Add(""));
        Assert.False(service.Add("   "));
        Assert.Empty(service.Entries);
    }

    /// <summary>Удаление пересчитывает порядок.</summary>
    [Fact]
    public void Remove_Renumbers()
    {
        var service = new HotlistService();
        service.Add("/a"); service.Add("/b"); service.Add("/c");
        Assert.True(service.Remove("/b"));
        Assert.False(service.Remove("/b")); // уже удалён
        Assert.Equal(["/a", "/c"], service.Entries.Select(e => e.Path));
        Assert.Equal([0, 1], service.Entries.Select(e => e.Order));
    }

    /// <summary>Перемещение записи меняет порядок.</summary>
    [Fact]
    public void Move_Reorders()
    {
        var service = new HotlistService();
        service.Add("/a"); service.Add("/b"); service.Add("/c");
        service.Move(2, 0);
        Assert.Equal(["/c", "/a", "/b"], service.Entries.Select(e => e.Path));
        service.Move(0, 5); // вне диапазона — без изменений
        Assert.Equal(["/c", "/a", "/b"], service.Entries.Select(e => e.Path));
    }

    /// <summary>Сериализация и восстановление из JSON.</summary>
    [Fact]
    public void SaveLoad_Roundtrip()
    {
        var service = new HotlistService();
        service.Add("/tmp/x", "Икс");
        service.Add("/tmp/y");
        var json = service.Save();

        var restored = new HotlistService();
        restored.Load(json);
        Assert.Equal(2, restored.Entries.Count);
        Assert.Equal("/tmp/x", restored.Entries[0].Path);
        Assert.Equal("Икс", restored.Entries[0].Name);
    }

    /// <summary>Повреждённый JSON — пустой список без исключения.</summary>
    [Fact]
    public void Load_CorruptedJson_EmptyList()
    {
        var service = new HotlistService();
        service.Load("не json {{{");
        Assert.Empty(service.Entries);
        service.Load(string.Empty);
        Assert.Empty(service.Entries);
    }

    /// <summary>Clear очищает список.</summary>
    [Fact]
    public void Clear_Works()
    {
        var service = new HotlistService();
        service.Add("/a");
        service.Clear();
        Assert.Empty(service.Entries);
    }
}