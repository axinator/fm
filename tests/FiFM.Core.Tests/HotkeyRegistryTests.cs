using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты реестра горячих клавиш (UI-03, этап 25): каталог по умолчанию,
/// переопределения, валидация жестов, конфликты, пресеты, экспорт/импорт.
/// </summary>
public class HotkeyRegistryTests
{
    // ===== Каталог по умолчанию =====

    [Fact]
    public void Defaults_NotEmpty() => Assert.NotEmpty(HotkeyRegistry.Defaults);

    [Fact]
    public void Defaults_CommandIds_Unique()
    {
        var duplicates = HotkeyRegistry.Defaults
            .GroupBy(d => d.CommandId, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);
        Assert.Empty(duplicates);
    }

    [Fact]
    public void Defaults_Gestures_Valid() =>
        Assert.All(HotkeyRegistry.Defaults, d => Assert.True(HotkeyRegistry.IsValidGesture(d.Gesture), d.Gesture));

    [Fact]
    public void Defaults_KnownCommands_HaveGestures()
    {
        Assert.Equal("F2", HotkeyRegistry.Defaults.First(d => d.CommandId == "RenameCommand").Gesture);
        Assert.Equal("Ctrl+Shift+K", HotkeyRegistry.Defaults.First(d => d.CommandId == "HotkeysCommand").Gesture);
    }

    // ===== GetGesture / переопределения =====

    [Fact]
    public void GetGesture_DefaultValue_WithoutOverrides()
    {
        var reg = new HotkeyRegistry();
        Assert.Equal("F2", reg.GetGesture("RenameCommand"));
        Assert.Equal(0, reg.OverrideCount);
        Assert.False(reg.IsOverridden("RenameCommand"));
    }

    [Fact]
    public void SetGesture_Valid_OverridesDefault()
    {
        var reg = new HotkeyRegistry();
        Assert.True(reg.SetGesture("RenameCommand", "Ctrl+Shift+F2"));
        Assert.Equal("Ctrl+Shift+F2", reg.GetGesture("RenameCommand"));
        Assert.True(reg.IsOverridden("RenameCommand"));
        Assert.Equal(1, reg.OverrideCount);
    }

    [Fact]
    public void SetGesture_Invalid_ReturnsFalse()
    {
        var reg = new HotkeyRegistry();
        Assert.False(reg.SetGesture("RenameCommand", "Ctrl+"));
        Assert.False(reg.SetGesture("RenameCommand", "Foo+Bar")); // не-модификатор
        Assert.False(reg.SetGesture("RenameCommand", "Ctrl+Ctrl+A")); // повтор модификатора
        Assert.False(reg.IsOverridden("RenameCommand"));
    }

    [Fact]
    public void SetGesture_Empty_RemovesOverride()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("RenameCommand", "F5");
        Assert.True(reg.SetGesture("RenameCommand", "")); // снятие переопределения
        Assert.False(reg.IsOverridden("RenameCommand"));
        Assert.Equal("F2", reg.GetGesture("RenameCommand"));
    }

    [Fact]
    public void Reset_RemovesSingleOverride()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("CopyCommand", "Ctrl+Shift+C");
        reg.Reset("CopyCommand");
        Assert.False(reg.IsOverridden("CopyCommand"));
        Assert.Equal(0, reg.OverrideCount);
    }

    [Fact]
    public void ResetAll_ClearsAllOverrides()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("CopyCommand", "Ctrl+Shift+C");
        reg.SetGesture("PasteCommand", "Ctrl+Shift+V");
        reg.ResetAll();
        Assert.Equal(0, reg.OverrideCount);
        Assert.Equal("Ctrl+C", reg.GetGesture("CopyToClipboardCommand"));
    }

    [Fact]
    public void Current_ReflectsOverrides()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("RenameCommand", "F13");
        var current = reg.Current;
        var rename = current.First(b => b.CommandId == "RenameCommand");
        Assert.Equal("F13", rename.Gesture);
        Assert.Equal("Переименовать", rename.Title);
    }

    // ===== Валидация жестов =====

    [Theory]
    [InlineData("F2", true)]
    [InlineData("Ctrl+Shift+E", true)]
    [InlineData("Win+A", true)]
    [InlineData("Alt+Enter", true)]
    [InlineData("Ctrl", true)] // одиночный ключ без модификаторов — допустим
    [InlineData("Ctrl+", false)] // ключ отсутствует
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    [InlineData("Ctrl+Ctrl+A", false)] // повтор модификатора
    [InlineData("Shift+Ctrl+A", true)] // порядок модификаторов свободный
    [InlineData("Meta+A", false)] // неизвестный модификатор
    public void IsValidGesture_Cases(string? gesture, bool expected) =>
        Assert.Equal(expected, HotkeyRegistry.IsValidGesture(gesture));

    // ===== Конфликты =====

    [Fact]
    public void FindConflicts_Defaults_Empty() => Assert.Empty(new HotkeyRegistry().FindConflicts());

    [Fact]
    public void FindConflicts_DetectsCollisionWithDefault()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("RenameCommand", "Ctrl+C"); // занял жест копирования в буфер
        var conflicts = reg.FindConflicts();
        Assert.Contains("Ctrl+C", conflicts);
    }

    [Fact]
    public void FindConflicts_NoFalsePositive_AfterReset()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("RenameCommand", "Ctrl+C");
        reg.Reset("RenameCommand");
        Assert.Empty(reg.FindConflicts());
    }

    // ===== Пресеты =====

    [Fact]
    public void SavePreset_StoresCurrentOverrides()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("RenameCommand", "F13");
        reg.SavePreset("Мой режим");
        Assert.Contains("Мой режим", reg.PresetNames);
    }

    [Fact]
    public void ApplyPreset_ReplacesCurrentOverrides()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("RenameCommand", "F13");
        reg.SavePreset("P");
        reg.ResetAll();
        reg.SetGesture("DeleteCommand", "F9");
        Assert.True(reg.ApplyPreset("P"));
        Assert.Equal("F13", reg.GetGesture("RenameCommand"));
        Assert.Equal("F8", reg.GetGesture("DeleteCommand"));
    }

    [Fact]
    public void ApplyPreset_Unknown_ReturnsFalse() =>
        Assert.False(new HotkeyRegistry().ApplyPreset("нет такого"));

    [Fact]
    public void DeletePreset_Removes()
    {
        var reg = new HotkeyRegistry();
        reg.SavePreset("P");
        Assert.True(reg.DeletePreset("P"));
        Assert.Empty(reg.PresetNames);
        Assert.False(reg.DeletePreset("P"));
    }

    [Fact]
    public void SavePreset_EmptyName_Throws() =>
        Assert.Throws<ArgumentException>(() => new HotkeyRegistry().SavePreset(" "));

    [Fact]
    public void PresetNames_Sorted()
    {
        var reg = new HotkeyRegistry();
        reg.SavePreset("B");
        reg.SavePreset("A");
        Assert.Equal(["A", "B"], reg.PresetNames);
    }

    // ===== Экспорт/импорт =====

    [Fact]
    public void ExportOverrides_ReturnsCopy()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("RenameCommand", "F13");
        var exported = reg.ExportOverrides();
        exported["PasteCommand"] = "F14"; // мутация копии не влияет на реестр
        Assert.Single(reg.ExportOverrides());
        Assert.Equal("Ctrl+V", reg.GetGesture("PasteCommand"));
    }

    [Fact]
    public void ImportOverrides_ReplacesCurrentAndSkipsInvalid()
    {
        var reg = new HotkeyRegistry();
        reg.SetGesture("RenameCommand", "F13");
        reg.ImportOverrides(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CopyCommand"] = "F10",
            ["BrokenCommand"] = "Ctrl+", // некорректный жест — пропускается
        });
        Assert.False(reg.IsOverridden("RenameCommand"));
        Assert.Equal("F10", reg.GetGesture("CopyCommand"));
        Assert.Equal(1, reg.OverrideCount);
    }

    [Fact]
    public void ImportOverrides_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new HotkeyRegistry().ImportOverrides(null!));

    // ===== Интеграция с конфигурацией =====

    [Fact]
    public void AppConfig_HotkeyOverrides_RoundTripViaRegistry()
    {
        var config = new AppConfig();
        config.HotkeyOverrides["RenameCommand"] = "F13";

        var reg = new HotkeyRegistry();
        reg.ImportOverrides(config.HotkeyOverrides);
        Assert.Equal("F13", reg.GetGesture("RenameCommand"));

        // Обратный путь: изменения реестра → конфиг
        reg.SetGesture("DeleteCommand", "Del");
        config.HotkeyOverrides = reg.ExportOverrides();
        Assert.Equal("Del", config.HotkeyOverrides["DeleteCommand"]);
    }

    [Fact]
    public void AppConfig_Clone_CopiesHotkeyOverrides()
    {
        var config = new AppConfig();
        config.HotkeyOverrides["RenameCommand"] = "F13";
        var clone = config.Clone();
        Assert.Equal("F13", clone.HotkeyOverrides["RenameCommand"]);
        clone.HotkeyOverrides.Remove("RenameCommand");
        Assert.True(config.HotkeyOverrides.ContainsKey("RenameCommand")); // копия независима
    }
}