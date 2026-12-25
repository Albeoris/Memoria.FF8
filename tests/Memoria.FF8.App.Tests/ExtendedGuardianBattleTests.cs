using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ExtendedGuardianBattleTests
{
    [Theory]
    [InlineData(GuardianEffectKind.Odin, 0)]
    [InlineData(GuardianEffectKind.Gilgamesh, 7)]
    [InlineData(GuardianEffectKind.Gilgamesh, 8)]
    [InlineData(GuardianEffectKind.Gilgamesh, 9)]
    [InlineData(GuardianEffectKind.Gilgamesh, 10)]
    [InlineData(GuardianEffectKind.Phoenix, 0)]
    [InlineData(GuardianEffectKind.Boko, 0)]
    [InlineData(GuardianEffectKind.MiniMog, 0)]
    [InlineData(GuardianEffectKind.Moomba, 0)]
    [InlineData(GuardianEffectKind.Angelo, 0)]
    [InlineData(GuardianEffectKind.Angelo, 1)]
    [InlineData(GuardianEffectKind.Angelo, 2)]
    [InlineData(GuardianEffectKind.Angelo, 3)]
    public void InstalledAdditionalGuardianCompletesItsChargedAttack(GuardianEffectKind kind, int variant)
    {
        Run(new GuardianDefinition { Id = "tests/extra", Name = "Extra", Effects = [new(kind, variant)], DamagePower = 90, Character = kind == GuardianEffectKind.Angelo ? 4 : null });
    }

    [Theory]
    [InlineData(GuardianEffectMode.Random)]
    [InlineData(GuardianEffectMode.Sequential)]
    public void MultipleInstalledEffectsShareOneChargeAndAffinityChange(GuardianEffectMode mode)
    {
        Run(new GuardianDefinition { Id = "tests/sequence", Name = "Dual", Effects = [new(GuardianEffectKind.Boko), new(GuardianEffectKind.Moomba)], Mode = mode });
    }

    [Fact]
    public void ReassignedOriginalGuardianUsesEachAttackTiming()
    {
        Run(new GuardianDefinition { Id = "tests/changed", NativeId = 0, Name = "Changed", Effects = [new(GuardianEffectKind.Moomba), new(GuardianEffectKind.Native, 0)], Compatibility = 3500 }, 0);
    }

    [Fact]
    public void LastManagedSlotCanSummonWithoutLearnedBoost()
    {
        Run(new GuardianDefinition { Id = "tests/last", Name = "Last", Effects = [new(GuardianEffectKind.Boko)], Learned = [20, 21, 22, 23], Abilities = [91], SummonAffinity = 250 }, 31, learnedBoost: false);
    }

    private static void Run(GuardianDefinition definition, int guardianId = 16, bool learnedBoost = true)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, assets.ReadColdProcessNativeBattleMemory()) with { GlobalRandom = new(917) });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        GuardianEffectKind kind = definition.Effects[0].Kind;
        int row = definition.Character ?? 3;
        string casterId = $"party-{row}";
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            ExpandedBattleGuardianTests.PrepareParty(current, learnedBoost: guardianId == 0 && learnedBoost, guardianId: 0);
            IEnumerable<GuardianDefinition> preceding = Enumerable.Range(16, Math.Max(0, guardianId - 16)).Select(id => definition with { Id = $"tests/slot-{id}" });
            NativeCharacterVitals vitals = current.State.CharacterVitals!.WithGuardianRoster([.. preceding, definition]).AcquireGuardianForce(guardianId).RefreshGuardianForces().Rest();
            if (row != 3)
            {
                vitals = vitals.WithBattleParty([0, 1, 2, checked((byte)row)], 4);
                vitals.Records[row] = vitals.Records[row] with { Junction = vitals.Records[row].Junction with { Commands = vitals.Records[3].Junction.Commands } };
            }
            if (!vitals.Records[row].Junction.GuardianForceAssignments.Contains(guardianId))
            {
                vitals = vitals.ToggleGuardianForceJunction(row, guardianId);
            }
            if (kind == GuardianEffectKind.Phoenix)
            {
                vitals.Records[1] = vitals.Records[1] with { HitPoints = new(0, 0), Status = 1 };
            }
            if (kind == GuardianEffectKind.MiniMog)
            {
                vitals.GuardianForces[0] = vitals.GuardianForces[0] with { HitPoints = 1 };
            }
            current.SetCharacterVitals(vitals);
        });
        BattleSession battle = ExpandedBattleInstalledEntry.Start(world);
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.Id == casterId);
        BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable).ToArray();
        BattleActionDefinition action = Assert.Single(battle.ActionDefinitions, candidate => candidate.Ability == BattleAbility.GuardianForce && candidate.Id == guardianId);
        BattleGuardianSummon plan = Assert.IsType<BattleGuardianSummon>(action.GuardianSummon);
        Assert.True(battle.CanSelectExpandedGuardianForce(caster.Id, guardianId));
        Assert.Equal(learnedBoost, action.NativeGuardianBoostAvailable);
        if (action.NativeAction!.SplitOnDefeat)
        {
            enemies[0].CurrentHp = 1;
        }
        int enemyIndex = kind == GuardianEffectKind.Moomba ? 1 : 0;
        int targetHp = enemies[enemyIndex].CurrentHp;
        int start = battle.Events.Count;
        uint gil = battle.Capture().NativeGil!.Gil;
        BattleModelOwner owner = battle.ReadPresentationModelOwner(casterId);
        caster.Atb = BattleSession.AtbMaximum;
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: casterId, TargetId: action.Allies ? caster.Id : enemies[enemyIndex].Id, Ability: BattleAbility.GuardianForce, ActionId: guardianId));
        Assert.Equal(guardianId, Assert.Single(battle.GuardianForceCasts).Command.ActionId);
        if (definition.Effects.Length > 1)
        {
            BattleSession charging = battle.ForkForContinuation();
            charging.Tick();
            Assert.Equal(guardianId, Assert.Single(charging.GuardianForceCasts).Command.ActionId);
        }
        List<NativeBattleActionHeaderSlot> attacks = [];
        HashSet<BattleActionHeaderReference> seen = [];
        bool pressed = false;
        bool split = false;
        BattleSession? resumed = null;
        for (int tick = 0; tick < 6000 && !battle.Events.Skip(start).Any(entry => entry.ActorId == casterId && entry.Kind == "ActionComplete"); tick++)
        {
            if (battle.GuardianForceCasts.Count > 0 && battle.ActiveAction is null && process.ActiveActionToken is null && battle.QueuedActions.Count == 0)
            {
                world.ApplyBattleInput(new(BattleInputKind.AdvanceTurn));
            }
            battle.PublishNativeGuardianBoostMappedButtons(0x100);
            if (!pressed && battle.NativeGuardianBoost is { Enabled: true, Phase: 4, Window: 1 })
            {
                pressed = battle.PressNativeGuardianBoost();
                if (definition.Effects.Length > 1)
                {
                    resumed = battle.ForkForContinuation();
                }
            }
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            if (resumed is not null)
            {
                resumed.PublishNativeGuardianBoostMappedButtons(0x100);
                resumed.Tick();
                Assert.Equal(battle.NativeGuardianBoost, resumed.NativeGuardianBoost);
                Assert.Equal(battle.ActiveAction?.ActionId, resumed.ActiveAction?.ActionId);
            }
            foreach (var header in process.ActionPackets.PublishedHeaders())
            {
                if (header.Slot.Command == 254 && header.Slot.Source == owner)
                {
                    if (header.Slot.PresentationData is { SplitOnDefeat: true } presentation)
                    {
                        split |= process.ActionPackets.ReadHeaderContacts(header.Reference).Any(packet => presentation.ShouldSplit(packet.Primary));
                    }
                    if (!seen.Add(header.Reference))
                    {
                        continue;
                    }
                    Assert.Equal(64 + guardianId, header.Slot.Action);
                    attacks.Add(header.Slot);
                }
            }
        }
        Assert.Single(battle.Events.Skip(start), entry => entry.ActorId == casterId && entry.Kind == "ActionComplete");
        Assert.Equal(definition.Compatibility - definition.SummonAffinity, caster.GuardianForceCompatibility![guardianId]);
        Assert.Equal(gil, battle.Capture().NativeGil!.Gil);
        Assert.Equal(definition.Mode == GuardianEffectMode.Random ? 1 : plan.Attacks.Length, attacks.Count);
        Assert.All(attacks, header => Assert.Contains(plan.Attacks, attack => attack.MagicId == header.Effect));
        Assert.Equal(learnedBoost && attacks.Any(header => header.PresentationData!.ImmediateGuardianContacts == false), pressed);
        if (kind == GuardianEffectKind.Moomba)
        {
            Assert.True(enemies[enemyIndex].CurrentHp < targetHp);
        }
        if (kind == GuardianEffectKind.Phoenix)
        {
            Assert.True(battle.Combatants.Single(actor => actor.Id == "party-1").IsAlive);
        }
        if (kind == GuardianEffectKind.MiniMog)
        {
            Assert.True(battle.GuardianForces.Single(guardian => guardian.Id == 0).HitPoints > 1);
        }
        if (action.NativeAction!.SplitOnDefeat)
        {
            Assert.False(enemies[0].IsAlive);
            Assert.True(split);
            Assert.Contains(battle.EnemyDefeats, defeat => defeat.GuardianForceId == guardianId);
        }
        if (resumed is not null)
        {
            Assert.Equal(battle.Combatants.Select(actor => actor.CurrentHp), resumed.Combatants.Select(actor => actor.CurrentHp));
            Assert.Equal(battle.GuardianForces, resumed.GuardianForces);
        }
        Assert.Null(process.ActiveActionToken);
    }
}
