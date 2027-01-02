using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ExtendedGuardianBattleTests
{
    [Theory]
    [InlineData(0x40u)]
    [InlineData(0x20u)]
    [InlineData(2u)]
    [InlineData(0x10u)]
    [InlineData(0u)]
    public void HowlSelectsOnlyTheMissingBuffOrRemovesAilmentsAcrossTheParty(uint missing)
    {
        Run(new GuardianDefinition
        {
            Id = "tests/howl",
            Name = "Howl",
            Character = 4,
            RequireLearnedLimit = true,
            Mode = missing == 0 ? GuardianEffectMode.Sequential : GuardianEffectMode.Random,
            Effects = [new(GuardianEffectKind.Angelo, 2), new(GuardianEffectKind.Howl)]
        }, howlMissing: missing);
    }

    [Theory]
    [InlineData(GuardianEffectKind.Gilgamesh, 7)]
    [InlineData(GuardianEffectKind.Gilgamesh, 8)]
    [InlineData(GuardianEffectKind.Gilgamesh, 9)]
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
    [InlineData(GuardianEffectKind.Odin, 0)]
    [InlineData(GuardianEffectKind.Gilgamesh, 10)]
    public void ManualZantetsukenAppliesCappedDamageAndSplitsOnlyDefeatedTargets(GuardianEffectKind kind, int variant)
    {
        Run(new GuardianDefinition { Id = "tests/manual", Name = "Manual", Effects = [new(kind, variant)], DamagePower = 90 }, maximumDamage: 8);
    }

    [Fact]
    public void ChargedOdinOnlyFinishesUnprotectedTargetsBelowTheThreshold()
    {
        Run(new GuardianDefinition { Id = "tests/blade", Name = "Blade", Effects = [new(GuardianEffectKind.Odin)], DamagePower = 90, FinishBelowOrEqualPercent = 10 }, maximumDamage: 8);
    }

    [Theory]
    [InlineData(GuardianEffectKind.Odin, 0)]
    [InlineData(GuardianEffectKind.Gilgamesh, 7)]
    [InlineData(GuardianEffectKind.Gilgamesh, 9)]
    [InlineData(GuardianEffectKind.Gilgamesh, 10)]
    [InlineData(GuardianEffectKind.Boko, 0)]
    [InlineData(GuardianEffectKind.Boko, 1)]
    [InlineData(GuardianEffectKind.Boko, 2)]
    [InlineData(GuardianEffectKind.Boko, 3)]
    public void ChargedGuardianCanExceedBaseDamageBeforeImpact(GuardianEffectKind kind, int variant)
    {
        GuardianEffect effect = new(kind, kind == GuardianEffectKind.Gilgamesh ? variant : 0);
        GuardianDefinition guardian = new() { Id = "tests/charged", Name = "Charged", DamagePower = 90, Effects = [effect], Learned = [21, 86, 91] };
        var boosted = Run(guardian, repeatedBoost: true, bokoStage: kind == GuardianEffectKind.Boko ? variant : null);
        Assert.InRange(boosted.Percent, 101, 250);
        Assert.True(boosted.Damage > 0);
    }

    [Theory]
    [InlineData(GuardianEffectKind.Boko)]
    [InlineData(GuardianEffectKind.Odin)]
    public void BoostClosesBeforeImpactAtThirtyHertz(GuardianEffectKind kind)
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("guardian-rate-");
        try
        {
            string mods = Path.Combine(temporary.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "BattlePresentation");
            Directory.CreateDirectory(Path.Combine(package, "tables"));
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"battle-rate-fixture","name":"Battle presentation","package":"Fixtures","description":{"en":"Battle timing fixture."}}""");
            File.WriteAllText(Path.Combine(package, NativeBattlePresentationRateResources.DocumentPath), """{"schemaVersion":1,"hostRate":30}""");
            using GameResourceHost resources = new(TestResources.GameDirectory, applicationBaseDirectory: temporary.FullName, watch: false, modLocations: new(mods, [mods], mods, mods));
            GuardianDefinition guardian = new() { Id = "tests/charged", Name = "Charged", DamagePower = 90, Effects = [new(kind)], Learned = [21, 86, 91] };
            var boosted = Run(guardian, repeatedBoost: true, thirtyHertzResources: resources);
            Assert.InRange(boosted.Percent, 101, 250);
            Assert.True(boosted.Damage > 0);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    [Fact]
    public void ChargedPhoenixRevivesAndLeavesThePinionAvailable()
    {
        GuardianDefinition phoenix = new() { Id = "tests/rebirth", Name = "Rebirth", Effects = [new(GuardianEffectKind.Phoenix)], AutoSummon = GuardianAutoSummon.Phoenix, OncePerBattle = true, Learned = [21] };
        var baseline = Run(phoenix, learnedBoost: false);
        var trained = Run(phoenix with { Learned = [21, 86] }, learnedBoost: false);
        var boosted = Run(phoenix with { Learned = [21, 86, 91] }, repeatedBoost: true);
        Assert.True(baseline.Damage > 0);
        Assert.True(trained.Damage > baseline.Damage, $"SumMag: {baseline.Damage} -> {trained.Damage}");
        Assert.InRange(boosted.Percent, 101, 250);
        Assert.True(boosted.Damage > trained.Damage);
        Assert.Equal(baseline.RevivedHp, trained.RevivedHp);
        Assert.Equal(trained.RevivedHp, boosted.RevivedHp);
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

    private static (int Damage, int RevivedHp, int Percent) Run(GuardianDefinition definition, int guardianId = 16, bool learnedBoost = true, int? maximumDamage = null, uint? howlMissing = null, bool repeatedBoost = false, int? bokoStage = null, GameResourceHost? thirtyHertzResources = null)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory, resources: thirtyHertzResources?.Resources, modelOverrides: thirtyHertzResources);
        if (thirtyHertzResources is not null)
        {
            Assert.Equal(30, assets.ReadNativeBattleGraphicsRules().PresentationHostRate);
        }
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, assets.ReadColdProcessNativeBattleMemory());
        if (bokoStage is int stage)
        {
            NativePocketStationState pocket = assets.ReadNewGamePocketStation();
            field = field with { PocketStation = pocket with { Raw = pocket.Raw.SetItem(45, checked((byte)stage)) } };
        }
        if (howlMissing.HasValue)
        {
            field = field with { LimitProgress = field.LimitProgress! with { AngeloFlags = 0x10 } };
        }
        if (maximumDamage is int cap)
        {
            field = field with { GameplayPreferences = field.GameplayPreferences with { Tuning = field.GameplayPreferences.Tuning with { MaximumDamage = cap } } };
        }
        GameSession session = new(field with { GlobalRandom = new(917) });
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
        BattleCombatant[] allies = battle.Combatants.Where(actor => actor.IsPlayer && actor.IsActive && actor.IsAlive).ToArray();
        const uint buffs = 0x72;
        if (howlMissing is uint missing)
        {
            Assert.True(plan.RequireLearnedLimit);
            Assert.True(allies.Length > 1);
            foreach (BattleCombatant ally in allies)
            {
                ally.NativeStatus0 = 0;
                ally.NativeStatus1 = buffs;
                for (int bit = 0; bit < 14; bit++)
                {
                    if ((buffs & (1u << bit)) != 0)
                    {
                        ally.NativeStatusTimers[bit] = -1111;
                    }
                }
            }
            Assert.False(battle.CanSelectExpandedGuardianForce(caster.Id, guardianId));
            foreach (BattleCombatant ally in allies)
            {
                if (missing == 0)
                {
                    ally.NativeStatus0 = 8;
                }
                else
                {
                    ally.NativeStatus1 &= ~missing;
                    ally.NativeStatusTimers[System.Numerics.BitOperations.TrailingZeroCount(missing)] = 0;
                }
            }
        }
        Assert.True(battle.CanSelectExpandedGuardianForce(caster.Id, guardianId));
        Assert.Equal(learnedBoost, action.NativeGuardianBoostAvailable);
        int survivorHp = 0;
        if (maximumDamage.HasValue)
        {
            Assert.True(action.NativeAction!.SplitOnDefeat);
            Assert.Equal(definition.DamagePower, action.NativeAction.Power);
            enemies[0].CurrentHp = 1;
            if (definition.FinishBelowOrEqualPercent.HasValue)
            {
                for (int i = 0; i < 2; i++)
                {
                    enemies[i].CurrentHp = maximumDamage.Value + enemies[i].MaximumHp / 10;
                    enemies[i].MutableNativeStatusResistances[24] = i == 0 ? (byte)199 : (byte)200;
                }
            }
            survivorHp = enemies[1].CurrentHp;
            Assert.True(survivorHp > maximumDamage.Value);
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
        int boostPercent = 0;
        int nextPress = 0;
        bool receivedBoostedHit = false;
        NativeBattleContactHalf[] contacts = [];
        BattleSession? resumed = null;
        for (int tick = 0; tick < 6000 && !battle.Events.Skip(start).Any(entry => entry.ActorId == casterId && entry.Kind == "ActionComplete"); tick++)
        {
            if (battle.GuardianForceCasts.Count > 0 && battle.ActiveAction is null && process.ActiveActionToken is null && battle.QueuedActions.Count == 0)
            {
                world.ApplyBattleInput(new(BattleInputKind.AdvanceTurn));
            }
            battle.PublishNativeGuardianBoostMappedButtons(0x100);
            if (battle.NativeGuardianBoost is { } widget)
            {
                boostPercent = Math.Max(boostPercent, widget.Percent);
            }
            if ((!pressed || repeatedBoost && tick >= nextPress) && battle.NativeGuardianBoost is { Enabled: true, Phase: 4, Window: 1, PendingPress: false })
            {
                pressed = battle.PressNativeGuardianBoost();
                nextPress = tick + 2;
                if (definition.Effects.Length > 1)
                {
                    resumed = battle.ForkForContinuation();
                }
            }
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            if (repeatedBoost && pressed && process.LastFrameServices?.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>().Any() == true)
            {
                Assert.False(battle.NativeGuardianBoost is { Phase: < 6 });
                receivedBoostedHit = true;
            }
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
                    if (repeatedBoost || header.Slot.PresentationData is { SplitOnDefeat: true } or { SummonEffect.Kind: GuardianEffectKind.Phoenix })
                    {
                        contacts = process.ActionPackets.ReadHeaderContacts(header.Reference).Select(packet => packet.Primary).ToArray();
                    }
                    if (!seen.Add(header.Reference))
                    {
                        continue;
                    }
                    Assert.Equal(64 + guardianId, header.Slot.Action);
                    attacks.Add(header.Slot);
                    if (howlMissing.HasValue)
                    {
                        resumed = battle.ForkForContinuation();
                    }
                }
            }
        }
        Assert.Single(battle.Events.Skip(start), entry => entry.ActorId == casterId && entry.Kind == "ActionComplete");
        if (repeatedBoost)
        {
            Assert.True(receivedBoostedHit);
        }
        Assert.Equal(definition.Compatibility - definition.SummonAffinity, caster.GuardianForceCompatibility![guardianId]);
        Assert.Equal(gil, battle.Capture().NativeGil!.Gil);
        Assert.Equal(definition.Mode == GuardianEffectMode.Random || howlMissing.HasValue ? 1 : plan.Attacks.Length, attacks.Count);
        Assert.All(attacks, header => Assert.Contains(plan.Attacks, attack => attack.MagicId == header.Effect));
        Assert.Equal(learnedBoost && attacks.Any(header => header.PresentationData!.ImmediateGuardianContacts == false), pressed);
        if (howlMissing.HasValue)
        {
            Assert.Equal(GuardianEffectKind.Howl, Assert.Single(attacks).PresentationData!.SummonEffect!.Kind);
            Assert.NotNull(resumed);
            foreach (BattleCombatant ally in allies)
            {
                Assert.Equal(buffs, ally.NativeStatus1 & (buffs | 0x800));
                Assert.Equal(0, ally.NativeStatus0 & 8);
                Assert.Equal(battle.ReadStatusPresentation(ally.Id), resumed.ReadStatusPresentation(ally.Id));
            }
        }
        if (kind == GuardianEffectKind.Moomba)
        {
            Assert.True(enemies[enemyIndex].CurrentHp < targetHp);
        }
        if (kind == GuardianEffectKind.Phoenix)
        {
            Assert.True(battle.Combatants.Single(actor => actor.Id == "party-1").IsAlive);
            if (definition.OncePerBattle)
            {
                BattleSession restored = battle.ForkForContinuation();
                Assert.True(restored.HasUsedGuardianForceSummon(guardianId));
                Assert.False(restored.CanSelectExpandedGuardianForce(caster.Id, guardianId));
                BattleActionDefinition pinion = Assert.Single(restored.ActionDefinitions, candidate => candidate.Ability == BattleAbility.Item && candidate.Id == 31);
                Assert.False(restored.IsGuardianCommandBlocked(pinion.NativeAction));
            }
        }
        if (kind == GuardianEffectKind.MiniMog)
        {
            Assert.True(battle.GuardianForces.Single(guardian => guardian.Id == 0).HitPoints > 1);
        }
        if (maximumDamage is int maximum)
        {
            NativeBattleActionPresentationData presentation = Assert.Single(attacks).PresentationData!;
            Assert.True(presentation.SplitOnDefeat);
            Assert.False(enemies[0].IsAlive);
            Assert.Equal(survivorHp - maximum, enemies[1].CurrentHp);
            Assert.Equal(enemies.Length, contacts.Length);
            Assert.All(contacts, contact => Assert.InRange(contact.PresentedAmount, 1, maximum));
            NativeBattleContactHalf split = Assert.Single(contacts, presentation.ShouldSplit);
            Assert.Equal(battle.ReadPresentationModelOwner(enemies[0].Id), split.Recipient);
            Assert.Contains(battle.EnemyDefeats, defeat => defeat.GuardianForceId == guardianId);
        }
        if (resumed is not null)
        {
            Assert.Equal(battle.Combatants.Select(actor => actor.CurrentHp), resumed.Combatants.Select(actor => actor.CurrentHp));
            Assert.Equal(battle.GuardianForces, resumed.GuardianForces);
        }
        Assert.Null(process.ActiveActionToken);
        return (contacts.Sum(contact => contact.PresentedAmount), kind == GuardianEffectKind.Phoenix ? battle.Combatants.Single(actor => actor.Id == "party-1").CurrentHp : 0, boostPercent);
    }
}
