using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverMixedBattleSnapshotTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Capture_and_read_keep_previous_flat_encoding(bool multiple, bool settings)
    {
        Guid encounter = new("A2C0DE82-E8A1-4B87-BBE8-8368CCA04148");
        CrossoverBattleRoster roster = new(1, encounter, 9, 300, []);
        Ff7BattleGuestVitalsBinding vitals = new(encounter, new string('A', 64), 0, 0, 0, 0, 100, 100, 1, 0, 0, 0);
        CrossoverGunbladeHostSnapshot attack = new(encounter, null, 0, 0, false, false, null, null, new(1), NativeBattleAuxiliaryState.Clear(), null, null, 0);
        CrossoverGuestEncounterSnapshot shared = new(new(encounter, "", "", [], new()), null, new(2), 1, [], false, null, null);
        CrossoverGuestActorSnapshot actor = new(null, null, null, null);
        CrossoverMixedBattleProfile profile = settings ? new()
        {
            StatusStatModifiers = [],
            EquipmentStatBonuses = new([new(0, 3, NativeEquipmentBonusStat.HitPoints, 25)]),
            RewardTuning = new() { ApMultiplier = 2 },
            RewardGrowth = new(null),
            AngelWingRules = new(null, null)
        } : new();
        CrossoverGuestScanWindow? scan = settings ? new(null!) : null;
        byte[] expected;
        byte[] actual;
        if (multiple)
        {
            CrossoverMixedBattleGuestSnapshot[] guests = [new(vitals, attack, actor), new(vitals with { HostSlot = 1, StoryCharacter = 1, OriginCharacter = 1, OriginRow = 1 }, attack, actor)];
            CrossoverMixedBattlePartySnapshot party = new(2, roster, guests, shared, profile) { GuestScan = scan };
            expected = settings
                ? JsonSerializer.SerializeToUtf8Bytes(new { party.Version, party.Roster, party.Guests, party.SharedActions, profile.StatusStatModifiers, profile.EquipmentStatBonuses, profile.RewardTuning, profile.RewardGrowth, profile.AngelWingRules, GuestScan = scan })
                : JsonSerializer.SerializeToUtf8Bytes(new { party.Version, party.Roster, party.Guests, party.SharedActions, profile.StatusStatModifiers });
            actual = JsonSerializer.SerializeToUtf8Bytes(party);
        }
        else
        {
            CrossoverMixedBattleSnapshot single = new(1, roster, vitals, attack, profile) { GuestScan = scan };
            expected = settings
                ? JsonSerializer.SerializeToUtf8Bytes(new { single.Version, single.Roster, single.Vitals, single.Attack, single.Actions, profile.StatusStatModifiers, profile.EquipmentStatBonuses, profile.RewardTuning, profile.RewardGrowth, profile.AngelWingRules, GuestScan = scan })
                : JsonSerializer.SerializeToUtf8Bytes(new { single.Version, single.Roster, single.Vitals, single.Attack, single.Actions, profile.StatusStatModifiers });
            actual = JsonSerializer.SerializeToUtf8Bytes(single);
        }
        Assert.Equal(expected, actual);
        CrossoverMixedBattleSnapshotMetadata restored = CrossoverMixedBattleSnapshotMetadata.Read(expected);
        CrossoverMixedBattleProfile detached = restored.Copy();
        Assert.IsType<CrossoverMixedBattleProfile>(detached);
        Assert.Equal(settings, detached.RewardTuning is not null);
        byte[] resaved = restored switch
        {
            CrossoverMixedBattleSnapshot saved => JsonSerializer.SerializeToUtf8Bytes(new CrossoverMixedBattleSnapshot(saved.Version, saved.Roster, saved.Vitals, saved.Attack, detached) { Actions = saved.Actions, GuestScan = saved.GuestScan }),
            CrossoverMixedBattlePartySnapshot saved => JsonSerializer.SerializeToUtf8Bytes(new CrossoverMixedBattlePartySnapshot(saved.Version, saved.Roster, saved.Guests, saved.SharedActions, detached) { GuestScan = saved.GuestScan }),
            _ => throw new InvalidOperationException("Unexpected mixed encounter version.")
        };
        Assert.Equal(expected, resaved);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"Version":"1"}""")]
    [InlineData("""{"Version":3}""")]
    [InlineData("""{"Version":1,"Roster":{},"Vitals":{}}""")]
    [InlineData("""{"Version":2,"Roster":{},"SharedActions":{}}""")]
    public void Reader_rejects_missing_versions_and_owners(string json)
    {
        Assert.Throws<InvalidDataException>(() => CrossoverMixedBattleSnapshotMetadata.Read(System.Text.Encoding.UTF8.GetBytes(json)));
    }
}
