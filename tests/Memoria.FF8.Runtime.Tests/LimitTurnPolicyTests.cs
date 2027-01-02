using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class LimitTurnPolicyTests
{
    [Theory]
    [InlineData(0, 0x21, false, false)]
    [InlineData(0x20, 0x21, false, true)]
    [InlineData(0, 0x11, true, false)]
    [InlineData(0x10, 0x11, false, false)]
    [InlineData(0x20, 0xFF, true, true)]
    [InlineData(0x30, 0xFF, false, true)]
    public void PartnerCommandsRequireIndependentKnownStoryFlags(byte flags, byte knownMask, bool combine, bool angelWing)
    {
        Assert.Equal(combine, NativeBattleLimitRules.AllowsAngelo(flags, knownMask));
        Assert.Equal(angelWing, NativeBattleLimitRules.AllowsAngelWing(flags, knownMask));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EffectiveRuleKeepsOneRollPerActorAcrossReselectionAndRestore(bool preference, bool forced)
    {
        BattleSession battle = Create(preference, forced);
        NativeBattleRandomState seed = battle.Capture().Random!;
        NativeBattleRandomState afterFirst = seed.Draw(out byte firstRoll);
        BattleCombatant caster = battle.Combatants[0];
        byte expected = NativeBattleLimitRules.CrisisLevel(caster.NativeLimit!, caster.CurrentHp, caster.MaximumHp, 0, 0, 0, firstRoll);
        battle.SelectPlayerCommandActor("first");
        Assert.Equal(expected, battle.GetNativeLimitLevel("first"));
        DetachedExpandedAiFixture.AssertSameRandom(afterFirst, battle.Capture().Random);
        battle.SelectPlayerCommandActor("first");
        DetachedExpandedAiFixture.AssertSameRandom(afterFirst, battle.Capture().Random);

        NativeBattleRandomState afterSecond = afterFirst.Draw(out _);
        battle.SelectPlayerCommandActor("second");
        battle.SelectPlayerCommandActor("first");
        Assert.Equal(expected, battle.GetNativeLimitLevel("first"));
        DetachedExpandedAiFixture.AssertSameRandom(afterSecond, battle.Capture().Random);

        BattleSession restored = BattleSession.Restore(NativeBattleStorageSnapshots.Capture(battle.Capture()));
        Assert.Equal(preference, restored.ReadDefinition().LimitOncePerTurn);
        Assert.Equal(forced, restored.ForceLimitOncePerTurn);
        restored.SelectPlayerCommandActor("second");
        restored.SelectPlayerCommandActor("first");
        Assert.Equal(expected, restored.GetNativeLimitLevel("first"));
        DetachedExpandedAiFixture.AssertSameRandom(afterSecond, restored.Capture().Random);

        BattleCombatant nextTurn = restored.Combatants[0];
        nextTurn.Atb = 0;
        Assert.Null(restored.Capture().Combatants[0].LimitTurnCrisis);
        nextTurn.Atb = BattleSession.AtbMaximum;
        restored.SelectPlayerCommandActor("first");
        DetachedExpandedAiFixture.AssertSameRandom(afterSecond.Draw(out _), restored.Capture().Random);
    }

    [Fact]
    public void OlderStockStateKeepsRerollingAndAZeroCrisisIsAStoredRollForTheProfile()
    {
        BattleSession stock = Create(false, false);
        string json = JsonSerializer.Serialize(stock.Capture());
        Assert.DoesNotContain(nameof(GameplayTuning.ForceLimitOncePerTurn), json);
        Assert.DoesNotContain(nameof(BattleDefinition.EffectiveLimitOncePerTurn), json);
        stock = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(json)!);
        NativeBattleRandomState random = stock.Capture().Random!;
        stock.SelectPlayerCommandActor("second");
        stock.SelectPlayerCommandActor("second");
        DetachedExpandedAiFixture.AssertSameRandom(random.Draw(out _).Draw(out _), stock.Capture().Random);
        Assert.Null(stock.Capture().Combatants[1].LimitTurnCrisis);

        BattleSession selected = Create(false, true);
        selected.SelectPlayerCommandActor("second");
        Assert.Equal((byte)0, selected.GetNativeLimitLevel("second"));
        Assert.Equal((byte)0, selected.Capture().Combatants[1].LimitTurnCrisis);
        selected.SelectPlayerCommandActor("second");
        DetachedExpandedAiFixture.AssertSameRandom(random.Draw(out _), selected.Capture().Random);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProfileChangesWaitForTheCurrentBattleAcrossAStandaloneSave(bool startsForced)
    {
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        GameplayTuning personal = new();
        GameplayTuning effective = personal with { ForceLimitOncePerTurn = startsForced };
        session.ConfigureGameplayTuning(personal, effective);
        BattleSession battle = Create(false, startsForced);
        battle.SelectPlayerCommandActor("first");
        session.SetBattle(battle.Capture());
        session.ConfigureGameplayTuning(personal, personal with { ForceLimitOncePerTurn = !startsForced });

        string path = TestResources.ArtifactFile($"limit-profile-{startsForced}.json");
        session.Save(path, compact: true);
        GameSession restored = new(GameSession.Load(path));
        Assert.False(restored.State.GameplayPreferences.LimitOncePerTurn);
        Assert.Equal(startsForced, restored.State.GameplayPreferences.EffectiveLimitOncePerTurn);
        Assert.Equal(!startsForced, restored.State.PendingGameplayPreferences!.EffectiveLimitOncePerTurn);
        BattleSnapshot saved = Assert.IsType<BattleSnapshot>(restored.State.Battle);
        Assert.Equal(startsForced, saved.Definition.EffectiveLimitOncePerTurn);
        Assert.Equal(startsForced, saved.Combatants[0].LimitTurnCrisis.HasValue);

        restored.SetBattle(null);
        Assert.Null(restored.State.PendingGameplayPreferences);
        Assert.False(restored.State.GameplayPreferences.LimitOncePerTurn);
        Assert.Equal(!startsForced, restored.State.GameplayPreferences.EffectiveLimitOncePerTurn);
    }

    private static BattleSession Create(bool preference, bool forced)
    {
        BattleNativeLimitDefinition limit = new(0, 5, 0, 255, [.. new byte[32]]);
        return new(new BattleDefinition
        {
            LimitOncePerTurn = preference,
            Tuning = new() { ForceLimitOncePerTurn = forced },
            InitialRandom = NativeBattleRandomState.ForecastPhase(0),
            NativeLimitsDisabled = false,
            Combatants =
            [
                new() { Id = "first", Name = "First", IsPlayer = true, NativeLimit = limit, CurrentHp = 1, MaximumHp = 1000, InitialAtb = BattleSession.AtbMaximum },
                new() { Id = "second", Name = "Second", IsPlayer = true, NativeLimit = limit, CurrentHp = 1000, MaximumHp = 1000, InitialAtb = BattleSession.AtbMaximum },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.TurnBased);
    }
}
