using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeEnemyRowAiTests
{
    public static void RunContracts()
    {
        Ff7BattleAiActor dead = new(4, 1, 0x209F, 0, 0, 0, 123, PreviousStatuses: 0);
        Ff7BattleAiActor inactive = Ff7BattleAiCallbacks.CompleteStatusChanges(dead);
        Check(inactive is { PreviousStatuses: 1, Conditions: 0x2087 }, "Enemy death must retain the death counter latch while releasing its active and targetable bits.");
        Ff7BattleAiActor revived = Ff7BattleAiCallbacks.CompleteStatusChanges(inactive with { Statuses = 0 });
        Check(revived is { HitPoints: 123, Conditions: 0x9F, PreviousStatuses: 0 }, "A scripted revival must restore active membership, supply missing HP and release the death latch.");
        Check(Ff7BattleAiCallbacks.SelectCounter(revived, 0, 0, 0, 0x10, 0, 0, 0).Callbacks is [3], "A revived enemy must be able to run its next death counter.");
        Ff7BattleAiActor party = Ff7BattleAiCallbacks.CompleteStatusChanges(inactive with { Slot = 0, Conditions = 0x2008, Statuses = 0, HitPoints = 15 });
        Check(party is { HitPoints: 15, Conditions: 8 }, "A revived resident must preserve explicit HP and manual control.");
        Ff7BattleAiActor scripted = Ff7BattleAiCallbacks.CompleteStatusChanges(dead with { PreviousStatuses = 1, Statuses = 9 });
        Check(scripted.Conditions == dead.Conditions, "An unrelated status update must preserve a scripted KO actor's membership.");
        CheckRowSelectors([new(0, 0, 8, 0, 0, 10, 10), inactive, new(5, 0, 8, 0, 0, 10, 10), new(6, 0, 0x48, 0, 0, 10, 10), new(7, 0, 0x848, 0, 0, 10, 10)]);
    }

    private static void CheckRowSelectors(Ff7BattleAiActor[] actors)
    {
        Ff7BattleAiMasks masks = Ff7BattleAiCallbacks.ProjectMasks(actors, 0);
        Ff7BattleAiContext context = new(5, actors, masks.Targetable, masks.KnockedOut);
        byte[] selectors =
        [
            0x12, 0, 0, 0x02, 0x80, 0x20, 0x00, 0x26, 0x40, 0x80, 0x60, 1, 0x40, 0x90,
            0x12, 0x10, 0, 0x02, 0x80, 0x20, 0x00, 0x2B, 0x40, 0x80, 0x60, 1, 0x40, 0x90,
            0x73
        ];
        Ff7BattleAiResult result = Ff7BattleAi.Run(selectors, context, [], new(1, [], [], [], null), new(new byte[3988], new(new byte[8])));
        Check(BinaryPrimitives.ReadUInt16LittleEndian(result.LocalMemory) == 0xC0 && BinaryPrimitives.ReadUInt16LittleEndian(result.LocalMemory.AsSpan(2)) == 0x80, "AI ally comparisons must distinguish the back row from short-range cover in sparse actor slots.");
    }

    public static void Run(IReadOnlyList<SceneFormation> scenes, Ff7Progress progress, IReadOnlyList<KernelSection> kernel, IReadOnlyList<short> materia)
    {
        SceneFormation formation = scenes.Single(scene => scene.FormationId == 336);
        Ff7BattleSession Read(Ff7Progress party, Ff7BattleSnapshot? snapshot = null) => new(formation, party, kernel, materia, 1, snapshot: snapshot);
        Ff7BattleSnapshot entry = Read(progress).Capture();
        Check(entry.Actors.Where(member => member.Actor.Slot >= 6).All(member => (member.Actor.Conditions & 0x840) == 0x840), "Both rear enemies start behind a matching front column.");
        Ff7BattleSnapshot Ready(Ff7BattleSnapshot snapshot) => snapshot with
        {
            Tick = 1,
            Actors = snapshot.Actors.Select(member => member.Actor.Slot == 0 ? member with { Gauge = ushort.MaxValue, AwaitingTurn = true } : member with { Gauge = 0 }).ToArray()
        };
        Ff7BattleSnapshot ready = Ready(entry);
        Ff7BattleSession shortRange = Read(progress, ready);
        CheckTargets(shortRange, 0x30);
        Check(!shortRange.Submit(0, Ff7BattleCommand.Attack, 0, 0x40), "A covered target must reject a short-range Attack.");
        Ff7BattleCommandOption spell = shortRange.Commands(0).First(option => option.Command == Ff7BattleCommand.Magic && (option.ValidTargets & 0xC0) == 0xC0);
        Check(shortRange.Submit(0, spell.Command, spell.Argument, 0x40) && Dispatch(shortRange) == 0x40, "An offensive spell must reach the protected rear row.");

        Ff7Progress gunner = progress with { Party = [1, 255, 255] };
        Ff7BattleSession gun = Read(gunner, Ready(Read(gunner).Capture()));
        CheckTargets(gun, 0xF0);
        Check(gun.Submit(0, Ff7BattleCommand.Attack, 0, 0x40) && Dispatch(gun) == 0x40, "A long-range weapon must preserve a covered rear target.");

        Ff7CharacterState cloud = progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0x0B);
        Ff7Progress rangedParty = progress with { Characters = progress.Characters.Select(character => character.Id == 0 ? character with { NativeRecord = record } : character).ToArray() };
        Ff7BattleSession ranged = Read(rangedParty, ready);
        CheckTargets(ranged, 0xF0);
        Check(ranged.Submit(0, Ff7BattleCommand.Attack, 0, 0x40), "Long Range must reach the protected rear row.");
        Check(Dispatch(ranged) == 0x40, "Long Range must preserve a queued rear target.");

        Ff7BattleSnapshot stale = ready with { Queue = Ff7BattleCommandQueue.Enqueue(ready.Queue, new(2, 0, 1, 0, 0x40)) };
        Ff7BattleSession queued = Read(progress, stale);
        Check(Dispatch(queued) is 0x10 or 0x20, "A stale short-range target must resolve against a reachable front slot.");

        Ff7BattleSnapshot vulnerable = ready with
        {
            Actors = ready.Actors.Select(member => member.Actor.Slot == 4 ? member with { Actor = member.Actor with { HitPoints = 1 } } : member).ToArray()
        };
        Ff7BattleSession battle = Read(progress, vulnerable);
        Check(battle.Submit(0, Ff7BattleCommand.Attack, 0, 0x10), "The front row must admit a short-range attack.");
        Check(Dispatch(battle) == 0x10, "A valid front target must survive command dispatch.");
        Ff7BattleSession restored = Read(progress, battle.Capture());
        for (int step = 0; step < 60; step++)
        {
            battle.Advance(waitForCommand: true);
            restored.Advance(waitForCommand: true);
            if ((Member(battle, 4).Conditions & 0x18) == 0 && (Member(battle, 6).Conditions & 0x800) == 0)
            {
                break;
            }
        }
        Check(Member(battle, 4).HitPoints == 0 && (Member(battle, 4).Conditions & 0x18) == 0, "A fresh KO must release the enemy's targetable and script-active bits.");
        Check((Member(battle, 6).Conditions & 0x840) == 0x40 && (Member(battle, 7).Conditions & 0x840) == 0x840, "Removing a front actor opens its column without promoting the whole row.");
        Check(JsonSerializer.Serialize(battle.Capture()) == JsonSerializer.Serialize(restored.Capture()), "The first post-KO row refresh must survive continuation.");
        CheckRowSelectors(battle.Actors.Select(member => member.Actor).ToArray());

        Ff7BattleActorState[] members = ready.Actors.Select(member => member.Actor.Slot == 0 ? member : battle.Actors.Single(other => other.Actor.Slot == member.Actor.Slot)).ToArray();
        Ff7BattleSession after = Read(progress, ready with { Actors = members, AiMasks = battle.Capture().AiMasks });
        CheckTargets(after, 0x60);
        Ff7BattleSession promoted = Transition(after, 5, dead: true);
        CheckTargets(promoted, 0xC0);
        Check(((Member(promoted, 6).Conditions | Member(promoted, 7).Conditions) & 0x840) == 0, "Losing both front actors must promote both rear actors.");
        Ff7BattleSession revived = Transition(promoted, 4, dead: false);
        CheckTargets(revived, 0x90);
        Check((Member(revived, 6).Conditions & 0x840) == 0x840 && (Member(revived, 7).Conditions & 0x840) == 0x40, "Revival must protect only the restored actor's column.");
        uint rearDamage = AttackExposedEnemy(after);
        uint frontDamage = AttackExposedEnemy(promoted);
        Check(rearDamage > 0 && rearDamage < frontDamage, "A reachable enemy still in the back row must take reduced melee damage until promoted.");

        static uint AttackExposedEnemy(Ff7BattleSession current)
        {
            uint hp = Member(current, 6).HitPoints;
            Check(current.Submit(0, Ff7BattleCommand.Attack, 0, 0x40) && Dispatch(current) == 0x40, "An exposed column must admit a direct weapon strike.");
            for (int step = 0; step < 60 && Member(current, 6).HitPoints == hp; step++)
            {
                current.Advance(waitForCommand: true);
            }
            return hp - Member(current, 6).HitPoints;
        }

        Ff7BattleSession Transition(Ff7BattleSession previous, int slot, bool dead)
        {
            Ff7BattleSnapshot snapshot = previous.Capture();
            int index = Array.FindIndex(snapshot.Actors, member => member.Actor.Slot == slot);
            Ff7BattleActorState target = snapshot.Actors[index];
            Ff7BattleAiActor changed = target.Actor with { Statuses = dead ? 1U : 0U, HitPoints = 0 };
            snapshot.Actors[index] = target with { Actor = Ff7BattleAiCallbacks.CompleteStatusChanges(changed) };
            Ff7BattleSession next = Read(progress, snapshot);
            next.Advance(waitForCommand: true);
            return next;
        }
    }

    private static ushort Dispatch(Ff7BattleSession battle)
    {
        for (int step = 0; step < 4 && battle.Action is null; step++)
        {
            battle.Advance(waitForCommand: true);
        }
        return battle.Action?.Command.TargetMask ?? throw new InvalidOperationException("The queued command did not reach target resolution.");
    }

    private static Ff7BattleAiActor Member(Ff7BattleSession battle, int slot) => battle.Actors.Single(member => member.Actor.Slot == slot).Actor;

    private static void CheckTargets(Ff7BattleSession battle, int enemies)
    {
        Check(AttackMask(battle.Commands(0)) == enemies && AttackMask(battle.PlayerMenuCommands(0)) == enemies && AttackMask(battle.AutoPlayCommands(0)) == enemies, "Attack targeting must agree across the menu, automation and submission.");
        static int AttackMask(IReadOnlyList<Ff7BattleCommandOption> options) => options.Single(option => option.Command == Ff7BattleCommand.Attack).ValidTargets & 0x3F0;
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
