using System.Buffers.Binary;
using System.Collections.Immutable;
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
    public void Package_frames_and_audio_override_the_selected_presentation()
    {
        byte[] replacement = new byte[ChocoboWorldPresentationResource.FrameBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(replacement.AsSpan(4), 0x80000000);
        byte[] wave = PcmWave();
        ChocoboWorldPresentationAssets original = new(ImmutableDictionary<int, ChocoboWorldBitmap>.Empty, ImmutableDictionary<int, ImmutableArray<byte>>.Empty);
        ChocoboWorldPresentationAssets selected = ChocoboWorldPresentationAssets.Overlay(original,
        [
            new(ChocoboWorldPresentationResource.FrameKey(55), "mono32", 1, "fixture", replacement),
            new(ChocoboWorldPresentationResource.WaveKey(110), "wav", 1, "fixture", wave)
        ]);
        Assert.True(selected.TryGetFrame(55, out ChocoboWorldBitmap frame));
        Assert.Equal(0x80000000U, frame.Rows[1]);
        Assert.True(selected.TryGetWave(110, out var actual));
        Assert.Equal(wave, actual.ToArray());
        Assert.False(selected.TryGetFrame(56, out _));
        Assert.False(original.TryGetWave(110, out _));
        Assert.False(original.TryGetFrame(55, out _));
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
            var classic = GameAssets.ChocoboWorldRequirementText(game, configuredExecutable: null);
            Assert.NotNull(classic);
            Assert.Equal("chocobo.journey.required-companion", classic.SemanticId);
            Assert.Contains("Chocobo_EN.exe", classic.Fallback);
            Assert.Contains("Data/Music/dmusic/FF8.dls", classic.Fallback);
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

    [Theory]
    [InlineData(false, "chocobo.journey.required-companion")]
    [InlineData(true, "chocobo.journey.required-files")]
    public void Journey_requires_one_playable_pair_and_rechecks_after_copy(bool remastered, string requirementId)
    {
        string? classic = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(classic), "Select installed English Classic resources.");
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-chocobo-");
        try
        {
            string game = temp.CreateSubdirectory("game").FullName;
            if (remastered)
            {
                File.WriteAllBytes(Path.Combine(game, "main.zzz"), []);
            }
            using GameAssets installed = new(classic!);
            using GameAssets isolated = new(game, resources: installed.Resources);
            installed.Resources.Prepare(null, encodedResources: [new(ChocoboWorldPresentationResource.FrameKey(55), "mono32", 1, "fixture", new byte[ChocoboWorldPresentationResource.FrameBytes])]).Commit();
            void RequiresFiles()
            {
                Assert.Equal(requirementId, GameAssets.ChocoboWorldRequirementText(game, configuredExecutable: null)?.SemanticId);
                Assert.Null(isolated.ReadChocoboWorldPresentationAssets(configuredExecutable: null));
            }
            RequiresFiles();
            string executable = Path.Combine(game, "Chocobo_EN.exe");
            File.Copy(Path.Combine(classic!, "Chocobo_EN.exe"), executable);
            RequiresFiles();
            Assert.Equal(executable, GameAssets.FindChocoboWorldExecutable(game, configuredExecutable: null));
            string relativeBank = Path.Combine("Data", "Music", "dmusic", "FF8.dls");
            string bank = Path.Combine(game, relativeBank);
            Directory.CreateDirectory(Path.GetDirectoryName(bank)!);
            File.WriteAllBytes(bank, "RIFF\x04\0\0\0DLS "u8.ToArray());
            RequiresFiles();
            string completeExecutable = Path.Combine(classic!, "Chocobo_EN.exe");
            ChocoboWorldPresentationAssets? configured = isolated.ReadChocoboWorldPresentationAssets(completeExecutable);
            Assert.NotNull(configured);
            Assert.Equal(Path.Combine(Path.GetFullPath(classic!), relativeBank), configured.InstrumentBankPath);
            Assert.NotNull(configured.InstrumentBank);
            File.Copy(Path.Combine(classic!, relativeBank), bank, overwrite: true);
            Assert.Null(GameAssets.ChocoboWorldRequirementText(game, configuredExecutable: null));
            ChocoboWorldPresentationAssets? selected = isolated.ReadChocoboWorldPresentationAssets(completeExecutable);
            Assert.NotNull(selected);
            Assert.Equal(game, selected.CompanionDirectory);
            Assert.Equal(bank, selected.InstrumentBankPath);
            Assert.NotNull(selected.InstrumentBank);
            Assert.True(selected.TryGetFrame(55, out var overridden));
            Assert.All(overridden.Rows, row => Assert.Equal(0u, row));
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
        using GameAssets installed = new(remastered!);
        Assert.Equal(GameDataEdition.Remastered, installed.Resources.Source.Edition);
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-chocobo-");
        try
        {
            string game = temp.CreateSubdirectory("Remastered").FullName;
            using GameAssets assets = new(game, resources: installed.Resources);
            string sibling = temp.CreateSubdirectory("FINAL FANTASY VIII").FullName;
            string executable = Path.Combine(sibling, "Chocobo_EN.exe");
            string installedExecutable = Path.Combine(Path.GetFullPath(classic!), "Chocobo_EN.exe");
            File.Copy(installedExecutable, executable);
            string relativeBank = Path.Combine("Data", "Music", "dmusic", "FF8.dls");
            string bank = Path.Combine(sibling, relativeBank);
            Directory.CreateDirectory(Path.GetDirectoryName(bank)!);
            File.Copy(Path.Combine(classic!, relativeBank), bank);
            Assert.Equal(executable, GameAssets.FindChocoboWorldExecutable(game + Path.DirectorySeparatorChar, configuredExecutable: null));
            Assert.Equal(sibling, assets.ReadChocoboWorldPresentationAssets(configuredExecutable: null)?.CompanionDirectory);
            string incomplete = Path.Combine(temp.FullName, "Chocobo_EN.exe");
            File.Copy(installedExecutable, incomplete);
            Assert.Equal(sibling, assets.ReadChocoboWorldPresentationAssets(incomplete)?.CompanionDirectory);
            Assert.Equal(Path.GetFullPath(classic!), assets.ReadChocoboWorldPresentationAssets(installedExecutable)?.CompanionDirectory);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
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
        string? classic = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null && classic is not null, "Select installed Remastered and English Classic resources.");
        string executable = Path.Combine(classic!, "Chocobo_EN.exe");
        using GameAssets assets = new(directory!);
        Assert.Equal(GameDataEdition.Remastered, assets.Resources.Source.Edition);
        ChocoboWorldPresentationAssets? before = assets.ReadChocoboWorldPresentationAssets(executable);
        Assert.NotNull(before);
        Assert.True(before.TryGetFrame(55, out var original));
        byte[] replacement = new byte[ChocoboWorldPresentationResource.FrameBytes];
        replacement[0] = 9;
        EncodedResource resource = new(ChocoboWorldPresentationResource.FrameKey(55), "mono32", 1, "fixture", replacement);
        assets.Resources.Prepare(null, encodedResources: [resource]).Commit();
        ChocoboWorldPresentationAssets? painted = assets.ReadChocoboWorldPresentationAssets(executable);
        Assert.NotNull(painted);
        Assert.True(painted.TryGetFrame(55, out ChocoboWorldBitmap frame));
        Assert.Equal(9U, frame.Rows[0]);
        assets.Resources.Prepare(null, encodedResources: []).Commit();
        ChocoboWorldPresentationAssets? restored = assets.ReadChocoboWorldPresentationAssets(executable);
        Assert.NotNull(restored);
        Assert.Equal(before.CompanionDirectory, restored.CompanionDirectory);
        Assert.Equal(before.InstrumentBankPath, restored.InstrumentBankPath);
        Assert.True(restored.TryGetFrame(55, out ChocoboWorldBitmap unpainted));
        Assert.Equal(original.Rows.ToArray(), unpainted.Rows.ToArray());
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
