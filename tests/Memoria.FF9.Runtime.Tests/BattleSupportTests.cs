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
        CheckWeaponStatus(resources);
        CheckRecovery(resources);
        CheckCoverAndMagic(resources);
        CheckSpellCost(resources);
        CheckDoubleCast(resources);
        CheckDamagePrograms(resources);
    }

    private static void CheckDamagePrograms(Ff9Resources resources)
    {
        // The Red Hat boosts Fire before elemental resistance. Shock checks the sword's
        // element against the target, but only the skill's own element receives the boost.
        CheckContact(resources, 25, BattleCondition.Freeze, 140);
        CheckContact(resources, 25, BattleCondition.Freeze, 98, BattleCondition.Freeze, neutral: true);
        CheckContact(resources, 25, BattleCondition.Freeze, 0, BattleCondition.Freeze, immune: true);
        CheckContact(resources, 29, BattleCondition.Heat, 70);
        CheckContact(resources, 45, BattleCondition.Heat, 320);
        CheckContact(resources, 176, 0, 184);
        CheckContact(resources, 152, BattleCondition.Freeze, 966);
        CheckContact(resources, 1, BattleCondition.Petrify, 0);
        CheckContact(resources, 5, BattleCondition.Zombie, 2000);
        CheckContact(resources, 43, BattleCondition.Zombie, -1000);
        CheckContact(resources, 142, 0, 0);
    }

    private static void CheckContact(Ff9Resources resources, int ability, BattleCondition ailment, int expected, BattleCondition remaining = 0, bool neutral = false, bool immune = false)
    {
        bool weapon = ability == 176;
        int slot = ability switch
        {
            1 or 5 => 2,
            142 or 152 or 176 => 3,
            _ => 1
        };
        GameProgress progress = Party(resources, slot);
        progress.LastBattle = 915;
        PartyMember caster = progress.Party.Members[slot];
        caster.Level = caster.Spirit = 1;
        caster.Strength = caster.Magic = 5;
        caster.Mp = caster.MaxMp = 100;
        caster.Row = 0;
        caster.Equipment[1] = 127;
        if (slot == 3)
        {
            caster.Equipment[0] = 23;
        }
        if (neutral)
        {
            Equip(caster, SupportAbility.MagicElementNull);
        }
        if (weapon)
        {
            Equip(caster, SupportAbility.Accuracy);
        }

        byte[] globals = new byte[2048];
        Ff9Battle initial = new(resources.LoadBattle(915), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        while (initial.Frame < 6)
        {
            initial.Tick();
        }
        progress.Ticks = initial.Frame;
        initial.Units[0].Queued = true;
        initial.Units[0].Atb = initial.Units[0].MaxAtb;
        int command = weapon ? 1 : Array.FindIndex(resources.Party.Commands, entry => entry.Abilities.Contains(ability));
        Ff9Battle.Command order = new(weapon ? BattleActionKind.Attack : BattleActionKind.Spell, 0, 16, ability, command);
        Ff9Battle.Snapshot saved = initial.Capture(false) with { Queue = [order] };
        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        for (int tick = 0; tick < 60 && battle.CurrentTiming == null; tick++)
        {
            battle.Tick();
        }
        BattleCommandTiming timing = battle.CurrentTiming ?? throw new InvalidOperationException($"No cast for {ability}.");
        Require(timing.Ability == ability && timing.Slot == 0, $"Expected ability {ability} to act first.");
        while (battle.Frame < timing.Impact)
        {
            battle.Tick();
        }
        BattleUnit target = battle.Units[1];
        target.MaxHp = 3000;
        target.Hp = 2000;
        target.Defense = target.MagicDefense = 0;
        target.Heading = 0;
        target.Elements = new((byte)(immune || neutral ? 1 : 0), 0, 0, 1);
        target.Status |= (uint)ailment;
        target.StatusTime[24] = target.StatusTime[25] = 2000;
        ((IBattleEventHost)battle).WriteMember(target.Slot, 77, 0);
        battle.Tick();
        Require(target.Hp == 2000 - expected && battle.Actions.Single().Damage == expected, $"ability {ability} with neutral={neutral}, immune={immune} expected {expected} damage, got {2000 - target.Hp}");
        Require((target.Status & (uint)(BattleCondition.Freeze | BattleCondition.Heat)) == (uint)remaining, $"ability {ability} must leave {remaining} after elemental checks");
        Require((target.LastImpact?.Symbols == BattleImpactSymbol.Guard) == immune, $"ability {ability} reports immunity independently of elemental suppression");
        if (ability is 1 or 142)
        {
            Require(battle.Figures.Single() is { Kind: BattleFigureKind.Hp, Amount: 0 }, $"ability {ability} reports zero HP for a successful zero roll");
        }
        if (ability is 5 or 43)
        {
            Require(battle.Figures.Count == 0 && target.LastImpact is { DirectHp: true, HasHitMotion: false }, $"ability {ability} sets undead HP directly");
        }
    }

    internal static void CheckFacingAtContact(Ff9Resources resources)
    {
        CheckEscapeExposure(resources);
        foreach ((int seed, BattleStartType start, int first, int opening, int repeat) in new[]
        {
            (26, BattleStartType.Normal, 0, 46, 46),
            (0, BattleStartType.Preemptive, 0, 68, 46),
            (1, BattleStartType.Normal, 4, 20, 16),
            (7, BattleStartType.BackAttack, 4, 30, 16)
        })
        {
            GameProgress progress = Party(resources, 0);
            progress.LastBattle = 305;
            progress.Party.Members[0].Row = start == BattleStartType.BackAttack ? 0 : 1;
            byte[] globals = new byte[2048];
            Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, globals, seed, retainEffectGraphics: false);
            Require(battle.StartType == start, "the selected encounter starts in the expected formation");
            foreach (BattleUnit unit in battle.Units)
            {
                IBattleEventHost host = battle;
                host.WriteMember(unit.Slot, 35, 900);
                host.WriteMember(unit.Slot, 36, 900);
            }

            Strike(progress, 1, opening);
            progress.Ticks = battle.Frame;
            battle = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress other, out _);
            while (battle.CurrentTiming != null && battle.Frame < 300)
            {
                battle.Tick();
            }
            Strike(other, 2, repeat);

            void Strike(GameProgress state, int number, int damage)
            {
                Prepare(battle, state, first);
                while (!battle.Finished && battle.Actions.Count < number && battle.Frame < 600)
                {
                    battle.Tick(battle.AutoPlayInput());
                }
                Require(battle.Actions.Count == number && battle.Actions[^1].Slot == first && battle.Actions[^1].Damage == damage, "only the first blow benefits from the exposed rear");
                Require(battle.Units[0].Heading == 180 && battle.Units[1].Heading == 0, "the recipient turns immediately without spending a turn");
                if (start == BattleStartType.Preemptive)
                {
                    Require(battle.Units[2].Heading == 180, "the untouched monster still faces away");
                }
            }
        }
    }

    private static void CheckEscapeExposure(Ff9Resources resources)
    {
        const int run = 0xc00;
        Check(1, run, 0, 20);
        Check(1, 0, run, 30);
        Check(1, 0, run, 30, zombie: true);
        Check(7, run, run, 30);

        void Check(int seed, int before, int atImpact, int expected, bool zombie = false)
        {
            GameProgress progress = Party(resources, 0);
            PartyMember member = progress.Party.Members[0];
            member.Row = seed == 7 ? 0 : 1;
            if (zombie)
            {
                member.Status = (int)BattleCondition.Zombie;
            }
            Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], seed, retainEffectGraphics: false);
            Prepare(battle, progress, 4);
            for (int tick = 0; tick < 100 && battle.CurrentTiming == null; tick++)
            {
                battle.Tick();
            }
            BattleCommandTiming attack = battle.CurrentTiming ?? throw new InvalidOperationException("The opening enemy attack did not start.");
            Require(attack.Slot == 4 && attack.TargetMask == 1 && battle.Frame < attack.Impact, "the enemy targets the leader before the escape input");
            while (battle.Frame < attack.Impact)
            {
                battle.Tick(new FieldInput(battle.Frame == attack.Impact - 1 ? before : 0));
            }
            BattleUnit leader = battle.Units[0];
            Require((leader.Heading == battle.Units[1].Heading) == (seed == 7), "only a back attack exposes the leader before the escape input");
            battle.Tick(new FieldInput(atImpact));
            int damage = battle.Actions.Single().Damage;
            Require(damage == expected && leader.Hp == 900 - expected, $"escape input {before}/{atImpact}, seed {seed}, zombie={zombie} expected {expected} damage, got {damage}");
            Require(leader.Heading == 180 && leader.RunningAway == (atImpact == run && !zombie), "turning to face the attacker is independent of the running pose");
        }
    }

    internal static void CheckWeaponStatus(Ff9Resources resources)
    {
        Strike(3, 27, 5, BattleCondition.Sleep, true);
        Strike(4, 37, 7, BattleCondition.Petrify, false);
        Strike(7, 47, 5, BattleCondition.Death, false);
        Strike(7, 47, 5, BattleCondition.EasyKill, false);

        void Strike(int slot, int weapon, ulong seed, BattleCondition expected, bool hitMotion)
        {
            GameProgress progress = Party(resources, slot);
            progress.LastBattle = 305;
            PartyMember caster = progress.Party.Members[slot];
            caster.Equipment[0] = weapon;
            Equip(caster, SupportAbility.AddStatus, SupportAbility.Accuracy);
            byte[] globals = new byte[2048];
            Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, globals, seed: 26, retainEffectGraphics: false);
            while (battle.Frame < 6)
            {
                battle.Tick();
            }

            BattleUnit target = battle.Units[1];
            target.MaxHp = target.Hp = 8000;
            if (expected == BattleCondition.EasyKill)
            {
                target.Status |= (uint)BattleCondition.EasyKill;
            }
            battle.Units[0].Atb = battle.Units[0].MaxAtb;
            battle.Tick();
            battle.Tick(new FieldInput(Ff9Session.ConfirmButton));
            BattleCommandTiming command = BattleTestInput.WaitForCommand(battle, "The weapon attack did not start.");
            while (battle.Frame < command.Impact)
            {
                battle.Tick();
            }
            progress.Random.State = seed;
            battle.Tick();
            Require(battle.Actions is [{ TargetMask: 16, Damage: > 0 }] && target.Status == (uint)expected, $"weapon {weapon} applies damage before {expected}");
            Require(target.Hp == (expected == BattleCondition.Death ? 0 : target.MaxHp - battle.Actions[0].Damage), "the status cannot absorb the preceding strike");
            Require(target.LastImpact?.HasHitMotion == hitMotion, "the attempted weapon status controls the damage pose");
            progress.Ticks = battle.Frame;
            Ff9Battle restored = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
            restored.Tick();
            Require(restored.Units[1].Status == target.Status && restored.Units[1].LastImpact == target.LastImpact, "the applied ailment and pose survive a save after impact");
        }
    }

    internal static void CheckAllyAttacks(Ff9Resources resources)
    {
        foreach (bool menu in new[] { false, true })
        {
            Strike(menu, 60, false, 0);
            Strike(menu, 57, true, 0);
            Strike(menu, 60, false, BattleCondition.Zombie);
            Strike(menu, 57, false, BattleCondition.Sleep);
            Strike(menu, 57, false, BattleCondition.Petrify);
            Strike(menu, 60, false, BattleCondition.Petrify);
        }
        Strike(false, 60, false, 0, automatic: true);

        void Strike(bool menu, int weapon, bool healer, BattleCondition status, bool automatic = false)
        {
            GameProgress progress = Party(resources, 2, 0);
            progress.LastBattle = 915;
            // An available Phoenix Down takes priority against the undead opponents.
            progress.Inventory.Clear();
            PartyMember caster = progress.Party.Members[2];
            caster.Hp = caster.MaxHp = 800;
            caster.Abilities = [];
            caster.Mp = 0;
            caster.Equipment[0] = weapon;
            if (healer)
            {
                Equip(caster, SupportAbility.Healer);
            }
            PartyMember patient = progress.Party.Members[0];
            patient.MaxHp = 1200;
            patient.Hp = 400;
            patient.Evasion = 0;
            patient.Status = (int)status;

            byte[] globals = new byte[2048];
            Ff9Battle battle = new(resources.LoadBattle(915), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
            while (battle.Frame < 6)
            {
                battle.Tick();
            }
            ((IBattleEventHost)battle).WriteMember(0, 40, battle.Units[0].MaxAtb);
            battle.Tick();
            if (menu)
            {
                Press(Ff9Session.MenuButton);
                Press(Ff9Session.ConfirmButton);
            }
            Require(battle.SelectedTarget == 4 && battle.IsSelectable(battle.Units[1]), "Attack defaults to an enemy and allows an ally");
            if (automatic)
            {
                while (battle.ReadySlot == 0 && battle.Frame < 32)
                {
                    battle.Tick(battle.AutoPlayInput());
                }
            }
            else
            {
                battle.Tick(menu ? new FieldInput(0x10) : new FieldInput(0, -1));
                battle.Tick();
                Require(battle.SelectedTarget == 1 && battle.SelectedMask == 2, "the cursor points at the injured ally");
                progress.Ticks = battle.Frame;
                battle = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
                Require(battle.SelectedMask == 2, "the ally remains selected after loading");
                Press(Ff9Session.ConfirmButton);
            }
            while (battle.Frame < 200 && battle.Actions.Count == 0)
            {
                battle.Tick();
            }
            Require(battle.Actions is [{ Kind: BattleActionKind.Attack, TargetMask: 2, Miss: false }], $"the weapon strike reaches its selected ally with weapon {weapon}, status {status}, menu={menu}, automatic={automatic}, got {string.Join(", ", battle.Actions)}");
            int damage = battle.Actions[0].Damage;
            Require(battle.Units[1].Hp == 400 - damage, "the recorded effect agrees with HP");
            if (status == BattleCondition.Petrify)
            {
                Require(damage == 0 && battle.Figures.Any(figure => figure is { Slot: 1, Kind: BattleFigureKind.Hp, Amount: 0 }), "petrified allies show zero for damage and recovery");
            }
            else
            {
                Require(status == 0 ? damage < 0 : damage > 0, "Healing Rod and Healer restore HP except on Zombie");
            }
            Require(!battle.Units[1].Has(BattleCondition.Sleep), "a physical hit wakes the target");

            void Press(int button)
            {
                battle.Tick(new FieldInput(button));
                battle.Tick();
            }
        }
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

    internal static void CheckJump(Ff9Resources resources, int effect)
    {
        bool trance = effect == 389;
        foreach (bool high in new[] { false, true })
        {
            GameProgress progress = Party(resources, 4, 0);
            PartyMember dragoon = progress.Party.Members[4];
            dragoon.Abilities = [];
            dragoon.Spirit = 22;
            if (trance)
            {
                dragoon.Status = 1 << 14;
                dragoon.Trance = 255;
            }
            if (high)
            {
                Equip(dragoon, SupportAbility.HighJump);
            }
            byte[] globals = new byte[2048];
            globals[16] = 1;
            Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, globals, 1, 1);
            Prepare(battle, progress, 0);
            IBattleEventHost script = battle;
            foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
            {
                script.WriteMember(enemy.Slot, 35, 3200);
                script.WriteMember(enemy.Slot, 36, 3200);
            }
            for (int tick = 0; tick < 20 && battle.ReadySlot == null; tick++)
            {
                battle.Tick();
            }
            Press(Ff9Session.MenuButton);
            Press(0x40);
            Press(0x40);
            Require(battle.SelectedAction == BattleActionKind.Jump && battle.SelectedAbility == (trance ? 172 : 178), "the dragoon can select the current jump command");
            Press(Ff9Session.ConfirmButton);
            Require(battle.SelectedMask == (trance ? 48 : 16), "the target cursor identifies the eventual recipients");
            Press(Ff9Session.ConfirmButton);
            BattleCommandTiming launch = BattleTestInput.WaitForCommand(battle, "Jump did not start.");
            Require(launch.Kind == BattleActionKind.Jump && launch.TargetMask == 1 && launch.Impact - launch.Start == 18, "takeoff uses the dragoon's own effect target");
            BattleUnit actor = battle.Units[0];
            AdvanceTo(launch.Impact);
            Require(actor.Targetable && !actor.Hidden, "the actor remains visible before takeoff");
            AdvanceTo(launch.End + 1);
            Require(!actor.Targetable && actor.Hidden && (actor.Status & (1u << 30)) != 0 && actor.Atb == actor.MaxAtb, "airborne players do not lose their turn or remain targetable");
            if (effect == 393)
            {
                return;
            }

            AdvanceTo(launch.Start + 154);
            BattleCommandTiming landing = battle.CurrentTiming ?? throw new InvalidOperationException("The jump timer did not trigger a landing.");
            Require(landing is { Kind: BattleActionKind.Spear } && landing.Start == launch.Start + 153 && landing.TargetMask == (trance ? 48 : 16), "the spirit-dependent timer queues the original target mask");
            AdvanceTo(landing.Impact);
            progress.Random.State = 49;
            AdvanceTo(landing.End + 1);
            int expected = trance ? high ? 176 : 128 : high ? 320 : 240;
            Require(battle.Actions[1].Damage == expected && battle.Actions[1].Program == (trance ? 83 : 48), "the spear applies the appropriate target split and High Jump multiplier");
            if (trance)
            {
                Require(actor.Trance == 125 && actor.Hidden && !actor.Targetable, "a trance jump spends the gauge on the spear and stays in the air");
                AdvanceTo(landing.End + 154);
                Require(battle.CurrentTiming is { Kind: BattleActionKind.Spear, TargetMask: 48 }, "the next spear launches without further input");
            }
            else
            {
                Require(actor.Targetable && !actor.Hidden && (actor.Status & (1u << 30)) == 0 && actor.Atb < actor.MaxAtb, "the dragoon becomes targetable and begins a new turn after landing");
            }

            void AdvanceTo(int frame)
            {
                while (battle.Frame < frame && !battle.Finished)
                {
                    foreach (BattleUnit other in battle.Units.Skip(1))
                    {
                        script.WriteMember(other.Slot, 40, 0);
                    }
                    battle.Tick();
                }
                Require(battle.Frame == frame, "the test battle did not end before landing");
            }

            void Press(int button)
            {
                battle.Tick(new FieldInput(button));
                battle.Tick();
            }
        }
    }

    internal static void CheckThrow(Ff9Resources resources, int effect)
    {
        (int id, int duration) = effect switch
        {
            272 => (1, 85),
            266 => (7, 83),
            267 => (16, 83),
            268 => (31, 83),
            269 => (41, 85),
            265 => (51, 85),
            270 => (57, 85),
            271 => (79, 85),
            277 => (85, 83),
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        foreach ((bool power, bool healer) in new[] { (false, false), (true, false), (true, true) })
        {
            GameProgress progress = Party(resources, 7);
            progress.Party.Join(resources.Party, 7, false, 7, 0, 7);
            PartyMember caster = progress.Party.Members[7];
            caster.Level = 15;
            caster.Abilities = [];
            if (healer)
            {
                Equip(caster, SupportAbility.PowerThrow, SupportAbility.Healer);
            }
            else if (power)
            {
                Equip(caster, SupportAbility.PowerThrow);
            }
            progress.AddItem(0, 1);
            progress.AddItem(id, 2);
            int stock = progress.ItemCount(id);
            Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], 1, 3);
            Prepare(battle, progress, 0);
            for (int tick = 0; tick < 20 && battle.ReadySlot == null; tick++)
            {
                battle.Tick();
            }
            Press(Ff9Session.MenuButton);
            Require(!battle.Choices.Any(choice => choice.Kind == BattleActionKind.Throw && choice.Ability == 0), "unthrowable weapons are excluded");
            for (int i = 0; i < battle.Choices.Count && battle.SelectedAction != BattleActionKind.Throw; i++)
            {
                Press(0x40);
            }
            Require(battle.SelectedAction == BattleActionKind.Throw && battle.SelectedAbility == id && battle.Choices[battle.ChoiceIndex].Count == stock, "Throw lists the available inventory");
            Press(Ff9Session.ConfirmButton);
            Require(battle.SelectedMask == 16 && !battle.CanGroup, "throw targets one enemy");
            Press(Ff9Session.ConfirmButton);
            BattleCommandTiming timing = BattleTestInput.WaitForCommand(battle, "The selected throw did not start.");
            Require(timing.Impact - timing.Start == 56 && timing.End - timing.Start == duration, "the selected weapon shape controls projectile timing");
            Require(((IEventHost)battle).ReadSystem(28) == 0 && ((IEventHost)battle).ReadSystem(29) == 0, "the projectile has not reached the enemy script yet");
            while (battle.Frame < timing.Impact && !battle.Finished)
            {
                battle.Tick();
            }
            Require(progress.ItemCount(id) == stock && battle.AvailableItemCount(id) == stock - 1, "the queued throw reserves one weapon before impact");
            progress.Random.State = 49;
            battle.Tick();
            Require(((IEventHost)battle).ReadSystem(28) == 15 && ((IEventHost)battle).ReadSystem(29) == id, "the enemy script sees Throw and the selected item ID at contact");
            int expected = (power ? 36 : 24) * (2 * resources.Party.Weapons[id].Power - battle.Units[1].Defense);
            Require(battle.Actions.Single() is { Kind: BattleActionKind.Throw, Program: 42 } action && action.Damage == (healer ? -expected : expected), $"Throw uses the projectile, Power Throw ({power}) and Healer ({healer})");
            Require(progress.ItemCount(id) == stock - 1 && battle.AvailableItemCount(id) == stock - 1, "impact spends the weapon and releases its reservation");

            void Press(int button)
            {
                battle.Tick(new FieldInput(button));
                battle.Tick();
            }
        }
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
                // Select Attack explicitly, including the deliberate use of Healer on an enemy.
                battle.Tick(battle.ReadySlot == 0 ? new FieldInput(Ff9Session.ConfirmButton) : default);
            }
            BattleAction action = battle.Actions.Single();
            Require(action.Kind == BattleActionKind.Attack && action.Damage == damage && battle.Units[0].Mp == mp, $"weapon modifiers for {string.Join(", ", abilities)}, got {action} and {battle.Units[0].Mp} MP");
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

    internal static void CheckCoverAndMagic(Ff9Resources resources)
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
            Require(battle.Units[0].LastImpact is { Damage: > 0, HasHitMotion: false }, "the protector stays in the cover pose during damage");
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
        Require(battle.Units[0] is { Mp: 6, CommandIdle: true }, "neither spell spends MP while the caster readies");
        BattleTestInput.WaitForCommand(battle, "The first spell did not start.");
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
