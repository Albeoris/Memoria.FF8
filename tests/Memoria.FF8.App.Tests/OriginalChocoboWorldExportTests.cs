using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class OriginalChocoboWorldExportTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "Memoria.FF8.ChocoboExport", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Classic_publishes_the_slot_companion_and_steam_signatures_and_retries_without_changes(bool away)
    {
        string directory = Profile(remastered: false);
        string slot = Path.Combine(directory, "slot1_save01.ff8");
        string companion = Path.Combine(directory, "chocorpg.ff8");
        string metadata = Path.Combine(directory, "metadata.xml");
        GameState source = State(away);
        OriginalChocoboWorldExport first = OriginalChocoboWorldExport.Prepare(source, slot);
        Publish(first);
        byte[] savedSlot = File.ReadAllBytes(slot);
        byte[] savedCompanion = File.ReadAllBytes(companion);
        byte[] savedMetadata = File.ReadAllBytes(metadata);
        Assert.Equal(source.PocketStation!.Raw.ToArray(), ReadMirror(savedSlot));
        NativeChocoboWorldImport transfer = NativeChocoboWorldReader.Read(savedCompanion);
        Assert.Equal(NativeChocoboWorldExportProjection.WithClassicAnimation(source.ChocoboWorldJourney!.NativeWorld.AsSpan()), transfer.RawWorld.ToArray());
        Assert.Equal(0, NativeChocoboWorldReader.ReadPcCompanion(savedCompanion).SelectedBank);
        Assert.Equal(100, transfer.Level);
        Assert.Equal(away ? 2 : 0, transfer.RawState[14]);
        Assert.Equal(away ? 7 : 0, transfer.ClassCounts[0]);
        Assert.Equal(0xBE, transfer.RawWorld[506]);
        XDocument xml = XDocument.Load(metadata);
        Assert.Equal(Signature(savedSlot), xml.Root!.Elements("savefile").Single(entry => (string?)entry.Attribute("type") == "ff8" && (string?)entry.Attribute("slot") == "1" && (string?)entry.Attribute("num") == "1").Element("signature")!.Value);
        Assert.Equal(Signature(savedCompanion), xml.Root.Elements("savefile").Single(entry => (string?)entry.Attribute("type") == "choco").Element("signature")!.Value);

        Publish(OriginalChocoboWorldExport.Prepare(source, slot));
        Assert.Equal(savedSlot, File.ReadAllBytes(slot));
        Assert.Equal(savedCompanion, File.ReadAllBytes(companion));
        Assert.Equal(savedMetadata, File.ReadAllBytes(metadata));
        Assert.Equal(3, Directory.GetFiles(directory).Length);
    }

    [Fact]
    public void Remastered_uses_last_home_mirror_and_keeps_source_journey_and_inventory()
    {
        string directory = Profile(remastered: true);
        string destination = Path.Combine(directory, "slot2_save24.ff8");
        GameState source = State(away: true);
        OriginalChocoboWorldExport plan = OriginalChocoboWorldExport.Prepare(source, destination);
        Assert.Null(plan.Companion);
        Assert.Contains(plan.Losses, loss => loss.Id == "save.chocobo-export.remastered-away");
        GameState projected = plan.Project(source, destination);
        Assert.Same(source.Economy, projected.Economy);
        Assert.Null(projected.ChocoboWorldJourney);
        Assert.NotEqual(0, source.PocketStation!.Flags & 2);
        Assert.Equal(source.ChocoboWorldJourney!.Home!.Raw.ToArray(), projected.PocketStation!.Raw.ToArray());
        Publish(plan);
        Assert.Equal(projected.PocketStation.Raw.ToArray(), ReadMirror(File.ReadAllBytes(destination)));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(directory)));
    }

    [Fact]
    public void Remastered_requires_home_for_an_attached_journey_without_a_home_snapshot()
    {
        string directory = Profile(remastered: true);
        GameState source = State(away: true);
        source = source with { ChocoboWorldJourney = source.ChocoboWorldJourney! with { Home = null } };
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => OriginalChocoboWorldExport.Prepare(source, Path.Combine(directory, "slot1_save01.ff8")));
        Assert.Contains("Choose Home", error.Message);
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_suspended_journey_requires_its_associated_mirror_in_either_edition(bool remastered)
    {
        string directory = Profile(remastered);
        string destination = Path.Combine(directory, "slot1_save01.ff8");
        GameState source = State(away: true);
        byte[] changed = source.PocketStation!.Raw.ToArray();
        changed[1]--;
        GameState suspended = source with { PocketStation = source.PocketStation with { Raw = [.. changed] } };
        Assert.Throws<InvalidDataException>(() => OriginalChocoboWorldExport.Prepare(suspended, destination));
        GameState renamed = source with { PocketStation = source.PocketStation with { ChocoboName = [.. new byte[12]] } };
        Assert.Equal(12, OriginalChocoboWorldExport.Prepare(renamed, destination).PocketStation!.ChocoboName!.Value.Length);
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public void The_loss_review_distinguishes_retained_native_evidence_from_consumed_reward_history()
    {
        string destination = Path.Combine(Profile(remastered: false), "slot1_save01.ff8");
        GameState inferred = State(away: false) with { ChocoboWorldJourney = null, GameplayPreferences = new() };
        Assert.Empty(OriginalChocoboWorldExport.Prepare(inferred, destination).Losses);
        NativeEconomy economy = inferred.Economy!.DeepCopy();
        economy.Items[0] = new(0, 0);
        GameState consumed = inferred with { Economy = economy };
        Assert.Contains(OriginalChocoboWorldExport.Prepare(consumed, destination).Losses, loss => loss.Id == "save.chocobo-export.history");
    }

    [Fact]
    public void The_export_rejects_a_new_unreviewed_provider_choice()
    {
        string destination = Path.Combine(Profile(remastered: false), "slot1_save01.ff8");
        GameState inferred = State(away: false) with { ChocoboWorldJourney = null, GameplayPreferences = new() };
        OriginalChocoboWorldExport plan = OriginalChocoboWorldExport.Prepare(inferred, destination);
        GameState pendingProvider = inferred with { PendingGameplayPreferences = new() { ChocoboWorldMode = ChocoboWorldMode.Memoria } };

        Assert.Throws<IOException>(() => plan.Project(pendingProvider, destination));
    }

    [Fact]
    public void Classic_preview_refuses_foreign_and_newer_worlds_and_rejects_changes_after_review()
    {
        string directory = Profile(remastered: false);
        string destination = Path.Combine(directory, "slot1_save01.ff8");
        string companion = Path.Combine(directory, "chocorpg.ff8");
        GameState source = State(away: true);
        WriteWorld(companion, State(away: true, worldId: 7));
        Assert.Contains("different Chocobo World journey", Assert.Throws<IOException>(() => OriginalChocoboWorldExport.Prepare(source, destination)).Message);
        WriteWorld(companion, State(away: true, revision: 10));
        Assert.Contains("newer", Assert.Throws<IOException>(() => OriginalChocoboWorldExport.Prepare(source, destination)).Message);
        WriteWorld(companion, State(away: true, revision: 8));
        OriginalChocoboWorldExport plan = OriginalChocoboWorldExport.Prepare(source, destination);
        WriteWorld(companion, State(away: true, revision: 11));
        byte[] newer = File.ReadAllBytes(companion);
        Assert.Throws<IOException>(() => Publish(plan));
        Assert.Equal(newer, File.ReadAllBytes(companion));
        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(Path.Combine(directory, "metadata.xml")));
    }

    [Theory]
    [InlineData(true, 7u)]
    [InlineData(false, 0x12345678u)]
    public void Classic_export_of_an_older_away_slot_requires_both_consumers_to_match(bool backupAway, uint backupWorld)
    {
        string directory = Profile(remastered: false);
        string destination = Path.Combine(directory, "slot1_save01.ff8");
        string companion = Path.Combine(directory, "chocorpg.ff8");
        GameState source = State(away: true);
        byte[] world = source.ChocoboWorldJourney!.NativeWorld.ToArray();
        State(backupAway, backupWorld, revision: 10).ChocoboWorldJourney!.NativeWorld.AsSpan(0, 256).CopyTo(world.AsSpan(256));
        File.WriteAllBytes(companion, NativeChocoboWorldReader.EncodePc(world));

        Assert.Throws<NotSupportedException>(() => OriginalChocoboWorldExport.Prepare(source with { ChocoboWorldJourney = null }, destination));
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public void Classic_export_preserves_a_foreign_primary_bank_even_when_the_companion_selects_the_second_bank()
    {
        string directory = Profile(remastered: false);
        string destination = Path.Combine(directory, "slot1_save01.ff8");
        string companion = Path.Combine(directory, "chocorpg.ff8");
        GameState source = State(away: true);
        byte[] world = State(away: true, worldId: 7, revision: 7).ChocoboWorldJourney!.NativeWorld.ToArray();
        State(away: true, revision: 8).ChocoboWorldJourney!.NativeWorld.AsSpan(0, 256).CopyTo(world.AsSpan(256));
        byte[] original = NativeChocoboWorldReader.EncodePc(world);
        File.WriteAllBytes(companion, original);

        Assert.Contains("different Chocobo World journey", Assert.Throws<IOException>(() => OriginalChocoboWorldExport.Prepare(source, destination)).Message);
        Assert.Equal(original, File.ReadAllBytes(companion));
        Assert.False(File.Exists(destination));
    }

    [Theory]
    [InlineData(0x12345678u, 8u, true)]
    [InlineData(0x12345678u, 9u, false)]
    [InlineData(7u, 8u, false)]
    public void Classic_export_accepts_only_the_recorded_predecessor_after_boko_changes_identity(uint worldId, uint revision, bool canReplace)
    {
        string directory = Profile(remastered: false);
        string destination = Path.Combine(directory, "slot1_save01.ff8");
        string companion = Path.Combine(directory, "chocorpg.ff8");
        GameState source = State(away: true);
        ChocoboWorldJourney journey = source.ChocoboWorldJourney!;
        byte[] world = journey.NativeWorld.ToArray();
        world[12] = 0x56;
        source = source with { ChocoboWorldJourney = journey with { Play = journey.Play with { World = [.. world] } } };
        WriteWorld(companion, State(away: true, worldId, revision));
        byte[] original = File.ReadAllBytes(companion);

        Assert.Throws<InvalidDataException>(() => OriginalChocoboWorldExport.Prepare(source, destination));
        source = source with { ChocoboWorldJourney = source.ChocoboWorldJourney! with { IdentityChange = new(755, 8) } };
        if (canReplace)
        {
            Publish(OriginalChocoboWorldExport.Prepare(source, destination));
            Assert.Equal(756, NativeChocoboWorldReader.Read(File.ReadAllBytes(companion)).BokoId);
            Assert.Equal(source.PocketStation!.Raw.ToArray(), ReadMirror(File.ReadAllBytes(destination)));
        }
        else
        {
            Assert.Throws<IOException>(() => OriginalChocoboWorldExport.Prepare(source, destination));
            Assert.Equal(original, File.ReadAllBytes(companion));
            Assert.False(File.Exists(destination));
        }
    }

    [Fact]
    public void Classic_export_of_an_older_away_slot_preserves_the_companion_and_updates_its_steam_signature()
    {
        string directory = Profile(remastered: false);
        string destination = Path.Combine(directory, "slot1_save01.ff8");
        string companion = Path.Combine(directory, "chocorpg.ff8");
        string metadata = Path.Combine(directory, "metadata.xml");
        GameState source = State(away: true);
        byte[] world = source.ChocoboWorldJourney!.NativeWorld.ToArray();
        State(away: true, revision: 10).ChocoboWorldJourney!.NativeWorld.AsSpan(0, 256).CopyTo(world.AsSpan(256));
        byte[] original = NativeChocoboWorldReader.EncodePc(world);
        File.WriteAllBytes(metadata, OriginalSaveMetadata.Prepare(destination, MakeSlot(source.PocketStation!))!.UpdatedBytes.ToArray());
        File.WriteAllBytes(companion, original);

        Publish(OriginalChocoboWorldExport.Prepare(source with { ChocoboWorldJourney = null }, destination));

        Assert.Equal(original, File.ReadAllBytes(companion));
        XElement entry = XDocument.Load(metadata).Root!.Elements("savefile").Single(element => (string?)element.Attribute("type") == "choco");
        Assert.Equal(Signature(original), entry.Element("signature")!.Value);
    }

    [Theory]
    [InlineData("chocorpg.ff8")]
    [InlineData("metadata.xml")]
    [InlineData(".memoria-original-save.pending")]
    public void Original_export_refuses_profile_bookkeeping_filenames(string fileName)
    {
        string directory = Profile(remastered: true);
        string destination = Path.Combine(directory, fileName);
        Assert.Throws<ArgumentException>(() => OriginalChocoboWorldExport.Prepare(State(away: false), destination));
        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public void Failed_metadata_replace_rolls_back_both_native_game_files()
    {
        string directory = Profile(remastered: false);
        string slot = Path.Combine(directory, "slot1_save01.ff8");
        string companion = Path.Combine(directory, "chocorpg.ff8");
        string metadata = Path.Combine(directory, "metadata.xml");
        Publish(OriginalChocoboWorldExport.Prepare(State(away: false, revision: 8), slot));
        byte[] oldSlot = File.ReadAllBytes(slot);
        byte[] oldCompanion = File.ReadAllBytes(companion);
        byte[] oldMetadata = File.ReadAllBytes(metadata);
        File.SetLastWriteTimeUtc(slot, new DateTime(2021, 2, 3, 4, 5, 6, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(companion, new DateTime(2022, 3, 4, 5, 6, 8, DateTimeKind.Utc));
        DateTime oldSlotTime = File.GetLastWriteTimeUtc(slot);
        DateTime oldCompanionTime = File.GetLastWriteTimeUtc(companion);
        OriginalChocoboWorldExport plan = OriginalChocoboWorldExport.Prepare(State(away: true), slot);
        using (FileStream held = new(metadata, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception? failure = Record.Exception(() => Publish(plan));
            Assert.True(failure is IOException or UnauthorizedAccessException);
        }
        Assert.Equal(oldSlot, File.ReadAllBytes(slot));
        Assert.Equal(oldCompanion, File.ReadAllBytes(companion));
        Assert.Equal(oldMetadata, File.ReadAllBytes(metadata));
        Assert.Equal(oldSlotTime, File.GetLastWriteTimeUtc(slot));
        Assert.Equal(oldCompanionTime, File.GetLastWriteTimeUtc(companion));
        Assert.Equal(3, Directory.GetFiles(directory).Length);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Interrupted_publication_recovers_or_rolls_back_without_overwriting_a_competing_edit(bool competingEdit, bool rollbackPending)
    {
        string directory = Profile(remastered: false);
        string slot = Path.Combine(directory, "slot1_save01.ff8");
        GameState source = State(away: true);
        OriginalChocoboWorldExport plan = OriginalChocoboWorldExport.Prepare(source, slot);
        byte[] newSlot = MakeSlot(plan.PocketStation!);
        OriginalSaveMetadataUpdate metadata = OriginalSaveMetadata.Prepare(slot, newSlot, companion: plan.Companion)!;
        OriginalSaveJournal journal = new(1, [
            new("slot1_save01.ff8", null, null, newSlot),
            new("chocorpg.ff8", null, null, plan.Companion!),
            new("metadata.xml", null, null, metadata.UpdatedBytes.ToArray())], rollbackPending);
        string pending = Path.Combine(directory, OriginalSavePublication.JournalFileName);
        string companion = Path.Combine(directory, "chocorpg.ff8");
        File.WriteAllBytes(pending, JsonSerializer.SerializeToUtf8Bytes(journal));
        File.WriteAllBytes(slot, newSlot);
        if (competingEdit)
        {
            WriteWorld(companion, State(away: true, revision: 10));
            byte[] winner = File.ReadAllBytes(companion);
            Assert.Throws<IOException>(() => OriginalSavePublication.Recover(directory));
            Assert.False(File.Exists(slot));
            Assert.False(File.Exists(metadata.Path));
            Assert.Equal(winner, File.ReadAllBytes(companion));
        }
        else if (rollbackPending)
        {
            File.WriteAllBytes(companion, plan.Companion!);
            OriginalSavePublication.Recover(directory);
            Assert.False(File.Exists(slot));
            Assert.False(File.Exists(companion));
            Assert.False(File.Exists(metadata.Path));
        }
        else
        {
            OriginalSavePublication.Recover(directory);
            OriginalSavePublication.Recover(directory);
            Assert.Equal(newSlot, File.ReadAllBytes(slot));
            Assert.Equal(plan.Companion, File.ReadAllBytes(companion));
            Assert.Equal(metadata.UpdatedBytes.ToArray(), File.ReadAllBytes(metadata.Path));
        }
        Assert.False(File.Exists(pending));
    }

    private static void Publish(OriginalChocoboWorldExport plan)
    {
        string temporary = plan.Destination + ".candidate";
        File.WriteAllBytes(temporary, MakeSlot(plan.PocketStation!));
        OriginalSavePublication.Publish(temporary, plan.Destination, overwrite: true, refreshPreview: true, reviewed: plan);
    }

    private static byte[] MakeSlot(NativePocketStationState pocket)
    {
        byte[] block = new byte[8192];
        block[0] = (byte)'S';
        block[1] = (byte)'C';
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(386), 0x08FF);
        pocket.Raw.AsSpan().CopyTo(block.AsSpan(5344));
        return NativePcSaveCodec.Encode(new NativePcSaveData(block));
    }

    private static byte[] ReadMirror(byte[] slot) => NativePcSaveCodec.Decode(slot).Block.AsSpan(5344, 64).ToArray();

    private static string Signature(byte[] content)
    {
        byte[] signed = [.. content, .. Encoding.ASCII.GetBytes("1234abcd")];
        return Convert.ToHexStringLower(MD5.HashData(signed));
    }

    private static void WriteWorld(string path, GameState state) => File.WriteAllBytes(path, NativeChocoboWorldReader.EncodePc(state.ChocoboWorldJourney!.NativeWorld.AsSpan()));

    internal static GameState State(bool away, uint worldId = 0x12345678, uint revision = 9)
    {
        byte[] world = new byte[512];
        world[0] = 3;
        world[2] = 0x12;
        world[3] = 0x21;
        world[4] = 0x42;
        world[7] = 4;
        world[12] = 0x55;
        world[13] = 7;
        world[14] = away ? (byte)2 : (byte)0;
        world[20] = away ? (byte)7 : (byte)0;
        world[45] = 3;
        world[47] = 7;
        world[506] = 0xBE;
        BinaryPrimitives.WriteUInt32LittleEndian(world.AsSpan(8), revision);
        BinaryPrimitives.WriteUInt32LittleEndian(world.AsSpan(40), worldId);
        byte[] homeRaw = world[..64];
        homeRaw[0] = 1;
        homeRaw[1] = 100;
        homeRaw[13] |= 0x80;
        homeRaw[14] = 0;
        homeRaw[20] = 0;
        NativePocketStationState home = new(NativeInputConfiguration.OriginalInitHash, [.. homeRaw]);
        byte[] awayRaw = homeRaw.ToArray();
        awayRaw[0] |= 2;
        BinaryPrimitives.WriteUInt32LittleEndian(awayRaw.AsSpan(20), 0xABCDEF12);
        NativePocketStationState pocket = away ? home with { Raw = [.. awayRaw] } : home;
        ChocoboWorldPlayState play = new() { World = world.ToImmutableArray(), RandomSeed = 123 };
        return new GameState
        {
            PocketStation = pocket,
            ChocoboWorldJourney = new(play, home, away, pocket.Raw),
            GameplayPreferences = new() { ChocoboWorldMode = ChocoboWorldMode.Memoria },
            Economy = new()
            {
                Version = 1,
                Rule = NativeEconomy.InitializationRule,
                InitOutSha256 = NativeInputConfiguration.OriginalInitHash,
                Items = [new(100, 1), .. Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount - 1)],
                Gil = 0,
                PastGil = 0,
                EventBankGil72 = 0,
                EventBankPastGil76 = 0
            },
            ChocoboRewards = new() { AcquiredUniqueRewardIds = ["ribbon"] }
        };
    }

    private string Profile(bool remastered)
    {
        string directory = remastered
            ? Path.Combine(root, "FINAL FANTASY VIII Remastered", "Steam", "123", "game_data", "user", "saves")
            : Path.Combine(root, "user_1234abcd");
        Directory.CreateDirectory(directory);
        return directory;
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
