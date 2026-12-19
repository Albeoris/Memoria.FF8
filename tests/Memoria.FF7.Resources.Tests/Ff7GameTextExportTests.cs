using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7GameTextExportTests
{
    private sealed record Localizer(IReadOnlyDictionary<string, string> Values) : IFf7TextLocalizer
    {
        public string? Find(string key) => Values.GetValueOrDefault(key);
    }

    [Fact]
    public void InlineMessagesExcludeDebugTextAndInstructionsAndKeepParameterBytes()
    {
        byte[] script = [0x61, 0x93, 0xFF, 0xA0, 0, 0x93, 0, 0x93, 0xEA, 0, 1, 0x21, 0xFF, 0x93, 0xF8, 2, 0x21, 0xEB, 0xFF, 0xFF, 0xFF, 0x73, 0xFF];
        IReadOnlyList<Range> ranges = Ff7BattleText.MessageRanges(script);
        Assert.Equal(2, ranges.Count);
        Assert.Equal("{character:1}Я", Ff7BattleText.Decode(script[ranges[0]], glyph: code => code == 0x21 ? "Я" : throw new InvalidDataException()));
        string text = Ff7BattleText.Decode(script[ranges[1]]);
        Assert.Equal("{color:02}A{item}", text);
        Assert.Equal("A{item}", Ff7BattleText.Plain(text));
        Ff7BattleText.ValidateParameters(text, "{color:02}Получено {item}");
        Assert.Throws<InvalidDataException>(() => Ff7BattleText.ValidateParameters(text, "{color:02}Получено {number}"));
        Assert.Throws<InvalidDataException>(() => Ff7BattleText.ValidateParameters("{character:1}", "{character:0}"));
        Assert.Throws<InvalidDataException>(() => Ff7BattleText.MessageRanges([0x93, 0xEA, 0, 0xFF]));
        Assert.Throws<InvalidDataException>(() => Ff7BattleText.MessageRanges([0xA0, 0, 0x93]));
        Assert.Throws<InvalidDataException>(() => Ff7BattleText.Decode([0x21]));
        Assert.Equal("A", Ff7BattleText.Decode([0x21], fixedWidth: true));
    }

    [Fact]
    public void BranchTargetsRemainReachableAcrossReturnsAndLoops()
    {
        byte[] script = [0x70, 9, 0, 0x93, 0x21, 0xFF, 0x73, 0x93, 0xFF, 0x93, 0x22, 0xFF, 0x72, 0, 0];
        IReadOnlyList<Range> ranges = Ff7BattleText.MessageRanges(script);
        Assert.Equal(new[] { "A", "B" }, ranges.Select(range => Ff7BattleText.Decode(script[range])));
    }

    [Fact]
    public void SelectedInstallationExportsEveryKernelSectionAndReadsTheSameKeysBack()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the game text check.");
        Ff7Installation original = Ff7Installation.Discover(root);
        IReadOnlyDictionary<string, string> exported = Ff7GameTextExport.Kernel(File.ReadAllBytes(original.GetRequired(Ff7ResourceRole.Kernel2).Path));
        Assert.Equal(1680, exported.Count);
        Dictionary<string, string> replacements = new()
        {
            [Ff7TextKeys.Executable("chocobo.racer", 0)] = "Жокей",
            [Ff7TextKeys.Executable("snowboard.continue", 0)] = "Продолжить"
        };
        for (int section = 0; section < 18; section++)
        {
            string key = Ff7TextKeys.Kernel(section, 0);
            Assert.Equal(original.KernelText.ReadSection(section)[0], exported[key]);
            replacements.Add(key, $"Секция {section}");
        }
        Ff7Installation localized = original.WithLocalizer(new Localizer(replacements));
        for (int section = 0; section < 18; section++)
        {
            Assert.Equal($"Секция {section}", localized.KernelText.ReadSection(section)[0]);
        }
        Assert.Equal("Секция 10", Ff7KernelTextResources.Load(localized).ItemNames[0]);
        Assert.Equal("Секция 8", Ff7BattleCommandResources.Load(localized).Name(0));
        Assert.Equal("Секция 14", localized.KernelText.MateriaNames[0]);
        Assert.Equal("Секция 9", localized.KernelText.SpellNames[0]);
        Assert.Equal(9, Ff7GameTextExport.Characters(File.ReadAllBytes(original.GetRequired(Ff7ResourceRole.Kernel).Path)).Count);
        IReadOnlyDictionary<string, string> executable = Ff7GameTextExport.Executable(original);
        Assert.Equal(Ff7GameTextExport.ExecutableKeys(original).Count, executable.Count);
        Assert.Equal(Ff7GameTextExport.CharacterName(original, 0), executable[Ff7TextKeys.CharacterName(0)]);
        Assert.Equal("ESCAPE", executable[Ff7TextKeys.Executable("input", 1)]);
        Assert.Equal("CONTINUE", executable[Ff7TextKeys.Executable("snowboard.continue", 0)]);
        Assert.Equal("Продолжить", localized.ExecutableText[Ff7TextKeys.Executable("snowboard.continue", 0)]);
        Assert.Equal("Жокей", localized.ExecutableText[Ff7TextKeys.Executable("chocobo.racer", 0)]);
    }
}
