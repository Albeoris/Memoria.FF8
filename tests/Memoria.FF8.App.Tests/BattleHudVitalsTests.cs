using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class BattleHudVitalsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "GameplayRegression")]
    public void FullGaugeKeepsItsReadyAppearanceDuringInternalDamageCallback(bool vector)
    {
        BattleSession session = new(new BattleDefinition
        {
            Combatants = [new() { Id = "party", Name = "Party", IsPlayer = true, CurrentHp = 500, MaximumHp = 500, InitialAtb = BattleSession.AtbMaximum }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.TurnBased);
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        UiTheme theme = vector ? new VectorUiTheme() : new UiTheme();
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        BattleUiTests.TestCanvas before = new();
        view.Draw(before, theme);
        Assert.Contains(before.Fills, fill => fill.Color == new UiColor(255, 255, 0));
        BattleCombatant actor = session.Combatants.Single(actor => actor.IsPlayer);
        typeof(BattleSession).GetMethod("QueueExpandedAiCallback", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(session, [actor, 2, null]);

        hud.BuildView();
        BattleUiTests.TestCanvas after = new();
        view.Draw(after, theme);

        Assert.False(actor.IsReady);
        Assert.True(session.IsCommandReady(actor.Id));
        Assert.Equal(before.Fills, after.Fills);
        Assert.True(PartyVitalsSample.Read(actor, null, null, session.ReadDisplayedVital(actor.Id), session.IsCommandReady(actor.Id)).Ready);
    }

    [Theory]
    [InlineData(960, 672, 1f, 2)]
    [InlineData(1920, 1080, 1f, 2)]
    [InlineData(1920, 1080, 1.5f, 4)]
    public void VectorGaugeSharesTheRenderedNameAndHpLine(int width, int height, float textScale, int count)
    {
        using SKBitmap bitmap = new(width, height);
        VectorUiTheme theme = new();
        using BattlePreviewCanvas canvas = new(bitmap, "");
        BattleSession session = new(new BattleDefinition
        {
            Combatants =
            [
                .. Enumerable.Range(0, count).Select(index => new BattleCombatantDefinition
                {
                    Id = $"party-{index}",
                    Name = index % 2 == 0 ? "Quistis" : "Squall",
                    IsPlayer = true,
                    CurrentHp = 405,
                    MaximumHp = 501,
                    InitialAtb = 5000
                }),
                new() { Id = "enemy", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible) { TextScale = textScale };
        UiView view = hud.BuildView();
        view.Resize(width, height);
        view.Draw(canvas, theme);
        BattleHudLayout layout = new(new(0, 0, width, height));
        for (int index = 0; index < count; index++)
        {
            BattleHudPartyRow row = BattleHudLayout.PartyRow(index, count, textScale);
            UiRect name = layout.Rect(520, row.Top, 150, row.VitalHeight);
            UiRect hp = layout.Rect(674, row.Top, 56, row.VitalHeight);
            UiRect gauge = layout.Rect(830, row.Top, 104, row.VitalHeight + 4);
            float gaugeCenter = InkCenter(gauge, color => color.Red >= 150 && color.Green >= 40 && color.Blue < 40);
            float nameCenter = InkCenter(name, IsText);
            float hpCenter = InkCenter(hp, IsText);
            Assert.True(Math.Abs(gaugeCenter - nameCenter) <= 2.5f * layout.Scale && Math.Abs(gaugeCenter - hpCenter) <= 2.5f * layout.Scale, $"Row {index}, gauge {gaugeCenter}, name {nameCenter}, HP {hpCenter}");
        }

        static bool IsText(SKColor color) => color.Red >= 150 && color.Red == color.Green && color.Green == color.Blue;

        float InkCenter(UiRect bounds, Func<SKColor, bool> matches)
        {
            List<int> rows = [];
            for (int y = (int)MathF.Floor(bounds.Y); y < (int)MathF.Ceiling(bounds.Bottom); y++)
            {
                for (int x = (int)MathF.Floor(bounds.X); x < (int)MathF.Ceiling(bounds.Right); x++)
                {
                    if (matches(bitmap.GetPixel(x, y)))
                    {
                        rows.Add(y);
                        break;
                    }
                }
            }
            Assert.NotEmpty(rows);
            return (rows[0] + rows[^1] + 1) / 2f;
        }
    }

    [Fact]
    public void ReadinessResetsAndNewCastOwnersPublishImmediately()
    {
        BattleSession battle = new(new BattleDefinition
        {
            Combatants = [new() { Id = "player", Name = "Player", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleCombatant actor = Assert.Single(battle.Combatants, actor => actor.IsPlayer);
        PartyVitalsSample previous = new(actor, null, null, new(200, 300), 0.8f, false);

        PartyVitalsSample ready = previous with { Gauge = 1, Ready = true };
        Assert.Equal((200, 1f), ready.InterpolateFrom(previous, 0.5f));
        PartyVitalsSample reset = previous with { Gauge = 0 };
        Assert.Equal((200, 0f), reset.InterpolateFrom(previous, 0.5f));
        Assert.Equal((200, 0f), reset.InterpolateFrom(ready, 0.5f));

        BattleAttackCommand command = new(actor.Id, "enemy", BattleTargetRequest.None, BattleAbility.GuardianForce, 1);
        PartyVitalsSample casting = previous with { Cast = command, Vital = new(450, 450), Gauge = 0.5f };
        PartyVitalsSample summoned = casting with { Gauge = 0.25f, Vital = new(400, 450) };
        Assert.Equal((450, 0.5f), casting.InterpolateFrom(previous, 0.5f));
        Assert.Equal((425, 0.375f), summoned.InterpolateFrom(casting, 0.5f));
        Assert.Equal((400, 0.25f), summoned.InterpolateFrom(casting with { Cast = command with { } }, 0.5f));
    }

    [Fact]
    public void RealCallbackPublishesIntermediateHpAndAtbWithoutAdvancingBattle()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        using BattleAssets battleAssets = new(assets.GameDirectory);
        BattleSession battle = InstalledBattlePractice.Create(new BattleDefinition
        {
            StageId = battleAssets.StageIds.First(),
            Combatants =
            [
                new() { Id = "player", Name = "Player", IsPlayer = true, ModelId = 0, CurrentHp = 600, MaximumHp = 600 },
                new() { Id = "enemy", Name = "Enemy", ModelId = 1, CurrentHp = 1000, MaximumHp = 1000 }
            ]
        }, BattleAtbMode.Normal, assets, battleAssets);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        for (int index = 0; index < 1200 && !battle.NativeEntryReady; index++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        BattleCombatant actor = Assert.Single(battle.Combatants, actor => actor.IsPlayer);
        NativeBattleContactHalf damage = new(battle.ReadPresentationModelOwner(actor.Id), 4, 0, 0, actor.NativeStatus0, 200, actor.NativeStatus1);
        typeof(BattleSession).GetMethod("PublishExpandedPartyPresentedContact", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(battle, [battle.ReadBattlePresentationRoster(), damage]);

        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { });
        BattlePresentedVital previousVital = battle.ReadDisplayedVital(actor.Id);
        NativeBattleAtbState previousAtb = Assert.IsType<NativeBattleAtbState>(actor.NativeAtb);
        TimeSpan callback = BattlePresentationTiming.ElapsedForCallbacks(1);
        hud.CaptureVitalsBeforeCallback(callback, callback);
        battle.AdvanceNativeGraphicsPresentation(callback);
        BattlePresentedVital currentVital = battle.ReadDisplayedVital(actor.Id);
        NativeBattleAtbState currentAtb = Assert.IsType<NativeBattleAtbState>(actor.NativeAtb);
        Assert.False(actor.IsReady);

        var (hp, gauge) = Read(TimeSpan.FromMilliseconds(16));
        var (nextHp, nextGauge) = Read(TimeSpan.FromMilliseconds(32));
        Assert.InRange(hp, currentVital.HitPoints + 1, previousVital.HitPoints - 1);
        Assert.InRange(nextHp, currentVital.HitPoints + 1, hp - 1);
        Assert.True(previousAtb.Current / (float)previousAtb.Maximum < gauge && gauge < nextGauge && nextGauge < currentAtb.Current / (float)currentAtb.Maximum);
        Assert.Equal((nextHp, nextGauge), Read(null));
        Assert.Equal((nextHp, nextGauge), Read(TimeSpan.Zero));
        Assert.Equal((currentVital.HitPoints, currentAtb.Current / (float)currentAtb.Maximum), Read(callback));
        Assert.Equal(currentVital, battle.ReadDisplayedVital(actor.Id));
        Assert.Equal(currentAtb, actor.NativeAtb);

        (int HitPoints, float Gauge) Read(TimeSpan? pending)
        {
            hud.UpdateVitalsPresentationPhase(pending);
            return hud.ReadAnimatedVitals(actor, null, null, currentVital);
        }
    }
}
