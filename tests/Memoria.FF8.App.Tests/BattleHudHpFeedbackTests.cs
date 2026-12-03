using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleHudHpFeedbackTests
{
    [Fact]
    public void ActualChangesDriveIndependentFadingEvenWhileDisplayedDigitsRoll()
    {
        BattleSession session = CreateBattle();
        BattleCombatant first = session.Combatants.Single(actor => actor.Id == "first");
        BattleCombatant second = session.Combatants.Single(actor => actor.Id == "second");
        bool paused = false;
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, readPresentationUi: () => new(false, true, false, paused));
        hud.ConfigureHpGauges(showGauges: true, highlightChanges: true);
        hud.AdvancePresentation(TimeSpan.Zero);
        Assert.Equal(0, hud.ReadHpChangeFeedback(first, null, null, new(400, 400)).Strength);

        first.CurrentHp = 0;
        second.CurrentHp = 300;
        hud.AdvancePresentation(TimeSpan.FromMilliseconds(64));
        Assert.Equal((1f, 0f, 1f, false), hud.ReadHpChangeFeedback(first, null, null, new(390, 400)));
        Assert.Equal((1f, 0.75f, 1f, false), hud.ReadHpChangeFeedback(second, null, null, new(400, 400)));

        hud.UpdateVitalsPresentationPhase(TimeSpan.FromMilliseconds(32));
        var partial = hud.ReadHpChangeFeedback(first, null, null, new(380, 400));
        Assert.InRange(partial.Strength, 0.9f, 0.99f);
        Assert.Equal((1f, 0f), (partial.FromRatio, partial.ToRatio));

        paused = true;
        hud.AdvancePresentation(TimeSpan.FromSeconds(5));
        hud.UpdateVitalsPresentationPhase(null);
        Assert.Equal(partial, hud.ReadHpChangeFeedback(first, null, null, new(380, 400)));

        paused = false;
        first.CurrentHp = 200;
        hud.AdvancePresentation(TimeSpan.FromMilliseconds(64));
        Assert.Equal((0f, 0.5f, 1f, true), hud.ReadHpChangeFeedback(first, null, null, new(370, 400)));
        Assert.InRange(hud.ReadHpChangeFeedback(second, null, null, new(390, 400)).Strength, 0.8f, 0.95f);
        hud.AdvancePresentation(TimeSpan.FromSeconds(1));
        Assert.Equal(0, hud.ReadHpChangeFeedback(first, null, null, new(300, 400)).Strength);
        Assert.Equal(0, hud.ReadHpChangeFeedback(second, null, null, new(375, 400)).Strength);
    }

    [Fact]
    public void TogglingEitherOptionOffDiscardsFeedbackBeforeTheNextDraw()
    {
        BattleSession session = CreateBattle();
        BattleCombatant actor = session.Combatants.Single(member => member.Id == "first");
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.ConfigureHpGauges(true, true);
        Assert.Equal(0, hud.ReadHpChangeFeedback(actor, null, null, new(400, 400)).Strength);

        actor.CurrentHp = 300;
        Assert.Equal(1, hud.ReadHpChangeFeedback(actor, null, null, new(390, 400)).Strength);
        hud.ConfigureHpGauges(false, true);
        hud.ConfigureHpGauges(true, true);
        Assert.Equal(0, hud.ReadHpChangeFeedback(actor, null, null, new(390, 400)).Strength);

        actor.CurrentHp = 200;
        Assert.Equal(1, hud.ReadHpChangeFeedback(actor, null, null, new(380, 400)).Strength);
        hud.ConfigureHpGauges(true, false);
        hud.ConfigureHpGauges(true, true);
        Assert.Equal(0, hud.ReadHpChangeFeedback(actor, null, null, new(380, 400)).Strength);
    }

    [Fact]
    public void MaximumAndOwnerChangesStartFreshBaselines()
    {
        BattleCombatant actor = CreateBattle().Combatants.Single(member => member.Id == "first");
        PartyHpSample original = new(actor, actor.Slot, true, null, null, new(400, 400));
        PartyHpFeedback baseline = default(PartyHpFeedback).Observe(original, 0);
        Assert.Equal(0, baseline.Read(0).Strength);
        PartyHpFeedback hit = baseline.Observe(original with { Vital = new(200, 400) }, 0.1);
        Assert.Equal((1f, 0.5f, 1f, false), hit.Read(0.1));
        BattleAttackCommand cast = new(actor.Id, "enemy", BattleTargetRequest.None, BattleAbility.GuardianForce, 1);

        Assert.Equal(0, hit.Observe(original with { Vital = new(600, 800) }, 0.2).Read(0.2).Strength);
        Assert.Equal(0, hit.Observe(original with { Actor = CreateBattle().Combatants.Single(member => member.Id == "first") }, 0.2).Read(0.2).Strength);
        Assert.Equal(0, hit.Observe(original with { Cast = cast }, 0.2).Read(0.2).Strength);
        Assert.Equal(0, hit.Observe(original with { FormInvocation = 1 }, 0.2).Read(0.2).Strength);
        Assert.Equal(0, hit.Observe(original with { Active = false }, 0.2).Read(0.2).Strength);
    }

    private static BattleSession CreateBattle()
    {
        return new(new BattleDefinition
        {
            Combatants =
            [
                new() { Id = "first", Name = "First", IsPlayer = true, CurrentHp = 400, MaximumHp = 400 },
                new() { Id = "second", Name = "Second", IsPlayer = true, CurrentHp = 400, MaximumHp = 400 },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
    }
}
