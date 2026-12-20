using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7PlayerSaveRoutingTests
{
    [Theory]
    [InlineData(Keys.F5, "quick-save")]
    [InlineData(Keys.F6, "save-menu")]
    [InlineData(Keys.F9, "quick-load")]
    [InlineData(Keys.F10, "load-menu")]
    public void Shared_shortcuts_reach_the_host_once_without_activating_title_continue(Keys key, string expected)
    {
        Ff7Scene scene = CreateTitle(new CombinedSessionSave { ActiveGame = SessionGame.Ff7 });
        List<InputFrame> requests = [];
        int continued = 0;
        scene.PlayerSaveRequested += requests.Add;
        scene.ContinueRequested += () => continued++;
        Sample(scene);
        Sample(scene, Keys.Down);
        Sample(scene);
        Sample(scene, key, Keys.J);
        Sample(scene, key, Keys.J);
        InputFrame frame = Assert.Single(requests);
        Assert.Equal(expected == "quick-save", frame.Save);
        Assert.Equal(expected == "quick-load", frame.QuickLoad);
        Assert.Equal(expected == "save-menu", frame.SaveMenu);
        Assert.Equal(expected == "load-menu", frame.LoadMenu);
        Assert.Equal(0, continued);
    }

    [Fact]
    public void Opening_continuation_round_trips_through_memoria_slots_before_native_saving_is_allowed()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using Ff7Session opening = Ff7Session.NewGame(installation);
        CombinedSessionSave envelope = new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff8Payload = [1, 2, 3],
            Ff8PayloadFormat = "test",
            Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, "test")]
        };
        Ff7Scene scene = CreateTitle(envelope);
        Assert.False(scene.CanSaveMemoria);
        Assert.Throws<InvalidOperationException>(() => scene.CapturePlayerSave(0));
        using PcmAudioOutput audio = new();
        Set(scene, "audioOutput", audio);
        Set(scene, "installation", installation);
        Set(scene, "<Session>k__BackingField", opening);
        Assert.Equal("md1stin", opening.Field.Name);
        Assert.True(scene.CanSaveMemoria);
        Assert.False(scene.CanSave);
        Assert.Throws<InvalidOperationException>(() => scene.CapturePlayerSave(PlayerSaveStore.MemoriaSlotCount + 1));

        string temporary = Path.Combine(Path.GetTempPath(), "memoria-ff7-opening-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            PlayerSaveStore store = new(Path.Combine(temporary, "checkpoint.ffsave"), directory: Path.Combine(temporary, "player"), discoverOriginalSaves: false, game: SessionGame.Ff7);
            store.SaveFf7(0, scene.CapturePlayerSave(0));
            store.SaveFf7(1, scene.CapturePlayerSave(1));
            int quickSlot = Assert.Single(store.ReadQuickEntries()).Slot;
            foreach (int slot in new[] { quickSlot, 1 })
            {
                CombinedSessionSave saved = store.LoadFf7(slot);
                Assert.Equal(envelope.Ff8Payload, saved.Ff8Payload);
                Assert.Equal(envelope.Mappings, saved.Mappings);
                using Ff7Session restored = Ff7Session.Restore(installation, saved.Ff7!);
                Assert.Equal(JsonSerializer.Serialize(opening.Capture()), JsonSerializer.Serialize(restored.Capture()));
                restored.AdvanceTick();
                Assert.True(restored.Host.Process.Tick > opening.Host.Process.Tick);
            }
        }
        finally
        {
            Directory.Delete(temporary, recursive: true);
        }
    }

    [Fact]
    public void Native_load_keeps_dormant_world_and_identity_without_carrying_old_battle_state()
    {
        CombinedSessionSave current = new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff8Payload = [1, 2, 3],
            Ff8PayloadFormat = "test",
            CharacterNameOverrides = new() { [0] = "Cloud" },
            Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, "test")]
        };
        Ff7Scene scene = CreateTitle(current);
        CombinedSessionSave incoming = new() { ActiveGame = SessionGame.Ff7 };
        CombinedSessionSave retained = scene.RetainDormantWorld(incoming);
        Assert.Equal(SessionGame.Ff7, retained.ActiveGame);
        Assert.Equal(current.Ff8Payload, retained.Ff8Payload);
        Assert.NotSame(current.Ff8Payload, retained.Ff8Payload);
        Assert.Equal(current.Ff8PayloadFormat, retained.Ff8PayloadFormat);
        Assert.Same(current.Mappings, retained.Mappings);
        Assert.Same(current.CharacterNameOverrides, retained.CharacterNameOverrides);
        Assert.Null(retained.MixedCombat);
        Assert.Null(retained.GuestBattleSettlements);
        CombinedSessionSave combined = incoming with { Ff8Payload = [4], Ff8PayloadFormat = "other" };
        Assert.Same(combined, scene.RetainDormantWorld(combined));
    }

    [Fact]
    public void Native_slot_load_preserves_live_guest_edits_and_shared_settings_without_a_recent_save()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select installed original FFVIII resources.");
        using GameAssets assets = new(root!);
        CombinedSessionSave stale = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Mappings = CharacterMappingAssociations.Assign([], 0, 0)
        }, GameplaySaveSessionLoaderTests.Document(assets, world: false));
        Ff7Scene scene = CreateTitle(stale);
        CrossoverSuspendedGuestState owner = new(stale);
        Set(scene, "suspendedGuests", owner);
        CrossoverGuestFieldVitals guest = new(owner, [new(0, 0)], assets.ReadNewGameCharacterVitals);
        ushort originalHp = guest.Read().Hp;
        guest.SubtractHitPoints(1);
        GameplaySaveComponentDocument document = owner.Read();
        owner.Commit(owner.Revision, document with { Economy = document.Economy with { Gil = 124 } });
        Set(scene, "envelope", stale with { CharacterNameOverrides = new() { [0] = "Leon" }, TurnBasedBattle = true, EnemyIntegration = new() { EnteredFromFf8 = true } });

        CombinedSessionSave standalone = new() { ActiveGame = SessionGame.Ff7 };
        CombinedSessionSave retained = scene.RetainDormantWorld(standalone);
        GameplaySaveComponentDocument restored = CrossoverSaveAdapter.ReadFf8ForResume(retained);
        Assert.Equal(originalHp - 1, restored.Characters.Records[0].HitPoints.Minimum);
        Assert.Equal(124u, restored.Economy.Gil);
        Assert.Equal("Leon", retained.CharacterNameOverrides![0]);
        Assert.Equal(BattleAtbMode.TurnBased, restored.Progression!.Rules.Preferences.AtbMode);
        Assert.True(retained.EnemyIntegration!.EnteredFromFf8);
        Assert.Null(retained.MixedCombat);
        Assert.Null(retained.MixedBattlePayload);
        Assert.Null(retained.GuestBattleSettlements);
        Assert.Same(stale, scene.RetainDormantWorld(stale));
    }

    [Fact]
    public void Original_export_projects_native_character_and_current_party_without_changing_combined_slot_or_other_bank_records()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        if (!initial.Process.Actors.Any(actor => actor.PlayerControlled))
        {
            Ff7Actor[] actors = initial.Process.Actors.ToArray();
            actors[0] = actors[0] with { PlayerControlled = true };
            initial = initial with { Process = initial.Process with { Actors = actors } };
        }
        Ff7CharacterState[] party = initial.Progress.Characters.ToArray();
        byte[] record = party[0].NativeRecord.ToArray();
        const string Name = "Native";
        record.AsSpan(16, 12).Fill(255);
        for (int index = 0; index < Name.Length; index++)
        {
            record[16 + index] = checked((byte)(Name[index] - 0x20));
        }
        record[2] = 63;
        record[28] = 2;
        record[29] = 1;
        party[0] = party[0] with { NativeRecord = record, Name = Name, Level = 19, HitPoints = 456, MagicPoints = 27, Experience = 789 };
        Ff7SessionSave native = initial with { Progress = initial.Progress with { Characters = party, Party = [0, 1, 255], Gil = 124 } };
        using GameAssets assets = new(ff8Root!);
        CombinedSessionSave combined = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = native,
            Mappings = CharacterMappingAssociations.Assign([], 0, 0),
            CharacterNameOverrides = new() { [0] = "Guest" },
            MixedCombat = new(0, 0)
        }, GameplaySaveSessionLoaderTests.Document(assets, world: false));

        string directory = Directory.CreateTempSubdirectory("memoria-ff7-guest-export-").FullName;
        try
        {
            PlayerSaveStore store = new(Path.Combine(directory, "checkpoint.ffsave"), directory: directory, originalDirectory: directory, gameDirectory: ff7Root!, game: SessionGame.Ff7);
            Ff7NativeSaveSlot neighbor = Ff7NativeSaveCodec.Export(initial, installation);
            string nativePath = store.GetPath(101);
            Ff7NativeSaveBank bank = Ff7NativeSaveBank.Create().WithSlot(2, neighbor);
            File.WriteAllBytes(nativePath, bank.Encode());
            store.SaveFf7(1, combined);
            byte[] originalCombined = File.ReadAllBytes(store.GetPath(1));
            store.SaveFf7(101, combined);
            store.TransferFf7(1, 102);

            Ff7NativeSaveSlot expected = Ff7NativeSaveCodec.Export(native, installation);
            Ff7NativeSaveBank exported = Ff7NativeSaveBank.Decode(File.ReadAllBytes(nativePath));
            Assert.Equal(bank.WithSlot(0, expected).WithSlot(1, expected).Encode(), exported.Encode());
            Assert.Equal(Name, exported.GetSlot(0).Name);
            Ff7Progress restored = Ff7NativeSaveCodec.ImportProgress(exported.GetSlot(0), native.Progress.InitialKernelData);
            Ff7CharacterState cloud = restored.Characters.Single(character => character.Id == 0);
            Assert.Equal((Name, 19, 456, 27, 789u), (cloud.Name, cloud.Level, cloud.HitPoints, cloud.MagicPoints, cloud.Experience));
            Assert.Equal((63, 2, 1), ((int)cloud.NativeRecord[2], (int)cloud.NativeRecord[28], (int)cloud.NativeRecord[29]));
            Assert.Equal(native.Progress.Party, restored.Party);
            Assert.Equal(native.Progress.Gil, restored.Gil);
            Assert.Equal(originalCombined, File.ReadAllBytes(store.GetPath(1)));
            Assert.Equal(combined.Ff8Payload, store.LoadFf7(1).Ff8Payload);
            Assert.Equal("Guest", store.LoadFf7(1).CharacterNameOverrides![0]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Autoplay_saves_the_guest_revision_owned_by_each_native_checkpoint()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select installed original FFVIII resources.");
        using GameAssets assets = new(root!);
        Ff7SessionSave native = CrossoverSaveAdapterTests.Ff7Fixture();
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff7, Ff7 = native }, GameplaySaveSessionLoaderTests.Document(assets, world: false));
        Ff7Scene scene = CreateTitle(envelope);
        using PcmAudioOutput audio = new();
        Set(scene, "audioOutput", audio);
        CrossoverSuspendedGuestState guests = new(envelope);
        Set(scene, "suspendedGuests", guests);
        CrossoverGuestFieldVitals guest = new(guests, [new(0, 0)], assets.ReadNewGameCharacterVitals);
        ushort originalHp = guest.Read().Hp;
        guest.SubtractHitPoints(1);
        Invoke(scene, "RememberAutoPlayCheckpoint", native);
        guest.SubtractHitPoints(1);

        string directory = Directory.CreateTempSubdirectory("memoria-ff7-guest-checkpoint-").FullName;
        try
        {
            string path = Path.Combine(directory, "current.ffsave");
            scene.ConfigureAutoPlayCheckpoint(path);
            Invoke(scene, "SaveAutoPlayCheckpoint", native);
            Assert.Equal(originalHp - 1, ReadHp(path));
            string choice = Assert.IsType<string>(Invoke(scene, "SaveAutoPlayChoiceCheckpoint", "branch", native));
            Assert.Equal(originalHp - 2, ReadHp(choice));
            Ff7SessionSave current = native with { Progress = native.Progress with { Gil = 124 } };
            Invoke(scene, "SaveAutoPlayCheckpoint", current);
            Assert.Equal(originalHp - 2, ReadHp(path));
            Assert.Equal(124u, CrossoverSaveAdapter.ReadEnvelope(path)!.Ff7!.Progress.Gil);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        static ushort ReadHp(string path) => CrossoverSaveAdapter.ReadFf8(CrossoverSaveAdapter.ReadEnvelope(path)!).Characters.Records[0].HitPoints.Minimum;
    }

    [Fact]
    public void Ff7_folder_selection_keeps_native_banks_separate_from_isolated_memoria_slots()
    {
        string temporary = Path.Combine(Path.GetTempPath(), "memoria-ff7-save-routing-" + Guid.NewGuid().ToString("N"));
        string original = Path.Combine(temporary, "native");
        Directory.CreateDirectory(original);
        try
        {
            PlayerSaveStore store = new(Path.Combine(temporary, "checkpoint.ffsave"), directory: Path.Combine(temporary, "player"), discoverOriginalSaves: false, game: SessionGame.Ff7);
            Assert.Null(store.OriginalDirectory);
            Assert.Empty(store.OriginalDirectoryCandidates);
            Assert.Throws<InvalidOperationException>(() => store.GetPath(101));
            store.SetOriginalDirectory(original);
            Assert.Equal(original, store.OriginalDirectory);
            Assert.Equal(Path.Combine(original, "save00.ff7"), store.GetPath(101));
            Assert.Equal(Path.Combine(original, "save04.ff7"), store.GetPath(175));
            Assert.Equal(Path.Combine(original, "save05.ff7"), store.GetPath(176));
            Assert.Equal(Path.Combine(original, "save09.ff7"), store.GetPath(250));
            Assert.Equal(Path.Combine(temporary, "player", "ff7"), Path.GetDirectoryName(store.GetPath(1)));
            Assert.Empty(Directory.EnumerateFiles(original));
        }
        finally
        {
            Directory.Delete(temporary, recursive: true);
        }
    }

    [Theory]
    [InlineData("3837340")]
    [InlineData("39140")]
    public void Steam_discovery_finds_manual_banks_for_the_selected_release(string product)
    {
        string temporary = Directory.CreateTempSubdirectory("memoria-ff7-steam-saves-").FullName;
        try
        {
            string appData = Path.Combine(temporary, "appdata");
            string documents = Path.Combine(temporary, "documents");
            string currentRoot = Path.Combine(appData, "FINAL FANTASY VII Steam Edition");
            string legacyRoot = Path.Combine(documents, "Square Enix", "FINAL FANTASY VII Steam");
            string current = Directory.CreateDirectory(Path.Combine(currentRoot, "76561198000000000")).FullName;
            string legacy = Directory.CreateDirectory(Path.Combine(legacyRoot, "user_123")).FullName;
            string otherProfile = Directory.CreateDirectory(Path.Combine(currentRoot, "76561198000000001")).FullName;
            string unrelated = Directory.CreateDirectory(Path.Combine(currentRoot, "backup")).FullName;
            string legacyBackup = Directory.CreateDirectory(Path.Combine(legacyRoot, "backup")).FullName;
            byte[] bank = Ff7NativeSaveBank.Create().Encode();
            PutNativeSlot(bank, 0, 1);
            File.WriteAllBytes(Path.Combine(current, "save09.ff7"), bank);
            File.WriteAllBytes(Path.Combine(legacy, "save09.ff7"), bank);
            File.WriteAllBytes(Path.Combine(otherProfile, "save10.ff7"), bank);
            File.WriteAllBytes(Path.Combine(unrelated, "save09.ff7"), bank);
            File.WriteAllBytes(Path.Combine(legacyBackup, "save09.ff7"), bank);

            string steamApps = Path.Combine(temporary, "steamapps");
            string selected = Path.Combine(steamApps, "common", "Selected game");
            Directory.CreateDirectory(Path.Combine(selected, "ff7", "workingdir", "data"));
            Assert.Empty(OriginalSaveLocation.FindFf7Candidates(selected, documents, appData));
            File.WriteAllText(Path.Combine(steamApps, $"appmanifest_{product}.acf"), $"\"AppState\" {{ \"appid\" \"{product}\" \"installdir\" \"Selected game\" }}");

            string found = Assert.Single(OriginalSaveLocation.FindFf7Candidates(selected, documents, appData));
            Assert.Equal(product == "3837340" ? current : legacy, found);
            PlayerSaveStore store = new(Path.Combine(temporary, "checkpoint.ffsave"), directory: Path.Combine(temporary, "player"), originalDirectory: found, discoverOriginalSaves: false, gameDirectory: selected, game: SessionGame.Ff7);
            PlayerSaveMenu menu = new(store);
            menu.Open(PlayerSaveMenuMode.Load);
            Assert.True(menu.SelectBank(2));
            PlayerSaveEntry entry = Assert.Single(menu.Entries, entry => entry.CanLoad);
            Assert.Equal(236, entry.Slot);
            Assert.Equal(TimeSpan.FromSeconds(42), entry.PlayTime);
            Assert.Equal(bank, File.ReadAllBytes(store.GetPath(entry.Slot)));

            if (product == "3837340")
            {
                File.WriteAllBytes(Path.Combine(otherProfile, "save00.ff7"), bank);
                Assert.Equal(new[] { current, otherProfile }, OriginalSaveLocation.FindFf7Candidates(selected, documents, appData));
            }
        }
        finally
        {
            Directory.Delete(temporary, recursive: true);
        }
    }

    [Fact]
    public void Original_bank_page_keeps_slot_diagnostics_and_reads_replaced_files_on_refresh()
    {
        string directory = Directory.CreateTempSubdirectory("memoria-ff7-save-page-").FullName;
        try
        {
            PlayerSaveStore store = new(Path.Combine(directory, "checkpoint.ffsave"), directory: directory, originalDirectory: directory, game: SessionGame.Ff7);
            byte[] data = Ff7NativeSaveBank.Create().Encode();
            PutNativeSlot(data, 0, 1);
            PutNativeSlot(data, 1, 2);
            PutNativeSlot(data, 2, 1);
            data[Ff7NativeSaveBank.HeaderSize + 2 * Ff7NativeSaveSlot.Size + 4] ^= 0x20;
            string path = store.GetPath(101);
            File.WriteAllBytes(path, data);
            File.WriteAllBytes(store.GetPath(116), [0x00]);

            IReadOnlyList<PlayerSaveEntry> rows = store.ReadEntries(1, includeQuick: false);
            Assert.Equal(Enumerable.Range(101, 75), rows.Select(row => row.Slot));
            Assert.True(rows[0].CanLoad);
            Assert.Equal(TimeSpan.FromSeconds(42), rows[0].PlayTime);
            Assert.False(rows[1].CanLoad);
            Assert.True(rows[1].CanCopy);
            Assert.Contains("unsupported", rows[1].Details);
            Assert.False(rows[2].CanCopy);
            Assert.Contains("checksum", rows[2].Details);
            Assert.Equal("Empty", rows[3].Details);
            Assert.Equal("save.slot.unavailable", rows[15].DetailsSystemId);
            Assert.Equal("Empty", rows[30].Details);

            string replacement = path + ".replacement";
            File.WriteAllBytes(replacement, Ff7NativeSaveBank.Create().Encode());
            File.SetLastWriteTimeUtc(replacement, File.GetLastWriteTimeUtc(path));
            File.Move(replacement, path, overwrite: true);
            Assert.Equal("Empty", store.ReadEntries(1, includeQuick: false)[0].Details);
            Assert.True(rows[0].CanLoad);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void PutNativeSlot(byte[] bank, int index, ushort module)
    {
        Span<byte> slot = bank.AsSpan(Ff7NativeSaveBank.HeaderSize + index * Ff7NativeSaveSlot.Size, Ff7NativeSaveSlot.Size);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(slot[0x24..], 42);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(slot[0xB94..], module);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(slot, Ff7NativeSaveSlot.ComputeChecksum(slot));
    }

    private static void Sample(Ff7Scene scene, params Keys[] keys)
    {
        scene.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 60)), new KeyboardState(keys));
    }

    private static Ff7Scene CreateTitle(CombinedSessionSave envelope)
    {
        Ff7Scene scene = (Ff7Scene)RuntimeHelpers.GetUninitializedObject(typeof(Ff7Scene));
        Set(scene, "sharedInput", new KeyboardInput { Profile = ControlsProfile.CreateDefault().WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Keys.J], []), replaceConflicts: true) });
        Set(scene, "sharedClock", new GameplayClock());
        Set(scene, "soundChannels", new Ff7SoundChannels());
        Set(scene, "samples", new Ff7ExternalSampleCache());
        Set(scene, "movieSkipGesture", new MovieSkipGesture());
        Set(scene, "noticeWindow", new NoticeWindow());
        Set(scene, "envelope", envelope);
        Set(scene, "suspendedGuests", new CrossoverSuspendedGuestState(envelope));
        return scene;
    }

    private static void Set(Ff7Scene scene, string name, object value)
    {
        typeof(Ff7Scene).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(scene, value);
    }

    private static object? Invoke(Ff7Scene scene, string name, params object[] arguments)
    {
        return typeof(Ff7Scene).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(scene, arguments);
    }
}
