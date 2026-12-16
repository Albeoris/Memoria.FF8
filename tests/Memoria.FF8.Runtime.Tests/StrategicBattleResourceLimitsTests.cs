using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class StrategicBattleResourceLimitsTests
{
    [Fact]
    public void DrawCastReservesTheSpellForItsOwnActorButStockDoesNot()
    {
        BattleSession battle = Prepare();
        battle.QueueAction("party-0", "enemy-0", BattleAbility.Draw, 1, drawCast: true, drawCastTargetId: "enemy-0");
        battle.QueueAction("party-1", "enemy-0", BattleAbility.Draw, 1);
        BattleSession continued = BattleSession.Restore(battle.Capture());

        Assert.False(continued.CanUseStrategicResource("party-0", BattleAbility.Magic, 1));
        Assert.True(continued.CanUseStrategicResource("party-1", BattleAbility.Magic, 1));
        Assert.False(continued.CanUseStrategicResource("party-0", BattleAbility.LimitBreak, (16 << 16) | 1));
        Assert.True(continued.CanUseStrategicResource("party-0", BattleAbility.Item, 1));
        Assert.True(continued.CanUseStrategicResource("party-0", BattleAbility.GuardianForce, 1));
    }

    [Theory]
    [InlineData(BattleAbility.Magic, 1)]
    [InlineData(BattleAbility.Item, 1)]
    [InlineData(BattleAbility.GuardianForce, 1)]
    [InlineData(BattleAbility.Item, 101)]
    public void SavedUseAppliesOnlyToTheSameCharacterResourceAndBattle(BattleAbility ability, int action)
    {
        BattleSession battle = Prepare();
        BattleSnapshot snapshot = battle.Capture() with { StrategicActionUses = ImmutableHashSet.Create(new BattleStrategicActionUse("party-0", ability, action)) };
        BattleSession continued = BattleSession.Restore(snapshot).ForkForContinuation();

        Assert.False(continued.CanUseStrategicResource("party-0", ability, action));
        Assert.True(continued.CanUseStrategicResource("party-0", ability, action + 1));
        Assert.True(continued.CanUseStrategicResource("party-1", ability, action));
        Assert.True(Prepare().CanUseStrategicResource("party-0", ability, action));
        if (ability == BattleAbility.Item && action == 101)
        {
            Assert.False(continued.CanUseStrategicResource("party-0", BattleAbility.LimitBreak, 14 << 16));
            Assert.True(continued.CanUseStrategicResource("party-0", BattleAbility.LimitBreak, (14 << 16) | 1));
        }
    }

    [Fact]
    public void AutoPotionUsesTheSameItemAllowanceAndKeepsTheNativePriority()
    {
        BattleSession battle = new(new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Items = [new(1, 5), new(2, 5), new(3, 5)],
            Combatants = [new() { Id = "party-0", Name = "First", IsPlayer = true }, new() { Id = "party-1", Name = "Second", IsPlayer = true }, new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleSession restored = BattleSession.Restore(battle.Capture() with
        {
            StrategicActionUses = [new("party-0", BattleAbility.Item, 3), new("party-0", BattleAbility.Item, 1)]
        });

        Assert.Equal(3, Select(battle, "party-0", 1200));
        Assert.Equal(2, Select(restored, "party-0", 1200));
        Assert.Equal(0, Select(restored, "party-0", 800));
        Assert.Equal(3, Select(restored, "party-1", 1200));
        Assert.All(restored.Items, stock => Assert.Equal(5, stock.Count));

        static int Select(BattleSession battle, string actor, int missing) =>
            Assert.IsType<int>(DetachedExpandedAiFixture.InvokeBattle(battle, "SelectNativeAutoPotionItem", actor, missing));
    }

    [Fact]
    public void ScanUsesTheOtherAvailableCasterAndNeverWaitsForASpentCaster()
    {
        BattleSession battle = Prepare();
        BattleStrategicActionUse first = new("party-0", BattleAbility.Magic, 50);
        BattleStrategicActionUse second = new("party-1", BattleAbility.Magic, 50);
        BattleSnapshot snapshot = battle.Capture();
        BattleSession oneCaster = BattleSession.Restore(snapshot with { StrategicActionUses = ImmutableHashSet.Create(first) });
        Bind(oneCaster);
        BattleInput scan = oneCaster.PlanStrategicAutoPlayInput(null);
        Assert.Equal((BattleInputKind.Action, "party-1", BattleAbility.Magic, 50), (scan.Kind, scan.ActorId, scan.Ability, scan.ActionId));

        BattleSession allSpent = BattleSession.Restore(snapshot with { StrategicActionUses = ImmutableHashSet.Create(first, second, first with { ActionId = 1 }, second with { ActionId = 1 }) });
        Bind(allSpent);
        BattleInput fallback = allSpent.PlanStrategicAutoPlayInput(null);

        Assert.Equal(BattleInputKind.Action, fallback.Kind);
        Assert.Equal(BattleAbility.Attack, fallback.Ability);
        Assert.Equal(1, allSpent.ReadStrategicAutoPlayProgress().UncoveredScanTypes);
        Assert.False(allSpent.Capture().NativeScannedModels!.Contains(16));
    }

    [Fact]
    public void AnUrgentHealingDrawCastSharesTheSpellAllowance()
    {
        BattleSession battle = Prepare(scanKnown: true, recoveryDraw: true);
        battle.Combatants[0].CurrentHp = 20;
        BattleInput recovery = battle.PlanStrategicAutoPlayInput(null);
        Assert.Equal((BattleAbility.Draw, 22, true, "enemy-0", "party-0"), (recovery.Ability, recovery.ActionId, recovery.DrawCast, recovery.TargetId, recovery.DrawCastTargetId));

        BattleSnapshot used = battle.Capture() with
        {
            StrategicActionUses = ImmutableHashSet.Create(new BattleStrategicActionUse("party-0", BattleAbility.Magic, 22), new BattleStrategicActionUse("party-1", BattleAbility.Magic, 22))
        };
        BattleSession continued = BattleSession.Restore(used);
        Bind(continued);
        BattleInput other = continued.PlanStrategicAutoPlayInput(null);

        Assert.False(other.DrawCast && other.ActionId == 22);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadyAllyCanAttackACoveredEnemyWhileTheCollectorWaitsOrDraws(bool queued)
    {
        BattleSession battle = Prepare(scanKnown: true, pendingStock: true, coveredEnemy: true, secondDrawer: queued);
        if (queued)
        {
            battle.QueueAction("party-0", "enemy-0", BattleAbility.Draw, 1);
        }
        else
        {
            battle.Combatants[0].Atb = 0;
        }

        BattleInput input = battle.PlanStrategicAutoPlayInput(null);

        Assert.Equal((BattleInputKind.Action, "party-1", "enemy-1", BattleAbility.Attack), (input.Kind, input.ActorId, input.TargetId, input.Ability));
        battle.QueueAction(input.ActorId!, input.TargetId!, input.Ability, input.ActionId);
        BattleAttackCommand attack = Assert.Single(battle.QueuedActions, item => item.Ability == BattleAbility.Attack);
        Assert.Equal(BattleTargetReplacement.None, attack.TargetRequest.Replacement);
        Assert.Equal("enemy-1", attack.TargetId);
    }

    [Fact]
    public void ReadyAllyCanMitigateDamageWithoutRepeatingTheCollectorsDraw()
    {
        BattleSession battle = Prepare(scanKnown: true, defenseSpells: true, pendingStock: true);
        BattleCombatant collector = battle.Combatants[0];
        collector.LastAttackerId = "enemy-0";
        battle.QueueAction(collector.Id, "enemy-0", BattleAbility.Draw, 1);
        battle = BattleSession.Restore(battle.Capture() with
        {
            Events = [new(0, "Damage", "enemy-0", collector.Id, 80, "Contact") { ProtectMitigatesDamage = true }]
        });
        Bind(battle);

        BattleInput input = battle.PlanStrategicAutoPlayInput(null);

        Assert.Equal((BattleInputKind.Action, "party-1", "party-0", BattleAbility.Magic, 29), (input.Kind, input.ActorId, input.TargetId, input.Ability, input.ActionId));
        battle.QueueAction(input.ActorId!, input.TargetId!, input.Ability, input.ActionId);
        Assert.Single(battle.QueuedActions, item => item.Ability == BattleAbility.Draw);
        Assert.False(battle.CanUseStrategicResource("party-1", BattleAbility.Magic, 29));
    }

    [Fact]
    public void QueuedScanProtectsItsUnobservedTypeWithoutHoldingBackTheOtherActor()
    {
        BattleSession battle = Prepare(coveredEnemy: true);
        battle.QueueAction("party-0", "enemy-0", BattleAbility.Magic, 50);

        BattleInput input = battle.PlanStrategicAutoPlayInput(null);

        Assert.Equal((BattleInputKind.Action, "party-1", "enemy-1", BattleAbility.Attack), (input.Kind, input.ActorId, input.TargetId, input.Ability));
        Assert.False(battle.Capture().NativeScannedModels!.Contains(16));
    }

    [Fact]
    public void PendingGuardianAcquisitionProtectsBothSourcesWithoutInvitingAnotherDraw()
    {
        BattleSession battle = Prepare(scanKnown: true, coveredEnemy: true, sharedGuardian: true);
        battle.QueueAction("party-0", "enemy-0", BattleAbility.Draw, 70);

        BattleInput input = battle.PlanStrategicAutoPlayInput(null);

        Assert.Equal(BattleInputKind.Tick, input.Kind);
        Assert.Single(battle.QueuedActions, item => item.Ability == BattleAbility.Draw);
    }

    [Theory]
    [InlineData(1, 20, 3, BattleAbility.Attack)]
    [InlineData(1, 20, 0, BattleAbility.Draw)]
    [InlineData(1, 0, 3, BattleAbility.Draw)]
    [InlineData(2, 20, 3, BattleAbility.Draw)]
    public void AThreatenedSoloFighterStopsRepeatingAlreadyCollectedDraws(int members, int hostileDamage, int previousStock, BattleAbility expected)
    {
        BattleSession battle = Prepare(scanKnown: true, pendingStock: true, secondDrawer: false, solo: members == 1);
        BattleCombatant solo = battle.Combatants[0];
        solo.CurrentHp -= 20;
        BattleSnapshot saved = battle.Capture() with
        {
            Events = [new(0, "Damage", "enemy-0", solo.Id, hostileDamage, "Enemy attack")],
            OriginalStockDrawOperations = [new(1, solo.Id, "enemy-0", new(1, (byte)previousStock, (byte)previousStock, previousStock == 0))],
            StrategicActionUses = battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => new BattleStrategicActionUse(actor.Id, BattleAbility.Magic, 1)).ToImmutableHashSet()
        };
        BattleSession continued = BattleSession.Restore(saved);
        Bind(continued);

        BattleInput input = continued.PlanStrategicAutoPlayInput(null);

        Assert.Equal((BattleInputKind.Action, solo.Id, "enemy-0", expected), (input.Kind, input.ActorId, input.TargetId, input.Ability));
        Assert.Equal(previousStock != 0 && expected == BattleAbility.Attack ? 1 : 0, continued.ReadStrategicAutoPlayProgress().Stocked);
    }

    [Theory]
    [InlineData(35, true, true, BattleAbility.Attack)]
    [InlineData(35, true, false, BattleAbility.Draw)]
    [InlineData(0, true, true, BattleAbility.Draw)]
    [InlineData(35, false, true, BattleAbility.Draw)]
    public void LethalEnemyContactDefersFirstStockUntilAlliesRecover(int damage, bool hostile, bool multipleEnemies, BattleAbility expected)
    {
        BattleSession battle = Prepare(scanKnown: true, pendingStock: true, coveredEnemy: multipleEnemies, secondDrawer: false);
        BattleCombatant recipient = battle.Combatants[0];
        recipient.CurrentHp = 52;
        BattleSession restored = BattleSession.Restore(battle.Capture() with
        {
            Events = [new(0, "Damage", hostile ? "enemy-0" : "party-1", recipient.Id, damage, "Contact")],
            StrategicActionUses = battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => new BattleStrategicActionUse(actor.Id, BattleAbility.Magic, 1)).ToImmutableHashSet()
        });
        Bind(restored);

        Assert.Equal(expected, restored.PlanStrategicAutoPlayInput(null).Ability);
        Assert.Equal(1, restored.ReadStrategicAutoPlayProgress().EligibleUnstocked);
        restored.Combatants[0].CurrentHp = restored.Combatants[0].MaximumHp;
        Assert.Equal(BattleAbility.Draw, restored.PlanStrategicAutoPlayInput(null).Ability);
    }

    [Theory]
    [InlineData(false, false, BattleAbility.Magic, 50)]
    [InlineData(true, true, BattleAbility.Draw, 70)]
    public void LethalEnemyContactKeepsFirstScanAndGuardianAcquisition(bool scanKnown, bool sharedGuardian, BattleAbility expectedAbility, int expectedId)
    {
        BattleSession battle = Prepare(scanKnown: scanKnown, pendingStock: true, coveredEnemy: true, sharedGuardian: sharedGuardian);
        BattleCombatant recipient = battle.Combatants[0];
        recipient.CurrentHp = 52;
        BattleSession restored = BattleSession.Restore(battle.Capture() with
        {
            Events = [new(0, "Damage", "enemy-0", recipient.Id, 35, "Contact")]
        });
        Bind(restored);

        BattleInput input = restored.PlanStrategicAutoPlayInput(null);
        Assert.Equal((expectedAbility, expectedId), (input.Ability, input.ActionId));
    }

    [Theory]
    [InlineData(true, false, false, BattleAbility.Draw, 1)]
    [InlineData(true, false, true, BattleAbility.Magic, 1)]
    [InlineData(false, false, true, BattleAbility.Magic, 50)]
    [InlineData(true, true, true, BattleAbility.Draw, 70)]
    public void TrainingDefersOrdinaryStockWhileKeepingScanAndGuardianAcquisition(bool scanKnown, bool sharedGuardian, bool training, BattleAbility expectedAbility, int expectedId)
    {
        BattleSession battle = Prepare(scanKnown: scanKnown, pendingStock: true, coveredEnemy: true, sharedGuardian: sharedGuardian);
        BattleInput input = battle.PlanStrategicAutoPlayInput(null, deferOrdinaryStock: training);
        Assert.Equal((expectedAbility, expectedId), (input.Ability, input.ActionId));
        Assert.Equal(1, battle.ReadStrategicAutoPlayProgress().EligibleUnstocked - (sharedGuardian ? 2 : 0));
    }

    [Theory]
    [InlineData(true, false, 1100, false, false, false, true)]
    [InlineData(false, false, 1100, false, false, false, false)]
    [InlineData(true, true, 1100, false, false, false, false)]
    [InlineData(true, false, 1700, false, false, false, false)]
    [InlineData(true, false, 800, false, false, false, false)]
    [InlineData(true, false, 1100, true, false, false, false)]
    [InlineData(true, false, 1100, false, true, false, false)]
    [InlineData(true, false, 1100, false, false, true, false)]
    public void UrgentProtectUsesOnlyConfirmedPhysicalDamageThatChangesSurvival(bool mitigatable, bool newerMagic, int health, bool alreadyProtected, bool pending, bool spent, bool expected)
    {
        BattleSession battle = Prepare(scanKnown: true, defenseSpells: true, pendingStock: true, coveredEnemy: true);
        BattleCombatant recipient = battle.Combatants[0];
        recipient.CurrentHp = health;
        if (alreadyProtected)
        {
            recipient.NativeStatus1 = 0x20;
        }
        if (pending)
        {
            battle.QueueAction("party-0", recipient.Id, BattleAbility.Magic, 29);
        }
        BattleEvent contact = new(0, "Damage", "enemy-0", recipient.Id, 800, "Contact") { ProtectMitigatesDamage = mitigatable };
        BattleEvent roundTrip = Assert.IsType<BattleEvent>(JsonSerializer.Deserialize<BattleEvent>(JsonSerializer.Serialize(contact)));
        Assert.Equal(mitigatable, roundTrip.ProtectMitigatesDamage);
        if (!mitigatable)
        {
            Assert.DoesNotContain("ProtectMitigatesDamage", JsonSerializer.Serialize(contact));
        }
        BattleSession restored = BattleSession.Restore(battle.Capture() with
        {
            Events = newerMagic ? [roundTrip, roundTrip with { ProtectMitigatesDamage = false }] : [roundTrip],
            StrategicActionUses = spent ? [new("party-0", BattleAbility.Magic, 29), new("party-1", BattleAbility.Magic, 29)] : []
        });
        Bind(restored);

        BattleInput input = restored.PlanStrategicAutoPlayInput(null);
        Assert.Equal(expected, input is { Ability: BattleAbility.Magic, ActionId: 29, TargetId: "party-0" });
    }

    [Theory]
    [InlineData(true, false, 29)]
    [InlineData(false, true, 30)]
    [InlineData(false, false, 0)]
    public void RoutineMitigationUsesTheLatestHostileDamageReceipt(bool protect, bool shell, int expected)
    {
        BattleSession battle = Prepare(scanKnown: true, defenseSpells: true, coveredEnemy: true);
        BattleCombatant recipient = battle.Combatants[0];
        recipient.CurrentHp = recipient.MaximumHp;
        recipient.LastAttackerId = "enemy-0";
        recipient.LastNativeAction = new(1, null, null, null, null, null);
        BattleEvent older = new(0, "Damage", "enemy-0", recipient.Id, 80, "Older contact") { ProtectMitigatesDamage = true };
        BattleEvent newest = new(0, "Damage", "enemy-0", recipient.Id, 80, "Latest contact") { ProtectMitigatesDamage = protect, ShellMitigatesDamage = shell };
        BattleSession restored = BattleSession.Restore(battle.Capture() with { Events = [older, newest] });
        Bind(restored);

        BattleInput input = restored.PlanStrategicAutoPlayInput(null);
        if (expected == 0)
        {
            Assert.False(input is { Ability: BattleAbility.Magic, ActionId: 29 or 30 });
        }
        else
        {
            Assert.Equal((BattleAbility.Magic, expected, recipient.Id), (input.Ability, input.ActionId, input.TargetId));
        }
    }

    [Theory]
    [InlineData(true, 0, 0, false)]
    [InlineData(false, 0, 0, true)]
    [InlineData(true, 2, 0, true)]
    [InlineData(true, 4, 0, true)]
    [InlineData(true, 0, 8, true)]
    public void StrategicEsunaPreservesUsefulSelfBerserkAndStillCuresHarm(bool voluntary, ushort additionalSaved, uint additionalBattle, bool cure)
    {
        BattleSession prepared = Prepare(scanKnown: true, defenseSpells: true, rescueSpells: true, nativeBerserkSupport: true);
        BattleSession battle = BattleSession.Restore(prepared.Capture() with { StrategicActionUses = ImmutableHashSet<BattleStrategicActionUse>.Empty });
        Bind(battle);
        BattleCombatant target = battle.Combatants[0];
        BattleCombatant caster = voluntary ? target : battle.Combatants[1];
        BattleNativeAction berserk = NativeAction(2, 41, 1, 108, 2, 0, "Berserk") with { Statuses0 = 0x20, StatusAttack = 255 };
        typeof(BattleSession).GetMethod("ApplyNativeActionStatuses", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(battle, [caster, target, berserk, false]);
        Assert.True(target.IsBerserk);
        target.NativeStatus0 |= additionalSaved;
        target.NativeStatus1 |= additionalBattle;
        if ((additionalBattle & 8) != 0)
        {
            target.NativeStatusTimers[3] = 120;
        }
        BattleSnapshot saved = battle.Capture();
        Assert.Equal(voluntary, saved.StrategicSelfBerserk?.Contains(target.Id) == true);
        BattleSession continued = BattleSession.Restore(saved);
        Bind(continued);

        BattleInput input = continued.PlanStrategicAutoPlayInput(null);
        Assert.Equal(cure, input is { Ability: BattleAbility.Magic, ActionId: 27, TargetId: "party-0" });
    }

    [Theory]
    [InlineData(1, 24, false)]
    [InlineData(4, 27, true)]
    public void RevivingAndCuringDangerousStatusesStillPrecedeUrgentProtect(ushort incapacitation, int expectedId, bool emergency)
    {
        BattleSession battle = Prepare(scanKnown: true, defenseSpells: true, pendingStock: true, coveredEnemy: true, rescueSpells: true);
        battle.Combatants[0].CurrentHp = 1100;
        battle.Combatants[1].NativeStatus0 = incapacitation;
        if (incapacitation == 1)
        {
            battle.Combatants[1].CurrentHp = 0;
            battle.Combatants[1].Atb = 0;
        }
        BattleSession restored = BattleSession.Restore(battle.Capture() with
        {
            Events = [new(0, "Damage", "enemy-0", "party-0", 800, "Contact") { ProtectMitigatesDamage = true }]
        });
        Bind(restored);

        BattleInput input = restored.PlanStrategicAutoPlayInput(null);
        Assert.Equal((BattleAbility.Magic, expectedId, "party-1", emergency), (input.Ability, input.ActionId, input.TargetId, input.StrategicEmergencyCure));
    }

    [Theory]
    [InlineData(true, 16, 1, BattleAbility.Attack)]
    [InlineData(false, 16, 1, BattleAbility.Draw)]
    [InlineData(true, 17, 1, BattleAbility.Draw)]
    [InlineData(true, 16, 0, BattleAbility.Draw)]
    [InlineData(true, 16, -1, BattleAbility.Draw)]
    public void UrgentSurvivalOffersPressureAfterRealStockOfAnIdenticalMonsterRow(bool threatened, int remainingModel, int priorAmount, BattleAbility expected)
    {
        BattleSession battle = Prepare(scanKnown: true, pendingStock: true, coveredEnemy: true, secondModel: remainingModel, secondStocksFire: true);
        BattleCombatant originalSource = battle.Combatants.Single(actor => actor.Id == "enemy-0");
        originalSource.CurrentHp = 0;
        originalSource.NativeStatus0 = 1;
        if (threatened)
        {
            battle.Combatants[0].CurrentHp = 0;
            battle.Combatants[0].NativeStatus0 = 1;
            battle.Combatants[0].Atb = 0;
        }
        BattleOriginalStockDrawOperation[] history = priorAmount < 0 ? [] : [new(1, "party-0", originalSource.Id, new(1, checked((byte)priorAmount), checked((byte)priorAmount), priorAmount == 0))];
        BattleSession restored = BattleSession.Restore(battle.Capture() with
        {
            OriginalStockDrawOperations = history,
            StrategicActionUses = ImmutableHashSet.Create(new BattleStrategicActionUse("party-0", BattleAbility.Magic, 1), new BattleStrategicActionUse("party-1", BattleAbility.Magic, 1))
        });
        Bind(restored);

        BattleInput input = restored.PlanStrategicAutoPlayInput(null);

        Assert.Equal((BattleInputKind.Action, "enemy-1", expected), (input.Kind, input.TargetId, input.Ability));
        Assert.Equal(history, restored.Capture().OriginalStockDrawOperations);
        Assert.Equal(1, restored.ReadStrategicAutoPlayProgress().EligibleUnstocked);
    }

    [Theory]
    [InlineData(1, 0, 29)]
    [InlineData(2, 0, 30)]
    [InlineData(1, 0x20, 0)]
    [InlineData(3, 0, 0)]
    public void PriorBattleUseDoesNotDisqualifyRelevantUnspentMitigation(byte attackType, uint existingStatus, int expectedSpell)
    {
        BattleSession battle = Prepare(scanKnown: true, defenseSpells: true);
        BattleSnapshot snapshot = battle.Capture() with
        {
            StrategicActionUses = ImmutableHashSet.Create(new BattleStrategicActionUse("party-0", BattleAbility.Magic, 1), new BattleStrategicActionUse("party-1", BattleAbility.Magic, 1)),
            Events = [new(0, "Damage", "enemy-0", "party-0", 80, "Contact") { ProtectMitigatesDamage = attackType == 1, ShellMitigatesDamage = attackType == 2 }]
        };
        BattleSession continued = BattleSession.Restore(snapshot);
        Bind(continued);
        BattleCombatant recipient = continued.Combatants[0];
        recipient.LastAttackerId = "enemy-0";
        recipient.NativeStatus1 = existingStatus;
        HashSet<int> usedEarlier =
        [
            BattleSession.StrategicAutoPlayActionKey(BattleAbility.Magic, 29),
            BattleSession.StrategicAutoPlayActionKey(BattleAbility.Magic, 30)
        ];

        BattleInput input = continued.PlanStrategicAutoPlayInput(usedEarlier);

        Assert.Equal(BattleInputKind.Action, input.Kind);
        Assert.Equal(expectedSpell == 0 ? BattleAbility.Attack : BattleAbility.Magic, input.Ability);
        Assert.Equal(expectedSpell, input.ActionId);
    }

    [Theory]
    [InlineData(122, false, true)]
    [InlineData(122, true, false)]
    [InlineData(17, false, false)]
    public void FinaleShellUsesAnUnspentCasterWhenGrieverIsPresent(int phaseModel, bool spent, bool expected)
    {
        BattleSession prepared = Prepare(scanKnown: true, defenseSpells: true, coveredEnemy: true, secondModel: phaseModel);
        BattleSession battle = BattleSession.Restore(prepared.Capture() with
        {
            StrategicActionUses = spent ? [new("party-0", BattleAbility.Magic, 30), new("party-1", BattleAbility.Magic, 30)] : []
        });
        Bind(battle);

        BattleInput input = battle.PlanStrategicAutoPlayInput(null, deferOrdinaryStock: true, preferFinaleSupport: true);

        Assert.Equal(expected, input is { Ability: BattleAbility.Magic, ActionId: 30 });
    }

    [Theory]
    [InlineData(441, 49, true)]
    [InlineData(441, 50, false)]
    [InlineData(441, 51, false)]
    [InlineData(440, 49, false)]
    public void RedGiantRepeatsRecoveryOnlyBelowHalfHp(int encounter, int hp, bool repeats)
    {
        BattleSession prepared = Prepare(scanKnown: true, redGiantEncounter: encounter);
        BattleSession battle = BattleSession.Restore(prepared.Capture() with
        {
            StrategicActionUses = [new("party-0", BattleAbility.Magic, 22), new("party-1", BattleAbility.Magic, 22)]
        });
        Bind(battle);
        battle.Combatants[0].CurrentHp = hp;
        BattleInput planned = battle.PlanStrategicAutoPlayInput(null);
        Assert.Equal(repeats, planned is { Ability: BattleAbility.Magic, ActionId: 22 });
        if (repeats)
        {
            battle.Combatants[0].CurrentHp = 50;
            Assert.Throws<InvalidOperationException>(() => battle.QueueAction(planned));
            Assert.Empty(battle.QueuedActions);
            battle.Combatants[0].CurrentHp = hp;
            battle.QueueAction(planned);
            Assert.Single(battle.QueuedActions, queued => queued is { TargetId: "party-0", Ability: BattleAbility.Magic, ActionId: 22 });
        }
    }

    [Fact]
    public void RedGiantCanRepeatLifeOnKoButNotDirectCureOrLifeOnLivingAlly()
    {
        BattleSession prepared = Prepare(scanKnown: true, redGiantEncounter: 441);
        BattleSession battle = BattleSession.Restore(prepared.Capture() with
        {
            StrategicActionUses = [new("party-1", BattleAbility.Magic, 24), new("party-1", BattleAbility.Magic, 22)]
        });
        Bind(battle);
        battle.Combatants[0].CurrentHp = 0;
        battle.Combatants[0].NativeStatus0 |= 1;
        BattleInput planned = battle.PlanStrategicAutoPlayInput(null);
        Assert.Equal((BattleAbility.Magic, 24, "party-0"), (planned.Ability, planned.ActionId, planned.TargetId));
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction("party-1", "party-0", BattleAbility.Magic, 22));
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction("party-1", "party-1", BattleAbility.Magic, 24));
        battle.QueueAction(planned);
        Assert.Single(battle.QueuedActions, queued => queued is { Ability: BattleAbility.Magic, ActionId: 24 });
    }

    [Theory]
    [InlineData(441, 499, 2, 1)]
    [InlineData(441, 500, 2, 0)]
    [InlineData(441, 499, 0, 0)]
    [InlineData(440, 499, 2, 0)]
    public void RedGiantAutoPotionUsesActualOwnerHpAndRemainingItemStock(int encounter, int hp, int stock, int expected)
    {
        BattleSession battle = PrepareRecoveryItem(encounter, hp, stock, NativeCommandSeal.None);

        Assert.Equal(expected, Assert.IsType<int>(DetachedExpandedAiFixture.InvokeBattle(battle, "SelectNativeAutoPotionItem", "party-0", 1000 - hp)));
        if (expected != 0)
        {
            BattleTargetRequest self = new(new BattleTargetSelection.Explicit([new BattlePartyActorReference("party-0")]), BattleTargetEligibility.Living, false, BattleTargetReplacement.None);
            DetachedExpandedAiFixture.InvokeBattle(battle, "QueueNativePlayerReaction", battle.Combatants[0], BattleNativePlayerReaction.AutoPotion, (byte)4, (ushort)expected, self);
            BattleAttackCommand queued = Assert.Single(battle.QueuedActions);
            Assert.Equal(("party-0", "party-0", BattleNativePlayerReaction.AutoPotion), (queued.ActorId, queued.TargetId, queued.NativePlayerReaction));
            Assert.Equal(stock - 1, Assert.Single(battle.Items).Count);
        }
    }

    [Theory]
    [InlineData(499, 2, NativeCommandSeal.None, true)]
    [InlineData(500, 2, NativeCommandSeal.None, false)]
    [InlineData(499, 0, NativeCommandSeal.None, false)]
    [InlineData(499, 2, NativeCommandSeal.Item, false)]
    public void RedGiantStrategicItemStillRequiresStockAndAnUnsealedCommand(int hp, int stock, NativeCommandSeal seal, bool repeats)
    {
        BattleSession battle = PrepareRecoveryItem(441, hp, stock, seal);
        battle.Combatants[1].CurrentHp = battle.Combatants[1].MaximumHp;
        BattleInput planned = battle.PlanStrategicAutoPlayInput(null);
        Assert.Equal(repeats, planned is { Ability: BattleAbility.Item, ActionId: 1 });
        if (repeats)
        {
            battle.QueueAction(planned);
            Assert.Single(battle.QueuedActions, queued => queued is { TargetId: "party-0", Ability: BattleAbility.Item, ActionId: 1 });
            Assert.Equal(stock - 1, Assert.Single(battle.Items).Count);
        }
    }

    private static BattleSession PrepareRecoveryItem(int encounter, int hp, int stock, NativeCommandSeal seal)
    {
        BattleNativeAction potion = NativeAction(4, 1, 4, 238, 4, 4, "Potion") with { TargetFlags = 0x10 };
        BattleNativeAction attack = NativeAction(1, 0, 5, 0, 0, 20, "Attack");
        BattleSession prepared = new(new()
        {
            EncounterId = encounter,
            NativeFieldBattleRules = (byte)seal,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            Items = stock == 0 ? [] : [new(1, stock)],
            NativeActions = [potion, attack],
            ActionDefinitions = [new(BattleAbility.Item, 1, "Potion", BattleActionEffect.Native, 0, true) { NativeAction = potion }],
            Combatants =
            [
                new() { Id = "party-0", Name = "Owner", IsPlayer = true, CurrentHp = hp, MaximumHp = 1000, Abilities = [BattleAbility.Attack, BattleAbility.Item], NativeAttack = attack, InitialAtb = BattleSession.AtbMaximum },
                new() { Id = "party-1", Name = "Other", IsPlayer = true, CurrentHp = 100, MaximumHp = 1000, Abilities = [BattleAbility.Attack], NativeAttack = attack },
                new() { Id = "enemy-0", Name = "Enemy" }
            ]
        }, BattleAtbMode.Normal);
        BattleSession battle = BattleSession.Restore(prepared.Capture() with
        {
            StrategicActionUses = [new("party-0", BattleAbility.Item, 1)]
        });
        Bind(battle);
        return battle;
    }

    [Fact]
    public void RedGiantSubmitsOneStockedMeltdownAcrossParty()
    {
        BattleSession battle = Prepare(scanKnown: true, redGiantEncounter: 441, hosted: true);
        BattleInput planned = battle.PlanStrategicAutoPlayInput(null);
        Assert.Equal((BattleAbility.Magic, 49, "party-1", "enemy-0"), (planned.Ability, planned.ActionId, planned.ActorId, planned.TargetId));

        battle.QueueAction(planned);
        Assert.Single(battle.QueuedActions, queued => queued is { Ability: BattleAbility.Magic, ActionId: 49, TargetId: "enemy-0" });
        Assert.False(battle.PlanStrategicAutoPlayInput(null) is { Ability: BattleAbility.Magic, ActionId: 49 });
        BattleStrategicActionUse actualCast = new("party-1", BattleAbility.Magic, 49);
        for (int frame = 0; frame < 64 && !battle.Events.Any(entry => entry is { Kind: "EffectContact", TargetId: "enemy-0" }); frame++)
        {
            NativeBattleLogicalHostFixture.StepHosted(battle);
        }
        Assert.Contains(actualCast, battle.Capture().StrategicActionUses!);
        Assert.Single(battle.Events, entry => entry is { Kind: "EffectContact", TargetId: "enemy-0" });
        Assert.Equal(2, battle.GetAvailableMagicCasts("party-1", 49));

        BattleSession prepared = Prepare(scanKnown: true, redGiantEncounter: 441);
        BattleSession afterNativeClear = BattleSession.Restore(prepared.Capture() with
        {
            StrategicActionUses = [new("party-0", BattleAbility.Magic, 49)]
        });
        Bind(afterNativeClear);
        Assert.False(afterNativeClear.PlanStrategicAutoPlayInput(null) is { Ability: BattleAbility.Magic, ActionId: 49 });
    }

    private static BattleSession Prepare(bool scanKnown = false, bool recoveryDraw = false, bool defenseSpells = false, bool pendingStock = false, bool coveredEnemy = false, bool secondDrawer = true, bool sharedGuardian = false, int secondModel = 17, bool secondStocksFire = false, bool solo = false, bool rescueSpells = false, bool nativeBerserkSupport = false, int? redGiantEncounter = null, bool hosted = false)
    {
        BattleNativeAction cast = NativeAction(2, 1, 1, 1, 2, 10, "Fire");
        BattleNativeAction scan = NativeAction(2, 50, 1, 40, 12, 0, "Scan");
        BattleNativeAction attack = NativeAction(1, 0, 5, 0, 0, 20, "Attack");
        BattleNativeAction cura = NativeAction(2, 22, 1, 25, 3, 36, "Cura") with { TargetFlags = 0x10 };
        BattleNativeAction protect = NativeAction(2, 29, 1, 32, 2, 0, "Protect") with { TargetFlags = 0x10, Statuses1 = 0x20, StatusAttack = 255 };
        BattleNativeAction shell = NativeAction(2, 30, 1, 33, 2, 0, "Shell") with { TargetFlags = 0x10, Statuses1 = 0x40, StatusAttack = 255 };
        BattleNativeAction life = NativeAction(2, 24, 1, 27, 5, 0, "Life") with { TargetFlags = 0x11, Statuses0 = 1 };
        BattleNativeAction esuna = NativeAction(2, 27, 1, 110, 3, 0, "Esuna") with { TargetFlags = 0x10, Statuses0 = nativeBerserkSupport ? (ushort)0x26 : (ushort)4, Statuses1 = nativeBerserkSupport ? 8u : 0u };
        BattleNativeAction meltdown = NativeAction(2, 49, 1, 148, 2, 138, "Meltdown") with { Statuses1 = 0x1000000, StatusAttack = 255 };
        List<BattleCombatantDefinition> combatants =
        [
            Ally("party-0"), Ally("party-1"),
            new() { Id = "enemy-0", Name = "Monster", ModelId = redGiantEncounter is null ? 16 : 130, Level = 7, NativeDrawSlots = [new(1, 0), new(sharedGuardian ? (byte)70 : (byte)0, 0), new(recoveryDraw ? (byte)22 : (byte)0, 0), new(0, 0)] }
        ];
        if (solo)
        {
            combatants.RemoveAt(1);
        }
        if (coveredEnemy)
        {
            combatants.Add(new() { Id = "enemy-1", Name = "Covered", ModelId = secondModel, Level = 7, NativeDrawSlots = [new(sharedGuardian ? (byte)70 : (byte)0, 0), new(secondStocksFire ? (byte)1 : (byte)0, 0), new(0, 0), new(0, 0)] });
        }
        BattleDefinition definition = new()
        {
            EncounterId = redGiantEncounter ?? 142,
            NativeFieldBattleRules = 0,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeScannedModels = new(NativeInputConfiguration.OriginalInitHash, [(scanKnown ? 1u << 16 : 0) | (coveredEnemy ? 1u << secondModel : 0), 0, 0, 0, scanKnown && redGiantEncounter is not null ? 4u : 0]),
            NativeKnownMagic = new(NativeInputConfiguration.OriginalInitHash, [0, 0]),
            GuardianForces = sharedGuardian ? [new(6, 100, 100, false)] : [],
            NativeActions = [cast, scan, attack, cura, protect, shell, life, esuna, meltdown],
            ActionDefinitions =
            [
                new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Native, 0, false, DrawResist: 0) { NativeAction = cast },
                new(BattleAbility.Magic, 50, "Scan", BattleActionEffect.Scan, 0, false) { NativeAction = scan },
                new(BattleAbility.Magic, 22, "Cura", BattleActionEffect.Native, 0, true) { NativeAction = cura },
                new(BattleAbility.Magic, 29, "Protect", BattleActionEffect.Native, 0, true) { NativeAction = protect },
                new(BattleAbility.Magic, 30, "Shell", BattleActionEffect.Native, 0, true) { NativeAction = shell },
                new(BattleAbility.Magic, 24, "Life", BattleActionEffect.Revive, 0, true) { NativeAction = life },
                new(BattleAbility.Magic, 27, "Esuna", BattleActionEffect.Native, 0, true) { NativeAction = esuna },
                new(BattleAbility.Magic, 49, "Meltdown", BattleActionEffect.Native, 0, false) { NativeAction = meltdown }
            ],
            Combatants = [.. combatants]
        };
        if (hosted)
        {
            return NativeBattleLogicalHostFixture.CreateHosted(definition);
        }
        BattleSession battle = new(definition, BattleAtbMode.Normal);
        Bind(battle);
        return battle;

        BattleCombatantDefinition Ally(string id)
        {
            int fire = pendingStock ? 1 : 100;
            return new()
            {
                Id = id, Name = id, IsPlayer = true, Level = 7, Magic = 12, InitialAtb = BattleSession.AtbMaximum, NativeAttack = attack,
                MaximumHp = defenseSpells ? 2000 : 100, CurrentHp = defenseSpells ? 2000 : 100,
                GuardianForceCompatibility = hosted ? Enumerable.Repeat((ushort)3100, 16).ToArray() : null,
                Abilities = id == "party-0" || secondDrawer ? [BattleAbility.Attack, BattleAbility.Magic, BattleAbility.Draw] : [BattleAbility.Attack, BattleAbility.Magic],
                MagicStocks = redGiantEncounter is not null ? id == "party-0" ? [new(50, 3), new(22, 3), new(24, 3)] : [new(50, 3), new(22, 3), new(24, 3), new(49, 3)] :
                    nativeBerserkSupport ? [new(1, fire), new(50, 3), new(22, 1), new(24, 1), new(27, 1)] :
                    rescueSpells ? [new(1, fire), new(50, 3), new(29, 1), new(30, 1), new(24, 1), new(27, 1)] :
                    defenseSpells ? [new(1, fire), new(50, 3), new(29, 1), new(30, 1)] : [new(1, fire), new(50, 3)]
            };
        }
    }

    private static BattleNativeAction NativeAction(byte command, ushort action, int section, ushort effect, byte type, byte power, string name)
    {
        return new(command, action, section, action)
        {
            Name = name, MagicId = effect, AttackType = type, Power = power, HitCount = 1, TargetFlags = 0x50,
            AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0,
            Statuses1 = 0, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
    }

    [Theory]
    [InlineData(true, 22)]
    [InlineData(false, 23)]
    public void ProtectedActorKeepsTheStrongestHealOnlyWhenTheCasterCanStabilizeAnAlly(bool hasCura, int expected)
    {
        BattleDefinition original = Prepare(scanKnown: true, redGiantEncounter: 142).ReadDefinition();
        BattleNativeAction curaga = NativeAction(2, 23, 1, 26, 3, 80, "Curaga") with { TargetFlags = 0x14 };
        BattleCombatantDefinition caster = original.Combatants[0] with { MagicStocks = hasCura ? [new(22, 1), new(23, 1)] : [new(23, 1)] };
        BattleCombatantDefinition patient = original.Combatants[1] with { CurrentHp = 100, MaximumHp = 1000, InitialAtb = 0 };
        NativeBattleEnemyLevel level = new(100, 10, 10, 10, 10, 10, new int[8], [], [], 0);
        NativeBattleEnemyTemplate template = new(7, Enumerable.Repeat(level, 101).ToArray())
        {
            NativeStatusAllocation = new(0, 0, [.. Enumerable.Repeat((byte)100, 40)])
        };
        BattleCombatantDefinition enemy = original.Combatants[2] with { ModelId = 16, SceneSlot = 0, NativeTemplate = template };
        BattleCombatantDefinition protectedActor = new()
        {
            Id = "protected", Name = "Protected", ModelId = 17, SceneSlot = 1, NativeTemplate = template, MaximumHp = 10000, CurrentHp = 10000,
            NativeAi = new([[0], [0], [0], [24, 1, 57, 0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, [])
        };
        BattleSession battle = new(original with
        {
            UsesOriginalEnemySlots = true,
            NativeFieldBattleMode = 0,
            NativeActions = [.. original.NativeActions, curaga],
            ActionDefinitions = [.. original.ActionDefinitions, new(BattleAbility.Magic, 23, "Curaga", BattleActionEffect.Native, 0, true) { NativeAction = curaga }],
            Combatants = [caster, patient, enemy, protectedActor]
        }, BattleAtbMode.Normal);
        Bind(battle);
        BattleInput plan = battle.PlanStrategicAutoPlayInput(null);
        Assert.Equal(("party-1", BattleAbility.Magic, expected), (plan.TargetId, plan.Ability, plan.ActionId));
    }

    private static void Bind(BattleSession battle)
    {
        var (roster, aliases) = battle.ReadBattlePresentationPacketBindings();
        NativeBattleGraphicsState graphics = NativeBattleHostedTestFixture.Graphics(roster, aliases, _ => new(0));
        NativeBattleHostedTestFixture.BindProcess(battle, graphics with { EntryReady = true, UiServices = NativeBattleUiServices.Initialize() });
    }
}
