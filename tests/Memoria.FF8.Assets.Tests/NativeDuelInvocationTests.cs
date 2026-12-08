using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeDuelInvocationTests
{
    [Fact]
    public void EmptyDuelRowsNeverReplaceTheLegitimateMoveZero()
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        BattleNativeLimitDefinition installed = assets.ReadNativeLimitDefinition(1);
        const byte moveSet = 1;
        const byte end = NativeBattleDuelRules.EmptySuccessor;
        BattleNativeLimitDefinition rules = installed with { DuelMoveSets = installed.DuelMoveSets.SetItem(4 * moveSet + 2, end) };
        ImmutableArray<BattleNativeDuelChoice> choices = NativeBattleDuelRules.Choices(rules, moveSet, 1, assets.NativeActions);
        Assert.Equal(new byte[] { 0, 6 }, choices.Select(choice => choice.MoveSetId));
        BattleNativeDuelChoice zero = choices[0];
        Assert.Equal(0, zero.ActionId);
        Assert.True(zero.Learned);
        Assert.False(choices[1].Learned);
        Assert.Equal(0, NativeBattleDuelRules.ActionId(rules, 0));
        Assert.Throws<InvalidDataException>(() => NativeBattleDuelRules.ActionId(rules, end));

        BattleNativeDuelState state = new(moveSet, BattleTargetRequest.None, 400, 279, BattleNativeDuelPhase.Ready)
        {
            Selection1D28DEF = 254, WidgetPhase = 4, WidgetRevealQ12 = 4096, AutomaticCountdown = 31
        };
        int draws = 0;
        ushort Draw()
        {
            draws++;
            return 32767;
        }
        BattleNativeDuelState automatic = NativeBattleDuelRules.AdvanceWidget(state, true, 0, true, choices, Draw);
        Assert.Equal((byte)0, automatic.Selection1D28DEF);
        Assert.Equal(1, draws);

        foreach (ushort pulse in zero.Buttons)
        {
            state = NativeBattleDuelRules.AdvanceWidget(state, true, pulse, false, choices, Draw);
        }
        Assert.Equal((byte)0, state.Selection1D28DEF);
        Assert.Equal(BattleNativeDuelPhase.AwaitingEffect, state.Phase);
        Assert.Equal(1, draws);
    }

    [Fact]
    public void AllEmptyNativeDuelRowsHaveNoHiddenManualOrAutomaticChoice()
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        BattleNativeLimitDefinition rules = assets.ReadNativeLimitDefinition(1);
        const byte moveSet = 11;
        Assert.Equal(8, NativeBattleDuelRules.ActionId(rules, moveSet));
        ImmutableArray<BattleNativeDuelChoice> choices = NativeBattleDuelRules.Choices(rules, moveSet, 0x3FF, assets.NativeActions);
        Assert.Empty(choices);
        BattleNativeDuelState state = new(moveSet, BattleTargetRequest.None, 400, 279, BattleNativeDuelPhase.Ready)
        {
            Selection1D28DEF = 254, WidgetPhase = 4, WidgetRevealQ12 = 4096, AutomaticCountdown = 31
        };
        BattleNativeDuelState manual = NativeBattleDuelRules.AdvanceWidget(state, true, 0x40, false, choices, static () => throw new InvalidOperationException());
        Assert.Equal((byte)254, manual.Selection1D28DEF);
        Assert.Equal(BattleNativeDuelPhase.Ready, manual.Phase);
        BattleNativeDuelState automatic = NativeBattleDuelRules.AdvanceWidget(state, true, 0, true, choices, static () => throw new InvalidOperationException());
        Assert.Equal((byte)255, automatic.Selection1D28DEF);
        Assert.Equal(BattleNativeDuelPhase.Finisher, automatic.Phase);
    }

    [Fact]
    public void Manual_native_matching_accepts_an_unlearned_finisher_and_uses_its_exact_button_words()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleNativeLimitDefinition rules = assets.ReadNativeLimitDefinition(1);
        BattleNativeDuelChoice finisher = Enumerable.Range(0, rules.DuelMoveSets.Length / 4).SelectMany(set => NativeBattleDuelRules.Choices(rules, (byte)set, 0, assets.NativeActions)).First(choice => choice.Finisher);
        ushort[] ring = new ushort[8];
        byte cursor = 6;
        foreach (ushort button in finisher.Buttons)
        {
            cursor = (byte)((cursor + 1) & 7);
            ring[cursor] = button;
        }

        Assert.False(finisher.Learned);
        Assert.All(finisher.Buttons, button => Assert.Equal(0, button & 0xF00));
        Assert.True(NativeBattleDuelRules.Matches(finisher, ring.ToImmutableArray(), cursor));
        ring[cursor] ^= 0x80;
        Assert.False(NativeBattleDuelRules.Matches(finisher, ring.ToImmutableArray(), cursor));
    }

    [Theory]
    [InlineData(31195u, 32765, false)]
    [InlineData(29360u, 32766, true)]
    [InlineData(27525u, 32767, true)]
    public void Automatic_three_choice_boundary_consumes_the_original_UI_draw(uint seed, int roll, bool invalidStackRead)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleNativeLimitDefinition rules = assets.ReadNativeLimitDefinition(1);
        byte moveSet = Enumerable.Range(0, rules.DuelMoveSets.Length / 4).Select(value => (byte)value).First(id => NativeBattleDuelRules.Choices(rules, id, 0x3FF, assets.NativeActions).Count(choice => choice.Learned) == 3);
        BattleNativeDuelChoice[] choices = NativeBattleDuelRules.Choices(rules, moveSet, 0x3FF, assets.NativeActions).Where(choice => choice.Learned).ToArray();
        NativeBattleUiRandomState random = new(seed);
        NativeBattleUiRandomState expected = random.Draw(out ushort actualRoll);
        Assert.Equal(roll, actualRoll);
        BattleNativeDuelState state = new(moveSet, BattleTargetRequest.None, 400, 279, BattleNativeDuelPhase.Ready) { Selection1D28DEF = 254, WidgetPhase = 4, WidgetRevealQ12 = 4096, AutomaticCountdown = 31 };
        BattleNativeDuelState Advance() => NativeBattleDuelRules.AdvanceWidget(state, true, 0, true, choices, () =>
        {
            random = random.Draw(out ushort draw);
            return draw;
        });
        if (invalidStackRead)
        {
            Assert.Throws<NotSupportedException>(Advance);
        }
        else
        {
            Assert.Equal(choices[2].MoveSetId, Advance().Selection1D28DEF);
        }
        Assert.Equal(expected, random);
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void ReviewedDuelTimerAndManualMatchUseTheEquippedWeaponAndSavedFlags(string installationVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), "Configure the corresponding installed game.");
        using BattleAssets assets = new(directory!);
        BattleNativeLimitDefinition rules = assets.ReadNativeLimitDefinition(1);
        const ushort mask = 0x3B0;
        int setCount = rules.DuelMoveSets.Length / 4;
        BattleNativeDuelChoice[] moves = Enumerable.Range(0, setCount)
            .SelectMany(set => NativeBattleDuelRules.Choices(rules, (byte)set, 0, assets.NativeActions)).DistinctBy(choice => choice.ActionId).ToArray();
        Assert.Equal(0x3B0, moves.Where(move => (mask & (1 << move.ActionId)) != 0).Aggregate(0, (found, move) => found | 1 << move.ActionId));
        foreach (BattleNativeDuelChoice move in moves)
        {
            ushort[] inputs = new ushort[8];
            move.Buttons.CopyTo(inputs);
            byte cursor = checked((byte)(move.Buttons.Length - 1));
            bool affected = (mask & (1 << move.ActionId)) != 0;
            Assert.True(NativeBattleDuelRules.Matches(move, inputs.ToImmutableArray(), cursor));
            Assert.Equal(!affected, NativeBattleDuelRules.Matches(move, inputs.ToImmutableArray(), cursor, mask));
            Assert.True(NativeBattleDuelRules.Matches(move with { Learned = true }, inputs.ToImmutableArray(), cursor, mask));
            if (affected)
            {
                inputs[0] = 0xFF;
                Assert.True(NativeBattleDuelRules.Matches(move, inputs.ToImmutableArray(), cursor, mask));
            }
        }

        BattleDefinition definition = new()
        {
            Tuning = new() { DuelTimerWeapon = 10, DuelTimerRawBonus = 12, DuelManualLearnedMask = mask },
            Combatants = [new() { Id = "party", Name = "Duel user", IsPlayer = true, NativeLimit = rules, WeaponId = 10 },
                new() { Id = "enemy", Name = "Opponent" }]
        };
        BattleSession current = new(definition, BattleAtbMode.Normal);
        BattleSession restored = BattleSession.Restore(NativeBattleStorageSnapshots.Capture(current.Capture()));
        MethodInfo timer = typeof(BattleSession).GetMethod("DuelInitialTimer", BindingFlags.Instance | BindingFlags.NonPublic)!;
        for (byte crisis = 1; crisis <= 4; crisis++)
        {
            Assert.Equal(NativeBattleDuelRules.Timer(rules, crisis) + 48, (short)timer.Invoke(restored, [restored.Combatants[0], crisis])!);
        }
        BattleSession ordinary = new(definition with { Combatants = [definition.Combatants[0] with { WeaponId = 9 }, definition.Combatants[1]] }, BattleAtbMode.Normal);
        Assert.Equal(NativeBattleDuelRules.Timer(rules, 1), (short)timer.Invoke(ordinary, [ordinary.Combatants[0], (byte)1])!);
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void Assigned_guardian_raises_only_crisis_one_with_the_original_draw(string installationVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), "Configure the corresponding installed game.");
        using GameAssets game = new(directory!);
        using BattleAssets assets = new(directory!);
        BattleNativeLimitDefinition limit = assets.ReadNativeLimitDefinition(0);
        NativeCharacterVitals untouched = game.ReadNewGameCharacterVitals().AcquireGuardianForce(15).RebuildParty().Rest();
        const int maximum = 1000;
        NativeBattleRandomState random = NativeBattleRandomState.ForecastPhase(0);
        NativeBattleRandomState after = random.Draw(out byte roll);
        int[] healthByCrisis = Enumerable.Range(1, maximum).GroupBy(hp => NativeBattleLimitRules.CrisisLevel(limit, hp, maximum, 0, 0, 0, roll)).OrderBy(group => group.Key).Select(group => group.First()).ToArray();
        Assert.Contains(healthByCrisis, hp => NativeBattleLimitRules.CrisisLevel(limit, hp, maximum, 0, 0, 0, roll) == 1);
        Assert.Contains(healthByCrisis, hp => NativeBattleLimitRules.CrisisLevel(limit, hp, maximum, 0, 0, 0, roll) == 0);
        foreach (bool assigned in new[] { false, true })
        {
            NativeCharacterVitals vitals = assigned ? untouched.ToggleGuardianForceJunction(0, 15) : untouched;
            foreach (int hp in healthByCrisis)
            {
                BattleSession battle = new(new BattleDefinition
                {
                    InitialRandom = random,
                    Tuning = new() { CrisisLevelOneGuardianForce = 15 },
                    MagicVitals = vitals,
                    NativeLimitsDisabled = false,
                    Combatants =
                    [
                        new() { Id = "party", Name = "Limit user", IsPlayer = true, ModelId = 0, MagicRecordId = 0, MaximumHp = maximum, CurrentHp = hp, InitialAtb = BattleSession.AtbMaximum, NativeLimit = limit },
                        new() { Id = "enemy", Name = "Opponent" }
                    ]
                }, BattleAtbMode.TurnBased);
                battle = BattleSession.Restore(battle.Capture() with { Random = random });
                BattleCombatant actor = battle.Combatants[0];
                byte stock = NativeBattleLimitRules.CrisisLevel(limit, actor.CurrentHp, actor.MaximumHp, 0, 0, 0, roll);
                byte expected = assigned && stock == 1 ? (byte)2 : stock;
                Assert.Equal(expected, battle.RefreshNativeLimit("party"));
                Assert.Equal(JsonSerializer.Serialize(after), JsonSerializer.Serialize(battle.Capture().Random));
                Assert.Equal(expected, BattleSession.Restore(battle.Capture()).GetNativeLimitLevel("party"));
            }
        }
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void WeaponSlotsUseExactBucketThresholdsAndTheOriginalFourDraws(string installationVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(directory), "Configure the corresponding installed game.");
        using BattleAssets assets = new(directory!);
        BattleNativeLimitDefinition rules = assets.ReadNativeLimitDefinition(5);
        NativeSlotsPolicy policy = new()
        {
            DefaultThresholds = new(19, 137, 175, 239),
            WeaponBuckets = [new(24, new(64, 180, 222, 253)), new(25, new(39, 159, 209, 249)), new(26, new(28, 148, 194, 244))],
            LevelOverrides = [new(27, 10, 10)]
        };
        policy.Validate();
        NativeSlotsPolicy restored = JsonSerializer.Deserialize<NativeSlotsPolicy>(JsonSerializer.SerializeToUtf8Bytes(policy))!;
        Assert.Equal(policy, restored);
        foreach (int weapon in new[] { 24, 25, 26, 27, 42 })
        {
            int[] thresholds = weapon switch
            {
                24 => [64, 180, 222, 253],
                25 => [39, 159, 209, 249],
                26 => [28, 148, 194, 244],
                _ => [19, 137, 175, 239]
            };
            for (int roll = 0; roll < 256; roll++)
            {
                int levelIndex = weapon == 27 ? 10 : 0;
                int bucket = thresholds.Count(threshold => roll >= threshold);
                int pair = 2 * (7 + 8 * rules.SlotsSelectionBytes[12 * bucket + 4 + levelIndex]);
                BattleNativeSlotsRoll expected = new(rules.SlotsSpellBytes[pair], (byte)(223 % rules.SlotsSpellBytes[pair + 1] + 1));
                Assert.Equal(expected, NativeBattleSlotsRules.Roll(rules, 9, 1, 4, (byte)roll, 7, 223, restored, weapon));
            }
        }
        for (int roll = 0; roll < 256; roll++)
        {
            Assert.Equal(NativeBattleSlotsRules.Roll(rules, 100, 1, 4, (byte)roll, 7, 223, restored, 27),
                NativeBattleSlotsRules.Roll(rules, 9, 1, 4, (byte)roll, 7, 223, restored, 27));
        }

        NativeBattleRandomState random = NativeBattleRandomState.ForecastPhase(0);
        BattleSession battle = new(new BattleDefinition
        {
            InitialRandom = random,
            Tuning = new() { Slots = restored },
            NativeActions = assets.NativeActions.ToArray(),
            Combatants = [new() { Id = "party", Name = "Slots user", IsPlayer = true, NativeLimit = rules, Level = 9, WeaponId = 27 },
                new() { Id = "enemy", Name = "Opponent" }]
        }, BattleAtbMode.Normal);
        NativeBattleRandomState expectedRandom = random.Draw(out byte level).Draw(out byte bucketRoll).Draw(out byte spell).Draw(out byte repeat);
        BattleNativeSlotsRoll expectedRoll = NativeBattleSlotsRules.Roll(rules, 9, 1, level, bucketRoll, spell, repeat, restored, 27);
        MethodInfo generate = typeof(BattleSession).GetMethod("GenerateNativeSlotsRoll", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(expectedRoll, (BattleNativeSlotsRoll)generate.Invoke(battle, [rules, battle.Combatants[0], (byte)1])!);
        Assert.Equal(JsonSerializer.Serialize(expectedRandom), JsonSerializer.Serialize(battle.Capture().Random));
    }

}
