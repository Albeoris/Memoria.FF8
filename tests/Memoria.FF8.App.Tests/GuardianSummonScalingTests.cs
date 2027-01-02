using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class GuardianSummonScalingTests
{
    [Fact]
    public void InstalledAdditionalGuardianAttacksOnlyUseBoostForScaledDamage()
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        GuardianDefinition owner = new() { Id = "tests/guardian", Name = "Guardian", DamagePower = 90 };
        Check(new(GuardianEffectKind.Odin), 11, 13);
        Check(new(GuardianEffectKind.Gilgamesh, 7), 11, 18);
        Check(new(GuardianEffectKind.Gilgamesh, 8), 35);
        Check(new(GuardianEffectKind.Gilgamesh, 9), 11, 18);
        Check(new(GuardianEffectKind.Gilgamesh, 10), 11, 18);
        Check(new(GuardianEffectKind.Phoenix), 11, 12);
        byte[] durations = [10, 12, 16, 17];
        for (byte stage = 0; stage < 4; stage++)
        {
            byte[] data = new byte[64];
            data[45] = stage;
            Check(new(GuardianEffectKind.Boko), 11, durations[stage], new NativePocketStationState(NativeInputConfiguration.OriginalInitHash, [.. data]));
        }
        Check(new(GuardianEffectKind.MiniMog), 24);
        Check(new(GuardianEffectKind.Moomba), 28);
        Check(new(GuardianEffectKind.Angelo), 1);
        Check(new(GuardianEffectKind.Angelo, 1), 1);
        Check(new(GuardianEffectKind.Angelo, 2), 2);
        Check(new(GuardianEffectKind.Howl), 2);

        void Check(GuardianEffect effect, byte type, byte duration = 0, NativePocketStationState? pocket = null)
        {
            BattleNativeAction hit = GuardianEffectRules.Resolve(16, owner with { Effects = [effect] }, effect, assets.NativeActions, pocket);
            Assert.Equal(type, hit.AttackType);
            Assert.Equal(type == 11, GuardianEffectRules.UsesBoost(hit));
            Assert.Equal(((byte)0, duration), GuardianEffectRules.BoostTiming(hit));
            if (type == 11)
            {
                int Damage(int sumMag, int boost) => NativeBattleDamage.GuardianForce(80, hit.Power, 30, hit.LevelModifier ?? 0, hit.PowerModifier ?? 0, sumMag, 128, boost);
                Assert.True(Damage(40, 100) > Damage(0, 100));
                Assert.True(Damage(0, 125) > Damage(0, 100));
            }
        }
    }

    [Fact]
    public void TwoPinionsThenGuardianThenOnePinionUseExactlyThreeItems()
    {
        const string casterId = "party-3";
        const int pinion = 31;
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory());
        GameSession session = new(field with { SavedBattleFlags = game.ReadNewGameSavedBattleFlags() });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        GameplayTuning tuning = session.State.GameplayPreferences.Tuning with { MultiItemCommand = 13, MaximumDamage = 1 };
        session.ConfigureGameplayTuning(tuning, tuning);
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) =>
        {
            NativeItemStock[] inventory = Enumerable.Repeat(new NativeItemStock(0, 0), definition.NativeItemInventory!.Length).ToArray();
            inventory[0] = new(pinion, 3);
            return definition with
            {
                Combatants = definition.Combatants.Select(actor => actor.Id == casterId ? actor with { NativeCommands = actor.NativeCommands.Add(new(13, "W-Item", 0x82, 0)) } : actor).ToArray(),
                NativeItemInventory = inventory,
                NativeFieldBattleRules = 0
            };
        });
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            ExpandedBattleGuardianTests.PrepareParty(current, learnedBoost: false, guardianId: 0);
            GuardianDefinition phoenix = new() { Id = "tests/phoenix", Name = "Phoenix", Effects = [new(GuardianEffectKind.Phoenix)], AutoSummon = GuardianAutoSummon.Phoenix, OncePerBattle = true, Learned = [21] };
            NativeCharacterVitals vitals = current.State.CharacterVitals!.WithGuardianRoster([phoenix]).AcquireGuardianForce(16).RefreshGuardianForces().Rest().ToggleGuardianForceJunction(3, 16);
            current.SetCharacterVitals(vitals.SetJunctionAbility(3, 1, 23, true));
        }, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: ExpandedBattleInstalledEntry.Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        ExpandedBattleInstalledEntry.WaitForEntry(world, battle);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == casterId);
        BattleCombatant enemy = battle.Combatants.First(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
        BattleActionDefinition item = battle.ActionDefinitions.Single(action => action.Ability == BattleAbility.Item && action.Id == pinion);
        string target = item.Allies ? casterId : enemy.Id;
        BattleInput useItem = new(BattleInputKind.Action, ActorId: casterId, TargetId: target, Ability: BattleAbility.Item, ActionId: pinion);
        Execute(useItem with { MultiItem = new(13, [new(pinion, target), new(pinion, target)]) }, 2, 1);
        Assert.False(battle.HasUsedGuardianForceSummon(16));
        Assert.Equal(4, battle.Capture().NativeScriptState.SavedBattleFlagsSetMask & 4);
        Execute(new(BattleInputKind.Action, ActorId: casterId, TargetId: enemy.Id, Ability: BattleAbility.GuardianForce, ActionId: 16), 1, 1);
        Assert.True(battle.HasUsedGuardianForceSummon(16));
        Assert.False(battle.IsGuardianCommandBlocked(item.NativeAction));
        Execute(useItem, 1, 0);
        Assert.True(battle.HasUsedGuardianForceSummon(16));

        void Execute(BattleInput input, int actions, int stock)
        {
            caster.Atb = BattleSession.AtbMaximum;
            int first = battle.Events.Count;
            int hp = enemy.CurrentHp;
            world.ApplyBattleInput(input);
            int Completed() => battle.Events.Skip(first).Count(entry => entry.ActorId == casterId && entry.Kind == "ActionComplete");
            for (int tick = 0; tick < 6000 && Completed() < actions; tick++)
            {
                if (battle.GuardianForceCasts.Count > 0 && battle.ActiveAction is null && battle.QueuedActions.Count == 0)
                {
                    world.ApplyBattleInput(new(BattleInputKind.AdvanceTurn));
                }
                world.ApplyBattleInput(new(BattleInputKind.Tick));
            }
            Assert.Equal(actions, Completed());
            Assert.Equal(hp - actions, enemy.CurrentHp);
            Assert.Equal(stock, battle.Items.Where(entry => entry.Id == pinion).Sum(entry => entry.Count));
        }
    }

    [Fact]
    public void PhoenixSummonHelpAndBattleRefusalFollowTheInterfaceLanguage()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        GuardianDefinition phoenix = new()
        {
            Id = "tests/rebirth", Name = "Phoenix", Effects = [new(GuardianEffectKind.Phoenix)],
            Unlock = GuardianUnlock.Phoenix, AutoSummon = GuardianAutoSummon.Phoenix, OncePerBattle = true, Learned = [21]
        };
        NativeCharacterVitals stock = assets.ReadNewGameCharacterVitals();
        NativeCharacterVitals vitals = stock.WithGuardianRoster([phoenix]).AcquireGuardianForce(16).RefreshGuardianForces().Rest();
        GameState state = new() { CharacterVitals = vitals, CharacterAppearance = assets.ReadNewGameCharacterAppearance() };
        LiveMenuCatalog menu = LiveMenuCatalog.ReadInstalled(assets);
        Ff7BattleCommandOption option = new(Ff7BattleCommand.Magic, 0xFE50, 0, true, true) { Category = "GF", UnsupportedReason = GuardianRosterText.Spent };
        HashSet<string> hints = [];
        HashSet<string> rejections = [];
        foreach (string language in new[] { "en", "fr", "de", "it", "es", "ja", "ru" })
        {
            menu.InterfaceLanguage = () => language;
            MenuGuardianForce entry = LiveMenuData.Build(state, catalog: menu).GuardianForces.Single(gf => gf.NativeId == 16);
            string hint = Assert.Single(entry.LearningChoices, choice => choice.IsPassive).Description!;
            Assert.True(hints.Add(hint), hint);
            string Localize(string key, string original) => SystemTextCatalog.TranslateCatalogKey(null, key, original, language);
            BattleUiTests.TestCanvas canvas = new();
            Ff7Scene.DrawBattleUnsupportedAbility(canvas, new UiTheme(), new(new(0, 0, 960, 672)), 1, option, Localize);
            string rejection = Assert.Single(canvas.TextDraws, draw => draw.Color == new UiColor(255, 80, 80)).Text;
            Assert.True(rejections.Add(rejection), rejection);
            if (language == "ru")
            {
                Assert.Equal("Феникс", entry.Name);
                Assert.Contains("перо", hint);
                Assert.Contains("призывали", rejection);
                Assert.Equal("Firebird", GuardianRosterText.Name(phoenix with { Name = "Firebird" }, menu.SystemText));
            }
        }
    }
}
