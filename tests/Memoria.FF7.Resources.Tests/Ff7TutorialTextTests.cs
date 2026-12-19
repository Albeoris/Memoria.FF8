using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7TutorialTextTests
{
    private sealed record Localizer(string Key, string Text) : IFf7TextLocalizer
    {
        public string? Find(string key) => key == Key ? Text : null;
    }

    [Fact]
    public void TextCommandsSkipOperandsAndKeepOrdinalsAcrossScriptSlots()
    {
        byte[] data = [6, 0, 0xFF, 0xFF, 19, 0, 0x12, 0x10, 0, 0x10, 0, 0, 0x10, 0, 0x10, 0, 0x21, 0xFF, 0x11, 0x19, 0x10, 0x22, 0xEA, 0xFF, 0x07];
        Dictionary<string, string> rows = [];
        Ff7TutorialText.AddMember(rows, "Demo.tut.NX", data, glyph: code => code == 0x21 ? "Я" : FieldText.DecodeEnglishGlyph(code));
        Assert.Equal(2, rows.Count);
        Assert.Equal(" Я", rows["ff7.tutorial.demo.tut.nx.0"]);
        Assert.Equal("B{CharacterName 0}", rows["ff7.tutorial.demo.tut.nx.1"]);
    }

    [Fact]
    public void LocalizedTextRetainsParametersAndUntranslatedJapaneseGlyphs()
    {
        byte[] data = [2, 0, 0x10, 0, 0xFF, 0x10, 0xFE, 0xE2, 0xFF, 0, 1, 0, 0xFF, 0x11];
        Dictionary<string, string> rows = [];
        string key = Ff7TutorialText.Key("demo.tut.XOne", 1);
        Ff7TutorialText.AddMember(rows, "demo.tut.XOne", data, japanese: true, localizer: new Localizer(key, "Ё{MemoryString 255 1}"));
        Assert.Equal("バ", rows["ff7.tutorial.demo.tut.xone.0"]);
        Assert.Equal("Ё{MemoryString 255 1}", rows[key]);
        Assert.Throws<InvalidDataException>(() => Ff7TutorialText.AddMember([], "demo.tut.XOne", data, japanese: true, localizer: new Localizer(key, "Ё")));
    }

    [Fact]
    public void SingleScriptSkipsUnusedDirectorySlots()
    {
        Dictionary<string, string> rows = [];
        Ff7TutorialText.AddMember(rows, "a.tut", [2, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0x10, 0x21, 0xFF, 0x11]);
        Assert.Equal("A", rows["ff7.tutorial.a.tut.0"]);
    }

    [Fact]
    public void ReadsCannotCrossScriptBoundaries()
    {
        Assert.Throws<InvalidDataException>(() => Ff7TutorialText.AddMember([], "demo.tut", [4, 0, 6, 0, 0x10, 0x21, 0xFF]));
        Assert.Throws<InvalidDataException>(() => Ff7TutorialText.AddMember([], "demo.tut", [2, 0, 0x12, 0, 0]));
        Assert.Throws<InvalidDataException>(() => Ff7TutorialText.AddMember([], "demo.tut", [3, 0, 0, 0x11]));
        Assert.Throws<InvalidDataException>(() => Ff7TutorialText.AddMember([], "demo.tut", [2, 0, 0xAA]));
    }

    [Fact]
    public void SelectedArchivesExposeLocalizedTutorialsForEachLanguage()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the tutorial check.");
        IReadOnlyList<string> languages = Ff7Installation.AvailableLanguages(root);
        Assert.NotEmpty(languages);
        foreach (string language in languages)
        {
            Ff7Installation installation = Ff7Installation.Discover(root, language);
            string path = installation.GetRequired(Ff7ResourceRole.FieldArchive).Path;
            IReadOnlyDictionary<string, string> rows = Ff7TutorialText.Export(path, language == "ja");
            using LgpArchive archive = LgpArchive.Open(path);
            foreach (LgpEntry entry in archive.Entries.Where(entry => entry.Name.Contains(".tut", StringComparison.OrdinalIgnoreCase)))
            {
                Assert.Contains(Ff7TutorialText.Key(entry.Name, 0), rows);
            }
            string key = Ff7TutorialText.Key("junpb.tut", 0);
            Assert.NotEmpty(rows[key]);
            Ff7Installation translated = installation.WithLocalizer(new Localizer(key, "Тест"));
            IReadOnlyDictionary<string, string> result = Ff7TutorialText.Load(translated);
            Assert.Equal("Тест", result[key]);
            Assert.Equal(rows.Count, result.Count);
            foreach ((string name, string text) in rows)
            {
                if (name != key)
                {
                    Assert.Equal(text, result[name]);
                }
            }
        }
    }
}
