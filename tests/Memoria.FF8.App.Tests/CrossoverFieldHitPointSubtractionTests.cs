using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverFieldHitPointSubtractionTests(ITestOutputHelper output)
{
    [Fact]
    public void Field_subtraction_publishes_the_bound_guest_row_without_the_additive_maximum_cap()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select installed original FFVIII resources.");
        using GameAssets game = new(root!);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(vitals) };
        NativeCharacterVital[] rows = document.Characters.Records.ToArray();
        rows[0] = rows[0] with { HitPoints = new(1, 1), Status = 0x10, BonusSources = null };
        rows[1] = rows[1] with { BonusSources = null };
        document = document with { Characters = document.Characters with { Records = rows } };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        byte[] original = payload.ToArray();
        CombinedSessionSave envelope = new() { ActiveGame = SessionGame.Ff8, Ff8Payload = original, Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombatBindings = [new(0, 0)] };
        CrossoverSuspendedGuestState owner = new(envelope);
        CrossoverGuestFieldVitals guest = new(owner, envelope.GetMixedCombatBindings(), () => vitals);

        IReadOnlyList<Ff7GuestFieldVitalsView> initial = guest.ReadAll();
        Assert.Same(initial, guest.ReadAll());
        Assert.Equal((ushort)1, Assert.Single(initial).Hp);
        envelope.MixedCombatBindings![0] = new(1, 0);
        CrossoverGuestFieldVitals candidate = new(owner, envelope.GetMixedCombatBindings(), () => vitals);
        Assert.Equal(1, candidate.Read().StoryCharacter);
        Assert.Equal(0, guest.Read().StoryCharacter);
        CrossoverSuspendedGuestState.PreparedEdit discarded = owner.Fork();
        CrossoverGuestFieldVitals discardedGuest = new(discarded.State, envelope.GetMixedCombatBindings(), () => vitals);
        discardedGuest.SubtractHitPoints(1, 501);
        Assert.Equal((ushort)0, discardedGuest.Read().Hp);
        Assert.Equal((ushort)1, guest.Read().Hp);
        original[0] = 0;
        CombinedSessionSave unchanged = owner.Capture(envelope);
        Assert.Equal(payload.ToArray(), unchanged.Ff8Payload);
        unchanged.Ff8Payload![0] = 0;
        Assert.Equal(payload.ToArray(), owner.Capture(envelope).Ff8Payload);
        Assert.Equal(0, owner.Revision);

        candidate.SubtractHitPoints(0, 501);
        Assert.Equal((ushort)1, guest.Read().Hp);
        candidate.SubtractHitPoints(1, 501);
        Assert.Equal((ushort)0, guest.Read().Hp);
        Assert.Equal((ushort)0, candidate.Read().Hp);
        guest.AddHitPoints(0, 1);
        Assert.Equal((ushort)1, guest.Read().Hp);
        guest.SubtractHitPoints(0, short.MinValue);
        Assert.Equal((ushort)32769, guest.Read().Hp);
        Assert.Equal(3, owner.Revision);
        GameplaySaveComponentDocument updated = new CrossoverSuspendedGuestState(owner.Capture(envelope)).Read();
        Assert.Equal((ushort)32769, updated.Characters.Records[0].HitPoints.Minimum);
        rows[0] = rows[0] with { HitPoints = new(32769, 32769) };
        Assert.Equal(JsonSerializer.Serialize(document), JsonSerializer.Serialize(updated));
        guest.SubtractHitPoints(0, 1);
        Assert.Equal((ushort)0, guest.Read().Hp);
    }

    [Fact]
    public void Battle_prepared_state_can_adopt_a_field_edit_before_either_owner_is_published()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select installed original FFVIII resources.");
        using GameAssets game = new(root!);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false);
        CombinedSessionSave baseline = CrossoverSaveAdapter.WithFf8(new(), document);
        CrossoverSuspendedGuestState owner = new(baseline);
        CrossoverGuestFieldVitals live = new(owner, [new(0, 0)], game.ReadNewGameCharacterVitals);
        ushort originalHp = live.Read().Hp;
        Assert.True(originalHp > 2);

        GameplaySaveComponentDocument rewarded = owner.Read() with { Economy = owner.Read().Economy with { Gil = 124 } };
        CombinedSessionSave encodedReward = CrossoverSaveAdapter.WithFf8(baseline, rewarded);
        byte[] encoded = encodedReward.Ff8Payload!;
        CrossoverSuspendedGuestState.PreparedEdit battle = owner.Prepare(owner.Revision, rewarded, encoded);
        byte[] expected = encoded.ToArray();
        encoded[0] = 0;
        Assert.Equal(expected, battle.State.Capture(baseline).Ff8Payload);

        CrossoverSuspendedGuestState.PreparedEdit entry = battle.State.Fork();
        CrossoverGuestFieldVitals guest = new(entry.State, [new(0, 0)], game.ReadNewGameCharacterVitals);
        guest.SubtractHitPoints(1);
        Assert.Equal(originalHp - 1, guest.Read().Hp);
        guest.SubtractHitPoints(1);
        entry.Commit();
        Assert.Equal(originalHp, live.Read().Hp);
        Assert.Equal(document.Economy.Gil, owner.Read().Economy.Gil);
        battle.Commit();
        Assert.Equal(originalHp - 2, live.Read().Hp);
        GameplaySaveComponentDocument restored = CrossoverSaveAdapter.ReadFf8(owner.Capture(baseline));
        Assert.Equal(124u, restored.Economy.Gil);
        Assert.Equal(originalHp - 2, restored.Characters.Records[0].HitPoints.Minimum);
    }

    [Fact]
    public void Economy_edits_keep_guest_vitals_cached_and_renames_refresh_party_views()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(root), "Select installed original FFVIII resources.");
        using GameAssets game = new(root!);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false);
        CrossoverSuspendedGuestState owner = new(CrossoverSaveAdapter.WithFf8(new(), document));
        int restored = 0;
        CrossoverGuestFieldVitals guest = new(owner, [new(0, 0)], ReadInstalled);
        IReadOnlyList<Ff7GuestFieldVitalsView> original = guest.ReadAll();
        GameplaySaveComponentDocument current = owner.Read();
        owner.Commit(owner.Revision, current with { Economy = current.Economy with { Gil = 124 } });
        Assert.Same(original, guest.ReadAll());
        Assert.Equal(1, restored);

        current = owner.Read();
        GameplaySaveProgression progression = current.Progression!;
        GameplaySaveSceneFacts scene = progression.SceneFacts!;
        Dictionary<int, string> names = new(scene.Names) { [GameNames.CharacterSubject(0)] = "Renamed" };
        owner.Commit(owner.Revision, current with { Progression = progression with { SceneFacts = scene with { Names = names } } });
        Assert.Equal("Renamed", guest.Read().Name);
        Assert.Equal(1, restored);
        guest.AddHitPoints(0, -1);
        Assert.Equal(Assert.Single(original).Hp - 1, guest.Read().Hp);
        Assert.Equal(1, restored);

        current = owner.Read();
        progression = current.Progression!;
        GameplayPreferences preferences = progression.Rules.Preferences;
        owner.Commit(owner.Revision, current with { Progression = progression with { Rules = progression.Rules with { Preferences = preferences with { Tuning = preferences.Tuning with { LevelBasedStatBonuses = !preferences.Tuning.LevelBasedStatBonuses } } } } });
        Assert.Equal("Renamed", guest.Read().Name);
        Assert.Equal(2, restored);

        NativeCharacterVitals ReadInstalled()
        {
            restored++;
            return game.ReadNewGameCharacterVitals();
        }
    }

    [Fact]
    public void Field_hp_edit_allocates_only_changed_rows_and_durable_capture_keeps_the_latest_revision()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(root), "Select installed original FFVIII resources.");
        using GameAssets game = new(root!);
        NativeCharacterVitals installed = game.ReadNewGameCharacterVitals();
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(installed) };
        CombinedSessionSave baseline = CrossoverSaveAdapter.WithFf8(new(), document);
        CrossoverSuspendedGuestState owner = new(baseline);
        CrossoverGuestFieldVitals guest = new(owner, [new(0, 0)], () => installed);
        CrossoverSuspendedGuestState.PreparedEdit stale = owner.Prepare(owner.Revision, owner.Read() with { Economy = owner.Read().Economy with { Gil = 50 } });
        int initialHp = guest.Read().Hp;
        guest.AddHitPoints(0, -1);
        Assert.Throws<InvalidOperationException>(stale.Commit);
        Assert.NotEqual(50u, owner.Read().Economy.Gil);
        guest.AddHitPoints(0, 1);

        CombinedSessionSave legacy = baseline;
        void LegacyEdit(short amount)
        {
            GameplaySaveComponentDocument source = CrossoverSaveAdapter.ReadFf8(legacy);
            NativeCharacterVitals vitals = source.RestoreCharacterVitals(installed);
            NativeCharacterVital[] rows = source.Characters.Records.ToArray();
            ushort hp = checked((ushort)Math.Clamp(rows[0].HitPoints.Minimum + amount, 0, CrossoverGuestRecord.MaximumHitPoints(vitals, 0, 0)));
            rows[0] = rows[0] with { HitPoints = new(hp, hp) };
            legacy = CrossoverSaveAdapter.WithFf8(legacy, source with { Characters = source.Characters with { Records = rows } });
        }

        LegacyEdit(-1);
        LegacyEdit(1);
        const int Edits = 20;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < Edits; index++)
        {
            LegacyEdit(index % 2 == 0 ? (short)-1 : (short)1);
        }
        long legacyPerEdit = (GC.GetAllocatedBytesForCurrentThread() - start) / Edits;

        start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < Edits; index++)
        {
            guest.AddHitPoints(0, index % 2 == 0 ? (short)-1 : (short)1);
        }
        long currentPerEdit = (GC.GetAllocatedBytesForCurrentThread() - start) / Edits;
        Assert.True(currentPerEdit < legacyPerEdit / 10);
        Assert.Equal(initialHp, guest.Read().Hp);

        guest.AddHitPoints(0, -1);
        CombinedSessionSave cold = owner.Capture(baseline);
        Assert.Equal(initialHp - 1, new CrossoverSuspendedGuestState(cold).Read().Characters.Records[0].HitPoints.Minimum);
        output.WriteLine($"Allocated bytes per HP edit: {legacyPerEdit} before and {currentPerEdit} after. FFVIII payload: {baseline.Ff8Payload!.Length} bytes before and {cold.Ff8Payload!.Length} after.");
    }
}
