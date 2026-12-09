using System.Buffers.Binary;
using System.Security.Cryptography;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class ChocoboWorldPresentationAssetTests
{
    [Fact]
    public void Synthetic_sprite_reads_mirroring_masks_and_one_alias()
    {
        byte[] layout = [2, 0, 3, 0, 8, 0, 2, 0, 0xFE, 1, 0, 0x10, 0xFE, 1, 1, 0x20, 0, 0x80];
        byte[] tiles = [0xFF, 1, 2, 4, 8, 16, 32, 64, 1, 0xFF, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var frames = NativeChocoboWorldPresentationReader.ReadFrames(layout, tiles);
        Assert.Equal(2, frames.Count);
        Assert.Equal(32, frames[0].Width);
        Assert.Equal(32, frames[0].Height);
        Assert.Equal(new uint[] { 128, 65, 2, 4, 8, 16, 32, 64 }, frames[0].Rows.Take(8));
        Assert.Equal(frames[0].Rows.ToArray(), frames[1].Rows.ToArray());
    }

    [Fact]
    public void Rejects_truncated_sprite_parts_and_out_of_range_aliases()
    {
        byte[] frame = [1, 0, 2, 0, 1, 0, 0, 0, 0, 0x10];
        Assert.Throws<InvalidDataException>(() => NativeChocoboWorldPresentationReader.ReadFrames(frame[..^1], new byte[8]));
        Assert.Throws<InvalidDataException>(() => NativeChocoboWorldPresentationReader.ReadFrames([1, 0, 2, 0, 1, 0x80], new byte[8]));
        Assert.Throws<InvalidDataException>(() => NativeChocoboWorldPresentationReader.ReadFrames([1, 0, 2, 0, 0, 0x80], new byte[8]));
    }

    [Fact]
    public void Selected_presentation_can_supply_frames_and_audio_without_an_executable()
    {
        byte[] replacement = new byte[ChocoboWorldPresentationResource.FrameBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(replacement.AsSpan(4), 0x80000000);
        byte[] wave = PcmWave();
        ChocoboWorldPresentationAssets? selected = ChocoboWorldPresentationAssets.Overlay(null,
        [
            new(ChocoboWorldPresentationResource.FrameKey(55), "mono32", 1, "fixture", replacement),
            new(ChocoboWorldPresentationResource.WaveKey(110), "wav", 1, "fixture", wave)
        ]);
        Assert.NotNull(selected);
        Assert.True(selected.TryGetFrame(55, out ChocoboWorldBitmap frame));
        Assert.Equal(0x80000000U, frame.Rows[1]);
        Assert.True(selected.TryGetWave(110, out var actual));
        Assert.Equal(wave, actual.ToArray());
        Assert.False(selected.TryGetFrame(56, out _));
        Assert.Null(ChocoboWorldPresentationAssets.Overlay(null, []));
    }

    [Fact]
    public void Rejects_truncation_and_invalid_wave_layout()
    {
        ResourceKey key = ChocoboWorldPresentationResource.WaveKey(110);
        byte[] wave = PcmWave();
        ChocoboWorldPresentationResource.Validate(key, wave);
        Assert.Throws<InvalidDataException>(() => ChocoboWorldPresentationResource.Validate(key, wave[..^1]));
        wave[32] = 4;
        Assert.Throws<InvalidDataException>(() => ChocoboWorldPresentationResource.Validate(key, wave));
        Assert.Throws<InvalidDataException>(() => ChocoboWorldPresentationResource.Validate(ChocoboWorldPresentationResource.FrameKey(55), new byte[127]));
    }

    [Fact]
    public void Unknown_companion_files_are_rejected()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-companion-");
        string local = Path.Combine(directory.FullName, "Chocobo_EN.exe");
        try
        {
            using (FileStream fake = File.Create(local))
            {
                fake.SetLength(1_722_056);
            }
            Assert.Null(NativeChocoboWorldPresentationReader.TryRead(local));
            Assert.Null(GameAssets.FindChocoboWorldExecutable(directory.FullName, local));
        }
        finally
        {
            File.Delete(local);
            Directory.Delete(directory.FullName);
        }
    }

    [Fact]
    public void Missing_companion_reports_the_required_files_for_each_edition()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-chocobo-");
        try
        {
            string game = temp.CreateSubdirectory("game").FullName;
            Assert.Equal("chocobo.journey.required-companion", GameAssets.ChocoboWorldRequirementText(game, configuredExecutable: null)?.SemanticId);
            File.WriteAllBytes(Path.Combine(game, "main.zzz"), []);
            var message = GameAssets.ChocoboWorldRequirementText(game, configuredExecutable: null);
            Assert.NotNull(message);
            Assert.Contains("Classic", message.Fallback);
            Assert.Contains("Remastered", message.Fallback);
            Assert.Contains("Chocobo_EN.exe", message.Fallback);
            Assert.Contains("Data/Music/dmusic/FF8.dls", message.Fallback);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void Isolated_remastered_requires_both_companion_files_and_rechecks_after_copy()
    {
        string? classic = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(classic), "Select installed English Classic resources.");
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-chocobo-");
        try
        {
            string game = temp.CreateSubdirectory("Remastered").FullName;
            File.WriteAllBytes(Path.Combine(game, "main.zzz"), []);
            void RequiresFiles()
            {
                Assert.Equal("chocobo.journey.required-files", GameAssets.ChocoboWorldRequirementText(game, configuredExecutable: null)?.SemanticId);
            }
            RequiresFiles();
            string executable = Path.Combine(game, "Chocobo_EN.exe");
            File.Copy(Path.Combine(classic!, "Chocobo_EN.exe"), executable);
            RequiresFiles();
            Assert.Null(GameAssets.ChocoboWorldRequirementText(temp.FullName, executable));
            string bank = Path.Combine("Data", "Music", "dmusic", "FF8.dls");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(game, bank))!);
            File.Copy(Path.Combine(classic!, bank), Path.Combine(game, bank));
            Assert.Null(GameAssets.ChocoboWorldRequirementText(game, configuredExecutable: null));
            File.Delete(executable);
            RequiresFiles();
            File.WriteAllText(executable, "unsupported executable");
            RequiresFiles();
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void Remastered_resolves_the_installed_classic_sibling_or_configured_source()
    {
        string? remastered = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        string? classic = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(remastered) && Directory.Exists(classic), "Select installed Classic and Remastered resources.");
        using GameAssets assets = new(remastered!);
        Assert.Equal(GameDataEdition.Remastered, assets.Resources.Source.Edition);
        string installation = Path.GetFullPath(classic!);
        string executable = Path.Combine(installation, "Chocobo_EN.exe");
        string? discovered = GameAssets.FindChocoboWorldExecutable(remastered!, configuredExecutable: null);
        string siblingDirectory = Path.Combine(Directory.GetParent(Path.GetFullPath(remastered!))!.FullName, "FINAL FANTASY VIII");
        if (string.Equals(installation, siblingDirectory, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            Assert.Equal(executable, discovered);
            Assert.Equal(executable, GameAssets.FindChocoboWorldExecutable(remastered! + Path.DirectorySeparatorChar, configuredExecutable: null));
            string missing = Path.Combine(siblingDirectory, Guid.NewGuid().ToString("N"), "Chocobo_EN.exe");
            Assert.Equal(executable, GameAssets.FindChocoboWorldExecutable(remastered!, missing));
            Assert.Equal(installation, assets.ReadChocoboWorldPresentationAssets(configuredExecutable: null)?.CompanionDirectory);
        }
        Assert.Equal(executable, GameAssets.FindChocoboWorldExecutable(remastered!, executable));
        Assert.Equal(installation, assets.ReadChocoboWorldPresentationAssets(executable)?.CompanionDirectory);
    }

    [Fact]
    public void Installed_english_resources_match_normalized_reference_frames_and_wave_directory()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select installed Classic resources with MEMORIA_FF8_GAME_DIR.");
        using GameAssets assets = new(directory!);
        string executable = Path.Combine(Path.GetFullPath(directory!), "Chocobo_EN.exe");
        Assert.Equal(executable, GameAssets.FindChocoboWorldExecutable(directory!, configuredExecutable: null));
        string unrelatedDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Equal(executable, GameAssets.FindChocoboWorldExecutable(unrelatedDirectory, executable));
        ChocoboWorldPresentationAssets? selected = assets.ReadChocoboWorldPresentationAssets(configuredExecutable: null);
        Assert.NotNull(selected);
        AssertFrameHash(selected, 55, "60E4501EA5B827D738261DC254ECA38820C9709304156BB5684BC1AEED3FE2A4");
        AssertFrameHash(selected, 179, "2D9FBB19B98E5E758A914E6FDBB2DF674EE073352DD0C93157A7795767C54ED2");
        Assert.True(selected.TryGetFrame(ChocoboWorldPresentationResource.FirstHexGlyphId, out ChocoboWorldBitmap glyph));
        Assert.InRange(glyph.Rows[0], 1U, 15U);
        int[] waveIds = [110, 111, 112, 113, 114, 115, 117, 118, 119, 120, 121];
        Assert.Equal(waveIds, Enumerable.Range(100, 30).Where(id => selected.TryGetWave(id, out _)));
    }

    [Fact]
    public void Remastered_package_selection_is_reversible_and_snapshots_stay_stable()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select installed Remastered resources with MEMORIA_FF8_REMASTERED_GAME_DIR.");
        using GameAssets assets = new(directory!);
        Assert.Equal(GameDataEdition.Remastered, assets.Resources.Source.Edition);
        ChocoboWorldPresentationAssets? before = assets.ReadChocoboWorldPresentationAssets(configuredExecutable: null);
        byte[] replacement = new byte[ChocoboWorldPresentationResource.FrameBytes];
        replacement[0] = 9;
        EncodedResource resource = new(ChocoboWorldPresentationResource.FrameKey(55), "mono32", 1, "fixture", replacement);
        assets.Resources.Prepare(null, encodedResources: [resource]).Commit();
        ChocoboWorldPresentationAssets? painted = assets.ReadChocoboWorldPresentationAssets(configuredExecutable: null);
        Assert.NotNull(painted);
        Assert.True(painted.TryGetFrame(55, out ChocoboWorldBitmap frame));
        Assert.Equal(9U, frame.Rows[0]);
        assets.Resources.Prepare(null, encodedResources: []).Commit();
        ChocoboWorldPresentationAssets? restored = assets.ReadChocoboWorldPresentationAssets(configuredExecutable: null);
        Assert.Equal(before?.CompanionDirectory, restored?.CompanionDirectory);
        if (before is not null && before.TryGetFrame(55, out ChocoboWorldBitmap original))
        {
            Assert.NotNull(restored);
            Assert.True(restored.TryGetFrame(55, out ChocoboWorldBitmap unpainted));
            Assert.Equal(original.Rows.ToArray(), unpainted.Rows.ToArray());
        }
        else
        {
            Assert.False(restored?.TryGetFrame(55, out _) ?? false);
        }
        Assert.True(painted.TryGetFrame(55, out frame));
        Assert.Equal(9U, frame.Rows[0]);
    }

    private static void AssertFrameHash(ChocoboWorldPresentationAssets selected, int id, string hash)
    {
        Assert.True(selected.TryGetFrame(id, out ChocoboWorldBitmap frame));
        byte[] bytes = new byte[ChocoboWorldPresentationResource.FrameBytes];
        for (int row = 0; row < frame.Rows.Length; row++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(row * sizeof(uint)), frame.Rows[row]);
        }
        Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static byte[] PcmWave()
    {
        byte[] result = new byte[46];
        "RIFF"u8.CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), 38);
        "WAVEfmt "u8.CopyTo(result.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(24), 11_025);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(28), 22_050);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(32), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(34), 16);
        "data"u8.CopyTo(result.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(40), 2);
        return result;
    }
}
