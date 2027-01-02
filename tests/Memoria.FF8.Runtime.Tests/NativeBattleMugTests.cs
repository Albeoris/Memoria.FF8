using System.Collections.Immutable;
using System.Text.Json;
using System.Reflection;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleMugTests
{
    [Theory]
    [InlineData(1, "Potion")]
    [InlineData(120, "Field item")]
    public void SuccessfulMugAddsTheOriginalBandItemAndStillPerformsItsWeaponHit(int itemId, string itemName)
    {
        BattleSession battle = Create(255, itemId: itemId, itemName: itemName);
        BattleSession restored = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!);

        Hit(battle);
        Hit(restored);

        Assert.Equal(new BattleStock(itemId, 2), Assert.Single(battle.Items));
        Assert.True(battle.Combatants.Single(actor => !actor.IsPlayer).CurrentHp < 500);
        Assert.NotEqual(0u, battle.Combatants.Single(actor => !actor.IsPlayer).NativeCombatantFlags & 0x800);
        Assert.Equal($"Stole 2 {itemName}s!", Assert.Single(battle.Events, entry => entry.Kind == "NativeText").Message);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.NotEqual(0u, BattleSession.Restore(battle.Capture()).Combatants.Single(actor => !actor.IsPlayer).NativeCombatantFlags & 0x800);
    }

    [Fact]
    public void ZeroRateUsesTheNothingMessageAndStillHitsWithoutATheftRoll()
    {
        BattleSession battle = Create(0);

        Hit(battle);

        Assert.Empty(battle.Items);
        Assert.True(battle.Combatants.Single(actor => !actor.IsPlayer).CurrentHp < 500);
        Assert.Equal("Nothing to steal", Assert.Single(battle.Events, entry => entry.Kind == "NativeText").Message);
        Assert.Equal(0u, battle.Combatants.Single(actor => !actor.IsPlayer).NativeCombatantFlags & 0x800);
    }

    [Fact]
    public void FailedTheftStillContinuesTheWeaponAttack()
    {
        BattleSession battle = Create(1);

        Hit(battle);

        Assert.Empty(battle.Items);
        Assert.True(battle.Combatants.Single(actor => !actor.IsPlayer).CurrentHp < 500);
        Assert.Equal("Failed", Assert.Single(battle.Events, entry => entry.Kind == "NativeText").Message);
    }

    [Fact]
    public void MuggedEnemyDoesNotProduceADropWhenTheSameAttackDefeatsIt()
    {
        BattleSession battle = Create(255, 5, true);

        Hit(battle);

        Assert.False(battle.Combatants.Single(actor => !actor.IsPlayer).IsAlive);
        Assert.Equal(-1, Assert.Single(battle.EnemyDefeats).DropSelection);
        Assert.Equal(new BattleStock(1, 2), Assert.Single(battle.Items));
    }

    [Fact]
    public void PlayerAllocationOwnsTheAlreadyStolenBitBeforeAnyMugAttempt()
    {
        BattleSession battle = Create(255);

        Assert.Equal(0x8801u, battle.Combatants.Single(actor => actor.IsPlayer).NativeCombatantFlags & 0x8801);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RareItemWeightsReachTheMugAndDefeatOwnersWithAnOrdinaryControl(bool mug)
    {
        RareItemProbabilities weights = new() { First = 34.375m, Second = 25.390625m, Third = 26.953125m, Fourth = 13.28125m };
        int[] counts = new int[4];
        for (int value = 0; value < 256; value++)
        {
            byte sample = (byte)value;
            sbyte expected = sample < 88 ? (sbyte)0 : sample < 153 ? (sbyte)1 : sample < 222 ? (sbyte)2 : (sbyte)3;
            sbyte actual = BattleEnemyRewardDefinition.SelectDropSlot(sample, true, weights);
            Assert.Equal(expected, actual);
            Assert.Equal(BattleEnemyRewardDefinition.SelectDropSlot(sample, false), BattleEnemyRewardDefinition.SelectDropSlot(sample, false, weights));
            counts[actual]++;
        }
        Assert.Equal([88, 65, 69, 34], counts);

        BattleSession rare = Create(255, mug ? 500 : 5, rewards: true, probabilities: weights, rare: true, seed: 127, mug: mug);
        BattleSession ordinary = Create(255, mug ? 500 : 5, rewards: true, probabilities: weights, rare: false, seed: 127, mug: mug);
        BattleSession restored = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(rare.Capture()))!);
        foreach (BattleSession battle in new[] { rare, ordinary, restored })
        {
            Hit(battle);
        }

        BattleStock Selected(BattleSession battle)
        {
            return Assert.Single(mug ? battle.Items : battle.NativeRewardItems);
        }
        Assert.Equal(Selected(rare), Selected(restored));
        Assert.NotEqual(Selected(ordinary), Selected(rare));
        Assert.Equal(JsonSerializer.Serialize(rare.Capture().Random), JsonSerializer.Serialize(ordinary.Capture().Random));
        Assert.Equal(JsonSerializer.Serialize(rare.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(25, true)]
    [InlineData(24, false)]
    public void JunctionedGuardianForceScalesTheEntireMugThreshold(byte rate, bool expected)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeCharacterVital character = vitals.Records[0];
        vitals.Records[0] = character with { Junction = character.Junction with { GuardianForces = 1 << 8 } };
        GameplayTuning tuning = new() { MugRateGuardianForce = 8, MugRateGuardianForceMultiplier = 2 };
        BattleSession battle = Create(rate, tuning: tuning, vitals: vitals, speed: 51, initialRandom: NativeBattleRandomState.ForecastPhase(0));
        battle.Capture().Random!.Draw(out byte roll);
        Assert.Equal(99, roll);
        Hit(battle);
        Assert.Equal(expected, battle.Items.Count != 0);

        BattleSession unrelated = Create(rate, tuning: tuning with { MugRateGuardianForce = 7 }, vitals: vitals, speed: 51, initialRandom: NativeBattleRandomState.ForecastPhase(0));
        Hit(unrelated);
        Assert.Empty(unrelated.Items);
    }

    [Theory]
    [InlineData(9, 9, 1, true)]
    [InlineData(8, 9, 1, false)]
    [InlineData(3, 3, 1, true)]
    [InlineData(9, 9, 0, false)]
    public void GuaranteedMugSelectsTheCharacterWithAnyWeaponAndKeepsTheRateZeroGate(int character, int selected, byte rate, bool expected)
    {
        GameplayTuning tuning = new() { GuaranteedMugCharacter = selected };
        BattleSession battle = Create(rate, tuning: tuning, model: character, initialRandom: NativeBattleRandomState.ForecastPhase(0));
        Hit(battle);
        Assert.Equal(expected, battle.Items.Count != 0);
    }

    [Theory]
    [InlineData(100, 0)]
    [InlineData(99, 1)]
    [InlineData(0, 2)]
    public void OnlyStolenItemsThatEnterTheInventoryReachTheBestiary(int owned, int added)
    {
        BattleSession battle = Create(255);
        if (owned > 0)
        {
            NativeItemStock[] slots = (NativeItemStock[])typeof(BattleSession).GetField("nativeItems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(battle)!;
            slots[0] = new NativeItemStock(1, checked((byte)owned));
        }

        Hit(battle);

        BattleCombatant enemy = battle.Combatants.Single(actor => !actor.IsPlayer);
        // The steal itself still happens natively: the enemy is marked stolen and the message is unchanged.
        Assert.NotEqual(0u, enemy.NativeCombatantFlags & 0x800);
        Assert.Equal(new BattleStock(1, Math.Min(100, owned + 2)), Assert.Single(battle.Items));
        Assert.Equal("Stole 2 Potions!", Assert.Single(battle.Events, entry => entry.Kind == "NativeText").Message);
        BestiaryBattleObservation observed = battle.ObserveBestiary();
        Assert.Equal([enemy.ModelId], observed.Mugged);
        if (added == 0)
        {
            Assert.DoesNotContain(battle.Events, entry => entry.Kind == "MugItem");
            Assert.Empty(observed.Steals);
        }
        else
        {
            BattleEvent mugged = Assert.Single(battle.Events, entry => entry.Kind == "MugItem");
            Assert.Equal(added, mugged.Amount);
            Assert.Equal(1, mugged.StolenItemId);
            Assert.Equal([new BestiaryItem(enemy.ModelId, 1)], observed.Steals);
        }
    }

    internal static void Hit(BattleSession battle)
    {
        BattleCombatant actor = battle.Combatants.Single(item => item.IsPlayer);
        BattleCombatant target = battle.Combatants.Single(item => !item.IsPlayer);
        byte commandId = actor.NativeCommands.Single().Command;
        BattleNativeAction native = actor.NativeAttack! with { Command = commandId, DispatchCommand = commandId };
        BattleTargetRequest request = new(new BattleTargetSelection.Explicit([new BattleEnemyActorReference(target.Id)]), BattleTargetEligibility.Living, false, BattleTargetReplacement.None);
        BattleActionPresentation command = new(actor.Id, target.Id, BattleActionPhase.Windup, request, BattleAbility.Attack, 0) { NativeAction = native, NativeQueuedCommand = commandId };
        BattleActionDefinition action = new(BattleAbility.Attack, 0, "Weapon attack", BattleActionEffect.Native, 0, false) { NativeAction = native };
        typeof(BattleSession).GetMethod("ProduceNativeInstalledContacts", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(battle, [actor, target, command, action, null, null]);
    }

    internal static BattleSession Create(byte rate, int enemyHp = 500, bool rewards = false, int itemId = 1, string itemName = "Potion", RareItemProbabilities? probabilities = null, bool rare = false, byte seed = 0, bool mug = true, GameplayTuning? tuning = null, NativeCharacterVitals? vitals = null, int speed = 1, int model = 1, NativeBattleRandomState? initialRandom = null)
    {
        BattleNativeAction attack = Action(1, 0) with { Name = "Weapon attack", AttackType = 1, Power = 4, Hit = 255, AttackFlags = 0 };
        BattleNativeAction potion = Action(4, 1) with { Name = "Potion" };
        string?[] messages = new string?[120];
        messages[11] = " 0123456789";
        messages[17] = "Failed";
        messages[18] = "Nothing to steal";
        messages[19] = "Stole";
        messages[71] = "";
        messages[115] = "!";
        messages[119] = "s";
        string?[] itemNames = new string?[itemId + 1];
        itemNames[itemId] = itemName;
        return new(new BattleDefinition
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Name = "Native Mug component",
            NativeMessageSpeed = 0,
            NativeGlobalMessages = messages,
            NativeItemNames = itemNames,
            NativeActions = [potion],
            NativeSeed = seed,
            InitialRandom = initialRandom,
            RareItem = rare,
            MagicVitals = vitals,
            Tuning = tuning ?? new() { RareItem = probabilities ?? new() },
            Combatants =
            [
                new() { Id = "party-0", Name = "Party", IsPlayer = true, ModelId = model, MagicRecordId = vitals is null ? null : 0, InitialAtb = BattleSession.AtbMaximum, Attack = 100, Speed = speed, Hit = 255, NativeAttack = attack, NativeCommands = [new(mug ? (byte)12 : (byte)1, mug ? "Mug" : "Attack", 0x50, 0)] },
                new() { Id = "enemy", Name = "Enemy", MaximumHp = Math.Max(enemyHp, 3000), CurrentHp = enemyHp, Defense = 0, Evasion = 0, NativeMug = new(rate, 10, 20, (probabilities is null ? Enumerable.Repeat(new BattleStock(itemId, 2), 12) : Enumerable.Range(0, 12).Select(index => new BattleStock(itemId, index % 4 + 1))).ToImmutableArray()), RewardSlot = rewards ? 0 : null, Rewards = rewards ? new(0, 0, 10, 20, 255, false, 255, (probabilities is null ? Enumerable.Repeat(new BattleStock(2, 1), 12) : Enumerable.Range(0, 12).Select(index => new BattleStock(2, index % 4 + 1))).ToImmutableArray()) : null }
            ]
        }, BattleAtbMode.Normal);
    }

    private static BattleNativeAction Action(byte command, ushort id)
    {
        return new(command, id, 4, id)
        {
            MagicId = 0,
            AttackType = 4,
            Power = 0,
            HitCount = 1,
            TargetFlags = 0x50,
            AttackFlags = 0,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            StatusAttack = 0,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = null,
            Critical = 0,
            PowerModifier = null,
            LevelModifier = null,
            RawRecord = [],
            SupplementalRecord = []
        };
    }
}
