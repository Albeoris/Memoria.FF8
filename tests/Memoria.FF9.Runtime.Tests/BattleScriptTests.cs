using System.Buffers.Binary;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleScriptTests
{
    internal static void TestDialog(Ff9Resources resources)
    {
        byte[] body = [0x1F, 0, 0, 0, 1, 0, 5, 0xD4, 10, 122, 9, 44, 127, 4];
        byte[] program = new byte[142 + body.Length];
        "EV"u8.CopyTo(program);
        program[2] = 2;
        program[3] = 1;
        program[128] = 8;
        BinaryPrimitives.WriteUInt16LittleEndian(program.AsSpan(130), (ushort)(body.Length + 6));
        program[137] = 1;
        program[140] = 4;
        body.CopyTo(program, 142);

        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        const string text = "[SPED=3]ABC[SIGL=7][WAIT=2]D[PAGE][PCHC=2,0][IMME][CHOO]A\nB";
        BattleResources source = resources.LoadBattle(336) with
        {
            Script = program,
            Messages = new Dictionary<int, string> { [1] = text }
        };
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(source, progress, resources.Party, globals, 1);
        IEventHost script = battle;
        battle.Tick();
        Require(battle.VisibleCharacters == 1 && battle.Message == "[SPED=3]ABC[SIGL=7]", "the initial text ends at its first wait");
        battle.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Require(script.ReadSystem(8) == 0 && battle.VisibleCharacters == 1, "input cannot skip a pending signal");
        for (int i = 0; i < 7; i++)
        {
            battle.Tick();
        }
        Require(script.ReadSystem(8) == 7 && battle.Dialog?.WaitTicks == 1, "the second UI update of the signal tick consumes one wait step");
        battle.Tick();
        Require(battle.Message?.EndsWith('D') == true && battle.Dialog?.WaitTicks == 0, "the delayed text becomes visible");
        Press(Ff9Session.ConfirmButton);
        Require(battle.Dialog?.Page == 0, "revealing the text does not close it");
        Press(Ff9Session.ConfirmButton);
        Require(battle.Dialog is { Page: 1, ChoiceCount: 2, Selection: 0 }, "the second page opens the question");
        Press(0x40);
        Require(script.ReadSystem(9) == 1 && globals[10] == 0, "selection moves without resuming the script");
        Press(Ff9Session.ConfirmButton);
        Require(battle.Message == null && globals[10] == 1, "the waiting script receives the selected answer");

        IReadOnlyList<MessagePart> parts = progress.MessageParts(resources, null, "[MOVE=18,0][MOVE=7,-1]A", battle.MessageValues);
        Require(parts is [{ Kind: MessagePartKind.Feed, Value: 14 }, { Kind: MessagePartKind.Feed, Value: 3 }, { Kind: MessagePartKind.Vertical, Value: -1 }, { Text: "A" }], "relative offsets accumulate without drawing the command itself");

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    internal static void TestSummonRay(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Join(resources.Party, 6, false, 6, 2, 6);
        progress.Party.Slots = [0, 2, 1, 6];
        byte[] globals = new byte[2048];
        globals[193] = 1;
        Ff9Battle battle = new(resources.LoadBattle(835), progress, resources.Party, globals, 1);
        int mana = battle.Units[3].Mp;
        int pages = 0;
        for (int tick = 0; tick < 1200 && !battle.Finished; tick++)
        {
            string? before = battle.Message;
            battle.Tick(battle.AutoPlayInput());
            if (before == null && battle.Message != null)
            {
                Require(battle.Phase == 8 && battle.VisibleCharacters == 1, "the localized result dialog begins after the summon");
                pages++;
            }
        }
        Require(battle.Actions is [{ Kind: BattleActionKind.Spell, Ability: 187, Slot: 3, TargetMask: 48, Damage: > 0 }], "only the forced summon strikes both actors");
        Require(battle.Units[3].Mp == mana && !progress.SeenSummons.Contains(187), "the scripted ray does not charge MP or record a normal summon");
        Require(battle.Finished && battle.Result == 1 && pages == 2 && !battle.Rewards.Paid, "both result messages release the script without a normal payout");
    }

    internal static void TestIncapacitatedVictory(Ff9Resources resources)
    {
        BattleResources source = resources.LoadBattle(915);
        foreach (int status in new[] { 1, 2, 1 << 12 })
        {
            GameProgress progress = new();
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [0, -1, -1, -1];
            PartyMember actor = progress.Party.Members[0];
            actor.EquippedSupport = 1ul << (int)SupportAbility.AutoHaste;
            actor.Status = 1 << 24;
            byte[] formation = new byte[8 + 56 + 116];
            formation[0] = 7;
            formation[1] = formation[2] = formation[9] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(formation.AsSpan(72), status);
            formation[76] = 100;
            formation[80] = 15;
            BattleMonster enemy = BattleScene.Read(formation).Monsters.Single();
            BattleScene scene = source.Scene with
            {
                Flags = source.Scene.Flags & ~BattleSceneFlags.NoVictoryPose,
                Monsters = source.Scene.Monsters.Select(_ => enemy).ToArray()
            };
            Ff9Battle battle = new(source with { Scene = scene }, progress, resources.Party, new byte[2048], seed: 1);
            while (!battle.Finished && battle.Frame < 20)
            {
                battle.Tick();
            }
            Require(battle.Result == 1 && battle.VictoryPose && battle.Units.Skip(1).All(unit => unit.Alive), "incapacitated enemies end combat without a death animation");
            Require(battle.Rewards.Gil == 0 && battle.Rewards.Experience == 0, "living enemies do not drop defeat rewards");
            Require(battle.Units[0].Status == 1 << 19, "victory clears temporary statuses but keeps the support effect");
        }
    }

    internal static void TestConditions(Ff9Resources resources)
    {
        const int trouble = 1 << 5;
        const int confuse = 1 << 10;
        const int berserk = 1 << 11;
        const int heat = 1 << 24;
        BattleResources encounter = resources.LoadBattle(915);
        Ff9Battle party = Play(0, confuse, 2);
        Require(party.Actions is [{ Kind: BattleActionKind.Attack, Slot: 0, TargetMask: 2, Damage: > 0 }], "confusion selects the party and then a target without menu input");
        int damage = party.Actions[0].Damage;
        Require(party.Units[1].Status == trouble && party.Units[1].Hp == 8000 - damage, "a physical hit removes confusion");
        Require(party.Units[0].Hp == 8000 - damage / 2 && party.Units[0].LastImpact?.Damage == damage / 2, "trouble shares half damage once, rounded down");
        Ff9Battle enemies = Play(0, berserk, 2);
        Require(enemies.Actions is [{ Kind: BattleActionKind.Attack, TargetMask: 32 }] && enemies.Units[0].Status == berserk, "berserk always attacks a monster");
        Ff9Battle burned = Play(0, heat, 0);
        Require(!burned.Units[0].Alive && burned.CurrentTiming == null && burned.Actions.Count == 0, "heat causes KO before the submitted attack starts");
        Require(burned.Figures.Single() is { Slot: 0, Kind: BattleFigureKind.Death }, "heat displays death even without an executing command");
        Ff9Battle distracted = Play(2, 0, 3);
        Require(distracted.BattleMessage == resources.BattleFollowText(27) && distracted.CurrentTiming == null && distracted.ReadySlot == null, "loss of concentration spends the turn");
        Ff9Battle focused = Play(2, 0, 0);
        Require(focused.Actions is [{ Kind: BattleActionKind.Attack }], "the same flag also allows an ordinary turn");

        Ff9Battle Play(int slot, int status, ulong randomState)
        {
            GameProgress progress = new();
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [slot, 3, -1, -1];
            foreach (int id in new[] { slot, 3 })
            {
                PartyMember member = progress.Party.Members[id];
                member.Hp = member.MaxHp = 8000;
                member.Level = 35;
                member.Strength = 50;
            }
            progress.Party.Members[slot].Status = status;
            progress.Party.Members[3].Status = confuse | trouble;
            byte[] globals = new byte[2048];
            globals[17] = 1;
            Ff9Battle battle = new(encounter, progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
            IBattleEventHost script = battle;
            while (battle.Frame < 6)
            {
                battle.Tick();
            }
            script.WriteMember(0, 40, ushort.MaxValue);
            progress.Random.State = randomState;
            for (int tick = 0; tick < 45 && battle.Actions.Count == 0 && battle.BattleMessage == null && battle.Units[0].Alive; tick++)
            {
                foreach (BattleUnit other in battle.Units.Skip(1))
                {
                    script.WriteMember(other.Slot, 40, 0);
                }
                bool forced = status is confuse or berserk;
                Require(!forced || battle.ReadySlot != 0, "forced attacks do not open the command menu");
                battle.Tick(new FieldInput(battle.ReadySlot == 0 ? Ff9Session.ConfirmButton : 0));
            }
            return battle;
        }
    }

    internal static void TestEnemySkill(Ff9Resources resources, int id)
    {
        GameProgress progress = new() { LastBattle = id };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        foreach (PartyMember member in progress.Party.Members.Take(4))
        {
            member.Hp = member.MaxHp = 8000;
            member.Mp = member.MaxMp = 400;
            member.Level = 70;
            member.Magic = member.Strength = 60;
            member.Defense = member.MagicDefense = 40;
        }
        for (int item = 236; item <= 239; item++)
        {
            progress.AddItem(item, 5);
        }
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        while (battle.Frame < 1000 && !battle.Finished)
        {
            foreach (BattleUnit unit in battle.Units.Where(unit => unit.IsPlayer))
            {
                ((IBattleEventHost)battle).WriteMember(unit.Slot, 40, 0);
            }
            if (battle.CurrentTiming is { Kind: BattleActionKind.EnemyCommand } timing && battle.Frame == timing.Impact &&
                battle.Resources.Scene.Attacks[timing.Ability] is { Program: 22 or 25 or 27 or 89 or 93 or 101 or 102 } skill)
            {
                Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out byte[] variables);
                int stock = progress.ItemCount(skill.Rate);
                int[] before = battle.Units.Select(unit => unit.Hp).ToArray();
                battle.Tick();
                copy.Tick();
                BattleAction action = battle.Actions[^1];
                Require(action.Frame == timing.Impact && action.Program == skill.Program && !action.Miss, $"enemy skill {id} hit the indicated target");
                Require(copy.Actions[^1] == action && copy.BattleMessage == battle.BattleMessage && globals.SequenceEqual(variables) &&
                    BattleSnapshotTests.Encode(progress).SequenceEqual(BattleSnapshotTests.Encode(resumed)), $"enemy skill {id} reproduced the contact after loading");
                if (skill.Program is 22 or 25 or 27 or 89 or 93)
                {
                    foreach (BattleUnit target in battle.Units.Where(unit => (unit.Mask & action.TargetMask) != 0))
                    {
                        Require(copy.Units[target.Slot].Hp == target.Hp && copy.Units[target.Slot].Status == target.Status, "direct HP and status changes survive loading");
                        if (skill.Program == 89)
                        {
                            BattleUnit caster = battle.Units[action.Slot];
                            Require(target.Hp == Math.Min(before[caster.Slot], target.MaxHp) && caster.Hp == Math.Min(before[target.Slot], caster.MaxHp) && action.Damage == 0, "HP exchange respects each maximum and causes no damage reaction");
                        }
                        else if (skill.Program == 93)
                        {
                            BattleCondition status = id == 300 ? BattleCondition.Blind : BattleCondition.Confuse;
                            Require(target.Hp is > 0 and < 10 && target.Has(status) && target.Has(BattleCondition.LowHp) && target.LastImpact is { DirectHp: true }, $"enemy skill {id} set low HP and the additional ailment");
                        }
                        else
                        {
                            Require(target.Hp == skill.Power && target.LastImpact is { DirectHp: true }, "the level or single-target skill sets the specified HP directly");
                        }
                    }
                    Require(!battle.Figures.Any(figure => figure.Frame >= action.Frame && figure.Kind == BattleFigureKind.Hp), "direct HP assignment is not displayed as numeric damage");
                }
                else
                {
                    Require(progress.ItemCount(skill.Rate) == stock - 1 && battle.BattleMessage == resources.BattleFollowText(31, resources.ItemNames[skill.Rate]), "enemy theft consumes and names the selected item");
                    Require((action.Damage > 0) == (skill.Program == 102), "only the damaging theft also takes HP");
                }
                return;
            }
            battle.Tick();
            progress.Ticks++;
        }
        throw new InvalidOperationException($"Formation {id} did not use its expected skill.");
    }

    internal static void TestTranceStatus(Ff9Resources resources)
    {
        const BattleCondition afflictions = BattleCondition.Silence | BattleCondition.Poison | BattleCondition.Virus;
        BattleUnit trance = Apply(915, 4, afflictions);
        uint remaining = (uint)afflictions & ~resources.Party.Statuses[14].Clear;
        Require(trance.Status == (remaining | (uint)BattleCondition.Trance) && trance.Trance == 255, "scripted trance clears the installed status mask");
        BattleUnit blocked = Apply(915, 4, BattleCondition.Zombie);
        Require(blocked.Trance == 255 && !blocked.Has(BattleCondition.Trance), "Zombie blocks the transformation despite a full gauge");
        BattleUnit zombie = Apply(827, 2, 0);
        Require(zombie.Has(BattleCondition.Zombie) && zombie.Trance == 0, "Zombie drains an untransformed player's gauge");
        BattleUnit protectedActor = Apply(827, 2, BattleCondition.Trance);
        Require(!protectedActor.Has(BattleCondition.Zombie) && protectedActor.Trance == 111, "an active trance prevents Zombie from draining the gauge");

        BattleUnit Apply(int encounter, int ability, BattleCondition initial)
        {
            GameProgress progress = new() { LastBattle = encounter };
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [0, -1, -1, -1];
            PartyMember member = progress.Party.Members[0];
            member.Trance = 111;
            member.Status = (int)initial;
            member.MagicEvasion = 0;
            byte[] globals = new byte[2048];
            globals[16] = 1;
            Ff9Battle battle = new(resources.LoadBattle(encounter), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
            while (battle.Frame < 6)
            {
                battle.Tick();
            }
            progress.Ticks = battle.Frame;
            Ff9Battle.Snapshot saved = battle.Capture(false) with
            {
                Queue = [new Ff9Battle.Command(BattleActionKind.EnemyCommand, 4, 1, ability)]
            };
            battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
            while (battle.Frame < 250 && !battle.Finished && battle.Actions.Count == 0)
            {
                battle.Tick();
            }
            Require(battle.Actions is [{ Slot: 4, TargetMask: 1 }], "the selected status attack reaches its target");
            progress.Ticks = battle.Frame;
            Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
            bool entering = encounter == 915 && initial != BattleCondition.Zombie;
            Require(copy.Capture(false).Queue.Count(action => action.Kind == BattleActionKind.Trance) == (entering ? 1 : 0), "only an accepted transformation schedules a visual change");
            return copy.Units[0];
        }
    }

    internal static void TestImpactStatus(Ff9Resources resources, int encounter)
    {
        int program = encounter switch
        {
            915 => 8,
            933 => 106,
            938 => 105,
            _ => throw new ArgumentOutOfRangeException(nameof(encounter))
        };
        GameProgress progress = new() { LastBattle = encounter };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [2, 3, -1, -1];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 8000;
            member.Mp = member.MaxMp = 300;
            member.Level = 70;
        }
        byte[] globals = new byte[2048];
        globals[16] = 1;
        Ff9Battle initial = new(resources.LoadBattle(encounter), progress, resources.Party, globals, seed: 26, retainEffectGraphics: false);
        while (initial.Frame < 700 && (initial.Frame < 6 || initial.Phase != 4 || initial.SequencePlaying))
        {
            foreach (BattleUnit unit in initial.Units)
            {
                unit.Atb = 0;
            }
            initial.Tick(new FieldInput(initial.Frame % 2 == 0 ? Ff9Session.ConfirmButton : 0));
        }

        int ability = initial.Resources.Scene.Attacks.ToList().FindIndex(attack => attack.Program == program);
        Require(initial.Phase == 4 && ability >= 0, $"encounter {encounter} entered command mode");
        Ff9Battle.Command enemy = new(BattleActionKind.EnemyCommand, 4, 1, ability);
        BattleUnit patient = initial.Units[0];
        if (program == 8)
        {
            patient.Status |= (uint)BattleCondition.Freeze;
            patient.StatusTime[25] = 10000;
        }
        else if (program == 106)
        {
            patient.Status |= (uint)(BattleCondition.Trance | BattleCondition.Blind);
            patient.Trance = 255;
            patient.Hp = 7500;
        }
        progress.Ticks = initial.Frame;
        Ff9Battle.Snapshot saved = initial.Capture(false) with { Queue = [enemy] };
        if (program == 106)
        {
            saved = saved with
            {
                EidolonOwner = 0,
                EidolonAbility = 153,
                EidolonTime = -1,
                Queue = [enemy, new Ff9Battle.Command(BattleActionKind.Spell, 0, 16, 153, 57)]
            };
        }

        Ff9Battle battle = Ff9Battle.Restore(resources, progress, globals, saved, retainEffectGraphics: false);
        while (battle.Frame < 1200 && (battle.CurrentTiming == null || battle.CurrentTiming.Impact > battle.Frame))
        {
            foreach (BattleUnit unit in battle.Units)
            {
                unit.Atb = 0;
            }
            battle.Tick();
        }
        Require(battle.CurrentTiming is { Kind: BattleActionKind.EnemyCommand } timing && timing.Impact == battle.Frame, "the selected command reaches its contact");
        progress.Ticks = battle.Frame;
        progress.Random.State = 54;
        Ff9Battle restored = BattleSnapshotTests.Resume(resources, battle, progress, globals, out GameProgress resumed, out _);
        battle.Tick();
        restored.Tick();
        BattleUnit target = battle.Units[0];
        Require(BattleSnapshotTests.Encode(battle.Capture(false)).SequenceEqual(BattleSnapshotTests.Encode(restored.Capture(false))) &&
            BattleSnapshotTests.Encode(progress).SequenceEqual(BattleSnapshotTests.Encode(resumed)), "a loaded contact produces identical combat and party state");

        switch (program)
        {
            case 8:
                Require(!target.Alive && battle.BattleMessage == resources.BattleFollowText(19), "physical contact shatters a frozen target");
                Require(target.LastImpact is { Damage: 0, HasHitMotion: false } && battle.Figures.Count == 0, "shattering does not display remaining HP as a damage roll");
                break;
            case 106:
                Ff9Battle.Snapshot result = battle.Capture(false);
                Require(target is { Expelled: true, Active: false, Hidden: true } && result is { EidolonOwner: -1, EidolonAbility: 0, EidolonTime: 0, Queue.Length: 0 }, "expulsion cancels the queued Eidolon and its timer");
                Require(progress.Party.Members[2] is { Hp: 7500, Trance: 0, Status: (int)BattleCondition.Blind }, "the expelled character immediately retains current HP and lasting ailments");
                break;
            case 105:
                Require(target.Hp == 1 && target.Has(BattleCondition.Sleep) && target.Trance == 6, "Grand Cross rolls HP, remaining ailments and the reaction in order");
                Require(target.LastImpact is { Damage: 7999, DirectHp: true, HasHitMotion: true } && battle.Figures.Count == 0, "direct HP loss triggers a pose without numeric damage");
                break;
        }
    }

    internal static void TestPeriodicFigures(Ff9Resources resources)
    {
        GameProgress progress = new() { LastBattle = 915 };
        byte[] globals = new byte[2048];
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        foreach (PartyMember member in progress.Party.Members.Take(4))
        {
            member.Hp = 800;
            member.MaxHp = 1600;
            member.Mp = member.MaxMp = 160;
            member.Spirit = member.Slot < 2 ? 5 : 55;
        }
        progress.Party.Members[0].Status = 1 << 1;
        progress.Party.Members[1].Status = 1 << 16;
        progress.Party.Members[2].Status = 1 << 18;
        progress.Party.Members[3].Status = 1 << 6;
        progress.Party.Members[3].EquippedSupport = 1ul << (int)SupportAbility.AutoRegen;
        Ff9Battle battle = new(resources.LoadBattle(915), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
        IBattleEventHost script = battle;
        while (battle.Frame < 60 && battle.Figures.DistinctBy(figure => figure.Slot).Count() < 4)
        {
            foreach (BattleUnit unit in battle.Units)
            {
                script.WriteMember(unit.Slot, 40, 0);
            }
            battle.Tick();
        }

        BattleFigure[] venom = battle.Figures.Where(figure => figure.Slot == 0).ToArray();
        Require(venom is [{ Kind: BattleFigureKind.Hp, Amount: 100 }, { Kind: BattleFigureKind.Mp, Amount: 10 }] && venom[1].Frame == venom[0].Frame + 4, "venom delays the MP figure after the HP figure");
        Require(battle.Units[0].Hp == 700 && battle.Units[0].Mp == 150 && battle.Units[1].Mp == 160, "only venom drains MP");
        Require(battle.Figures.Count == 5 && battle.Figures.All(figure => figure.Periodic), "the status queue is independent of hit reactions");
        foreach (int slot in new[] { 1, 2, 3 })
        {
            BattleFigure figure = battle.Figures.Single(item => item.Slot == slot);
            Require(figure.Amount == (slot == 2 ? -100 : 100) && battle.Units[slot].Hp == 800 - figure.Amount && battle.Units[slot].LastImpact == null, "poison damages, regen heals and undead reverse recovery");
        }

        BattleUnit ally = battle.Units[3];
        int interval = (60 - ally.Spirit) * 4 * resources.Party.Statuses[18].Interval;
        battle.Tick();
        battle.Tick();
        Require(ally.PulseTime[18] > 0 && ally.PulseTime[18] < interval, "Auto-Regen has a partially spent interval");
        script.WriteMember(3, 36, 0);
        script.WriteMember(3, 36, 600);
        Require(ally.PulseTime[18] == interval, "revival starts a new Auto-Regen interval");
        progress.Ticks = battle.Frame;
        Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
        for (int tick = 0; tick < (interval + 9) / 10; tick++)
        {
            copy.Tick();
            Require(copy.Units[3].Hp == 600, "loading a revived unit does not advance its pulse");
        }
        copy.Tick();
        Require(copy.Units[3].Hp == 500, "the first new Auto-Regen pulse still honors Zombie");
    }

    internal static void TestImpactSymbols(Ff9Resources resources)
    {
        BattleResources source = resources.LoadBattle(915);
        Cast(25, 1, 0, BattleImpactSymbol.Guard, BattleFigureKind.Guard);
        Cast(25, 0, 0, BattleImpactSymbol.None, BattleFigureKind.Hp);
        Cast(143, 0, 100, BattleImpactSymbol.Miss, BattleFigureKind.Miss);
        Cast(143, 0, 0, BattleImpactSymbol.Death, BattleFigureKind.Death);

        void Cast(int spell, int immunity, int evasion, BattleImpactSymbol symbol, BattleFigureKind kind)
        {
            GameProgress progress = new();
            PartyState.Initialize(resources.Party, progress);
            int slot = spell == 143 ? 3 : 1;
            progress.Party.Slots = [slot, -1, -1, -1];
            PartyMember caster = progress.Party.Members[slot];
            caster.Level = caster.Magic = 99;
            caster.Mp = caster.MaxMp = 400;
            caster.Abilities = [spell];
            Ff9Battle battle = new(source, progress, resources.Party, new byte[2048], seed: 1, retainEffectGraphics: false);
            IBattleEventHost script = battle;
            script.WriteMember(0, 40, ushort.MaxValue);
            while (battle.Frame < 40 && battle.ReadySlot == null)
            {
                Advance();
            }
            Press(Ff9Session.MenuButton);
            for (int step = 0; step < battle.Choices.Count && battle.SelectedAbility != spell; step++)
            {
                Press(0x40);
            }
            Require(battle.SelectedAbility == spell, "the caster can choose the command");
            Press(Ff9Session.ConfirmButton);
            BattleUnit target = battle.Units.Single(unit => unit.Slot == battle.SelectedTarget);
            script.WriteMember(target.Slot, 36, 1);
            script.WriteMember(target.Slot, 48, immunity);
            script.WriteMember(target.Slot, 77, evasion);
            Press(Ff9Session.ConfirmButton);
            while (battle.Frame < 500 && battle.Actions.Count == 0)
            {
                Advance();
            }

            BattleAction action = battle.Actions.Single();
            Require(target.LastImpact?.Symbols == symbol && action.Miss == (kind == BattleFigureKind.Miss), "guard and miss have distinct outcomes");
            Require(target.Alive == (kind is BattleFigureKind.Guard or BattleFigureKind.Miss), "only lethal damage or the Death status defeats this target");
            BattleFigure figure = battle.Figures.Single();
            Require(figure.Slot == target.Slot && figure.Kind == kind && figure.Amount == action.Damage, "the queued figure follows the calculation");

            void Press(int buttons)
            {
                Advance(buttons);
                Advance();
            }

            void Advance(int buttons = 0)
            {
                foreach (BattleUnit unit in battle.Units.Skip(1))
                {
                    script.WriteMember(unit.Slot, 40, 0);
                }
                battle.Tick(new FieldInput(buttons));
            }
        }
    }

    internal static void TestRestrictions(Ff9Resources resources)
    {
        Ff9Battle noMagic = ForcedTurn(resources, 457, mage: true);
        Require(noMagic.Choices.Count > 0 && noMagic.Choices.All(choice => choice.Ability != 25) && noMagic.Choices.Any(choice => choice.Ability == 188), "the anti-magic area blocks Fire but still allows Focus");
        Ff9Battle distant = ForcedTurn(resources, 211, mage: false);
        Require(distant.BattleMessage == resources.BattleFollowText(23) && distant.CurrentTiming == null && distant.ReadySlot == null, "an unreachable target rejects the close attack and releases the turn");
    }

    internal static void TestMagicTransfer(Ff9Resources resources, int ability)
    {
        foreach (int encounter in new[] { 246, 915 })
        {
            GameProgress progress = new() { LastBattle = encounter };
            PartyState.Initialize(resources.Party, progress);
            progress.Party.Slots = [1, -1, -1, -1];
            PartyMember caster = progress.Party.Members[1];
            caster.Hp = 1000;
            caster.MaxHp = 2000;
            caster.Mp = 100;
            caster.MaxMp = 400;
            caster.Magic = 25;
            caster.Abilities = [ability];

            byte[] globals = new byte[2048];
            Ff9Battle battle = new(resources.LoadBattle(encounter), progress, resources.Party, globals, seed: 1, retainEffectGraphics: false);
            IBattleEventHost script = battle;
            script.WriteMember(0, 40, ushort.MaxValue);
            script.WriteMember(4, 36, 50);
            script.WriteMember(4, 38, 5);
            while (battle.ReadySlot == null && battle.Frame < 100)
            {
                script.WriteMember(4, 40, 0);
                battle.Tick();
            }
            Press(Ff9Session.MenuButton);
            for (int i = 0; i < battle.Choices.Count && battle.SelectedAbility != ability; i++)
            {
                Press(0x40);
            }
            Require(battle.SelectedAbility == ability, "the caster learned the transfer spell");
            Press(Ff9Session.ConfirmButton);
            Press(Ff9Session.ConfirmButton);
            BattleCommandTiming timing = BattleTestInput.WaitForCommand(battle, "The selected spell did not start.");
            while (battle.Frame < timing.Impact)
            {
                script.WriteMember(4, 40, 0);
                battle.Tick();
            }
            progress.Ticks = battle.Frame;
            Ff9Battle copy = BattleSnapshotTests.Resume(resources, battle, progress, globals, out _, out _);
            battle.Tick();
            copy.Tick();

            BattleUnit actor = battle.Units[0];
            BattleUnit target = battle.Units[1];
            Require(actor.LastImpact?.Frame == timing.Impact && target.LastImpact?.Frame == timing.Impact, "the two changes occur on contact");
            Require(copy.Figures.SequenceEqual(battle.Figures) && copy.Units[0].LastImpact == actor.LastImpact && copy.Units[1].LastImpact == target.LastImpact, "transfer amounts through loading");
            bool undead = encounter == 915;
            if (ability == 39)
            {
                int mana = undead ? -33 : 5;
                Require(actor.Mp == 98 + mana && target.Mp == 5 - mana && actor.LastImpact?.MpDamage == -mana && target.LastImpact?.MpDamage == mana, "Osmose is capped at available MP after paying for the spell");
            }
            else
            {
                int amount = undead ? -594 : 572;
                Require(actor.Hp == 1000 + amount && target.Hp == Math.Max(0, 50 - amount) && actor.LastImpact?.Damage == -amount && target.LastImpact?.Damage == amount, "Drain applies the full amount independently to each HP pool");
            }
            BattleFigureKind kind = ability == 39 ? BattleFigureKind.Mp : BattleFigureKind.Hp;
            Require(battle.Figures.Count == 2 && battle.Figures.All(figure => figure.Kind == kind) && battle.Figures.Sum(figure => figure.Amount) == 0, "matching figures on the caster and target");

            void Press(int button)
            {
                battle.Tick(new FieldInput(button));
                battle.Tick();
            }
        }
    }

    internal static void TestDrain(Ff9Resources resources, int encounter)
    {
        Ff9Battle battle = ForcedTurn(resources, encounter, mage: false);
        int amount = encounter == 246 ? 676 : -240;
        Require(battle.Actions is [{ Program: 6, Miss: false }] && battle.Actions[0].Damage == amount, "weapon power reverses before defense and undead reverse drain");
        Require(battle.Units[0].Hp == 3000 + amount && battle.Units[0].LastImpact?.Damage == -amount, "the caster receives the opposite HP change");
        Require(battle.Units[1].LastImpact?.Damage == amount, "the target and caster show separate HP figures");
    }

    private static Ff9Battle ForcedTurn(Ff9Resources resources, int encounter, bool mage)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        int slot = mage ? 1 : 3;
        progress.Party.Slots = [slot, -1, -1, -1];
        PartyMember leader = progress.Party.Members[slot];
        if (mage)
        {
            leader.Abilities = [25];
        }
        else
        {
            leader.Equipment[0] = 19;
        }
        leader.Hp = 3000;
        leader.MaxHp = 9000;
        leader.Mp = 100;
        Ff9Battle battle = new(resources.LoadBattle(encounter), progress, resources.Party, new byte[2048], 1);
        IBattleEventHost script = battle;
        script.WriteMember(0, 40, battle.Units[0].MaxAtb);
        for (int tick = 0; tick < 250 && !battle.Finished && battle.Actions.Count == 0 && battle.Choices.Count == 0 && battle.BattleMessage == null; tick++)
        {
            foreach (BattleUnit enemy in battle.Units.Where(unit => !unit.IsPlayer))
            {
                script.WriteMember(enemy.Slot, 40, 0);
            }
            int buttons = battle.ReadySlot == 0 ? mage ? Ff9Session.MenuButton : Ff9Session.ConfirmButton : 0;
            battle.Tick(new FieldInput(buttons));
        }
        return battle;
    }

    internal static void TestSoloRecovery(Ff9Resources resources)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        progress.Inventory.Clear();
        progress.AddItem(239, 1);
        PartyMember leader = progress.Party.Members[0];
        leader.Hp = 200;
        leader.MaxHp = 864;
        leader.Mp = 0;
        Ff9Battle battle = new(resources.LoadBattle(132), progress, resources.Party, new byte[2048], 1);
        IBattleEventHost script = battle;
        script.WriteMember(0, 40, battle.Units[0].MaxAtb);
        for (int i = 0; i < 200 && battle.Actions.Count == 0; i++)
        {
            script.WriteMember(4, 40, 0);
            battle.Tick(battle.AutoPlayInput());
        }
        Require(battle.Actions is [{ Kind: BattleActionKind.Item, Ability: 239, Slot: 0, TargetMask: 1 }], "the lone survivor can spend an elixir after exhausting potions");
        Require(battle.Units[0].Hp == leader.MaxHp && battle.Units[0].Mp == leader.MaxMp && progress.ItemCount(239) == 0, "the emergency action restores both resources once");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
