using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed partial class NativePcSaveConverterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FfNxScanHistoryUsesOnlyTheBankSelectedByEveryFormationModelByte(bool extended)
    {
        GameState stock = Defaults() with { ScannedModels = NativeScannedModels.FromNativeWords([0, 0, 0, 0, 0]) };
        GameState selected = FfNxDefaults(stock, out NativeGuardianForceAbilityResource identity);
        NativePcSaveData image = FfNxImage(stock);
        const int relocated = NativePcSaveData.EventBankOffset + 785;
        const int vanilla = NativePcSaveData.MainOffset + 3260;
        uint[] extendedWords = [1u << 3, 1u << 7, 1u << 9, 1u << 11, 1u << 13, 1u << 5, 1u << 17, 1u << 31];
        for (int index = 0; index < extendedWords.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(image.Block.AsSpan(relocated + index * 4), extendedWords[index]);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(image.Block.AsSpan(vanilla), 1u << 17);
        byte[] formationTable = new byte[1024 * 128];
        formationTable[1023 * 128 + 63] = extended ? (byte)160 : (byte)159;

        byte[] file = NativePcSaveCodec.Encode(image);
        GameState imported = NativePcSaveConverter.Import(file, selected, _ => "fixture", "en", identity.SourceMap.SourceKernelSha256, identity, formationTable);
        NativeScannedModels scans = imported.ScannedModels!;
        Assert.Equal(extended, scans.Contains(false, 149));
        Assert.Equal(extended, scans.Contains(true, 3));
        Assert.Equal(extended, scans.Contains(false, 239));
        Assert.Equal(!extended, scans.Contains(false, 1));
        Assert.Equal(!extended, imported.EventMemory.Cells.ContainsKey(785));
        if (extended)
        {
            Assert.Equal(extendedWords, scans.Words.ToArray());
            Assert.Throws<NotSupportedException>(() => scans.ToVanillaWords());
        }
        Assert.Equal(image.Block.AsSpan(relocated, 32).ToArray(), imported.OriginalSave!.Block.AsSpan(relocated, 32).ToArray());
    }

    [Fact]
    public void VanillaScanHistoryImportAndExportRetainExactPartyAndEnemyBits()
    {
        NativeScannedModels scans = NativeScannedModels.FromNativeWords([0, 0, 0, 0, 0]).Add(true, 3).Add(false, 7).Add(false, 143);
        GameState source = Defaults() with { ScannedModels = scans };
        byte[] file = NativePcSaveConverter.Export(source);
        GameState imported = NativePcSaveConverter.Import(file, source, _ => "fixture", "en");
        Assert.True(imported.ScannedModels!.SameValue(scans));
        NativePcSaveData image = NativePcSaveCodec.Decode(file);
        Assert.Equal((1u << 3) | (1u << 23), BinaryPrimitives.ReadUInt32LittleEndian(image.Block.AsSpan(NativePcSaveData.MainOffset + 3260)));
        Assert.Equal(1u << 31, BinaryPrimitives.ReadUInt32LittleEndian(image.Block.AsSpan(NativePcSaveData.MainOffset + 3276)));
        GameState extended = imported with { ScannedModels = scans.Add(false, 144) };
        Assert.Contains("Scan history", Assert.Throws<NotSupportedException>(() => NativePcSaveConverter.Export(extended)).Message);
    }
}
