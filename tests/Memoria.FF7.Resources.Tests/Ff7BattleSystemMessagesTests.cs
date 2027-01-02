using System.Buffers.Binary;
using Memoria.FF7.Formats;
using static Memoria.FF7.Resources.Ff7BattleSystemMessages;

namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7BattleSystemMessagesTests
{
    private sealed record Localizer(IReadOnlyDictionary<string, string> Values) : IFf7TextLocalizer
    {
        public string? Find(string key) => Values.GetValueOrDefault(key);
    }

    [Fact]
    public void TranslatedBattleMessagesRetainOnlyTheirNativeArguments()
    {
        Dictionary<string, string> values = new()
        {
            [Ff7TextKeys.Kernel(16, ItemReceived)] = "Получено {item}.",
            [Ff7TextKeys.Kernel(16, GilReceived)] = "Получено {number} гил.",
            [Ff7TextKeys.Kernel(16, 0x57)] = "{actor} не может повторить за {target}.",
            [Ff7TextKeys.Kernel(16, ManipulateSucceeded)] = "Цель — {actor}{occurrence}.",
            [Ff7TextKeys.Kernel(16, InsufficientMp)] = "Не хватает MP.",
            [Ff7TextKeys.Kernel(16, EnemyInsufficientMp)] = "{actor}{occurrence} израсходовал все MP.",
            [Ff7TextKeys.Kernel(16, EnemySkillLearned)] = "Изучен навык «{target}».",
            [Ff7TextKeys.Kernel(16, PlayerStealFailed)] = "Неудача!"
        };
        Localizer localizer = new(values);
        Ff7BattleSystemMessages Read() => Ff7BattleSystemMessages.Read(Section(), new Dictionary<int, string> { [0] = "Зелье" }, localizer: localizer);
        Ff7BattleSystemMessages messages = Read();
        Assert.Equal("Получено Зелье.", messages.FormatItemMessage(ItemReceived, 0));
        Assert.Equal("Получено 65535 гил.", messages.FormatNumberMessage(GilReceived, ushort.MaxValue));
        Assert.Equal("А не может повторить за Б.", messages.FormatMimeFailure("А", "Б"));
        Assert.Equal("Цель — Волк A.", messages.FormatManipulateMessage("Волк A"));
        Assert.Equal("Не хватает MP.", messages.ReadPlainMessage(InsufficientMp));
        Assert.Equal("Волк A израсходовал все MP.", messages.FormatEnemyInsufficientMp("Волк A"));
        Assert.Equal("Изучен навык «Белый ветер».", messages.FormatEnemySkillLearned("Белый ветер"));
        Assert.Equal("Неудача!", messages.ReadPlainMessage(PlayerStealFailed));
        Assert.Equal("GЗельеH", messages.FormatItemMessage(MorphSucceeded, 0));
        values[Ff7TextKeys.Kernel(16, ItemReceived)] = "Получено {number}.";
        Assert.Throws<InvalidDataException>(() => Read());
    }

    [Fact]
    public void NativeTokensBindUnsignedWordsAndKeepResourceGlyphsAndDictionaryExpansion()
    {
        Dictionary<int, string> names = new() { [0] = "Sample", [319] = "Accessory" };
        byte[] section = Section([0x21, 0xEB, 0xFF, 0xFF, 0x22, 0xFF], [0xF9, 5, 0x23, 0xFF], [0x24, 0xEC, 0xFF, 0xFF, 0x25, 0xFF], [0xEC, 0xFF, 0xFF, 0x26, 0xFF]);
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Read(section, names);
        names[0] = "Changed";
        Assert.Equal("ASampleB", messages.FormatItemMessage(ItemReceived, 0));
        Assert.Equal("AAccessoryC", messages.FormatItemMessage(ItemStolen, 319));
        Assert.Equal("D65535E", messages.FormatNumberMessage(GilReceived, ushort.MaxValue));
        Assert.Equal("0F", messages.FormatNumberMessage(GilStolen, 0));
        Assert.Equal("GSampleH", messages.FormatItemMessage(MorphSucceeded, 0));
        Assert.Equal("CloudITifaJ", messages.FormatMimeFailure("Cloud", "Tifa"));
        Assert.Equal("CloudK", messages.FormatMimeFailure("Cloud", null));
        Assert.Equal("LGuard HoundM", messages.FormatManipulateMessage("Guard Hound"));
        Assert.Equal("7", messages.ReadPlainMessage(LuckySevens));
        Assert.Equal("P", messages.ReadPlainMessage(InsufficientMp));
        Assert.Equal("QGuard Hound AR", messages.FormatEnemyInsufficientMp("Guard Hound A"));
        Assert.Equal("NWhite WindO", messages.FormatEnemySkillLearned("White Wind"));
        Assert.Equal(new byte[] { 0x21, 0xEB, 0xFF, 0xFF, 0x23, 0xFF }, KernelTextArchive.ReadExpandedStrings(section, 128)[ItemStolen].ToArray());
        Assert.Throws<NotSupportedException>(() => messages.FormatItemMessage(52, 0));
        Assert.Throws<NotSupportedException>(() => messages.FormatNumberMessage(55, 0));
        Assert.Throws<NotSupportedException>(() => messages.FormatItemMessage(GilReceived, 0));
        Assert.Throws<NotSupportedException>(() => messages.FormatNumberMessage(ItemStolen, 0));
        Assert.Throws<NotSupportedException>(() => messages.FormatNumberMessage(0x56, 0));
        Assert.Throws<NotSupportedException>(() => messages.FormatItemMessage(ItemReceived, ushort.MaxValue));
    }

    [Fact]
    public void EnemyMpMessageCanOmitBothActorAndOccurrence()
    {
        byte[] plain = Section(enemyMp: [0xF8, 0xED, 0x33, 0xFF]);
        Dictionary<int, string> names = [];
        Assert.Equal("S", Ff7BattleSystemMessages.Read(plain, names).FormatEnemyInsufficientMp("Ignored"));
        Localizer localizer = new(new Dictionary<string, string> { [Ff7TextKeys.Kernel(16, EnemyInsufficientMp)] = "No MP." });
        Assert.Equal("No MP.", Ff7BattleSystemMessages.Read(plain, names, localizer: localizer).FormatEnemyInsufficientMp("Ignored"));
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(Section(enemyMp: [0xED, 0xFF, 0xFF, 0xFF]), names));
    }

    [Fact]
    public void EachTemplateRequiresTheUnboundTokensOfItsProvedKind()
    {
        Dictionary<int, string> names = new() { [0] = "Sample" };
        foreach (byte[] invalid in new byte[][] { [0xFF], [0xEB, 0, 0xFF, 0xFF], [0xEB, 0xFF, 0xFF, 0xEB, 0xFF, 0xFF, 0xFF] })
        {
            Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(Section(itemReceived: invalid), names));
        }
        foreach (byte control in new byte[] { 0xEA, 0xEC, 0xED, 0xF0, 0xF1, 0xE0 })
        {
            Assert.Throws<NotSupportedException>(() => Ff7BattleSystemMessages.Read(Section(itemReceived: [control, 0xFF, 0xFF, 0xFF]), names));
        }
        Assert.Throws<NotSupportedException>(() => Ff7BattleSystemMessages.Read(Section(numberReturned: [0xEB, 0xFF, 0xFF, 0xFF]), names));
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(Section(numberStolen: [0xEC])[..^(127 - GilStolen)], names));
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(Section(numberStolen: [0xEC, 0xFF, 0xFF])[..^(127 - GilStolen)], names));
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(Section(mimeWrongLimit: [0xED, 0xFF, 0xFF, 0xFF]), names));
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(Section(mimeWrongLimit: [0xED, 0xFF, 0xFF, 0xEE, 0, 0xFF, 0xFF]), names));
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(Section(manipulate: [0xED, 0xFF, 0xFF, 0xFF]), names));
    }

    [Fact]
    public void SharedExpansionRejectsCorruptDirectoriesReferencesAndOversizedStrings()
    {
        Dictionary<int, string> names = new();
        byte[] badDirectory = Section();
        badDirectory[1] = 0;
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(badDirectory, names));
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(new byte[255], names));
        byte[] badOffset = Section();
        BinaryPrimitives.WriteUInt16LittleEndian(badOffset.AsSpan(ItemReceived * 2), 0);
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(badOffset, names));
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(Section(numberStolen: [0xF9])[..^(127 - GilStolen)], names));
        Assert.Throws<InvalidDataException>(() => Ff7BattleSystemMessages.Read(Section(numberStolen: [0xF9, 0]), names));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.ReadExpandedStrings(Section(), 128, maximumStringBytes: 3));
        Assert.Throws<NotSupportedException>(() => KernelTextArchive.ReadPlainStrings(Section(), 128));
    }

    [Fact]
    public void OriginalEconomyMessagesUseNativeTemplatesAndKernelItemNames()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the battle system message check.");
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(Ff7Installation.Discover(root));
        Assert.Equal("Received Potion.", messages.FormatItemMessage(ItemReceived, 0));
        Assert.Equal("Stole Potion!", messages.FormatItemMessage(PlayerStealSucceeded, 0));
        Assert.StartsWith("Couldn't steal anything", messages.ReadPlainMessage(PlayerStealFailed));
        Assert.Equal("Nothing to steal.", messages.ReadPlainMessage(PlayerNothingToSteal));
        Assert.Equal("Ether was stolen.", messages.FormatItemMessage(ItemStolen, 3));
        Assert.Equal("Received 65535 gil.", messages.FormatNumberMessage(GilReceived, ushort.MaxValue));
        Assert.Equal("0 gil was stolen.", messages.FormatNumberMessage(GilStolen, 0));
        Assert.Equal("Changed into Potion.", messages.FormatItemMessage(MorphSucceeded, 0));
        Assert.Equal("Cloud cannot mimic Tifa.", messages.FormatMimeFailure("Cloud", "Tifa"));
        Assert.Equal("Cloud made a useless imitation.", messages.FormatMimeFailure("Cloud", null));
        Assert.Contains("Guard Hound", messages.FormatManipulateMessage("Guard Hound"));
        Assert.Contains("Matra Magic", messages.FormatEnemySkillLearned("Matra Magic"));
    }

    private static byte[] Section(byte[]? itemReceived = null, byte[]? itemStolen = null, byte[]? numberReturned = null, byte[]? numberStolen = null, byte[]? mimeWrongLimit = null, byte[]? manipulate = null, byte[]? enemyMp = null)
    {
        List<byte> data = new(new byte[256]);
        for (int index = 0; index < 128; index++)
        {
            byte[] text = index switch
            {
                PlayerStealSucceeded => [0xEB, 0xFF, 0xFF, 0xFF],
                LuckySevens => [0xF8, 2, 0x17, 0xFF],
                ItemReceived => itemReceived ?? [0xEB, 0xFF, 0xFF, 0xFF],
                ItemStolen => itemStolen ?? [0xEB, 0xFF, 0xFF, 0xFF],
                GilReceived => numberReturned ?? [0xEC, 0xFF, 0xFF, 0xFF],
                GilStolen => numberStolen ?? [0xEC, 0xFF, 0xFF, 0xFF],
                MorphSucceeded => [0x27, 0xEB, 0xFF, 0xFF, 0x28, 0xFF],
                0x57 => mimeWrongLimit ?? [0xED, 0xFF, 0xFF, 0x29, 0xEE, 0xFF, 0xFF, 0x2A, 0xFF],
                0x58 => [0xED, 0xFF, 0xFF, 0x2B, 0xFF],
                ManipulateSucceeded => manipulate ?? [0x2C, 0xED, 0xFF, 0xFF, 0xEF, 0xFF, 0xFF, 0x2D, 0xFF],
                InsufficientMp => [0x30, 0xFF],
                EnemyInsufficientMp => enemyMp ?? [0x31, 0xED, 0xFF, 0xFF, 0xEF, 0xFF, 0xFF, 0x32, 0xFF],
                EnemySkillLearned => [0x2E, 0xEE, 0xFF, 0xFF, 0x2F, 0xFF],
                _ => [0xFF]
            };
            ushort offset = checked((ushort)data.Count);
            data[index * 2] = (byte)offset;
            data[index * 2 + 1] = (byte)(offset >> 8);
            data.AddRange(text);
        }
        return data.ToArray();
    }
}
