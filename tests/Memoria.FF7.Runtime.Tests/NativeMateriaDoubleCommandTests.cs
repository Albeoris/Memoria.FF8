using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeMateriaDoubleCommandTests
{
    public static void Run(Ff7Installation installation, IReadOnlyList<KernelSection> kernel)
    {
        using Ff7Session basis = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = basis.Capture();
        Ff7CharacterState[] members = initial.Progress.Characters.ToArray();
        byte[] record = members[0].NativeRecord.ToArray();
        record[28] = 3;
        record[29] = 12;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        Equip(0, 49);
        Equip(1, 23);
        Equip(2, 50);
        Equip(3, 23);
        Equip(8, 19);
        Equip(9, 20);
        Equip(10, 21);
        Equip(11, 48);
        Equip(12, 49);
        Equip(13, 35);
        Equip(14, 74);
        Equip(15, 75);
        members[0] = members[0] with { NativeRecord = record };
        Ff7Progress progress = initial.Progress with { Party = [0, 255, 255], Characters = members, Inventory = [new(0, 2), new(1, 1)], FullCombatEnabled = true };
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 300);
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        Ff7BattleSession Start(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, installation: installation);
        Ff7BattleSnapshot ready = Ready(Start().Capture());
        Ff7BattleSession items = Start(ready);
        Check(items.CanUseDoubleCommand(0, Ff7BattleCommand.Item) && !items.CanUseDoubleCommand(0, Ff7BattleCommand.Attack) && !items.CanUseDoubleCommand(1, Ff7BattleCommand.Item), "W-Item must belong to the equipped resident and its category only.");
        Ff7BattleSelection potion = new(0, 1);
        Ff7BattleSelection hiPotion = new(1, 1);
        Ff7Progress lastPotion = progress with { Inventory = [new(0, 1)] };
        Ff7BattleSession lastEntry = new(formation, lastPotion, kernel, modifiers, 1, installation: installation);
        Ff7BattleSession last = new(formation, lastPotion, kernel, modifiers, 1, snapshot: Ready(lastEntry.Capture()), installation: installation);
        Check(last.MenuCommandId(0, Ff7BattleCommand.Item) == 0x17 && last.SecondCommandOptions(0, Ff7BattleCommand.Item, potion).Count == 0, "One potion cannot supply the two required W-Item selections.");
        Check(!last.SubmitDoubleCommand(0, Ff7BattleCommand.Item, potion, potion) && !last.Submit(0, Ff7BattleCommand.Item, 0, 1) && last.ReadyPlayer == 0 && last.Capture().Inventory.Single().Quantity == 1, "A lone potion must remain unspent when the second W-Item choice cannot be made.");
        Ff7BattleSnapshot frog = Ready(Start().Capture());
        frog.Actors[0] = frog.Actors[0] with { Actor = frog.Actors[0].Actor with { Statuses = Ff7NativeBattleStatuses.Frog } };
        Ff7BattleSession transformed = Start(frog);
        Check(transformed.CanUseDoubleCommand(0, Ff7BattleCommand.Item) && transformed.SubmitDoubleCommand(0, Ff7BattleCommand.Item, potion, potion), "Frog must preserve W-Item just as it preserves ordinary Item.");
        Finish(transformed);
        Check(!transformed.Capture().Inventory.Any(item => item.ItemId == 0 && item.Quantity > 0), "Both W-Item selections must use the ordinary Item execution rule under Frog.");
        Check(items.SecondCommandOptions(0, Ff7BattleCommand.Item, potion).Single(option => option.Argument == 0).Cost == 1, "The second item menu must reserve just one potion.");
        Check(items.SecondCommandOptions(0, Ff7BattleCommand.Item, hiPotion).All(option => option.Argument != 1), "The second menu must hide the last reserved item.");
        Check(!items.SubmitDoubleCommand(0, Ff7BattleCommand.Item, hiPotion, hiPotion) && !items.SubmitDoubleCommand(0, Ff7BattleCommand.Item, potion, new(0, 0)), "An invalid target or empty item stack must reject the entire selection.");
        Check(items.ReadyPlayer == 0 && items.Capture().Queue.Ready.All(entry => entry is null) && items.Commands(0).Single(option => option is { Command: Ff7BattleCommand.Item, Argument: 1 }).Cost == 1, "Cancelled and rejected choices must not change inventory, readiness or the queue.");
        Check(items.SubmitDoubleCommand(0, Ff7BattleCommand.Item, potion, hiPotion), "Two distinct item choices must share one turn.");
        Finish(items);
        Ff7BattleSnapshot spent = items.Capture();
        Check(spent.Inventory.Single(item => item.ItemId == 0).Quantity == 1 && !spent.Inventory.Any(item => item.ItemId == 1 && item.Quantity > 0) && spent.MimeHistory is [{ Argument: 0 }, { Argument: 1 }], "W-Item must spend each selection once and preserve both for Mime.");
        spent.Actors[0] = spent.Actors[0] with { AwaitingTurn = true, Gauge = ushort.MaxValue };
        Ff7BattleSession mime = Start(spent);
        Check(mime.Submit(0, Ff7BattleCommand.Mime, 0, 1), "The resident must be able to mime the completed pair.");
        Finish(mime);
        Check(mime.Capture().Inventory.SequenceEqual(spent.Inventory), "Miming the item pair must consume no stock.");

        Ff7BattleSession spells = Start(ready);
        ushort enemies = (ushort)(spells.Commands(0).Single(option => option is { Command: Ff7BattleCommand.Magic, Argument: 27 }).ValidTargets & 0x3F0);
        Ff7BattleSelection fire = new(27, enemies, true);
        Ff7BattleSelection ice = new(30, enemies, true);
        Check(!spells.Submit(0, Ff7BattleCommand.Magic, 27, enemies, true) && !spells.SubmitMagicSequence(0, 27, [enemies], [true]), "Neither ordinary magic nor the guest multicast entry point may bypass W-Magic.");
        Check(spells.SubmitDoubleCommand(0, Ff7BattleCommand.Magic, fire, fire), "W-Magic must allow both group selections with one Quadra charge and one All use.");
        Ff7BattleSnapshot staged = spells.Capture();
        Check(staged.Queue.Ready.OfType<Ff7BattleQueuedCommand>().Count() == 2 && staged.Actors[0].Actor.MagicPoints == 999, "W-Magic must stage both commands before any MP expense.");
        spells = Start(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(staged))!);
        for (int tick = 0; tick < 240 && spells.Actors[0].Actor.MagicPoints == 999; tick++)
        {
            spells.Advance(waitForCommand: true);
        }
        Check(spells.Actors[0].Actor.MagicPoints == 995 && spells.Actors[0].QuadraMagicUses?[27] == 0 && spells.Actors[0].AllUses?[27] == 1, "The first Quadra cast must spend MP and its own charge, preserving All.");
        spells = Start(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(spells.Capture()))!);
        Finish(spells);
        Check(spells.Actors[0].Actor.MagicPoints == 991 && spells.Actors[0].AllUses?[27] == 0 && spells.Capture().MimeHistory is [{ Argument: 27 }, { Argument: 27 }], "After restoration the second selection must spend one All charge and one more MP cost.");

        Ff7BattleSession repeated = Start(ready);
        Check(repeated.SubmitDoubleCommand(0, Ff7BattleCommand.Magic, ice, ice), "The second group spell must be selectable before dispatch spends the last All use.");
        Finish(repeated);
        Check(repeated.Actors[0].Actor.MagicPoints == 991 && repeated.Capture().MimeHistory is [{ GroupTarget: true }, { GroupTarget: false }], "The second spell must fall back to a single target when All is exhausted.");

        Ff7BattleSession singleton = Start(ready);
        Check(singleton.SubmitDoubleCommand(0, Ff7BattleCommand.Magic, new(30, 1, true), ice), "W-Magic must accept the whole party when it consists of one resident.");
        Finish(singleton);
        Check(singleton.Actors[0].Actor.MagicPoints == 991 && singleton.Actors[0].AllUses?[30] == 0 && singleton.Capture().MimeHistory is [{ GroupTarget: false, TargetMask: 1 }, { GroupTarget: true, TargetMask: 0x30 }], "A singleton selection must preserve All for the second spell against both enemies.");

        Ff7BattleSnapshot limited = Ready(Start().Capture());
        limited.Actors[0] = limited.Actors[0] with { Actor = limited.Actors[0].Actor with { MagicPoints = 4 } };
        Ff7BattleSession oneCast = Start(limited);
        Check(oneCast.SubmitDoubleCommand(0, Ff7BattleCommand.Magic, new(30, 1), fire), "The second spell must use current MP for menu admission, with an independent argument and side.");
        Finish(oneCast);
        Check(oneCast.Actors[0].Actor.MagicPoints == 0 && oneCast.Actors[0].QuadraMagicUses?[27] == 0 && oneCast.Actors[0].AllUses?[27] == 1, "A failed second spell must consume its Quadra charge before MP admission and preserve All.");

        Ff7BattleSession lastAll = Start(limited);
        Check(lastAll.SubmitDoubleCommand(0, Ff7BattleCommand.Magic, new(30, 1), ice), "Both Ice selections must be available before the first payment.");
        Finish(lastAll);
        Check(lastAll.Actors[0].Actor.MagicPoints == 0 && lastAll.Actors[0].AllUses?[30] == 0, "A failed second group spell must consume its All charge.");

        using Ff7Session host = Ff7Session.Restore(installation, initial with { Progress = progress });
        host.Host.StartEncounter(new FieldHostRequest(1L << 40, host.Host.Process.Actors[0].Entity, 7, 0, new FieldBattleCommand(300)), 0);
        Ff7SessionSave entry = host.Capture();
        using Ff7Session run = Ff7Session.Restore(installation, entry with { Battle = Ready(entry.Battle!) });
        Ff7BattleSession summon = run.Battle!;
        Ff7BattleSelection choco = new(0x38, enemies);
        Ff7BattleSelection shiva = new(0x39, enemies);
        Check(!summon.Submit(0, Ff7BattleCommand.Summon, choco.Argument, choco.Targets), "The ordinary summon entry point must not bypass W-Summon.");
        Check(summon.SecondCommandOptions(0, Ff7BattleCommand.Summon, choco).Any(option => option is { Argument: 0x38, RemainingUses: 1 }) && summon.SubmitDoubleCommand(0, Ff7BattleCommand.Summon, choco, shiva), "W-Summon must defer stock spending and admit a distinct second summon.");
        Finish(summon);
        Check(summon.Actors[0].Actor.MagicPoints == 953 && summon.Actors[0].SummonUses?[0x38] == 0 && summon.Actors[0].SummonUses?[0x39] == 0, "W-Summon must spend both costs and each summon stock exactly once.");

        Ff7BattleSnapshot lowMp = Ready(entry.Battle!);
        lowMp.Actors[0] = lowMp.Actors[0] with { Actor = lowMp.Actors[0].Actor with { MagicPoints = 32 } };
        using Ff7Session poor = Ff7Session.Restore(installation, entry with { Battle = lowMp });
        Ff7BattleSession rejected = poor.Battle!;
        Check(rejected.SubmitDoubleCommand(0, Ff7BattleCommand.Summon, choco, shiva), "The two summons are each affordable before the first executes.");
        Finish(rejected);
        Check(rejected.Actors[0].Actor.MagicPoints == 18 && rejected.Actors[0].SummonUses?[0x38] == 0 && rejected.Actors[0].SummonUses?[0x39] == 0, "A rejected second summon must consume its own summon stock without debiting MP.");

        void Equip(int slot, byte id)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64 + slot * 4), id);
        }
    }

    private static Ff7BattleSnapshot Ready(Ff7BattleSnapshot snapshot)
    {
        Ff7BattleActorState caster = snapshot.Actors[0];
        snapshot.Actors[0] = caster with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = caster.Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
        for (int index = 1; index < snapshot.Actors.Length; index++)
        {
            Ff7BattleActorState target = snapshot.Actors[index];
            snapshot.Actors[index] = target with { Actor = target.Actor with { HitPoints = 9999, MaxHitPoints = 9999 } };
        }
        return snapshot with { Intro = null };
    }

    private static void Finish(Ff7BattleSession battle)
    {
        for (int tick = 0; tick < 5600 && battle.Actors[0].Gauge == ushort.MaxValue; tick++)
        {
            battle.Advance(waitForCommand: true);
        }
        Check(battle.Actors[0].Gauge < ushort.MaxValue, "The pair must release its owner's gauge after the final action.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
