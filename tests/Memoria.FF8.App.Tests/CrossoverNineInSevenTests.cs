using System.Text.Json;
using Memoria.Battle;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverNineInSevenTests
{
    [Fact]
    public void WeaponHealingAndReachSurviveTheHostDamageCalculation()
    {
        CrossoverVisitor guest = new("Visitor", 24, 450, 450, 20, 20, 35, 40, 10, 8, 8, 12, 4, 3, 10, true, false, default, [], []);
        int Strike(CrossoverVisitor source)
        {
            Ff7BattlePlayerStats stats = Ff7Scene.PrepareBattleVisitor(0, source, []).Stats;
            Ff7BattleDamageActor target = stats.Actor with { BackRow = false };
            Ff7BattleRng random = new(new byte[3988], Ff7BattleRng.BeginBattle());
            return Ff7NativeBattleDamage.Resolve(stats.Actor, target, stats.Attack, random).Damage;
        }

        int ordinary = Strike(guest);
        int reached = Strike(guest with { LongRange = true });
        Assert.True(ordinary > 0);
        Assert.True(reached > ordinary);
        Assert.Equal(Strike(guest with { BackRow = false }), reached);
        Assert.Equal(-reached, Strike(guest with { LongRange = true, HealsWithWeapon = true }));
    }

    [Fact]
    public void SuccessfulTheftsRespectTheSourceCounterLimit()
    {
        GameProgress progress = new() { StealCount = 9997 };
        progress.RecordSuccessfulThefts(0);
        Assert.Equal(9997, progress.StealCount);
        progress.RecordSuccessfulThefts(1);
        Assert.Equal(9998, progress.StealCount);
        progress.RecordSuccessfulThefts(2);
        Assert.Equal(9999, progress.StealCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => progress.RecordSuccessfulThefts(-1));
    }

    [Fact]
    public void InstalledWeaponSupportsAndSwordMagicRecheckTheDeployedPartnerAfterResume()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(ix), "Select installed FFVII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        using CrossoverFf9Guest visitors = new(ix!, nine.Capture());
        PartyMember knight = visitors.Member(3);
        PartyMember mage = visitors.Member(1);
        knight.EquippedSupport = 0;
        mage.Abilities = [];
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleSpell[] spells = Ff7NativeBattleSpells.Catalog(kernel).ToArray();
        int[] deployed = [knight.Slot, mage.Slot];
        Ff7BattleVisitor Knight() => Ff7Scene.PrepareBattleVisitor(0, visitors, knight.Slot, spells, deployed);
        Ff7BattleVisitor ordinary = Knight();
        Assert.False(ordinary.Stats.Attack.Healing);
        Assert.False(ordinary.Stats.Attack.LongRange);
        Assert.DoesNotContain(ordinary.Commands.Techniques, technique => technique.Partner.HasValue);
        mage.Abilities = [resources.SwordSpell(0)];
        Assert.DoesNotContain(Ff7Scene.PrepareBattleVisitor(0, visitors, knight.Slot, spells, [knight.Slot]).Commands.Techniques, technique => technique.Partner.HasValue);
        knight.EquippedSupport = 1UL << (int)SupportAbility.Healer | 1UL << (int)SupportAbility.LongReach | 1UL << (int)SupportAbility.HalfMp;
        Ff7BattleVisitor caster = Knight();
        Assert.True(caster.Stats.Attack.Healing);
        Assert.True(caster.Stats.Attack.LongRange);
        BattleTechnique sword = caster.Commands.Techniques.First(technique => technique.Partner.HasValue);
        Assert.Equal(mage.Slot, sword.Partner!.Value.SourceSlot);
        Assert.Equal(visitors.Session.Catalog.Abilities[sword.SourceId].MpCost, sword.MinimumMp);
        Assert.Equal(sword.MinimumMp / 2, sword.Cost);
        Assert.True(sword.Cost > 0);
        Assert.Equal(knight.Attack + visitors.Session.Catalog.Abilities[sword.SourceId].Power, sword.Contact!.Power);
        Ff7BattleVisitor partner = Ff7Scene.PrepareBattleVisitor(1, visitors, mage.Slot, spells, deployed);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[324];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        var modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, original.Progress with { Party = [0, 1, 255] }, kernel, modifiers, 1, requestFlags: 4, animations: animations, battleVisitors: [caster, partner], snapshot: snapshot);
        Ff7BattleSession host = Open();
        AdvanceUntil(() => host.ReadyPlayer == 0);
        Ff7BattleSnapshot ready = host.Capture();
        Ff7BattleActorState[] injured = ready.Actors.ToArray();
        injured[1] = injured[1] with { Actor = injured[1].Actor with { HitPoints = 1 } };
        host = Open(ready with { Actors = injured });
        Ff7BattleCommandOption strike = host.PlayerMenuCommands(0).Single(choice => choice.Command == Ff7BattleCommand.Attack);
        Assert.False(strike.DefaultsToEnemies);
        Assert.True((strike.ValidTargets & 2) != 0);
        Assert.Equal(Ff7BattleRecoveryKind.HitPoints, host.DescribeRecovery(0, strike, 1));
        var rescue = Ff7Scene.ReadAutoPlayBattleTurn(host, 0).Choice;
        Assert.True(rescue is { Command.HealingWeapon: true, TargetSlot: 1 });
        Assert.True(host.Submit(0, strike.Command, strike.Argument, 2));
        AdvanceUntil(() => host.LastHit?.Source == 0);
        Assert.True(host.LastHit!.Damage.Damage < 0);
        Assert.True(host.Actors[1].Actor.HitPoints > 1);
        Ff7BattleVisitor living = partner;
        partner = living with { UnmappedConditions = CombatCondition.Zombie };
        host = Open(ready);
        Assert.Equal(Ff7BattleRecoveryKind.None, host.DescribeRecovery(0, strike, 1));
        Assert.True(host.Submit(0, strike.Command, strike.Argument, 2));
        AdvanceUntil(() => host.LastHit?.Source == 0);
        Assert.True(host.LastHit!.Damage.Damage > 0);
        partner = living;
        host = Open(ready);
        Assert.True(Ff7Scene.ReadAutoPlayBattleTurn(host, 0).Choice is { Command.Command: Ff7BattleCommand.Defend, TargetSlot: 0 });
        Ff7BattleCommandOption Option() => host.PlayerMenuCommands(0).Single(choice => choice.Command == Ff7BattleCommand.Technique && choice.DisplayName == sword.Name);
        Ff7BattleCommandOption option = Option();
        Assert.Null(option.UnsupportedReason);
        Assert.True(host.Submit(0, option.Command, option.Argument, 16));
        Ff7BattleSnapshot queued = host.Capture();
        Assert.Equal(caster.Mp, queued.Actors[0].Actor.MagicPoints);
        host = Open(queued);
        AdvanceUntil(() => host.PerformingTechnique == sword && host.Action is { Applied: false });
        Ff7BattleSnapshot beforeImpact = host.Capture();
        host = Open(beforeImpact);
        AdvanceUntil(() => host.LastHit?.Source == 0);
        Assert.True(host.LastHit!.Damage.Damage > 0);
        Assert.Equal(caster.Mp - sword.Cost, host.Actors[0].Actor.MagicPoints);
        Assert.Equal(partner.Mp, host.Actors[1].Actor.MagicPoints);

        foreach (uint status in new[] { Ff7NativeBattleStatuses.Silence, Ff7NativeBattleStatuses.Small, Ff7NativeBattleActionResolver.Death })
        {
            host = Open(WithStatus(ready, 1, status));
            Ff7BattleCommandOption blocked = Option();
            Assert.NotNull(blocked.UnsupportedReason);
            Assert.Equal(0, blocked.ValidTargets);
            Assert.DoesNotContain(host.AutoPlayCommands(0), candidate => candidate.Command == option.Command && candidate.Argument == option.Argument);
            NotSupportedException refusal = Assert.Throws<NotSupportedException>(() => host.Submit(0, option.Command, option.Argument, 16));
            Assert.Equal(blocked.UnsupportedReason, refusal.Message);
            Assert.Equal(caster.Mp, host.Actors[0].Actor.MagicPoints);
        }
        host = Open(WithStatus(ready, 0, Ff7NativeBattleStatuses.Small));
        Assert.NotNull(Option().UnsupportedReason);
        host = Open(ready with { Actors = ready.Actors.Select(actor => actor.Actor.Slot == 0 ? actor with { Actor = actor.Actor with { MagicPoints = checked((ushort)sword.Cost) } } : actor).ToArray() });
        Assert.NotNull(Option().UnsupportedReason);
        foreach (Ff7BattleSnapshot interrupted in new[] { WithStatus(queued, 1, Ff7NativeBattleStatuses.Silence), WithStatus(beforeImpact, 1, Ff7NativeBattleActionResolver.Death) })
        {
            host = Open(interrupted);
            AdvanceUntil(() => host.ReadyPlayer == 0);
            Assert.Equal(caster.Mp, host.Actors[0].Actor.MagicPoints);
            Assert.NotEqual(0, host.LastHit?.Source);
        }

        static Ff7BattleSnapshot WithStatus(Ff7BattleSnapshot source, int slot, uint status)
        {
            Ff7BattleActorState[] actors = source.Actors.ToArray();
            Ff7BattleAiActor actor = actors[slot].Actor;
            actors[slot] = actors[slot] with { Actor = actor with { Statuses = status, HitPoints = status == Ff7NativeBattleActionResolver.Death ? 0u : actor.HitPoints } };
            return source with { Actors = actors };
        }

        void AdvanceUntil(Func<bool> done)
        {
            for (int tick = 0; tick < 2400 && !done() && host.Outcome == Ff7BattleOutcome.Fighting; tick++)
            {
                host.Advance();
            }
            Assert.True(done(), $"Battle stopped at {host.Tick}, outcome {host.Outcome}, hit {host.LastHit}.");
        }
    }

    [Fact]
    public void InstalledSourceOwnsTranceUnlocksWeaponPowerTheftAndMagicCosts()
    {
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ix), "Select installed FFIX resources.");
        using Ff9Resources resources = new(ix!);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        using CrossoverFf9Guest visitors = new(ix!, session.Capture());
        PartyMember caster = visitors.Member(1);
        PartyMember thief = visitors.Member(0);
        visitors.Session.Machine.Globals[16] = 0;
        Assert.Null(visitors.Trance(caster.Slot));
        visitors.Session.Machine.Globals[16] = 1;
        caster.Trance = 254;
        caster.EquippedSupport |= 1UL << (int)SupportAbility.HighTide;
        CombatGaugeRules rules = Assert.IsType<CombatGaugeRules>(visitors.Trance(caster.Slot));
        int Random() => throw new InvalidOperationException("High Tide must not roll the random stream.");
        Assert.Equal(rules.Initial, rules.ReceiveHit(rules.Initial, CombatCondition.Stop, 1, caster.MaxHp, Random));
        CombatGauge active = rules.ReceiveHit(rules.Initial, CombatCondition.None, 1, caster.MaxHp, Random);
        Assert.Equal(new CombatGauge(255, true), active);
        Assert.Equal(active, rules.ReceiveHit(active, CombatCondition.None, 1, caster.MaxHp, Random));
        Assert.Equal(24, rules.WeaponPower!(active, CombatCondition.None, 16));
        Assert.Equal(16, rules.WeaponPower!(rules.Initial, CombatCondition.None, 16));
        Assert.Equal(0, rules.Exit(active));
        Assert.Equal(254, rules.Exit(rules.Initial));
        Assert.Equal(rules.Spend(active, false), rules.Spend(rules.Spend(active, true), true));
        Assert.Equal(CombatTheft.Steal, visitors.Theft(thief.Slot, false));
        thief.EquippedSupport |= 1UL << (int)SupportAbility.Mug;
        Assert.Equal(CombatTheft.Mug, visitors.Theft(thief.Slot, false));
        CombatSpell standard = visitors.Read(caster.Slot).Spells.First(spell => spell.Cost > 0);
        caster.EquippedSupport |= 1UL << (int)SupportAbility.HalfMp;
        CombatSpell dual = visitors.Read(caster.Slot, true).Spells.Single(spell => spell.Name == standard.Name);
        Assert.False(standard.DoubleCast);
        Assert.True(dual.DoubleCast);
        Assert.Equal(standard.Cost / 2, dual.Cost);
        int[] before = [.. caster.AbilityPoints];
        int experience = caster.Experience;
        visitors.Apply(caster.Slot, caster.Hp, caster.Mp, 100, 100, 0, 0, rules.Initial, expelled: true);
        Assert.Equal(before, caster.AbilityPoints);
        Assert.Equal(experience, caster.Experience);
        visitors.Apply(caster.Slot, caster.Hp, caster.Mp, 100, 100, BattleCondition.Virus, BattleCondition.Virus);
        Assert.Equal(before, caster.AbilityPoints);
        Assert.Equal(experience, caster.Experience);
        caster.EquippedSupport |= 1UL << (int)SupportAbility.AbilityUp;
        visitors.Apply(caster.Slot, caster.Hp, caster.Mp, 1, 1, 0, BattleCondition.Virus);
        PartyMember control = session.Progress.Party.Members[caster.Slot];
        session.Award(control, 1, 1);
        Assert.True(control.AbilityPoints.Sum() > before.Sum());
        Assert.Equal(2 * (control.AbilityPoints.Sum() - before.Sum()), caster.AbilityPoints.Sum() - before.Sum());
        Assert.Equal(experience + 1, caster.Experience);
    }

    [Fact]
    public void InstalledEnemyHitActivatesVisitorDoubleMagicAndRestoresBothQueuedDebits()
    {
        string? vii = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ix = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(vii) && Directory.Exists(ix), "Select installed FFVII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(vii!);
        using Ff7Session original = Ff7Session.NewGame(installation);
        using Ff9Resources resources = new(ix!);
        Ff9Session nine = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        nine.Machine.Globals[16] = 1;
        PartyMember mage = nine.Progress.Party.Members[1];
        nine.Award(mage, 5000, 0);
        mage.Hp = mage.MaxHp;
        mage.Trance = 254;
        using CrossoverFf9Guest visitors = new(ix!, nine.Capture());
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleSpell[] spells = Ff7NativeBattleSpells.Catalog(kernel).ToArray();
        Ff7BattleVisitor caster = Ff7Scene.PrepareBattleVisitor(0, visitors, 1, spells);
        Assert.NotEmpty(caster.ActiveCommands!.DoubleCastSpells);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[324];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        var modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        Ff7BattleSession Start(Ff7BattleVisitor visitor, Ff7BattleSnapshot? snapshot = null)
        {
            return new Ff7BattleSession(formation, original.Progress with { Party = [0, 255, 255] }, kernel, modifiers, 1, requestFlags: 4, snapshot: snapshot, animations: animations, battleVisitors: [visitor], systemMessages: messages);
        }

        Ff7BattleSession battle = Start(caster);
        AdvanceUntil(() => battle.ReadyPlayer == 0);
        Assert.Equal(caster.Gauge!.Initial, battle.Actors[0].VisitorGauge);
        Assert.False(battle.CanUseDoubleCommand(0, Ff7BattleCommand.Magic));
        Ff7BattleSnapshot previous = battle.Capture();
        previous.Actors[0] = previous.Actors[0] with { VisitorGauge = null, LimitGauge = 17 };
        battle = Start(caster, previous);
        Assert.Equal(caster.Gauge.Initial, battle.Actors[0].VisitorGauge);
        Assert.Equal(0, battle.Actors[0].LimitGauge);
        AdvanceUntil(() => battle.Actors[0].VisitorGauge?.Active == true && battle.ReadyPlayer == 0);
        Assert.True(battle.Actors[0].Actor.HitPoints < caster.Hp);
        Assert.Equal(0, battle.Actors[0].LimitGauge);
        Assert.True(battle.CanUseDoubleCommand(0, Ff7BattleCommand.Magic));
        Ff7BattleCommandOption spell = battle.PlayerMenuCommands(0).First(choice => choice.Command == Ff7BattleCommand.Magic && choice.Cost > 0 && choice.Cost * 2 <= caster.Mp && (choice.ValidTargets & 16) != 0);
        Ff7BattleSelection pick = new(spell.Argument, 16);
        Ff7BattleSnapshot lowMp = battle.Capture();
        lowMp.Actors[0] = lowMp.Actors[0] with { Actor = lowMp.Actors[0].Actor with { MagicPoints = checked((ushort)spell.Cost) } };
        Ff7BattleSession lastCast = Start(caster, lowMp);
        Assert.False(lastCast.CanUseDoubleCommand(0, spell.Command, spell.Argument));
        Assert.False(lastCast.SubmitDoubleCommand(0, spell.Command, pick, pick));
        Assert.True(lastCast.Submit(0, spell.Command, spell.Argument, pick.Targets));
        Assert.True(battle.SubmitDoubleCommand(0, spell.Command, pick, pick));
        Assert.Equal(caster.Mp, battle.Actors[0].Actor.MagicPoints);
        battle = Start(caster, JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!);
        Assert.True(battle.Actors[0].VisitorGauge?.Active);
        AdvanceUntil(() => battle.Actors[0].Actor.MagicPoints < caster.Mp);
        Assert.Equal(caster.Mp - spell.Cost, battle.Actors[0].Actor.MagicPoints);
        battle = Start(caster, JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!);
        CombatGauge spent = caster.Gauge.Spend(caster.Gauge.Spend(new CombatGauge(255, true), true), true);
        AdvanceUntil(() => battle.Actors[0].VisitorGauge == spent);
        Assert.Equal(caster.Mp - spell.Cost * 2, battle.Actors[0].Actor.MagicPoints);
        PartyMember member = visitors.Member(1);
        int[] before = [.. member.AbilityPoints];
        Ff7BattleActorState actor = battle.Actors[0];
        visitors.Apply(1, checked((int)actor.Actor.HitPoints), actor.Actor.MagicPoints, 1, 1, 0, 0, actor.VisitorGauge);
        PartyMember restored = Ff9Session.Restore(resources, visitors.Capture(), retainEffectGraphics: false).Progress.Party.Members[1];
        Assert.Equal(caster.Gauge.Exit(spent), restored.Trance);
        Assert.Equal(caster.Mp - spell.Cost * 2, restored.Mp);
        Assert.True(restored.AbilityPoints.Sum() > before.Sum());

        visitors.Session.Award(visitors.Member(0), 5000, 0);
        visitors.Member(0).Hp = visitors.Member(0).MaxHp;
        Ff7BattleVisitor thief = Ff7Scene.PrepareBattleVisitor(0, visitors, 0, spells);
        battle = Start(thief);
        AdvanceUntil(() => battle.ReadyPlayer == 0);
        Ff7BattleCommandOption steal = battle.PlayerMenuCommands(0).Single(choice => choice.Command == Ff7BattleCommand.Steal);
        Assert.True(battle.Submit(0, steal.Command, steal.Argument, 16));
        AdvanceUntil(() => battle.ReadyPlayer == 0);

        void AdvanceUntil(Func<bool> done)
        {
            for (int tick = 0; tick < 3600 && !done() && battle.Outcome == Ff7BattleOutcome.Fighting; tick++)
            {
                battle.Advance();
            }
            Assert.True(done(), $"Battle stopped at {battle.Tick}, outcome {battle.Outcome}, gauge {battle.Actors[0].VisitorGauge}, HP {battle.Actors[0].Actor.HitPoints}/{battle.Actors[0].Actor.MaxHitPoints}, MP {battle.Actors[0].Actor.MagicPoints}, hit {battle.LastHit}.");
        }
    }
}
