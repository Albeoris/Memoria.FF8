using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GuardianCommandPresentationTests
{
    [Fact]
    public void LearnedTauntAndSightUnseeingCompleteThroughTheInstalledAttackPresentation()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, assets.ReadColdProcessNativeBattleMemory());
        GameSession session = new(field with { GlobalRandom = new(917) });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        ExpandedBattleInstalledEntry.Prepare(world, session, PrepareCommands);
        BattleSession battle = ExpandedBattleInstalledEntry.Start(world);
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.Id == "party-3");
        BattleCombatant enemy = battle.Combatants.First(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
        BattleModelOwner owner = battle.ReadPresentationModelOwner(caster.Id);
        int initialHp = enemy.CurrentHp;
        Execute(EngineGuardianAbilities.TauntCommand);
        Assert.Equal(caster.Id, battle.Capture().Taunts[enemy.Id]);
        Assert.Equal(initialHp, enemy.CurrentHp);
        Assert.NotEqual(0, caster.NativeStatus0 & 8);
        Execute(EngineGuardianAbilities.SightUnseeingCommand);
        Assert.Equal(0, caster.NativeStatus0 & 8);
        Assert.True(enemy.CurrentHp < initialHp);

        void Execute(byte command)
        {
            caster.Atb = BattleSession.AtbMaximum;
            Assert.True(Assert.Single(battle.GetNativePlayerActionChoices(caster.Id, false, command)).Available);
            int start = battle.Events.Count;
            battle.QueueNativePlayerCommand(caster.Id, enemy.Id, command, 0);
            BattleAttackCommand queued = Assert.Single(battle.QueuedActions, action => action.ActorId == caster.Id);
            Assert.Equal(command, queued.NativeAction!.Command);
            Assert.Equal(enemy.Id, queued.TargetId);
            bool presented = false;
            for (int tick = 0; tick < 1200 && !battle.Events.Skip(start).Any(entry => entry.ActorId == caster.Id && entry.Kind == "ActionComplete"); tick++)
            {
                world.ApplyBattleInput(new(BattleInputKind.Tick));
                presented |= process.ActionPackets.PublishedHeaders().Any(header => header.Slot.Source == owner && header.Slot.Command == 1);
            }
            Assert.True(presented);
            Assert.Single(battle.Events.Skip(start), entry => entry.ActorId == caster.Id && entry.Kind == "ActionComplete");
            Assert.Null(process.ActiveActionToken);
        }
    }

    private static void PrepareCommands(GameSession session)
    {
        ExpandedBattleGuardianTests.PrepareParty(session, learnedBoost: false, guardianId: 0);
        GuardianDefinition guardian = new()
        {
            Id = "tests/commands",
            Name = "Commands",
            Effects = [new(GuardianEffectKind.Native)],
            AbilityKeys = [EngineGuardianAbilities.Taunt, EngineGuardianAbilities.SightUnseeing]
        };
        NativeCharacterVitals vitals = session.State.CharacterVitals!.WithGuardianRoster([guardian]).AcquireGuardianForce(16).RefreshGuardianForces().Rest().ToggleGuardianForceJunction(3, 16);
        for (int index = 0; index < guardian.AbilityKeys.Length; index++)
        {
            string key = guardian.AbilityKeys[index];
            int ability = vitals.MenuDefinitions.Extensions.Single(extension => extension.Id == key).Ability;
            vitals = vitals.SelectGuardianForceLearning(16, ability).AwardGuardianForceAbilityPoints(16, 150).SetJunctionAbility(3, index, ability, true);
            Assert.True(vitals.HasEquippedCommand(3, key));
        }
        vitals.Records[3] = vitals.Records[3] with { Status = 8 };
        session.SetCharacterVitals(vitals);
    }
}
