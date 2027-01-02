using System.Collections.Immutable;
using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class EncounterPolicySessionTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void NativeCallbackAdmitsOneMainActionAndEnemyDoubleCastsWithoutStocks(bool doubleActive, int expectedCasts)
    {
        BattleSession battle = Create(doubleActive);
        for (int frame = 0; frame < 40 && !battle.Events.Any(entry => entry.Kind == "EncounterPolicy"); frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal(1ul, battle.EncounterPolicies!.Cursors["enemy"].CommittedTurns);
        Assert.Equal(expectedCasts, battle.Events.Count(entry => entry.Kind == "Scan" && entry.ActorId == "enemy"));
        Assert.Equal(expectedCasts, battle.Presentation!.NativeActionPackets.ActionCount);
        if (doubleActive)
        {
            Assert.Equal((byte)1, battle.Presentation!.NativeActionPackets.ExportRetained().Headers[0].ReadOriginalByte(17));
        }
        Assert.Empty(battle.Combatants.Single(actor => actor.Id == "enemy").MagicStocks);
        Assert.Single(battle.ScanKnowledge.Observations);
    }

    [Fact]
    public void AdmittedMainActionCursorAndCompiledPolicySurvivePrivateCheckpointRestore()
    {
        BattleSession battle = Create(true);
        for (int frame = 0; frame < 40 && !battle.Events.Any(entry => entry.Kind == "EncounterPolicy"); frame++)
        {
            StepHosted(battle);
        }
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(battle.ReadDefinition().EncounterMod!.GenerationIdentity, restored.ReadDefinition().EncounterMod!.GenerationIdentity);
        Assert.Equal(1ul, restored.EncounterPolicies!.Cursors["enemy"].CommittedTurns);
        Assert.Equal(2ul, restored.EncounterPolicies.Cursors["enemy"].NextOwnTurn);
        Assert.Single(restored.ScanKnowledge.Observations);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void EnemyPolicyReflectionPreservesCasterMainTurnAndRepeatCountAcrossSnapshot(bool doubleActive, int casts)
    {
        BattleSession battle = Create(doubleActive, true);
        NativeBattleRandomState initialRandom = battle.Capture().Random!;
        for (int frame = 0; frame < 40 && !battle.Events.Any(entry => entry.Kind == "Reflect"); frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal(casts, battle.Events.Count(entry => entry.Kind == "Reflect"));
        Assert.Equal(casts, battle.Events.Count(entry => entry.Kind == "Damage" && entry.ActorId == "enemy" && entry.TargetId == "enemy"));
        Assert.Equal(1000, battle.Combatants.Single(actor => actor.Id == "party").CurrentHp);
        NativeBattleActionPacketsState packets = battle.Presentation!.NativeActionPackets;
        Assert.Equal(casts * 2, packets.ActionCount);
        NativeBattleActionHeaderSlot[] headers = packets.PublishedHeaders().Select(entry => entry.Slot).ToArray();
        Assert.Equal(Enumerable.Repeat((byte)2, casts).Concat(Enumerable.Repeat((byte)247, casts)), headers.Select(header => header.Command));
        if (doubleActive)
        {
            Assert.Equal((byte)1, headers[0].ReadRepeatModeMinusOne());
            Assert.Equal((byte)1, headers[casts].ReadRepeatModeMinusOne());
            var caster = new BattleEnemyActorModel(new("enemy"));
            var reflector = new BattlePartyActorModel(new("party"));
            Assert.All(headers.Skip(casts), header =>
            {
                Assert.Equal(caster, header.Caster);
                Assert.Equal(reflector, header.Source);
            });

            NativeBattleRandomState expected = initialRandom.Draw(out _).Draw(out _);
            for (int cast = 0; cast < casts; cast++)
            {
                byte roll;
                do
                {
                    expected = expected.Draw(out roll);
                }
                while (roll % NativeBattleSlots.EnemyCount != 0);
            }
            BattleCombatant enemy = battle.Combatants.Single(actor => actor.Id == "enemy");
            int[] damage = new int[casts];
            for (int cast = 0; cast < casts; cast++)
            {
                expected = expected.Draw(out byte roll);
                damage[cast] = NativeBattleDamage.Magic(enemy.Magic, enemy.Spirit, 10, roll, true, battle.Difficulty);
            }
            Assert.Equal(damage, battle.Events.Where(entry => entry.Kind == "Damage").Select(entry => entry.Amount));
            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
        }
        int priorEvents = battle.Events.Count;
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(battle.Combatants.Single(actor => actor.Id == "enemy").CurrentHp, restored.Combatants.Single(actor => actor.Id == "enemy").CurrentHp);
        Assert.Equal(1ul, restored.EncounterPolicies!.Cursors["enemy"].CommittedTurns);
        Assert.Empty(restored.Combatants.Single(actor => actor.Id == "enemy").MagicStocks);
        for (int callback = 0; callback < 20 && restored.ActiveAction is not null; callback++)
        {
            StepHosted(restored);
        }
        Assert.Null(restored.ActiveAction);
        Assert.Equal(casts, restored.Events.Count(entry => entry.Kind == "Reflect"));
        Assert.Equal(Enumerable.Repeat("party", casts).Concat(Enumerable.Repeat("enemy", casts)), restored.Events.Where(entry => entry.Kind == "EffectContact" && entry.ActorId == "enemy").Select(entry => entry.TargetId));
        Assert.Single(restored.Events.Skip(priorEvents), entry => entry.Kind == "ActionComplete" && entry.ActorId == "enemy");
    }

    [Theory]
    [InlineData(-1111)]
    [InlineData(120)]
    public void SingleUseReflectTurnsOnlyTheFirstSpellOfDoubleBackOnTheCaster(short duration)
    {
        BattleDefinition source = Create(doubleActive: true, reflect: true).ReadDefinition();
        BattleSession battle = CreateHosted(source with { Tuning = source.Tuning with { ConsumeReflectOnBounce = true } }, BattleAtbMode.Normal);
        BattleCombatant party = battle.Combatants.Single(actor => actor.Id == "party");
        party.NativeStatusTimers[7] = duration;
        BattleSession fork = battle.ForkForContinuation();
        for (int callback = 0; callback < 40 && !battle.Events.Any(entry => entry.Kind == "Reflect"); callback++)
        {
            StepHosted(battle);
            StepHosted(fork);
        }
        Assert.Single(battle.Events, entry => entry.Kind == "Reflect" && entry.TargetId == "party");
        Assert.Single(battle.Events, entry => entry.Kind == "Damage" && entry.TargetId == "party");
        Assert.Single(battle.Events, entry => entry.Kind == "Damage" && entry.TargetId == "enemy");
        Assert.Equal(0u, party.NativeStatus1 & 0x80);
        Assert.Equal(-1111, party.NativeStatusTimers[7]);
        NativeBattleRandomState liveRandom = battle.Capture().Random!;
        NativeBattleRandomState restoredRandom = fork.Capture().Random!;
        Assert.Equal(liveRandom.Lane, restoredRandom.Lane);
        Assert.Equal(liveRandom.Indexes.ToArray(), restoredRandom.Indexes.ToArray());
        Assert.Equal(battle.Events, fork.Events);
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(0u, restored.Combatants.Single(actor => actor.Id == "party").NativeStatus1 & 0x80);
        AssertReflectedInvocation(restored);
    }

    [Theory]
    [InlineData((byte)2, (byte)10, (byte)1, false, 0, true)]
    [InlineData((byte)2, (byte)10, (byte)2, false, 1, false)]
    [InlineData((byte)2, (byte)10, (byte)2, true, 0, true)]
    [InlineData((byte)2, (byte)10, (byte)0, true, 0, false)]
    [InlineData((byte)2, (byte)0, (byte)1, false, 0, false)]
    [InlineData((byte)3, (byte)10, (byte)1, false, 0, false)]
    public void ReflectedChargesCountOnlyDamagingReturns(byte type, byte power, byte charges, bool doubleActive, byte spent, bool broken)
    {
        BattleDefinition source = Create(doubleActive, reflect: true).ReadDefinition();
        BattleNativeAction[] spells = source.NativeActions.Select(spell => spell with { AttackType = type, Power = power }).ToArray();
        BattleSession battle = CreateHosted(source with
        {
            NativeDamageStages = new(null, null, null, null) { BarrierLimits = new(null, null, charges) },
            NativeActions = spells,
            ActionDefinitions = [source.ActionDefinitions.Single() with { NativeAction = spells[0] }],
            Combatants = source.Combatants.Select(actor => actor.IsPlayer ? actor : actor with { CurrentHp = 500 }).ToArray()
        }, BattleAtbMode.Normal);
        for (int callback = 0; callback < 40 && !battle.Events.Any(entry => entry.Kind == "Reflect"); callback++)
        {
            StepHosted(battle);
        }
        Assert.Equal(doubleActive ? 2 : 1, battle.Events.Count(entry => entry.Kind == "Reflect"));
        BattleCombatant owner = battle.Combatants.Single(actor => actor.Id == "party");
        Assert.Equal(spent, owner.NativeBarrierHits.Reflect);
        Assert.Equal(broken, (owner.NativeStatus1 & 0x80) == 0);
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(owner.NativeBarrierHits, restored.Combatants.Single(actor => actor.Id == "party").NativeBarrierHits);
        StepHosted(battle);
        StepHosted(restored);
        Assert.Equal(battle.Events, restored.Events);
    }

    [Fact]
    public void EnemyReflectedFreeMagicPacketSurvivesTheSharedInventorySnapshotValidator()
    {
        BattleDefinition source = Create(false, true).ReadDefinition();
        BattleDefinition definition = source with
        {
            EncounterMod = null,
            Combatants = source.Combatants.Select(actor => actor.Id == "enemy" ? actor with { NativeAi = null, Abilities = [BattleAbility.Magic], MagicStocks = [new(1, 1)] } : actor).ToArray()
        };
        BattleSession battle = CreateHosted(definition, BattleAtbMode.Normal);
        battle.QueueAction("enemy", "party", BattleAbility.Magic, 1);
        for (int frame = 0; frame < 40 && !battle.Events.Any(entry => entry.Kind == "Reflect"); frame++)
        {
            StepHosted(battle);
        }
        Assert.Single(battle.Events, entry => entry.Kind == "Reflect");
        AssertReflectedInvocation(battle);
        BattleSession restored = battle.ForkForContinuation();
        AssertReflectedInvocation(restored);
        Assert.Single(restored.Events, entry => entry.Kind == "Damage" && entry.ActorId == "enemy" && entry.TargetId == "enemy");
        StepHosted(restored);
        Assert.Single(restored.Events, entry => entry.Kind == "Reflect");
    }
    [Fact]
    public void EnemyOrdinaryMagicCannotClaimThePlayerFreeMagicSnapshotFlag()
    {
        BattleDefinition source = Create(false).ReadDefinition();
        BattleDefinition definition = source with
        {
            EncounterMod = null,
            Combatants = source.Combatants.Select(actor => actor.Id == "enemy" ? actor with { NativeAi = null, Abilities = [BattleAbility.Magic], MagicStocks = [new(50, 1)] } : actor).ToArray()
        };
        BattleSession battle = CreateHosted(definition, BattleAtbMode.Normal);
        battle.QueueAction("enemy", "party", BattleAbility.Magic, 50);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleAttackCommand command = Assert.Single(snapshot.QueuedActions);
        Assert.Equal((byte)2, command.NativeQueuedCommand);
        BattleSnapshot invalid = snapshot with { QueuedActions = [command with { FreeNativeMagic = true }] };
        Assert.Contains("free magic", Assert.Throws<InvalidDataException>(() => RestoreHosted(invalid)).Message);
    }

    [Theory]
    [InlineData("Protect", 0x20u)]
    [InlineData("Shell", 0x40u)]
    [InlineData("Regen", 0x10u)]
    [InlineData("Reflect", 0x80u)]
    [InlineData("Haste", 2u)]
    public void NamedFamilyStatusesExcludeUnrelatedFourthActorAndHasteSelectsAnAlly(string spellName, uint status)
    {
        BattleDefinition source = Create(false).ReadDefinition();
        BattleNativeAction spell = source.NativeActions[0] with { AttackType = 2, StatusAttack = 255, Statuses1 = status, TargetFlags = 16, MagicId = 0 };
        EncounterCompiledDefinition mod = source.EncounterMod!;
        EncounterCompiledAction action = new(EncounterCompiledActionKind.Cast, [new(spellName, spell, -1, false, false)], spellName == "Haste" ? EncounterCompiledTargetKind.RandomAlly : EncounterCompiledTargetKind.GroupAllLiving, "family", false, false, null, []);
        EncounterCompiledPolicy policy = new(mod.NormalActionPolicies["original"], [new("family", 1, ulong.MaxValue, 0, action)]);
        BattleCombatantDefinition enemy = source.Combatants.Single(actor => actor.Id == "enemy");
        BattleCombatantDefinition[] actors = source.Combatants.Concat(new[] { "support", "assault", "fourth" }.Select((id, index) => enemy with { Id = id, Name = id, SceneSlot = index + 1, InitialAtb = 0, NativeAi = null, Speed = 1 })).ToArray();
        byte seed = Enumerable.Range(0, 256).Select(value => (byte)value).First(value =>
        {
            NativeBattleRandomState.Initialize(value).Draw(out byte draw);
            return draw % 4 == 2;
        });
        BattleSession battle = CreateHosted(source with { NativeStatusRules = new(0, Enumerable.Repeat((byte)30, 14).ToImmutableArray()), NativeSeed = seed, Combatants = actors, NativeActions = [spell], ActionDefinitions = [new(BattleAbility.Magic, spell.ActionId, spellName, BattleActionEffect.Native, 0, true) { NativeAction = spell }], EncounterMod = mod with { Policies = mod.Policies.SetItem(policy.Id, policy), Groups = mod.Groups.SetItem("family", ["original", "scene-1", "scene-2"]) } }, BattleAtbMode.Normal);
        for (int frame = 0; frame < 40 && !battle.Events.Any(entry => entry.Kind == "EncounterPolicy"); frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal(1ul, battle.EncounterPolicies!.Cursors["enemy"].CommittedTurns);
        if (spellName == "Haste")
        {
            Assert.Equal((byte)1, battle.Presentation!.NativeActionPackets.ContactCount);
            Assert.NotEqual(0u, battle.Capture().Combatants.Single(actor => actor.Id == "fourth").NativeStatus!.Battle & status);
            return;
        }
        Assert.Equal((byte)3, battle.Presentation!.NativeActionPackets.ContactCount);
        foreach (string id in new[] { "enemy", "support", "assault" })
        {
            Assert.NotEqual(0u, battle.Capture().Combatants.Single(actor => actor.Id == id).NativeStatus!.Battle & status);
        }
        Assert.Equal(0u, battle.Capture().Combatants.Single(actor => actor.Id == "fourth").NativeStatus!.Battle & status);
        Assert.DoesNotContain(battle.Events, entry => entry.TargetId == "fourth" && entry.Kind == "Damage");
    }

    [Fact]
    public void AcceptedSummonControlSurvivesPrivateForkAndAdmitsItsModelLoad()
    {
        BattleDefinition source = Create(false).ReadDefinition();
        NativeBattleEnemyLevel level = new(1000, 10, 10, 10, 10, 10, Enumerable.Repeat(800, 8).ToArray(), [], [], 0);
        NativeBattleEnemyTemplate template = new(1, Enumerable.Repeat(level, 101).ToArray()) { NativeStatusAllocation = new(0, 0, Enumerable.Repeat((byte)100, 40).ToImmutableArray()) };
        EncounterCompiledDefinition mod = source.EncounterMod!;
        EncounterCompiledAction action = new(EncounterCompiledActionKind.SummonGroup, [], EncounterCompiledTargetKind.Self, null, false, false, null, [new("support", "anchor")]);
        EncounterCompiledPolicy policy = new(mod.NormalActionPolicies["original"], [new("summon", 1, ulong.MaxValue, 0, action)]);
        BattleDefinition definition = source with
        {
            Combatants = source.Combatants.Select(actor => actor.Id == "enemy" ? actor with { NativeTemplate = template, Level = 1, Speed = 10, Attack = 10, Magic = 10, Defense = 10, Spirit = 10, SceneSlot = 0 } : actor).ToArray(),
            EncounterMod = mod with { Policies = mod.Policies.SetItem(policy.Id, policy), Templates = mod.Templates.SetItem("support", new("support", "original", "family", policy.Id, "arrival")) }
        };
        NativeBattleGraphicsResource model = new([0, 0]) { AnimationFrames = [1], ModelLoadSources = [new(0, false, 0, 1, "body", [])] };
        BattleSession battle = CreateHosted(definition, BattleAtbMode.Normal, (_, owner, _) => new(Assert.IsType<BattleEnemyActorModel>(owner).Actor.ActorId, 104, model) { InitialPosition = new(0, 0, 0) });
        for (int frame = 0; frame < 40 && battle.EncounterPolicies?.PendingSummon is null; frame++)
        {
            StepHosted(battle);
        }
        Assert.NotNull(battle.EncounterPolicies?.PendingSummon);
        Assert.Equal(1ul, battle.EncounterPolicies!.Cursors["enemy"].CommittedTurns);
        Assert.Null(battle.EncounterAllocation);

        BattleSnapshot pending = battle.CaptureForContinuation();
        var summon = Assert.Single(pending.LogicalContinuation!.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>(), invocation => invocation.Command.NativeAction?.PresentationOnly == true);
        Assert.Equal((byte)0, summon.Header.Command);
        Assert.Equal(mod.CastingSequence, summon.Header.Sequence);
        Assert.Equal((ushort)9, summon.Header.Action);
        Assert.Equal((ushort)0, summon.Header.Effect);
        Assert.Equal(summon.HeaderReference, battle.Presentation!.NativeActionPackets.ActiveHeader);

        BattleSession restored = battle.ForkForContinuation();
        StepHosted(battle);
        StepHosted(restored);
        Assert.Equal(BattleEncounterAllocationPhase.Loading, restored.EncounterAllocation!.Phase);
        Assert.Equal(battle.EncounterAllocation!.ActorIds.ToArray(), restored.EncounterAllocation.ActorIds.ToArray());
        Assert.Equal(battle.EncounterAllocation.BatchId, restored.EncounterAllocation.BatchId);
        Assert.Equal("support", Assert.Single(restored.EncounterAllocation.Roles));
        Assert.DoesNotContain(restored.Events, entry => entry.Kind is "Damage" or "DamageText");
        Assert.Equal(1000, restored.Combatants.Single(actor => actor.Id == "enemy").CurrentHp);

        BattleSnapshot loading = restored.CaptureForContinuation();
        var load = Assert.Single(loading.LogicalContinuation!.EncounterLoadAdmissions);
        Assert.Equal(new BattleEnemyActorModel(new(Assert.Single(restored.EncounterAllocation.ActorIds))), load.Load.ModelOwner);
        Assert.Equal((byte)104, load.Binding.ModelId);
        Assert.NotNull(loading.PresentationContinuation!.LoadCheckpoint);
        Assert.Throws<InvalidDataException>(() => RestoreHosted(loading with { LogicalContinuation = loading.LogicalContinuation with { EncounterLoadAdmissions = [] } }));
    }

    [Theory]
    [InlineData(0x20000u, 0u, 2, 3)]
    [InlineData(0x40000u, 0u, 3, 3)]
    [InlineData(0u, 0x40000u, 3, 3)]
    [InlineData(0x40000u, 0x20000u, 3, 3)]
    [InlineData(0u, 0u, 1, 3)]
    [InlineData(0x40000u, 0u, 3, 2)]
    [InlineData(0x40000u, 0u, 3, 1)]
    public void MirrorUsesOwnOrOriginalMulticastAndScansDistinctOpponents(uint originalStatus, uint mirrorStatus, int casts, int opponents)
    {
        BattleDefinition source = Create(false).ReadDefinition();
        EncounterCompiledDefinition mod = source.EncounterMod!;
        BattleCombatantDefinition original = source.Combatants.Single(actor => actor.Id == "enemy");
        BattleCombatantDefinition party = source.Combatants.Single(actor => actor.Id == "party");
        BattleDefinition definition = source with
        {
            Combatants = [party, party with { Id = "party-b" }, party with { Id = "party-c" }, original with { NativeStatus1 = originalStatus, InitialAtb = 0, NativeAi = null, SceneSlot = 0 }, original with { Id = "mirror", NativeStatus1 = mirrorStatus, SceneSlot = 1 }],
            EncounterMod = mod with
            {
                NormalActionPolicies = mod.NormalActionPolicies.Remove("original"),
                Templates = mod.Templates.SetItem("scene-1", new("scene-1", "original", "family", "mod/policy", "arrival"))
            }
        };
        definition = definition with { Combatants = definition.Combatants.Where(actor => opponents == 3 || actor.Id != "party-c" && (opponents == 2 || actor.Id != "party-b")).ToArray() };
        BattleSession battle = CreateHosted(definition, BattleAtbMode.Normal);
        for (int frame = 0; frame < 40 && !battle.Events.Any(entry => entry.Kind == "EncounterPolicy"); frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal(casts, battle.Events.Count(entry => entry.Kind == "Scan" && entry.ActorId == "mirror"));
        Assert.Equal(Math.Min(casts, opponents), battle.ScanKnowledge.Observations.Length);
        Assert.Equal(casts, battle.Presentation!.NativeActionPackets.ActionCount);
        Assert.Equal(Math.Min(casts, opponents), battle.EncounterPolicies!.Cursors["mirror"].LastTargetIds.Length);
        BattleSession restored = battle.ForkForContinuation();
        Assert.Equal(battle.EncounterPolicies.Cursors["mirror"].LastTargetIds.ToArray(), restored.EncounterPolicies!.Cursors["mirror"].LastTargetIds.ToArray());
    }

    [Theory]
    [InlineData(0u, 1, 3)]
    [InlineData(0x20000u, 2, 3)]
    [InlineData(0x40000u, 3, 3)]
    [InlineData(0x40000u, 3, 2)]
    public void MirrorGroupSpellRepeatsWithinNamedAlliesAfterDistinctRecipientsAreExhausted(uint originalStatus, int casts, int allies)
    {
        BattleDefinition source = Create(false).ReadDefinition();
        EncounterCompiledDefinition mod = source.EncounterMod!;
        BattleCombatantDefinition original = source.Combatants.Single(actor => actor.Id == "enemy");
        EncounterCompiledPolicy policy = mod.Policies["mod/policy"];
        EncounterCompiledRule rule = policy.Rules[0];
        rule = rule with { Action = rule.Action with { Target = EncounterCompiledTargetKind.GroupAllLiving, Group = "family" } };
        BattleSession battle = CreateHosted(source with
        {
            Combatants = [source.Combatants[0], original with { NativeStatus1 = originalStatus, InitialAtb = 0, NativeAi = null, SceneSlot = 0 }, original with { Id = "mirror", SceneSlot = 1 }, original with { Id = "other", InitialAtb = 0, NativeAi = null, SceneSlot = 2 }],
            EncounterMod = mod with
            {
                NormalActionPolicies = mod.NormalActionPolicies.Remove("original"),
                Policies = mod.Policies.SetItem(policy.Id, policy with { Rules = [rule] }),
                Templates = mod.Templates.SetItem("scene-1", new("scene-1", "original", "family", policy.Id, "arrival")),
                Groups = mod.Groups.SetItem("family", allies == 3 ? ["original", "scene-1", "scene-2"] : ["original", "scene-1"])
            }
        }, BattleAtbMode.Normal);
        for (int frame = 0; frame < 40 && !battle.Events.Any(entry => entry.Kind == "EncounterPolicy"); frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal(casts, battle.Events.Count(entry => entry.Kind == "Scan"));
        Assert.Equal(Math.Min(casts, allies), battle.ScanKnowledge.Observations.Length);
        Assert.Equal(casts, battle.Presentation!.NativeActionPackets.ActionCount);
        Assert.Equal(Math.Min(casts, allies), battle.EncounterPolicies!.Cursors["mirror"].LastTargetIds.Length);
        Assert.DoesNotContain(battle.Events, entry => entry.Kind == "Scan" && entry.TargetId == "party");
        if (allies == 2)
        {
            Assert.DoesNotContain(battle.Events, entry => entry.Kind == "Scan" && entry.TargetId == "other");
        }
    }

    [Theory]
    [InlineData(EncounterCompiledTargetKind.RandomAlly, "enemy")]
    [InlineData(EncounterCompiledTargetKind.RandomOpponent, "party")]
    public void WaterDamagesItsSelectedSideEvenWhenTripleRepeatsOneRecipient(EncounterCompiledTargetKind targetKind, string recipientId)
    {
        BattleDefinition source = Create(false, true).ReadDefinition();
        BattleNativeAction water = source.NativeActions[0] with { ActionId = 10, KernelIndex = 10, Name = "Water", Element = 64, TargetFlags = 0x54 };
        EncounterCompiledDefinition mod = source.EncounterMod!;
        EncounterCompiledPolicy policy = mod.Policies["mod/policy"];
        EncounterCompiledRule rule = policy.Rules[0];
        rule = rule with { Action = rule.Action with { Spells = [new("Water", water, 6, true, false)], Target = targetKind } };
        BattleSession battle = CreateHosted(source with
        {
            Combatants = source.Combatants.Select(actor => actor with { NativeStatus1 = actor.IsPlayer ? 0 : 0x40000u }).ToArray(),
            NativeActions = [water],
            ActionDefinitions = [new(BattleAbility.Magic, 10, "Water", BattleActionEffect.Native, water.Power, false) { NativeAction = water }],
            EncounterMod = mod with { Policies = mod.Policies.SetItem(policy.Id, policy with { Rules = [rule] }) }
        }, BattleAtbMode.Normal);
        for (int frame = 0; frame < 40 && !battle.Events.Any(entry => entry.Kind == "EncounterPolicy"); frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal(3, battle.Events.Count(entry => entry.Kind == "Damage" && entry.ActorId == "enemy" && entry.TargetId == recipientId && entry.Amount > 0));
        Assert.DoesNotContain(battle.Events, entry => entry.Kind == "Miss" || entry.Kind == "Reflect");
        Assert.Equal(3, battle.Presentation!.NativeActionPackets.ActionCount);
        Assert.Equal(new[] { recipientId }, battle.EncounterPolicies!.Cursors["enemy"].LastTargetIds.ToArray());
        string otherId = recipientId == "enemy" ? "party" : "enemy";
        Assert.Equal(1000, battle.Combatants.Single(actor => actor.Id == otherId).CurrentHp);
    }

    [Fact]
    public void RestoredTargetHistoryRequiresDistinctAllocatedIdentities()
    {
        BattleSnapshot source = Create(false).Capture();
        foreach (ImmutableArray<string> targets in new ImmutableArray<string>[] { default, ["unknown"], ["party", "party"] })
        {
            BattleEncounterPolicyState state = new(source.Definition.EncounterMod!.GenerationIdentity, ImmutableDictionary<string, EncounterActionCursor>.Empty.Add("enemy", new(1) { LastTargetIds = targets }));
            Assert.Throws<InvalidDataException>(() => BattleSession.Restore(source with { EncounterPolicies = state }));
        }
    }

    private static void AssertReflectedInvocation(BattleSession battle)
    {
        BattleSnapshot continuation = battle.CaptureForContinuation();
        var invocation = Assert.Single(continuation.LogicalContinuation!.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>(), invocation => invocation.Header.Command == 247);
        Assert.True(invocation.Command.FreeNativeMagic);
        Assert.Equal("enemy", invocation.Command.ActorId);
    }

    private static BattleSession Create(bool doubleActive, bool reflect = false)
    {
        BattleNativeAction scan = new(2, 50, 1, 50)
        {
            MagicId = 1,
            AttackType = 12,
            Power = 0,
            HitCount = 1,
            TargetFlags = 0x54,
            AttackFlags = 1,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            StatusAttack = 0,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            RawRecord = [0],
            SupplementalRecord = []
        };
        if (reflect)
        {
            scan = scan with { ActionId = 1, KernelIndex = 1, AttackType = 2, Power = 10, AttackFlags = 0x11 };
        }
        NativeBattleAiDefinition ai = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(2, 0, 50), 48).ToArray(), 0, []);
        BattleDefinition definition = new()
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeActions = reflect ? [scan, scan with { Command = 247 }] : [scan],
            ActionDefinitions = [new(BattleAbility.Magic, scan.ActionId, reflect ? "Fire" : "Scan", BattleActionEffect.Native, 0, false) { NativeAction = scan }],
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, MaximumHp = 1000, CurrentHp = 1000, NativeStatus1 = reflect ? 0x80u : 0, ElementDefenses = [700, 800, 850, 900, 1000, 800, 800, 800] },
                new() { Id = "enemy", Name = "Enemy", ModelId = 88, MaximumHp = 1000, CurrentHp = 1000, NativeAi = ai, NativeCombatantFlags = 0x11, InitialAtb = BattleSession.AtbMaximum, NativeStatus1 = doubleActive ? 0x20000u : 0 }
            ]
        };
        const string json = """
            {"schemaVersion":1,"documentId":"mod","encounter":"fixture.encounter","atomic":true,"operations":[
              {"id":"policy","kind":"AddActionPolicy","policy":"policy","rules":[{"id":"scan","when":{"ownTurnAtLeast":1},"action":{"kind":"Cast","spell":"Scan","target":"randomOpponent","casts":"nativeDouble"}}]},
              {"id":"assign","kind":"SetNormalActionPolicy","actor":"original","expectedOwner":"nativeNormalAction","policy":"policy","preserveNativeLifecycle":true}
            ]}
            """;
        string payload = reflect ? json.Replace("\"Scan\"", "\"Fire\"", StringComparison.Ordinal) : json;
        EncounterPatchComposition composition = EncounterPatchComposer.Compose(new("fixture.encounter", "Classic", ["original"]), [new("package", "gameplay/encounters/test.json", EncounterPatchDocument.Parse(payload))]);
        EncounterCompiledDefinition compiled = EncounterPolicyRuntime.Compile(composition, definition, new("fixture.encounter", "enemy", 11, 11, [8, 9, 10], true));
        return CreateHosted(definition with { EncounterMod = compiled }, BattleAtbMode.Normal);
    }
}
