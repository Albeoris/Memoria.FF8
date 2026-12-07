using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed partial class NativePcSaveConverterTests
{
    [Fact]
    public void FfNxImportUsesDeclaredSourceAndPreservesSavedHighAbilitiesAndUnmappedProgress()
    {
        GameState stock = Defaults();
        GameState selected = FfNxDefaults(stock, out NativeGuardianForceAbilityResource identity);
        NativePcSaveData image = FfNxImage(stock);
        byte[] file = NativePcSaveCodec.Encode(image);
        byte[] source = file.ToArray();
        Assert.Throws<NotSupportedException>(() => NativePcSaveConverter.Import(file, selected, _ => "fixture", "en"));
        Assert.Throws<NotSupportedException>(() => NativePcSaveConverter.Import(file, stock, _ => "fixture", "en", identity.SourceMap.SourceKernelSha256, identity));
        Assert.Throws<NotSupportedException>(() => NativePcSaveConverter.Import(file, selected, _ => "fixture", "en", new string('b', 64), identity));

        GameState imported = NativePcSaveConverter.Import(file, selected, _ => "fixture", "en", identity.SourceMap.SourceKernelSha256, identity);
        NativeGuardianForceVital guardian = imported.CharacterVitals!.GuardianForces[6];
        Assert.True(guardian.HasLearnedAbility(22));
        Assert.False(guardian.HasLearnedAbility(28));
        Assert.True(guardian.HasLearnedAbility(154));
        Assert.Equal(0x4241u, guardian.Experience);
        Assert.Equal((byte)28, guardian.Learning);
        Assert.Equal((byte)13, guardian.AbilityProgress[0]);
        Assert.Equal((byte)34, imported.OriginalSave!.Block[NativePcSaveData.MainOffset + 6 * 68 + 64]);
        Assert.Equal(image.Block.AsSpan(0x1810, 524).ToArray(), imported.OriginalSave.Block.AsSpan(0x1810, 524).ToArray());
        Assert.Equal(source, file);
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => NativePcSaveConverter.Export(imported with { CharacterVitals = stock.CharacterVitals }));
        Assert.Contains("FFNx extension data", error.Message);
    }

    [Theory]
    [InlineData(0x1814, false)]
    [InlineData(0x1818, false)]
    [InlineData(0x181C, true)]
    public void FfNxImportRejectsInvalidOrStaleAbilityExtension(int offset, bool reviseChecksum)
    {
        GameState stock = Defaults();
        GameState selected = FfNxDefaults(stock, out NativeGuardianForceAbilityResource identity);
        NativePcSaveData image = FfNxImage(stock);
        image.Block[offset] ^= 0x80;
        if (reviseChecksum)
        {
            WriteFfNxChecksum(image.Block, 0x1810, 512);
        }
        Assert.Throws<InvalidDataException>(() => NativePcSaveConverter.Import(NativePcSaveCodec.Encode(image), selected, _ => "fixture", "en", identity.SourceMap.SourceKernelSha256, identity));
    }

    [Fact]
    public void FfNxImportOfAnOlderSaveUsesOnlyItsNativeLearnedBank()
    {
        GameState stock = Defaults();
        GameState selected = FfNxDefaults(stock, out NativeGuardianForceAbilityResource identity);
        NativePcSaveData image = FfNxImage(stock);
        image.Block.AsSpan(0x1810, 524).Clear();

        GameState imported = NativePcSaveConverter.Import(NativePcSaveCodec.Encode(image), selected, _ => "fixture", "en", identity.SourceMap.SourceKernelSha256, identity);
        Assert.True(imported.CharacterVitals!.GuardianForces[6].HasLearnedAbility(22));
        Assert.False(imported.CharacterVitals.GuardianForces[6].HasLearnedAbility(154));
    }

    [Fact]
    public void FfNxInventoryValidatesEchoAndRetainsLastSlot()
    {
        GameState stock = Defaults();
        GameState selected = FfNxDefaults(stock, out NativeGuardianForceAbilityResource identity);
        NativePcSaveData image = FfNxImage(stock);
        Span<byte> inventory = image.Block.AsSpan(0x1600, 522);
        "FXIM"u8.CopyTo(inventory);
        BinaryPrimitives.WriteUInt16LittleEndian(inventory[4..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(inventory[6..], 255);
        image.Block.AsSpan(NativePcSaveData.MainOffset + 2804, 396).CopyTo(inventory[12..]);
        inventory[520] = 254;
        inventory[521] = 9;
        WriteFfNxChecksum(image.Block, 0x1600, 510);
        byte[] source = NativePcSaveCodec.Encode(image);
        Assert.Throws<NotSupportedException>(() => NativePcSaveConverter.Import(source, selected, _ => "fixture", "en", identity.SourceMap.SourceKernelSha256, identity));
        NativeItemStock[] expanded = Enumerable.Repeat(new NativeItemStock(0, 0), 255).ToArray();
        selected = selected with { Economy = selected.Economy! with { Items = expanded } };
        GameState imported = NativePcSaveConverter.Import(source, selected, _ => "fixture", "en", identity.SourceMap.SourceKernelSha256, identity);
        Assert.Equal(new NativeItemStock(254, 9), imported.Economy!.Items[254]);
        inventory[12] = 254;
        inventory[13] = 9;
        WriteFfNxChecksum(image.Block, 0x1600, 510);
        Assert.Throws<InvalidDataException>(() => NativeFfNxSaveImport.Read(image.Block, identity));
    }

    private static GameState FfNxDefaults(GameState stock, out NativeGuardianForceAbilityResource identity)
    {
        NativeCharacterVitals vitals = stock.CharacterVitals!;
        NativeGuardianForceAbilityIdentityMap map = new(1, new string('a', 64), vitals.InitOutSha256, [new(28, 22), new(34, 28), new(128, 154, "fixture/summon-bonus")], [6]);
        identity = new(vitals.KernelSha256, vitals.InitOutSha256, [new("fixture/summon-bonus", 154, NativeGuardianForceAbilityKind.Guardian, 10, 0, 15, 0, "Fixture bonus", null)], [], [], [6], map);
        NativeGuardianForceMenuDefinitions menu = vitals.MenuDefinitions with { Extensions = identity.Extensions, RemovedAbilities = [] };
        return stock with { CharacterVitals = vitals with { MenuDefinitions = menu } };
    }

    private static NativePcSaveData FfNxImage(GameState stock)
    {
        NativePcSaveData image = NativePcSaveCodec.Decode(NativePcSaveConverter.Export(stock));
        int guardian = NativePcSaveData.MainOffset + 6 * 68;
        image.Block[guardian + 20 + 28 / 8] |= 1 << (28 % 8);
        image.Block[guardian + 64] = 34;
        image.Block[guardian + 36] = 13;
        BinaryPrimitives.WriteUInt32LittleEndian(image.Block.AsSpan(guardian + 12), 0x4241);
        Span<byte> abilities = image.Block.AsSpan(0x1810, 524);
        "FXAB"u8.CopyTo(abilities);
        BinaryPrimitives.WriteUInt16LittleEndian(abilities[4..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(abilities[6..], 16);
        for (int id = 0; id < 16; id++)
        {
            image.Block.AsSpan(NativePcSaveData.MainOffset + id * 68 + 20, 16).CopyTo(abilities[(12 + id * 16)..]);
        }
        abilities[12 + 256 + 6 * 16] = 1;
        WriteFfNxChecksum(image.Block, 0x1810, 512);
        return image;
    }

    private static void WriteFfNxChecksum(byte[] image, int offset, int dataLength)
    {
        uint hash = 2166136261;
        foreach (byte value in image.AsSpan(offset + 12, dataLength))
        {
            hash = unchecked((hash ^ value) * 16777619);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(offset + 8), hash);
    }
}
