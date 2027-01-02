using System.Text.Json;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

internal static class BattleStealTests
{
    internal static void TestSteal(Ff9Resources resources, int effect)
    {
        (int slot, int impact, int end) = effect switch
        {
            200 => (0, 10, 27),
            273 => (0, 17, 29),
            19 => (5, 8, 23),
            119 => (6, 6, 26),
            20 => (7, 10, 27),
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        GameProgress progress = Party(resources, slot);
        PartyMember thief = progress.Party.Members[slot];
        if (effect == 273)
        {
            thief.Equipment[0] = 10;
            thief.SerialId = 1;
        }
        Ff9Battle battle = Begin(resources, progress, 1);
        int stock = progress.ItemCount(236);
        BattleCommandTiming timing = Choose(battle, 177);
        Require(timing is { Kind: BattleActionKind.Steal, TargetMask: 16 } && timing.Impact == timing.Start + impact && timing.End == timing.Start + end, "the thief's equipped weapon and model select the original timing");
        Require(((IEventHost)battle).ReadSystem(28) == 0 && ((IEventHost)battle).ReadSystem(29) == 0, "selection alone does not publish an enemy reaction");
        AdvanceTo(battle, timing.Impact);
        Require(progress.StealCount == 0 && progress.ItemCount(236) == stock, "no transfer before impact");
        progress.Random.State = 1;
        battle.Tick();
        Require(((IEventHost)battle).ReadSystem(28) == 2 && ((IEventHost)battle).ReadSystem(29) == 177, "enemy AI sees the theft command at contact");
        Require(battle.Actions.Single() is { Program: 58, Miss: false, Damage: 0 } && battle.Units[1].LastImpact == null, "steal without Mug does not produce damage figures");
        Require(progress.StealCount == 1 && progress.ItemCount(236) == stock + 1 && battle.BattleMessage == resources.BattleFollowText(12, resources.ItemNames[236]), "success grants one item and shows the localized message");
        Require(battle.Units[1].StealItems[0] == 255 && battle.Units[2].StealItems[0] == 236 && battle.Units[1].Monster!.StealItems[0] == 236, "only this instance of the monster loses its item");
        AdvanceTo(battle, timing.End + 1);
        Require(battle.CurrentTiming == null && progress.StealCount == 1, "the animation completes without a second payout");

        if (effect != 200)
        {
            return;
        }

        Ready(battle);
        timing = Choose(battle, 177);
        AdvanceTo(battle, timing.Impact);
        ulong random = progress.Random.State;
        battle.Tick();
        Require(battle.BattleMessage == resources.BattleFollowText(11) && progress.Random.State == random && progress.StealCount == 1, "empty targets skip the entire random check");
        TestSupport(resources);
    }

    private static void TestSupport(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0);
        PartyMember thief = progress.Party.Members[0];
        thief.EquippedSupport = 1UL << (int)SupportAbility.MasterThief;
        Ff9Battle failed = Begin(resources, progress, 1);
        AdvanceTo(failed, Choose(failed, 177).Impact);
        progress.Random.State = 6;
        failed.Tick();
        Require(failed.Actions.Single().Miss && failed.BattleMessage == resources.BattleFollowText(10) && progress.StealCount == 0, "accuracy can still fail with Master Thief");

        thief.EquippedSupport |= 1UL << (int)SupportAbility.Bandit;
        Ff9Battle bandit = Begin(resources, progress, 1);
        AdvanceTo(bandit, Choose(bandit, 177).Impact);
        progress.Random.State = 6;
        bandit.Tick();
        Require(progress.Random.State == 6 && progress.StealCount == 1, "Bandit skips accuracy and Master Thief skips absent rare tiers");

        thief.EquippedSupport |= 1UL << (int)SupportAbility.Mug | 1UL << (int)SupportAbility.StealGil;
        Ff9Battle mug = Begin(resources, progress, 4);
        int gil = progress.Gil;
        int stock = progress.ItemCount(249);
        int hp = mug.Units[1].Hp;
        AdvanceTo(mug, Choose(mug, 181).Impact);
        progress.Random.State = 49;
        mug.Tick();
        Require(mug.Actions.Single() is { Damage: 3, Ability: 181 } && mug.Units[1].Hp == hp - 3 && progress.Gil == gil + 2, "Mug rolls damage before Steal Gil");
        Require(mug.Units[1].StealItems[3] == 255 && progress.ItemCount(249) == stock + 1 && progress.StealCount == 2, "Master Thief can obtain the rarest tier");
    }

    internal static void TestThievery(Ff9Resources resources)
    {
        GameProgress progress = Party(resources, 0);
        progress.StealCount = 5;
        progress.Party.Members[0].Abilities = [108];
        GameProgress restored = JsonSerializer.Deserialize<GameProgress>(JsonSerializer.Serialize(progress))!;
        Ff9Battle battle = Begin(resources, restored, 1);
        int mp = battle.Units[0].Mp;
        AdvanceTo(battle, Choose(battle, 108).Impact);
        battle.Tick();
        Require(battle.Actions.Single() is { Program: 67, Damage: 57 } && battle.Units[0].Mp == mp - 8, "Thievery uses the restored number of steals and the caster's dexterity");
    }

    internal static void TestSkill(Ff9Resources resources, int effect)
    {
        (int ability, int slot) = effect switch
        {
            131 => (7, 2),
            250 => (102, 0),
            229 => (104, 0),
            312 => (107, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(effect))
        };
        GameProgress progress = Party(resources, slot);
        PartyMember caster = progress.Party.Members[slot];
        caster.Abilities = [ability];
        caster.Hp = caster.MaxHp = 127;
        if (ability == 104)
        {
            caster.Equipment[0] = 10;
            caster.SerialId = 1;
        }
        Ff9Battle battle = Begin(resources, progress, 3);
        BattleCommandTiming timing = Choose(battle, ability);
        AdvanceTo(battle, timing.Impact);
        progress.Random.State = 49;
        battle.Tick();
        BattleAction action = battle.Actions.Single();
        Require(action.Frame == timing.Impact && !action.Miss, "the selected skill resolves on its scheduled frame");
        if (ability == 104)
        {
            Require((battle.Units[1].Status & (1u << 16)) != 0 && action.Damage == 0, "Soul Blade applies the equipped weapon's poison");
            return;
        }
        if (ability == 107)
        {
            Require(action.Damage == 7 && progress.Random.State != 49, "Lucky Seven rolls when the current HP ends in seven");
            caster.Hp = 126;
            Ff9Battle unlucky = Begin(resources, progress, 3);
            AdvanceTo(unlucky, Choose(unlucky, ability).Impact);
            progress.Random.State = 49;
            unlucky.Tick();
            Require(unlucky.Actions.Single().Damage == 1 && progress.Random.State == 49, "a nonmatching HP value deals one without a random draw");
            return;
        }
        BattleUnit target = battle.Units[1];
        IReadOnlyList<string> text = resources.BattleLibra;
        string[] expected = ability == 102
            ? [resources.BattleDetect(249), resources.BattleDetect(237), resources.BattleDetect(240), resources.BattleDetect(236)]
            : [$"{battle.Resources.Messages[1]}{text[10]}{target.Level}", $"{text[11]}68{text[13]}68{text[12]}170{text[13]}170", text[1], resources.BattleWeakness(0)];
        foreach (string page in expected)
        {
            Require(battle.ScannedSlot == 4 && battle.BattleMessage == page, $"the live inspection expected {page}, got {battle.BattleMessage} on slot {battle.ScannedSlot}");
            for (int tick = 0; tick < resources.BattleMessageTicks; tick++)
            {
                foreach (BattleUnit unit in battle.Units)
                {
                    ((IBattleEventHost)battle).WriteMember(unit.Slot, 40, 0);
                }
                battle.Tick();
            }
        }
        Require(battle.ScannedSlot == null && battle.BattleMessage == null && progress.StealCount == 0, "the final inspection page expires without transferring items");
    }

    private static GameProgress Party(Ff9Resources resources, int slot)
    {
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [slot, -1, -1, -1];
        PartyMember caster = progress.Party.Members[slot];
        caster.Level = 15;
        caster.Spirit = 19;
        caster.Mp = caster.MaxMp = 40;
        return progress;
    }

    private static Ff9Battle Begin(Ff9Resources resources, GameProgress progress, int pattern)
    {
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], 1, pattern);
        Ready(battle);
        return battle;
    }

    private static void Ready(Ff9Battle battle)
    {
        foreach (BattleUnit unit in battle.Units)
        {
            ((IBattleEventHost)battle).WriteMember(unit.Slot, 40, unit.IsPlayer ? 65535 : 0);
        }
        for (int tick = 0; tick < 20 && battle.ReadySlot == null; tick++)
        {
            battle.Tick();
        }
        Require(battle.ReadySlot == 0, "an actor is ready for manual input");
    }

    private static BattleCommandTiming Choose(Ff9Battle battle, int ability)
    {
        Press(Ff9Session.MenuButton);
        for (int i = 0; i < battle.Choices.Count && battle.SelectedAbility != ability; i++)
        {
            Press(0x40);
        }
        Require(battle.SelectedAbility == ability, "the installed command is available in the manual list");
        Press(Ff9Session.ConfirmButton);
        Require(battle.ChoosingTarget && battle.SelectedMask == 16 && !battle.CanGroup, "a single enemy is selected");
        Press(Ff9Session.ConfirmButton);
        return BattleTestInput.WaitForCommand(battle, "The selected command did not start.");

        void Press(int buttons)
        {
            battle.Tick(new FieldInput(buttons));
            battle.Tick();
        }
    }

    private static void AdvanceTo(Ff9Battle battle, int frame)
    {
        while (battle.Frame < frame && !battle.Finished)
        {
            battle.Tick();
        }
        Require(battle.Frame == frame, "the active command reached the expected frame");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
