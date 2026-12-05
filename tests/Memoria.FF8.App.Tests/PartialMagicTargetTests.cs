using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class PartialMagicTargetTests
{
    [Fact]
    public void TripleCuragaCanHealTwoSelectedAlliesWithoutHealingTheHoveredThirdAlly()
    {
        BattleSession session = CreateSession(0x40000, spellName: "Curaga", injuredParty: true);
        List<BattleInput> inputs = [];
        BattleHudController hud = CreateHud(session, inputs);
        BeginTargetSelection(hud);
        Assert.Equal(3, hud.MagicCastCount);
        hud.SelectTarget("caster", true);
        hud.SelectTarget("ally", true);
        hud.SelectTarget("third-ally", false);

        hud.Navigate(MenuInput.Alternate);

        Assert.Equal(new[] { "caster", "ally" }, Assert.Single(inputs).MagicTargets);
        Assert.Equal(new ushort[] { 1, 2 }, TargetWords(session, Assert.Single(session.QueuedActions)));
        Complete(session);
        Assert.Equal(3, Assert.Single(session.Combatants[0].MagicStocks).Count);
        Assert.True(session.Combatants.Single(actor => actor.Id == "caster").CurrentHp > 1);
        Assert.True(session.Combatants.Single(actor => actor.Id == "ally").CurrentHp > 1);
        Assert.Equal(1, session.Combatants.Single(actor => actor.Id == "third-ally").CurrentHp);
        Assert.Equal(new[] { "caster", "ally" }, session.Events.Where(item => item.Kind == "Healing").Select(item => item.TargetId));
    }

    [Theory]
    [InlineData(0x20000u, 1)]
    [InlineData(0x40000u, 1)]
    [InlineData(0x40000u, 2)]
    public void AlternateConfirmsOnlyCollectedTargetsAndSpendsTheirActualStock(uint status, int count)
    {
        BattleSession session = CreateSession(status);
        List<BattleInput> inputs = [];
        BattleHudController hud = CreateHud(session, inputs);
        BeginTargetSelection(hud);
        for (int index = 0; index < count; index++)
        {
            hud.SelectTarget("enemy-a", true);
        }
        hud.SelectTarget("enemy-b", false);
        Assert.True(hud.CanConfirmMagicTargets);
        Assert.Empty(inputs);

        hud.Navigate(MenuInput.Alternate);

        BattleInput input = Assert.Single(inputs);
        Assert.Equal("enemy-a", input.TargetId);
        Assert.Equal(Enumerable.Repeat("enemy-a", count), input.MagicTargets);
        BattleAttackCommand queued = Assert.Single(session.QueuedActions);
        Assert.Equal(Enumerable.Repeat((ushort)8, count), TargetWords(session, queued));
        Assert.Equal(count == 2 && status == 0x40000 ? 3 : 0, queued.NativeMagicCastMode);
        Assert.False(hud.SelectingTarget);
        Assert.False(hud.CanConfirmMagicTargets);
        Assert.Empty(hud.MagicConfirmCaption);
        Complete(session);
        Assert.Equal(5 - count, Assert.Single(session.Combatants[0].MagicStocks).Count);
        Assert.Equal(count, session.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy-a"));
        Assert.DoesNotContain(session.Events, item => item.Kind == "Damage" && item.TargetId == "enemy-b");
    }

    [Theory]
    [InlineData(0x20000u)]
    [InlineData(0x40000u)]
    public void AlternateWithNoCollectedTargetsLeavesSelectionAndStockUnchanged(uint status)
    {
        BattleSession session = CreateSession(status);
        List<BattleInput> inputs = [];
        BattleHudController hud = CreateHud(session, inputs);
        BeginTargetSelection(hud);
        hud.SelectTarget("enemy-b", false);
        int casts = hud.MagicCastCount;

        hud.Navigate(MenuInput.Alternate);

        Assert.True(hud.SelectingTarget);
        Assert.Equal("enemy-b", hud.SelectedTarget!.Id);
        Assert.Equal(casts, hud.MagicCastCount);
        Assert.False(hud.CanConfirmMagicTargets);
        Assert.Empty(hud.MagicConfirmCaption);
        Assert.Empty(inputs);
        Assert.Empty(session.QueuedActions);
        Assert.Equal(5, Assert.Single(session.Combatants[0].MagicStocks).Count);
    }

    [Fact]
    public void CancelRemovesTheLastCollectedTargetBeforeAlternateConfirmation()
    {
        BattleSession session = CreateSession(0x40000);
        List<BattleInput> inputs = [];
        BattleHudController hud = CreateHud(session, inputs);
        BeginTargetSelection(hud);
        hud.SelectTarget("enemy-a", true);
        hud.SelectTarget("enemy-b", true);

        hud.Navigate(MenuInput.Cancel);

        Assert.True(hud.SelectingTarget);
        Assert.True(hud.CanConfirmMagicTargets);
        hud.SelectTarget("enemy-b", false);
        hud.Navigate(MenuInput.Alternate);
        BattleInput input = Assert.Single(inputs);
        Assert.Equal(new[] { "enemy-a" }, input.MagicTargets);
        BattleAttackCommand queued = Assert.Single(session.QueuedActions);
        Assert.Empty(queued.MagicCasts);
        Assert.Equal(new ushort[] { 8 }, TargetWords(session, queued));
    }

    [Fact]
    public void ConfirmationCaptionUsesConfiguredBindingOnlyWhileTargetsRemainCollected()
    {
        BattleSession session = CreateSession(0x40000);
        BattleHudController hud = CreateHud(session, []);
        hud.MagicConfirmBindingHint = "Custom card binding";
        BeginTargetSelection(hud);
        Assert.Empty(hud.MagicConfirmCaption);

        hud.SelectTarget("enemy-a", true);

        Assert.Contains("Custom card binding", hud.MagicConfirmCaption);
        Assert.Contains("×1", hud.MagicConfirmCaption);
        BattleUiTests.TestCanvas canvas = new();
        hud.BuildView().Draw(canvas, new UiTheme());
        Assert.Contains(canvas.TextDraws, draw => draw.Text.Contains("Custom card binding", StringComparison.Ordinal));
        hud.SelectTarget("enemy-b", true);
        Assert.Contains("×2", hud.MagicConfirmCaption);
        hud.Navigate(MenuInput.Cancel);
        Assert.Contains("×1", hud.MagicConfirmCaption);
        hud.Navigate(MenuInput.Cancel);
        Assert.True(hud.SelectingTarget);
        Assert.False(hud.CanConfirmMagicTargets);
        Assert.Empty(hud.MagicConfirmCaption);
        hud.Navigate(MenuInput.Alternate);
        Assert.Empty(session.QueuedActions);
    }

    private static void BeginTargetSelection(BattleHudController hud)
    {
        hud.BuildView();
        hud.Choose(0);
        hud.Choose(0);
        Assert.True(hud.SelectingTarget);
    }

    private static BattleHudController CreateHud(BattleSession session, List<BattleInput> inputs)
    {
        return new(session, session.QueueAttack, () => { }, () => { }, execute: input =>
        {
            inputs.Add(input);
            session.QueueAction(input);
        });
    }

    private static ushort[] TargetWords(BattleSession session, BattleAttackCommand command)
    {
        IEnumerable<BattleTargetRequest> requests = command.MagicCasts.IsDefaultOrEmpty ? [command.TargetRequest] : command.MagicCasts.Select(cast => cast.Targets);
        return requests.Select(request => NativeBattleTargetRequestAdapter.ProjectOriginalWord(request, target => session.Combatants.Single(actor => actor.Id == target.ActorId).Slot)!.Value).ToArray();
    }

    private static void Complete(BattleSession session)
    {
        for (int frame = 0; frame < 1200 && (session.ActiveAction is not null || session.QueuedActions.Count != 0 || session.Presentation!.HasActiveAction); frame++)
        {
            session.Tick();
        }
        Assert.Null(session.ActiveAction);
        Assert.Empty(session.QueuedActions);
        Assert.False(session.Presentation!.HasActiveAction);
    }

    private static BattleSession CreateSession(uint status, string spellName = "Fire", bool injuredParty = false)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleActionDefinition spell = Assert.Single(assets.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.Name == spellName);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        NativeCharacterVital character = vitals.Records[0];
        BattleNativePlayerStatRules rules = assets.ReadPlayerNativeStatRules(vitals, 0);
        BattleNativeCharacterGrowth growth = new(character.HitPointBonus, character.StatBonuses.ToImmutableArray());
        BattleStock stock = new(spell.Id, 5);
        NativeMagicStock[] inventory = BattleCombatant.ExpandMagicStocks([stock]);
        BattleNativePlayerStatistics statistics = rules.Project(inventory, growth);
        BattleEncounter formation = assets.LoadEncounter(7);
        BattleStage stage = assets.LoadStage(formation.StageId);
        BattleEnemyPlacement[] placements = NativeBattleComponentInputs.SelectEnemies(formation, preserveOriginalFormationEnemies: true).Take(2).ToArray();
        BattleDefinition original = NativeBattleMusicSessionPresentationTests.CreateDefinition(game, assets, out _);
        BattleCombatantDefinition caster = original.Combatants[0] with
        {
            Id = "caster",
            Name = "Caster",
            MaximumHp = statistics.MaximumHp,
            CurrentHp = injuredParty ? 1 : statistics.MaximumHp,
            Magic = statistics.Magic,
            NativeStatus1 = status,
            Abilities = [BattleAbility.Magic],
            MagicStocks = [stock],
            NativePlayerStatRules = rules,
            NativeGrowth = growth,
            NativeStatusResistances = new byte[40]
        };
        BattleCombatantDefinition[] party = injuredParty ? [caster, Ally("ally", 3), Ally("third-ally", 4)] : [caster, Ally("ally", 3)];
        BattleCombatantDefinition[] actors = [.. party, Enemy("enemy-a", placements[0]), Enemy("enemy-b", placements[1])];
        BattleDefinition definition = NativeBattleComponentInputs.PrepareMusic(original with
        {
            Combatants = actors,
            EncounterId = formation.Id,
            StageId = formation.StageId,
            NativeStageSource = stage.NativeSource,
            NativeStageCameraBank = stage.NativeCameraBank,
            NativeStageCameraSelectors = [formation.PrimaryCamera, formation.AlternativeCamera],
            NativeStageCameraControl = stage.NativeCameraControl,
            NativeActions = assets.NativeActions.ToArray(),
            ActionDefinitions = [spell],
            NativeFieldBattleRules = 0,
            NativeMessageSpeed = 1,
            NativeStatusRules = assets.ReadNativeStatusRules(0),
            NativeCommonEffectTexture = game.ReadNativeCommonEffectTexture(),
            NativeEffectCatalog = game.ReadNativeEffectCatalogForEffects([spell.NativeAction!.MagicId])
        }, game.GameDirectory, 0, 5, -1);
        NativeBattleGraphicsDefinition graphics = assets.ReadNativeGraphicsDefinition(actors, game.ReadNativeBattleGraphicsRules(), formation);
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        for (int frame = 0; frame < 600 && (!battle.NativeEntryReady || !battle.CanChoosePlayerCommand(caster.Id)); frame++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        Assert.True(battle.CanChoosePlayerCommand(caster.Id));
        return battle;

        BattleCombatantDefinition Ally(string id, int model)
        {
            return new()
            {
                Id = id,
                Name = id,
                IsPlayer = true,
                ModelId = model,
                WeaponId = vitals.Records[model].Weapon,
                MaximumHp = 1000,
                CurrentHp = injuredParty ? 1 : 1000,
                NativeDeathCount = 0,
                NativeStatusResistances = new byte[40]
            };
        }

        BattleCombatantDefinition Enemy(string id, BattleEnemyPlacement placement)
        {
            return new()
            {
                Id = id,
                Name = assets.ReadEnemyName(placement.ModelId),
                ModelId = placement.ModelId,
                SceneSlot = placement.Slot,
                Information246 = assets.ReadEnemyNativeInformation246(placement.ModelId),
                Information254 = assets.ReadEnemyNativeEntryFlags(placement.ModelId),
                MaximumHp = 60000,
                CurrentHp = 60000,
                Speed = 1,
                ElementDefenses = [800, 800, 800, 800, 800, 800, 800, 800],
                NativeStatusResistances = new byte[40]
            };
        }
    }
}
