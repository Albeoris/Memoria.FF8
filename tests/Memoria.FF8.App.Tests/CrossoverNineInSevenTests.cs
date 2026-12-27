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
