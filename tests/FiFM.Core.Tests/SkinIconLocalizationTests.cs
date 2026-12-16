using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты скинов (UI-01): валидность цветов, встроенные скины,
/// добавление/замена/удаление через SkinStore.
/// </summary>
public class SkinStoreTests
{
    [Fact]
    public void BuiltIn_AllValid()
    {
        foreach (var skin in Skin.BuiltIn)
            Assert.True(skin.IsValid);
        Assert.True(Skin.BuiltIn.Count >= 4);
    }

    [Fact]
    public void IsValid_BadColor_False()
    {
        var skin = new Skin { Name = "x", AccentColor = "red" };
        Assert.False(skin.IsValid);
    }

    [Fact]
    public void IsValid_AcceptedFormats()
    {
        Assert.True(new Skin { Name = "x", AccentColor = "#AABBCC" }.IsValid);
        Assert.True(new Skin { Name = "x", AccentColor = "#AABBCCDD" }.IsValid);
    }

    [Fact]
    public void Upsert_NewSkin_Appended()
    {
        var result = SkinStore.Upsert([], new Skin { Name = "Мой", AccentColor = "#123456" });
        Assert.True(result.Succeeded);
        Assert.Equal(1, result.ProcessedCount);
    }

    [Fact]
    public void Upsert_SameName_Replaces()
    {
        var skins = new List<Skin> { new() { Name = "Мой", AccentColor = "#123456" } };
        SkinStore.Upsert(skins, new Skin { Name = "Мой", AccentColor = "#654321" });
        var updated = SkinStore.Upsert(skins, new Skin { Name = "Мой", AccentColor = "#654321" });
        Assert.True(updated.Succeeded);
        Assert.Single(skins);
    }

    [Fact]
    public void Upsert_InvalidSkin_Fail()
    {
        var result = SkinStore.Upsert([], new Skin { Name = "", AccentColor = "красный" });
        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Remove_BuiltInSkin_Fail()
    {
        var result = SkinStore.Remove([], "Синий");
        Assert.False(result.Succeeded);
        Assert.Contains("Встроенный", result.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Remove_UserSkin_Ok()
    {
        var skins = new List<Skin> { new() { Name = "Мой", AccentColor = "#123456" } };
        var result = SkinStore.Remove(skins, "Мой");
        Assert.True(result.Succeeded);
        Assert.Equal(0, result.ProcessedCount);
    }

    [Fact]
    public void Exists_BuiltInAndUser()
    {
        Assert.True(SkinStore.Exists("Синий", []));
        Assert.True(SkinStore.Exists("Мой", [new Skin { Name = "Мой", AccentColor = "#123456" }]));
        Assert.False(SkinStore.Exists("НетТакого", []));
    }
}

/// <summary>
/// Тесты иконок файлов (UI-02): категории по расширению и ключи ресурсов.
/// </summary>
public class FileIconResolverTests
{
    private static FileEntry Entry(string name, bool isDir = false) => new()
    {
        FullPath = "/d/" + name,
        Name = name,
        IsDirectory = isDir,
        Size = isDir ? 0 : 10,
        Modified = DateTime.Now,
    };

    [Theory]
    [InlineData("prog.exe", IconCategory.Executable)]
    [InlineData("script.sh", IconCategory.Executable)]
    [InlineData("archive.zip", IconCategory.Archive)]
    [InlineData("backup.7z", IconCategory.Archive)]
    [InlineData("photo.png", IconCategory.Image)]
    [InlineData("song.mp3", IconCategory.Audio)]
    [InlineData("movie.mp4", IconCategory.Video)]
    [InlineData("notes.txt", IconCategory.Text)]
    [InlineData("report.pdf", IconCategory.Text)]
    [InlineData("mystery.xyz", IconCategory.Unknown)]
    public void Resolve_ByExtension(string name, IconCategory expected) =>
        Assert.Equal(expected, FileIconResolver.Resolve(Entry(name)));

    [Fact]
    public void Resolve_Directory_AlwaysDirectory()
    {
        Assert.Equal(IconCategory.Directory, FileIconResolver.Resolve(Entry("dir", true)));
    }

    [Fact]
    public void Resolve_UppercaseExtension_CaseInsensitive()
    {
        Assert.Equal(IconCategory.Image, FileIconResolver.Resolve(Entry("PHOTO.PNG")));
    }

    [Theory]
    [InlineData(IconCategory.Directory, "folder")]
    [InlineData(IconCategory.Executable, "executable")]
    [InlineData(IconCategory.Archive, "archive")]
    [InlineData(IconCategory.Unknown, "file")]
    public void IconKey_Mapping(IconCategory category, string expected) =>
        Assert.Equal(expected, FileIconResolver.IconKey(category));

    [Theory]
    [InlineData(IconCategory.Directory, "📁")]
    [InlineData(IconCategory.Executable, "🚀")]
    [InlineData(IconCategory.Archive, "📦")]
    [InlineData(IconCategory.Image, "🖼")]
    [InlineData(IconCategory.Audio, "🎵")]
    [InlineData(IconCategory.Video, "🎬")]
    [InlineData(IconCategory.Text, "📄")]
    [InlineData(IconCategory.Unknown, "❓")]
    public void Glyph_Mapping(IconCategory category, string expected) =>
        Assert.Equal(expected, FileIconResolver.Glyph(category));

    [Theory]
    [InlineData("dir", true, "📁")]
    [InlineData("app.exe", false, "🚀")]
    [InlineData("script.BAT", false, "🚀")]
    [InlineData("pack.zip", false, "📦")]
    [InlineData("pic.JPG", false, "🖼")]
    [InlineData("track.mp3", false, "🎵")]
    [InlineData("clip.mkv", false, "🎬")]
    [InlineData("doc.md", false, "📄")]
    [InlineData("strange.xyz", false, "❓")]
    public void EntryIcon_ByCategory(string name, bool isDir, string expected) =>
        Assert.Equal(expected, Entry(name, isDir).Icon);

    [Fact]
    public void EntryIcon_ParentEntry_IsFolderGlyph()
    {
        // Служебная запись «..» — каталог, глиф папки
        Assert.Equal("📁", FileEntry.ParentEntry.Icon);
    }
}

/// <summary>
/// Тесты локализации (UI-04): перевод ключей, смена языка, фолбэки.
/// </summary>
public class LocalizationTests
{
    [Fact]
    public void DefaultLanguage_Russian()
    {
        var svc = LocalizationService.CreateDefault();
        Assert.Equal(UiLanguage.Ru, svc.Language);
        Assert.Equal("Файлы", svc.T("Menu.File"));
    }

    [Fact]
    public void SetLanguage_English_Translates()
    {
        var svc = LocalizationService.CreateDefault();
        svc.SetLanguage(UiLanguage.En);
        Assert.Equal("File", svc.T("Menu.File"));
        Assert.Equal("Cancel", svc.T("Button.Cancel"));
    }

    [Fact]
    public void UnknownKey_ReturnsKey()
    {
        var svc = LocalizationService.CreateDefault();
        Assert.Equal("No.Such.Key", svc.T("No.Such.Key"));
    }

    [Fact]
    public void MissingTranslation_FallsBackToRussian()
    {
        var svc = new LocalizationService();
        svc.Register("only.ru", new Dictionary<UiLanguage, string> { [UiLanguage.Ru] = "только по-русски" });
        svc.SetLanguage(UiLanguage.En);
        Assert.Equal("только по-русски", svc.T("only.ru"));
    }

    [Fact]
    public void DefaultSet_HasKeyStrings()
    {
        var svc = LocalizationService.CreateDefault();
        Assert.NotEmpty(svc.T("Status.Ready"));
        Assert.NotEmpty(svc.T("Dialog.ConfirmDelete"));
    }
}
