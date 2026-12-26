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
        for (int i = 0; i < 14; i++)
        {
            battle.Tick();
        }
        Require(script.ReadSystem(8) == 7 && battle.Dialog?.WaitTicks == 2, "text speed controls the signal time");
        battle.Tick();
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

    internal static void TestRestrictions(Ff9Resources resources)
    {
        Ff9Battle noMagic = ForcedTurn(resources, 457, mage: true);
        Require(noMagic.Choices.Count > 0 && noMagic.Choices.All(choice => choice.Ability != 25) && noMagic.Choices.Any(choice => choice.Ability == 188), "the anti-magic area blocks Fire but still allows Focus");
        Ff9Battle distant = ForcedTurn(resources, 211, mage: false);
        Require(distant.BattleMessage == resources.BattleFollowText(23) && distant.CurrentTiming == null && distant.ReadySlot == null, "an unreachable target rejects the close attack and releases the turn");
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
