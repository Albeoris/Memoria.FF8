using System.Collections.Immutable;
using Memoria.FF7.Events;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverSaveAdapterTests
{
    [Fact]
    public void Disabled_roster_removes_all_five_crossover_mappings_and_reduces_idle_combat_bindings()
    {
        CharacterAppearanceMapping[] mappings = Enumerable.Range(4, 7).Select(character => new CharacterAppearanceMapping(SessionGame.Ff7, character - 4, SessionGame.Ff8, character, "test")).ToArray();
        Ff7MixedCombatBinding native = new(0, 4);
        CombinedSessionSave save = new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff8Payload = [1, 2, 3],
            Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec,
            Mappings = mappings,
            MixedCombatBindings = [native, new(2, 6), new(6, 10)],
            CharacterNameOverrides = new() { [0] = "Cloud" }
        };

        Assert.Same(save, CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(save, extendedRosterEnabled: true));
        CombinedSessionSave disabled = CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(save, extendedRosterEnabled: false);
        disabled.Validate();
        Assert.Equal(mappings[..2], disabled.Mappings);
        Assert.Equal(native, disabled.MixedCombat);
        Assert.Null(disabled.MixedCombatBindings);
        Assert.Same(save.Ff8Payload, disabled.Ff8Payload);
        Assert.Same(save.CharacterNameOverrides, disabled.CharacterNameOverrides);
        Assert.Same(disabled, CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(disabled, extendedRosterEnabled: true));
    }

    [Fact]
    public void Disabled_roster_removes_future_mappings_and_keeps_the_active_guest_encounter_owner()
    {
        Ff7BattleGuestVitalsBinding owner = new(Guid.NewGuid(), new string('A', 64), 0, 0, 6, 6, 100, 100, 5, 0, 0, 0);
        Ff7BattleSnapshot battle = new(1, 0, 0, 0, [], new([]), new([], [], [], []), [], GuestVitals: owner);
        CombinedSessionSave save = new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff8Payload = [1, 2, 3],
            Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec,
            Ff7 = Ff7Fixture() with { Battle = battle },
            Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 6, "test")],
            MixedCombat = new(0, 6),
            MixedBattlePayload = [4, 5, 6]
        };

        CombinedSessionSave disabled = CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(save, extendedRosterEnabled: false);
        Assert.Empty(disabled.Mappings);
        Assert.Same(save.MixedCombat, disabled.MixedCombat);
        Assert.Same(save.MixedBattlePayload, disabled.MixedBattlePayload);
        Assert.Same(battle, disabled.Ff7!.Battle);

        CombinedSessionSave settled = disabled with { Ff7 = disabled.Ff7 with { Battle = null }, MixedBattlePayload = null };
        Assert.Empty(CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(settled, extendedRosterEnabled: false).GetMixedCombatBindings());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FF7_debug_state_handoff_uses_its_own_loader_regardless_of_argument_order(bool stateFirst)
    {
        string path = Path.GetFullPath("standalone-ff7.ffsave");
        string[] arguments = stateFirst ? ["--state", path, "--ff7-debug"] : ["--ff7-debug", "--state", path];
        LaunchOptions options = PlayerStateLoader.Parse(arguments);
        Assert.True(options.Ff7Debug);
        Assert.Equal(path, options.CrossoverStatePath);
        Assert.Null(options.StatePath);
        Assert.Equal(SceneKind.Title, options.InitialState.Scene);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FF8_slots_display_active_FF7_envelopes_and_reject_implicit_world_loading(bool suspendedFf8)
    {
        string directory = Path.Combine(Path.GetTempPath(), "Memoria-crossover-isolation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            PlayerSaveStore store = new(Path.Combine(directory, "checkpoint"), directory, discoverOriginalSaves: false);
            CombinedSessionSave combined = new()
            {
                ActiveGame = SessionGame.Ff7,
                Ff7 = Ff7Fixture(),
                Ff8Payload = suspendedFf8 ? [9, 8, 7] : null,
                Ff8PayloadFormat = suspendedFf8 ? "opaque-test-payload" : null,
                Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 0, Ff7ModelAppearance.StandardFieldSquallProfileVersion)]
            };
            CombinedSessionCodec.Save(store.GetPath(1), combined);
            byte[] before = File.ReadAllBytes(store.GetPath(1));
            PlayerSaveEntry entry = Assert.Single(store.ReadEntries(false), item => item.Slot == 1);
            Assert.False(entry.CanLoad);
            Assert.False(entry.CanCopy);
            Assert.Null(entry.DetailsSystemId);
            Assert.Equal(SessionGame.Ff7, entry.ActiveGame);
            Assert.Contains("FFVII", entry.Details);
            Assert.NotNull(entry.SavedAt);
            Assert.NotNull(entry.PlayTime);
            Assert.Throws<InvalidDataException>(() => store.Load(1));
            Assert.Equal(before, File.ReadAllBytes(store.GetPath(1)));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void FF7_load_menu_uses_its_own_namespace_without_an_active_FF8_continuation()
    {
        string directory = Path.Combine(Path.GetTempPath(), "Memoria-ff7-own-load-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            PlayerSaveStore ff8 = new(Path.Combine(directory, "checkpoint"), directory, discoverOriginalSaves: false);
            PlayerSaveStore ff7 = new(Path.Combine(directory, "checkpoint"), directory, discoverOriginalSaves: false, game: SessionGame.Ff7);
            CombinedSessionSave saved = new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() };
            ff7.SaveFf7(1, saved);
            PlayerSaveEntry own = Assert.Single(ff7.ReadEntries(false), entry => entry.Slot == 1);
            Assert.True(own.CanLoad);
            Assert.True(own.CanCopy);
            Assert.False(Assert.Single(ff8.ReadEntries(false), entry => entry.Slot == 1).CanLoad);
            PlayerSaveMenu menu = new(ff7);
            menu.Open(PlayerSaveMenuMode.Load);
            int loaded = -1;
            menu.Update(new InputFrame(0, 0, true, false, false, false), _ => Assert.Fail("Unexpected save."), slot => loaded = slot);
            Assert.Equal(1, loaded);
            Assert.False(menu.IsOpen);
            Assert.Equal(SessionGame.Ff7, ff7.LoadFf7(1).ActiveGame);
            Assert.Null(ff7.LoadFf7(1).Ff8Payload);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
    [Fact]
    public void Quick_list_reclassifies_same_size_corruption_and_replacement_with_the_old_timestamp()
    {
        string directory = Directory.CreateTempSubdirectory("memoria-quick-revision-").FullName;
        try
        {
            PlayerSaveStore store = new(Path.Combine(directory, "checkpoint"), directory, discoverOriginalSaves: false, game: SessionGame.Ff7);
            CombinedSessionSave stage = new() { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() };
            store.SaveFf7(0, stage);
            string older = store.GetPath(0);
            store.SaveFf7(0, stage);
            string newest = store.GetPath(0);
            Assert.All(store.ReadQuickEntries(), row => Assert.True(row.CanLoad));

            byte[] pristine = File.ReadAllBytes(newest);
            DateTime stamp = File.GetLastWriteTimeUtc(newest);
            byte[] corrupt = pristine.ToArray();
            corrupt["MEMORIA-CROSSOVER\0"u8.Length + sizeof(int)] ^= 1;
            File.WriteAllBytes(newest, corrupt);
            File.SetLastWriteTimeUtc(newest, stamp);
            IReadOnlyList<PlayerSaveEntry> rows = store.ReadQuickEntries();
            Assert.Equal(new[] { 0, -1 }, rows.Select(row => row.Slot));
            Assert.Equal("save.slot.unavailable", rows[0].DetailsSystemId);
            Assert.True(rows[1].CanLoad);
            Assert.Throws<InvalidDataException>(() => store.LoadFf7(0));

            string replacement = newest + ".replacement";
            File.WriteAllBytes(replacement, pristine);
            File.SetLastWriteTimeUtc(replacement, stamp);
            File.Move(replacement, newest, overwrite: true);
            Assert.True(store.ReadQuickEntries()[0].CanLoad);
            File.Delete(newest);
            Assert.True(Assert.Single(store.ReadQuickEntries()).CanLoad);
            Assert.Equal(older, store.GetPath(0));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    internal static Ff7SessionSave Ff7Fixture()
    {
        FieldMachine machine = new(new FieldProgram([0, 0x5F, 0x12, 1], [new ushort[32]]));
        machine.Initialize();
        return new()
        {
            ResourceProfile = "fixture",
            Language = "en",
            FieldName = "md1stin",
            Progress = new()
            {
                InitialKernelData = [1],
                Characters = [new(0, "Cloud", 6, 100, 314, 54, new byte[132])],
                Party = [0, 255, 255],
                Inventory = [new(0, 2)],
                Materia = [],
                Gil = 240
            },
            Vm = machine.Capture(),
            Process = new()
        };
    }

    [Fact]
    public void Active_ffviii_save_publishes_the_current_atb_preference_after_importing_a_legacy_override()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        CombinedSessionSave legacy = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff7 = Ff7Fixture(),
            TurnBasedBattle = true
        }, document);
        GameState restored = GameplaySaveSessionLoader.Restore(CrossoverSaveAdapter.ReadFf8ForResume(legacy), assets.GameDirectory, assets);
        Assert.Equal(BattleAtbMode.TurnBased, restored.GameplayPreferences.AtbMode);
        GameSession session = new(restored);
        using GameWorld world = new(session, assets.GameDirectory, sharedAssets: assets);
        world.EnsureField();
        session.SetGameplayPreferences(restored.GameplayPreferences with { AtbMode = BattleAtbMode.Normal });
        CombinedSessionSave active = CrossoverSaveAdapter.ConsumeActiveFf8AtbOverride(legacy);
        CombinedSessionSave saved = CrossoverSaveAdapter.WithFf8(active, world.CaptureGameplaySave());
        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, saved);
        stream.Position = 0;
        CombinedSessionSave cold = CombinedSessionCodec.Read(stream);

        Assert.Null(cold.TurnBasedBattle);
        Assert.Equal(BattleAtbMode.Normal, CrossoverSaveAdapter.ReadFf8ForResume(cold).Progression!.Rules.Preferences.AtbMode);
        Assert.Equal(legacy.Ff7!.Progress.Gil, cold.Ff7!.Progress.Gil);
        CombinedSessionSave dormant = legacy with { ActiveGame = SessionGame.Ff7 };
        Assert.Same(dormant, CrossoverSaveAdapter.ConsumeActiveFf8AtbOverride(dormant));
    }

    [Fact]
    public void Opened_combined_quick_save_restores_both_worlds_from_the_selected_revision()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        Ff7SessionSave native = Ff7Fixture();
        CombinedSessionSave first = CrossoverSaveAdapter.WithFf8(new()
        {
            ActiveGame = SessionGame.Ff8,
            Ff7 = native,
            Mappings = CharacterMappingAssociations.Assign([], 0, 0),
            TurnBasedBattle = true
        }, document);
        CombinedSessionSave second = CrossoverSaveAdapter.WithFf8(first with { Ff7 = native with { Progress = native.Progress with { Gil = 124 } }, Mappings = [], TurnBasedBattle = false }, document with { Economy = document.Economy with { Gil = 125 } });
        string directory = Directory.CreateTempSubdirectory("memoria-ff8-pinned-quick-save-").FullName;
        try
        {
            PlayerSaveStore store = new(Path.Combine(directory, "diagnostic.ff8"), directory, discoverOriginalSaves: false);
            store.SetQuickSaveCount(2);
            WriteQuick(first);
            string pinned = store.GetPath(0);
            using FileStream selected = File.OpenRead(pinned);
            WriteQuick(second);
            Assert.NotEqual(pinned, store.GetPath(0));
            (GameState state, CombinedSessionSave? retained) = CrossoverSaveAdapter.ReadFf8PlayerSelection(selected,
                envelope => GameplaySaveSessionLoader.Restore(CrossoverSaveAdapter.ReadFf8ForResume(envelope), assets.GameDirectory, assets),
                () => throw new InvalidOperationException("The selected combined quick save must supply its own FFVIII continuation."));

            Assert.Equal(document.Economy.Gil, state.Economy!.Gil);
            Assert.Equal(BattleAtbMode.TurnBased, state.GameplayPreferences.AtbMode);
            Assert.Equal(native.Progress.Gil, retained!.Ff7!.Progress.Gil);
            Assert.Equal(first.Mappings, retained.Mappings);
            Assert.Equal(first.Ff8Payload, retained.Ff8Payload);

            void WriteQuick(CombinedSessionSave save)
            {
                GameSession state = new(new GameState { Scene = SceneKind.Field });
                store.Save(0, state, writeGameplay: (path, _, _) =>
                {
                    CombinedSessionCodec.Save(path, save);
                    return state.State;
                }, combinedSession: true);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combined_player_slot_preserves_native_FF8_components_and_uses_the_normal_loader(bool world)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        using BattleAssets battleAssets = new(assets.GameDirectory);
        int borrowedWeapon = battleAssets.WeaponDefinitions.First(weapon => weapon.CharacterId == 8).Id;
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world) with
        {
            BattleLoadouts = new()
            {
                Characters = ImmutableSortedDictionary<int, BattleCharacterLoadoutOverride>.Empty
                    .Add(0, new() { WeaponId = borrowedWeapon, LimitFamilies = [] })
                    .Add(8, new() { LimitFamilies = [BattleLimitFamily.Combine, BattleLimitFamily.Duel, BattleLimitFamily.Slot] })
            }
        };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave combined = new() { ActiveGame = SessionGame.Ff8, Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec };
        CombinedSessionSave staleMapping = combined with { Mappings = [new(SessionGame.Ff7, 0, SessionGame.Ff8, 6, "test")] };
        Assert.Empty(CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(staleMapping).Mappings);
        string directory = Path.Combine(Path.GetTempPath(), "Memoria-crossover-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            PlayerSaveStore store = new(Path.Combine(directory, "diagnostic.ff8"), directory, discoverOriginalSaves: false, loadMemoria: path => PlayerStateLoader.Load(path, sharedAssets: assets));
            string path = store.GetPath(1);
            CombinedSessionCodec.Save(path, combined);
            CombinedSessionSave restored = Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(path));
            Assert.Equal(combined.Ff8Payload, restored.Ff8Payload);
            Assert.Equal(document.Resume, CrossoverSaveAdapter.ReadFf8(restored).Resume);
            GameState state = store.Load(1);
            Assert.Equal(world ? SceneKind.WorldMap : SceneKind.Field, state.Scene);
            Assert.Equal(document.Economy.Gil, state.Economy!.Gil);
            Assert.Equal(borrowedWeapon, state.BattleLoadouts!.Get(0)!.WeaponId);
            Assert.Empty(state.BattleLoadouts.Get(0)!.LimitFamilies!);
            Assert.Equal(document.Characters.Records[0].Weapon, state.CharacterVitals!.Records[0].Weapon);
            PlayerSaveEntry entry = Assert.Single(store.ReadEntries(false), item => item.Slot == 1);
            Assert.True(entry.CanLoad);
            Assert.Equal(document.Progression!.Clocks.Playtime!.Seconds, entry.PlayTime!.Value.TotalSeconds);
            CombinedSessionSave ff7Active = combined with { ActiveGame = SessionGame.Ff7, Ff7 = Ff7Fixture() };
            CombinedSessionCodec.Save(path, ff7Active);
            CombinedSessionSave ff7Restored = Assert.IsType<CombinedSessionSave>(CrossoverSaveAdapter.ReadEnvelope(path));
            Assert.Equal(combined.Ff8Payload, ff7Restored.Ff8Payload);
            GameplaySaveComponentDocument dormant = CrossoverSaveAdapter.ReadFf8ForResume(ff7Restored with { TurnBasedBattle = true });
            Assert.Equal(borrowedWeapon, dormant.BattleLoadouts!.Get(0)!.WeaponId);
            Assert.Empty(dormant.BattleLoadouts.Get(0)!.LimitFamilies!);
            Assert.Equal([BattleLimitFamily.Combine, BattleLimitFamily.Duel, BattleLimitFamily.Slot], dormant.BattleLoadouts.Get(8)!.LimitFamilies!);
            Assert.Equal(document.Characters.Records[0].Weapon, dormant.Characters.Records[0].Weapon);
            PlayerSaveEntry ff7Entry = Assert.Single(store.ReadEntries(false), item => item.Slot == 1);
            Assert.False(ff7Entry.CanLoad);
            Assert.False(ff7Entry.CanCopy);
            Assert.Equal(SessionGame.Ff7, ff7Entry.ActiveGame);
            Assert.Contains("md1stin", ff7Entry.Details);
            Assert.Contains("Cloud", ff7Entry.Details);
            Assert.Null(ff7Entry.DetailsSystemId);
            Assert.NotNull(ff7Entry.PlayTime);
            Assert.Throws<InvalidDataException>(() => store.Load(1));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void MixedSettlementHistoryKeepsItsDistinctDurableAndLegacyHostOwners()
    {
        Ff7SessionSave host = Ff7Fixture();
        string hash = new('A', 64);
        Ff7BattleReceipt[] victories = Enumerable.Range(1, 32).Select(request => new Ff7BattleReceipt(2, request, (ushort)request, new(1, 2, 3, []))).ToArray();
        Ff7FieldBattleResultReceipt field = new(1, 33, 40, Ff7BattleOutcome.Defeat);
        Ff7WorldBattleResultReceipt world = new(2, 34, 41, Ff7BattleOutcome.Escaped);
        Ff7GuestBattleSettlementReceipt Guest(long generation, long request, int formation, Ff7BattleOutcome outcome = Ff7BattleOutcome.Victory)
            => new(Guid.NewGuid(), generation, request, formation, 0, 0, hash, hash, 100, hash) { Outcome = outcome };

        Ff7GuestBattleSettlementReceipt[] guests =
        [
            .. victories.Select(result => Guest(result.FieldGeneration, result.RequestId, result.Formation)).Reverse(),
            Guest(field.FieldGeneration, field.RequestId, field.Formation, field.Outcome),
            Guest(world.FieldGeneration, world.RequestId, world.Formation, world.Outcome),
            Guest(1, 35, 42, Ff7BattleOutcome.Escaped)
        ];
        CombinedSessionSave envelope = new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff8Payload = [1],
            Ff8PayloadFormat = "opaque-fixture",
            Ff7 = host with
            {
                FieldGeneration = 2,
                Progress = host.Progress with { CompletedBattles = victories, FieldBattleResults = [field], WorldBattleResults = [world] }
            },
            GuestBattleSettlements = guests
        };
        using MemoryStream bytes = new();
        CombinedSessionCodec.Write(bytes, envelope);
        bytes.Position = 0;
        CombinedSessionSave restored = CombinedSessionCodec.Read(bytes);
        Assert.Equal(guests, restored.GuestBattleSettlements);
        Assert.Single(restored.Ff7!.Progress.FieldBattleResults!);

        Assert.Throws<InvalidDataException>(() => (envelope with { GuestBattleSettlements = [guests[0] with { FormationId = 0 }] }).Validate());
        Assert.Throws<InvalidDataException>(() => (envelope with { GuestBattleSettlements = [guests[^3] with { Outcome = Ff7BattleOutcome.Escaped }] }).Validate());
        Assert.Throws<InvalidDataException>(() => (envelope with { GuestBattleSettlements = [guests[^2] with { FormationId = 0 }] }).Validate());
        Assert.Throws<InvalidDataException>(() => (envelope with { GuestBattleSettlements = [guests[0], guests[1] with { EncounterId = guests[0].EncounterId }] }).Validate());
        Assert.Throws<InvalidDataException>(() => (envelope with { GuestBattleSettlements = [guests[0], guests[0] with { EncounterId = Guid.NewGuid() }] }).Validate());
    }

    [Fact]
    public void Unknown_FF8_execution_contract_is_rejected_before_any_game_is_replaced()
    {
        CombinedSessionSave combined = new() { ActiveGame = SessionGame.Ff8, Ff8Payload = [1, 2, 3], Ff8PayloadFormat = "unsupported" };
        Assert.Throws<NotSupportedException>(() => CrossoverSaveAdapter.ReadFf8(combined));
    }

    [Fact]
    public void Fresh_FF7_campaign_retains_suspended_FF8_and_mappings_without_previous_native_receipts()
    {
        Ff7SessionSave fresh = Ff7Fixture();
        Ff7BattleReceipt victory = new(0, 1, 42, new(1, 2, 3, []));
        string hash = new('A', 64);
        CombinedSessionSave previous = new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff7 = fresh with { Progress = fresh.Progress with { CompletedBattles = [victory] } },
            Ff8Payload = [1, 2, 3],
            Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec,
            Mappings = CharacterMappingAssociations.Assign([], 0, 0),
            CharacterNameOverrides = new() { [0] = "Leon" },
            TurnBasedBattle = true,
            MixedCombat = new(0, 0),
            GuestBattleSettlements = [new(Guid.NewGuid(), victory.FieldGeneration, victory.RequestId, victory.Formation, 0, 0, hash, hash, 100, hash)]
        };
        previous.Validate();
        Assert.Throws<InvalidDataException>(() => (previous with { Ff7 = fresh }).Validate());

        CombinedSessionSave next = CrossoverSaveAdapter.WithNewFf7Campaign(previous, fresh);
        next.Validate();
        Assert.Same(fresh, next.Ff7);
        Assert.Same(previous.Ff8Payload, next.Ff8Payload);
        Assert.Same(previous.Mappings, next.Mappings);
        Assert.Same(previous.CharacterNameOverrides, next.CharacterNameOverrides);
        Assert.Equal(previous.TurnBasedBattle, next.TurnBasedBattle);
        Assert.Null(next.MixedCombat);
        Assert.Null(next.MixedBattlePayload);
        Assert.Null(next.GuestBattleSettlements);
        Assert.Single(previous.GuestBattleSettlements!);
    }
}
