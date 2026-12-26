using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleSupportTests
{
    internal static void Run(Ff9Resources resources)
    {
        CheckGuardianMog(resources);
        CheckStatusSetup(resources);
        CheckPhysicalModifiers(resources);
        CheckRecovery(resources);
        CheckCoverAndMagic(resources);
        CheckSpellCost(resources);
        CheckDoubleCast(resources);
    }

    internal static void CheckGuardianMog(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0, 6);
        progress.Party.Join(resources.Party, 6, false, 6, 2, 6);
        PartyMember leader = progress.Party.Members[0];
        PartyMember protectedMember = progress.Party.Members[6];
        leader.Status = protectedMember.Status = 8;
        Equip(protectedMember, SupportAbility.GuardianMog);
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], 1, 0);
        battle.Tick();
        Require(battle.Units[0].Status == 8 && battle.Units[1].Status == 8, "Guardian Mog does not prevent silence during battle");
        ((IBattleEventHost)battle).WriteMember(4, 36, 0);
        for (int tick = 0; tick < 100 && !battle.Finished; tick++)
        {
            battle.Tick();
        }
        Require(battle.Finished && leader.Status == 8 && protectedMember.Status == 0, "Guardian Mog clears only the wearer's status on return to the field");
    }

    internal static void CheckChakra(Ff9Resources resources, bool trance)
    {
        foreach (bool power in new[] { false, true })
        {
            GameProgress progress = Party(resources, 7, 0);
            progress.Party.Join(resources.Party, 7, false, 7, 0, 7);
            PartyMember caster = progress.Party.Members[7];
            caster.Hp = 20;
            caster.MaxHp = 127;
            caster.Mp = 10;
            caster.MaxMp = 40;
            caster.Abilities = [125];
            PartyMember ally = progress.Party.Members[0];
            ally.Hp = 800;
            ally.Mp = 39;
            if (power)
            {
                Equip(caster, SupportAbility.PowerUp);
            }
            if (trance)
            {
                caster.Status = 1 << 14;
                caster.Trance = 255;
            }
            Ff9Battle battle = Start(resources, progress, 1);
            Prepare(battle, progress, 0);
            for (int tick = 0; tick < 20 && battle.ReadySlot == null; tick++)
            {
                battle.Tick();
            }
            Press(Ff9Session.MenuButton);
            Press(0x40);
            Press(0x40);
            Require(battle.SelectedAbility == (trance ? 133 : 125), "Chakra changes to the party-wide version under trance");
            Press(Ff9Session.ConfirmButton);
            Require(battle.SelectedMask == (trance ? 3 : 1), "the menu shows the complete set of recipients");
            Press(Ff9Session.ConfirmButton);
            for (int tick = 0; tick < 200 && battle.Actions.Count == 0; tick++)
            {
                battle.Tick();
            }
            int hp = power ? 50 : 25;
            int mp = power ? 16 : 8;
            BattleUnit actor = battle.Units[0];
            Require(battle.Actions.Single().Program == 37 && actor.Hp == 20 + hp && actor.Mp == 6 + mp, "Chakra spends its cost and regenerates separate HP and MP percentages");
            Require(actor.LastImpact is { } impact && impact.Damage == -hp && impact.MpDamage == -mp, "both values reach the combat display");
            Require(battle.Units[1].Hp == (trance ? 900 : 800) && battle.Units[1].Mp == (trance ? 40 : 39), "each recipient is capped independently");

            void Press(int button)
            {
                battle.Tick(new FieldInput(button));
                battle.Tick();
            }
        }
    }

    private static void CheckStatusSetup(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0);
        PartyMember leader = progress.Party.Members[0];
        Equip(leader, SupportAbility.Alert, SupportAbility.AutoFloat, SupportAbility.AutoHaste, SupportAbility.AutoReflect, SupportAbility.AutoRegen, SupportAbility.BodyTemp, SupportAbility.Insomniac, SupportAbility.Antibody, SupportAbility.BrightEyes, SupportAbility.Loudmouth, SupportAbility.Jelly, SupportAbility.Locomotion, SupportAbility.ClearHeaded);
        Ff9Battle battle = Start(resources, progress, 7);
        BattleUnit actor = battle.Units[0];
        Require(battle.StartType != BattleStartType.BackAttack, "Alert prevents the back attack rolled with this seed");
        const uint permanent = (1u << 18) | (1u << 19) | (1u << 21) | (1u << 29);
        const uint immune = 1 | 2 | 8 | 16 | (1u << 10) | (1u << 12) | (1u << 16) | (1u << 17) | (1u << 20) | (1u << 24) | (1u << 25) | (1u << 31);
        Require(actor.PermanentStatuses == permanent && actor.ImmuneStatuses == immune, "automatic states and status wards");
        IBattleEventHost host = battle;
        Require(host.ReadMember(0, 44) == permanent >> 24 && host.ReadMember(0, 45) == (permanent & 0xFFFFFF), "event selectors see permanent states");
        Require(host.ReadMember(0, 42) == immune >> 24 && host.ReadMember(0, 43) == (immune & 0xFFFFFF), "event selectors see status wards");
        host.WriteMember(0, 36, 0);
        Require((actor.Status & permanent) == permanent, "KO preserves equipment-granted states");
        host.WriteMember(0, 36, 1);
        for (int tick = 0; tick < 10; tick++)
        {
            host.WriteMember(0, 40, 0);
            battle.Tick();
        }
        Require(actor.Atb == 60, "Auto-Haste increases the gauge increment");
    }

    private static void CheckPhysicalModifiers(Ff9Resources resources)
    {
        Check(22, 40);
        Check(46, 40, SupportAbility.LongReach);
        Check(34, 35, SupportAbility.MpAttack);
        Check(34, 40, SupportAbility.BeastKiller);
        Check(22, 40, SupportAbility.BirdKiller);
        Check(102, 35, SupportAbility.BeastKiller, SupportAbility.MpAttack, SupportAbility.LongReach);
        Check(-22, 40, SupportAbility.Healer);

        void Check(int damage, int mp, params SupportAbility[] abilities)
        {
            GameProgress progress = Party(resources, 0);
            PartyMember actor = progress.Party.Members[0];
            Equip(actor, abilities);
            actor.Row = 0;
            Ff9Battle battle = Start(resources, progress, 26);
            Prepare(battle, progress, 0);
            for (int tick = 0; tick < 60 && battle.Actions.Count == 0; tick++)
            {
                battle.Tick(battle.AutoPlayInput());
            }
            BattleAction action = battle.Actions.Single();
            Require(action.Kind == BattleActionKind.Attack && action.Damage == damage && battle.Units[0].Mp == mp, $"weapon modifiers for {string.Join(", ", abilities)}");
        }
    }

    private static void CheckRecovery(Ff9Resources resources)
    {
        Ff9Battle counter = Hit(SupportAbility.Counter, SupportAbility.EyeForEye, SupportAbility.AutoPotion);
        Require(counter.Actions.Count == 2 && counter.Actions[1] is { Kind: BattleActionKind.Attack, TargetMask: 16 } && counter.AvailableItemCount(236) == 1, "an immediate counter takes priority over Auto-Potion");
        Require(counter.ReadySlot == 0, "counter preserves the normal turn");
        Ff9Battle potion = Hit(SupportAbility.AutoPotion, SupportAbility.Chemist);
        Require(potion.Actions.Count == 2 && potion.Actions[1] is { Kind: BattleActionKind.Item, Ability: 236, Damage: -300 }, "automatic item uses the actor's Chemist potency");
        Require(potion.Units[0].Hp == 450 && potion.AvailableItemCount(236) == 0 && potion.ReadySlot == 0, "automatic item consumes one reservation and preserves ATB");
        Ff9Battle recover = Hit(SupportAbility.RestoreHp, SupportAbility.HighTide);
        Require(recover.Units[0].Hp == 600 && recover.Units[0].Trance == 50, "HP and full-spirit trance recovery at low HP");

        Ff9Battle revive = Hit(SupportAbility.AutoLife);
        Require(!revive.Finished && revive.Units[0].Alive && revive.Units[0].Hp == 1 && (revive.Units[0].Status & (1u << 13)) == 0, "automatic revival spends one charge before defeat");
        ((IBattleEventHost)revive).WriteMember(0, 36, 0);
        for (int tick = 0; tick < 120 && !revive.Finished; tick++)
        {
            revive.Tick();
        }
        Require(revive.Result == 6, "automatic revival cannot repeat after its charge has been spent");

        Ff9Battle Hit(params SupportAbility[] abilities)
        {
            GameProgress progress = Party(resources, 0);
            PartyMember actor = progress.Party.Members[0];
            Equip(actor, abilities);
            actor.Row = 0;
            actor.Hp = actor.HasSupport(SupportAbility.AutoLife) ? 1 : 160;
            progress.Inventory.Clear();
            progress.AddItem(236, 1);
            Ff9Battle battle = Start(resources, progress, 1);
            Prepare(battle, progress, 4);
            for (int tick = 0; tick < 160 && !battle.Finished; tick++)
            {
                battle.Tick();
            }
            return battle;
        }
    }

    private static void CheckCoverAndMagic(Ff9Resources resources)
    {
        foreach (SupportAbility ability in new[] { SupportAbility.Cover, SupportAbility.ProtectGirls })
        {
            GameProgress progress = Party(resources, 0, 2);
            Equip(progress.Party.Members[0], ability);
            int hp = ability == SupportAbility.Cover ? 120 : 200;
            progress.Party.Members[2].Hp = hp;
            Ff9Battle battle = Start(resources, progress, 26);
            Prepare(battle, progress, 4);
            progress.Random.State = 0;
            for (int tick = 0; tick < 60; tick++)
            {
                battle.Tick();
            }
            Require(battle.Actions.Single() is { TargetMask: 1, Damage: > 0 } && battle.Units[1].Hp == hp && battle.Units[0].Hp < battle.Units[0].MaxHp, $"{ability} intercepts the intended single-target strike");
        }

        GameProgress magic = Party(resources, 0, 2);
        PartyMember recipient = magic.Party.Members[2];
        Equip(recipient, SupportAbility.ReturnMagic, SupportAbility.AbsorbMp);
        recipient.Mp = 0;
        Ff9Battle reply = Start(resources, magic, 1);
        Prepare(reply, magic, 4);
        for (int tick = 0; tick < 180 && reply.Actions.Count < 2; tick++)
        {
            reply.Tick();
        }
        Require(reply.Actions.Count == 2 && reply.Actions[0] is { Slot: 4, TargetMask: 2, Program: 21 } && reply.Actions[1] is { Slot: 1, TargetMask: 16, Program: 21 }, "Return Magic reuses the incoming monster spell against its caster");
        Require(reply.Units[1].Mp == 4, "Absorb MP credits the spell price and Return Magic spends no MP");
    }

    private static void CheckSpellCost(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 2);
        PartyMember leader = progress.Party.Members[2];
        leader.Hp = 200;
        leader.Mp = 3;
        leader.Abilities = [1];
        Equip(leader, SupportAbility.HalfMp, SupportAbility.Concentrate, SupportAbility.AutoReflect, SupportAbility.ReflectNull);
        Ff9Battle battle = Start(resources, progress, 1);
        Prepare(battle, progress, 0);
        for (int tick = 0; tick < 180 && battle.Actions.Count == 0; tick++)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        Require(battle.Actions.Single() is { Kind: BattleActionKind.Spell, Ability: 1, TargetMask: 1, Damage: -592 }, "Concentrate and Reflect-Null allow Cure through Auto-Reflect");
        Require(battle.Units[0].Mp == 0 && battle.Units[0].Hp == 792, "half-cost spell accepted and charged once");
    }

    private static void CheckDoubleCast(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 1);
        PartyMember caster = progress.Party.Members[1];
        caster.Abilities = [25, 26];
        caster.Mp = 6;
        caster.Status = 1 << 14;
        caster.Trance = 255;
        Equip(caster, SupportAbility.HalfMp, SupportAbility.MagicElementNull);
        Ff9Battle battle = Start(resources, progress, 26);
        Prepare(battle, progress, 0);
        IBattleEventHost script = battle;
        foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
        {
            script.WriteMember(enemy.Slot, 35, 900);
            script.WriteMember(enemy.Slot, 36, 900);
            script.WriteMember(enemy.Slot, 49, resources.Party.Abilities[25].Element);
        }
        while (battle.Frame < 20 && battle.ReadySlot == null)
        {
            battle.Tick();
        }
        Press(Ff9Session.MenuButton);
        Press(0x40);
        Press(0x40);
        Require(battle.SelectedAbility == 25 && battle.Choices.Any(choice => choice is { Ability: 26, Cost: 6 }), "the command menu displays both discounted prices");
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(battle.SecondCast && battle.Choices.Single() is { Ability: 25, Cost: 3 } && battle.Units[0].Mp == 6, "the second cast reserves only the first discounted cost");
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        Require(battle.Units[0].Mp == 3, "the first cast consumes three MP");
        for (int tick = 0; tick < 360 && battle.Actions.Count < 2; tick++)
        {
            battle.Tick();
        }
        Require(battle.Actions.Count == 2 && battle.Actions.All(action => action is { Kind: BattleActionKind.Spell, Ability: 25, Damage: > 0 }) && battle.Units[0].Mp == 0, "both spells bypass absorption and each charges its own cost");

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    private static GameProgress Party(Ff9Resources resources, params int[] slots)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        Array.Fill(progress.Party.Slots, -1);
        slots.CopyTo(progress.Party.Slots, 0);
        foreach (int slot in slots)
        {
            PartyMember member = progress.Party.Members[slot];
            member.Hp = member.MaxHp = 900;
            member.Mp = member.MaxMp = 40;
            member.Spirit = 50;
        }
        return progress;
    }

    private static Ff9Battle Start(Ff9Resources resources, GameProgress progress, int seed)
    {
        byte[] globals = new byte[2048];
        globals[16] = 1;
        return new Ff9Battle(resources.LoadBattle(305), progress, resources.Party, globals, seed);
    }

    private static void Prepare(Ff9Battle battle, GameProgress progress, int first)
    {
        progress.Random.State = 49;
        foreach (BattleUnit unit in battle.Units)
        {
            ((IBattleEventHost)battle).WriteMember(unit.Slot, 40, unit.Slot == first ? 65535 : 0);
        }
    }

    private static void Equip(PartyMember member, params SupportAbility[] abilities)
    {
        member.EquippedSupport = 0;
        foreach (SupportAbility ability in abilities)
        {
            member.EquippedSupport |= 1UL << (int)ability;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
