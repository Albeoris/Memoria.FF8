using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuestLimitLearningTests
{
    [Fact]
    public void Learning_projection_preserves_unrelated_staged_owners_and_rejects_stale_source_bytes()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the original FFVIII installation.");
        using GameAssets game = new(directory!);
        GameplaySaveComponentDocument initialized = GameplaySaveSessionLoaderTests.Document(game, world: false);
        GameplaySaveComponentDocument original = initialized with { Limits = initialized.Limits with { SpecialMagicFlags = 0x80 }, Progression = initialized.Progression! with { Collections = initialized.Progression!.Collections with { ShotAvailability = 0x40 } } };
        GameplaySaveComponentDocument staged = original with { Economy = original.Economy with { Gil = original.Economy.Gil + 1 } };
        Guid encounter = Guid.NewGuid();
        CrossoverGuestLimitLearningSettlement learning = new(encounter, 0x40, 3, 0x80, 4);
        string before = JsonSerializer.Serialize(original);
        GameplaySaveComponentDocument applied = CrossoverBattleVitalsSettlement.ApplyLimitLearning(original, staged, learning, encounter, [2, 5]);
        Assert.Equal((byte)0x43, applied.Progression!.Collections.ShotAvailability);
        Assert.Equal((byte)0x84, applied.Limits.SpecialMagicFlags);
        Assert.Equal(staged.Economy, applied.Economy);
        Assert.Equal(before, JsonSerializer.Serialize(original));
        Assert.Throws<InvalidDataException>(() => CrossoverBattleVitalsSettlement.ApplyLimitLearning(original, staged, learning with { ShotBefore = 0 }, encounter, [2, 5]));
        Assert.Throws<InvalidDataException>(() => CrossoverBattleVitalsSettlement.ApplyLimitLearning(original, staged, learning with { SlotsBefore = 0 }, encounter, [2, 5]));
        Assert.Throws<InvalidDataException>(() => CrossoverBattleVitalsSettlement.ApplyLimitLearning(original, staged, learning, encounter, [2]));
        Assert.Throws<InvalidDataException>(() => CrossoverBattleVitalsSettlement.ApplyLimitLearning(original, staged, learning, Guid.NewGuid(), [2, 5]));
        Assert.Same(staged, CrossoverBattleVitalsSettlement.ApplyLimitLearning(original, staged, new(encounter), encounter, []));
        GameplaySaveComponentDocument borrowed = original with
        {
            BattleLoadouts = new() { Characters = ImmutableSortedDictionary<int, BattleCharacterLoadoutOverride>.Empty.Add(0, new() { LimitFamilies = [BattleLimitFamily.Shot, BattleLimitFamily.Slot] }) }
        };
        GameplaySaveComponentDocument borrowedResult = CrossoverBattleVitalsSettlement.ApplyLimitLearning(borrowed, staged, learning, encounter, [0]);
        Assert.Equal(applied.Progression!.Collections.ShotAvailability, borrowedResult.Progression!.Collections.ShotAvailability);
        Assert.Equal(applied.Limits.SpecialMagicFlags, borrowedResult.Limits.SpecialMagicFlags);
        Assert.Throws<InvalidDataException>(() => CrossoverBattleVitalsSettlement.ApplyLimitLearning(borrowed, staged, learning, encounter, [1]));
    }

    [Fact]
    public void Stock_discovery_and_completed_Limit_learning_survive_a_cold_guest_checkpoint()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Fire", 5, 4);
        CrossoverGuestHostActions provider = fixture.ProcessProvider;
        CrossoverGuestEncounter encounter = (CrossoverGuestEncounter)typeof(CrossoverGuestHostActions).GetField("encounter", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(provider)!;
        BattleAssets assets = (BattleAssets)typeof(CrossoverGuestHostActions).GetField("assets", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(provider)!;
        BattleNativeAction special = Assert.Single(assets.NativeActions, action => action is { Command: 16, ActionId: 51 });
        encounter.LimitLearning = encounter.LimitLearning.Dispatch(special);
        encounter.DiscoverDrawMagic(46);
        encounter.DiscoverDrawMagic(46);
        CrossoverGuestHostActionsSnapshot saved = provider.Capture();
        Assert.Equal((byte)1, saved.LimitLearning?.SlotsSetMask);
        Assert.Equal((byte)46, Assert.Single(saved.KnownDrawMagic));
        fixture.RestoreCapturedGuest(saved);
        CrossoverGuestHostActionsSnapshot restored = fixture.ProcessProvider.Capture();
        Assert.Equal(saved.LimitLearning, restored.LimitLearning);
        Assert.Equal(saved.KnownDrawMagic.ToArray(), restored.KnownDrawMagic.ToArray());

        using GameAssets game = new(TestResources.GameDirectory);
        NativeKnownMagic known = game.ReadNewGameKnownMagic();
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false);
        document = document with { Progression = document.Progression! with { Collections = document.Progression!.Collections with { KnownMagic = known.Words } } };
        GameplaySaveComponentDocument updated = CrossoverBattleVitalsSettlement.ApplyDrawDiscoveries(document, restored.KnownDrawMagic);
        Assert.Equal(known.Add(46).Words.ToArray(), updated.Progression!.Collections.KnownMagic!.Value.ToArray());
        Assert.Equal(known.Words.ToArray(), document.Progression!.Collections.KnownMagic!.Value.ToArray());
    }
}
