using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleHudAllocationTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void StablePartyAndCommandMenuReuseTheirStorage(bool ready, bool vector)
    {
        BattleHudController hud = Create(ready);
        BattleUiTests.TestCanvas canvas = new();
        UiTheme theme = vector ? new VectorUiTheme() : new UiTheme();
        hud.ConfigureHpGauges(vector, vector);
        for (int i = 0; i < 16; i++)
        {
            Draw(hud, canvas, theme);
        }

        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            Draw(hud, canvas, theme);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;

        Assert.Contains("One", canvas.Texts);
        Assert.Contains("Two", canvas.Texts);
        Assert.Contains("Haste", canvas.Texts);
        Assert.Contains("7654", canvas.Texts);
        Assert.Equal(ready, canvas.Texts.Contains("Attack"));
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void SwitchingCommandActorRebuildsLabelsWithoutChangingThePublishedList()
    {
        BattleHudController hud = Create(true);
        BattleUiTests.TestCanvas canvas = new();
        UiTheme theme = new();
        Draw(hud, canvas, theme);
        IReadOnlyList<string> before = hud.ChoiceLabels;
        hud.Party[1].CurrentHp = 6000;
        hud.Party[1].NativeStatus1 = 0;
        hud.SelectParty("two");
        Draw(hud, canvas, theme);

        Assert.Equal(new[] { "Attack", "Magic", "GF", "Draw" }, before);
        Assert.Equal(new[] { "Attack", "Magic" }, hud.ChoiceLabels);
        Assert.Contains("Magic", canvas.Texts);
        Assert.DoesNotContain("Draw", canvas.Texts);
        Assert.Contains("6000", canvas.Texts);
        Assert.DoesNotContain("7654", canvas.Texts);
        Assert.DoesNotContain("Haste", canvas.Texts);
    }

    private static void Draw(BattleHudController hud, BattleUiTests.TestCanvas canvas, UiTheme theme)
    {
        canvas.Texts.Clear();
        canvas.TextDraws.Clear();
        canvas.Images.Clear();
        canvas.Pointers.Clear();
        canvas.Fills.Clear();
        canvas.Lines.Clear();
        canvas.Clips.Clear();
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        view.Draw(canvas, theme);
    }

    private static BattleHudController Create(bool ready)
    {
        BattleSession session = new(new BattleDefinition
        {
            Combatants =
            [
                new() { Id = "one", Name = "One", IsPlayer = true, InitialAtb = ready ? BattleSession.AtbMaximum : 0, Abilities = [BattleAbility.Attack, BattleAbility.Magic, BattleAbility.GuardianForce, BattleAbility.Draw], MaximumHp = 4321, CurrentHp = 3210 },
                new() { Id = "two", Name = "Two", IsPlayer = true, InitialAtb = ready ? BattleSession.AtbMaximum : 0, Abilities = [BattleAbility.Attack, BattleAbility.Magic], MaximumHp = 8765, CurrentHp = 7654, NativeStatus1 = 2 },
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.TurnBased);
        return new(session, session.QueueAttack, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
    }
}
