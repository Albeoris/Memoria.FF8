using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativePlayerControlCommandTests
{
    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed native Steal, Mug and Manipulate: MEMORIA_FF7_GAME_DIR unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(candidate => candidate.FormationId == 300);
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));

        const int controller = 0;
        int enemySlot = Create(Party(byte.MaxValue)).Actors.First(actor => actor.Identity == 16).Actor.Slot;
        ushort enemyMask = (ushort)(1 << enemySlot);
        foreach (bool mug in new[] { false, true })
        {
            Ff7BattleCommand command = mug ? Ff7BattleCommand.Mug : Ff7BattleCommand.Steal;
            Ff7Progress equipped = Party(30, mug);
            Ff7Progress plain = Party(byte.MaxValue, mug);
            Ff7BattleSession? successful = null;
            uint successSeed = 0;
            for (uint seed = 1; seed <= 128; seed++)
            {
                Ff7BattleSession battle = Ready(equipped, seed);
                Check(battle.Commands(controller).Any(option => option.Command == command && option.UnsupportedReason is null), "Steal materia must grant its original rank-dependent command.");
                Check(battle.Submit(controller, command, 0, enemyMask), "Original MP occurrence rejected resident theft.");
                AdvanceThroughContact(battle);
                if (Actor(battle, enemySlot).PlayerTheftConsumed)
                {
                    successful = battle;
                    successSeed = seed;
                    break;
                }
            }
            Check(successful is not null, "Sneak Glove never raised the original enemy's theft chance.");
            Ff7BattleSession without = Ready(plain, successSeed);
            uint startHp = Actor(without, enemySlot).Actor.HitPoints;
            Check(without.Submit(controller, command, 0, enemyMask), "An equipped Steal materia must work without the accessory.");
            AdvanceThroughContact(without);
            Check(!Actor(without, enemySlot).PlayerTheftConsumed, "The same theft roll must fail with a negative unassisted level term.");
            Check(mug ? Actor(successful!, enemySlot).Actor.HitPoints < startHp : Actor(successful!, enemySlot).Actor.HitPoints == startHp, "Only Mug should deal the weapon's HP damage.");

            Ff7BattleSession shown = Ready(equipped, successSeed, present: true);
            Check(shown.Submit(controller, command, 0, enemyMask), "Original presentation session rejected the theft command.");
            Check(StartAction(shown).Animation == (mug ? 0x24 : 0x22), "Steal and Mug lost their original source model animation.");
            AdvanceThroughContact(shown);
            Check(Actor(shown, enemySlot).PlayerTheftConsumed, "The original Steal/Mug sequence did not publish its inventory transaction.");
        }

        bool linkedStole = false;
        const ushort fire = 0x1B;
        for (uint seed = 1; seed <= 128 && !linkedStole; seed++)
        {
            Ff7BattleSession linked = Ready(Party(30, fireLink: true), seed);
            Check(linked.Submit(controller, Ff7BattleCommand.Magic, fire, enemyMask), "Linked Fire must remain an available native spell.");
            AdvanceThroughContact(linked);
            linkedStole = Actor(linked, enemySlot).PlayerTheftConsumed;
            if (linkedStole)
            {
                Ff7BattleSession unlinked = Ready(Party(30, fireLink: false), seed);
                Check(unlinked.Submit(controller, Ff7BattleCommand.Magic, fire, enemyMask), "Unlinked Fire must remain available.");
                AdvanceThroughContact(unlinked);
                Check(unlinked.LastHit?.Damage == linked.LastHit?.Damage && !Actor(unlinked, enemySlot).PlayerTheftConsumed, "Steal As Well must share the original spell damage and only add theft.");
            }
        }
        Check(linkedStole, "Original Fire + Steal As Well never published the resident theft receipt.");

        Ff7Progress reactive = Party(30, counterSteal: true);
        bool reacted = false;
        for (uint seed = 1; seed <= 128 && !reacted; seed++)
        {
            Ff7BattleSession ready = Ready(reactive, seed, present: true);
            Ff7BattleSnapshot beforeImpact = ready.Capture();
            SceneBattleAttack machineGun = ready.Data.Attacks.Single(attack => attack.Id == 0x110);
            Ff7BattleQueuedCommand enemyAttack = new(2, enemySlot, 0x20, checked((ushort)machineGun.Slot), 1, machineGun.Id);
            beforeImpact = beforeImpact with { Queue = Ff7BattleCommandQueue.Enqueue(beforeImpact.Queue, enemyAttack) };
            Ff7BattleSession battle = Create(reactive, beforeImpact, present: true);
            bool dispatched = false;
            for (int tick = 0; tick < 1600 && battle.Outcome == Ff7BattleOutcome.Fighting; tick++)
            {
                battle.Advance();
                if (battle.Action is { Command.EquipmentReaction: Ff7EquipmentReactionTrigger.OnHit } reaction)
                {
                    Check(reaction.Command is { ActorSlot: controller, CommandId: (byte)Ff7BattleCommand.Steal } && reaction.Animation == 0x22, "Counter + Steal must dispatch the resident's original Steal presentation.");
                    dispatched = true;
                }
                if (dispatched && battle.Action is null)
                {
                    reacted = Actor(battle, enemySlot).PlayerTheftConsumed;
                    break;
                }
            }
        }
        Check(reacted, "An original enemy contact must be able to trigger Counter + Steal and its Sneak Glove receipt.");

        Ff7Progress hypno = Party(31);
        Ff7BattleSession controlled = Ready(hypno, 17, present: true);
        Check(controlled.Submit(controller, Ff7BattleCommand.Manipulate, 0, enemyMask), "The original Manipulate command must target the enemy.");
        Check(StartAction(controlled).Animation == 0x2C, "Manipulate must keep its original model sequence.");
        AdvanceThroughContact(controlled);
        Check(controlled.ControlledEnemySlot(controller) == enemySlot && Actor(controlled, enemySlot).Gauge == 0, "HypnoCrown must guarantee the otherwise impossible control roll and stop the enemy turn gauge.");
        Ff7BattleSession failed = Ready(Party(byte.MaxValue), 17);
        Check(failed.Submit(controller, Ff7BattleCommand.Manipulate, 0, enemyMask), "Manipulate must be selectable without HypnoCrown.");
        AdvanceThroughContact(failed);
        Check(failed.ControlledEnemySlot(controller) is null && failed.LastHit?.Damage.Missed == true, "Unassisted control must fail its zero-chance roll.");

        Ff7BattleSnapshot afterControl = MarkReady(controlled.Capture(), controller);
        Ff7BattleSnapshot cold = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(afterControl))!;
        Ff7BattleSession acting = Create(hypno, cold, present: true);
        Ff7BattleCommandOption[] originalMoves = acting.Commands(controller).Where(option => option.UnsupportedReason is null).ToArray();
        Check(originalMoves.Length == 2 && originalMoves.All(option => option.Command == Ff7BattleCommand.ControlledEnemy && !string.IsNullOrEmpty(option.DisplayName)), "Control menu must expose the original enemy's two Manipulate attack IDs.");
        Ff7BattleCommandOption move = originalMoves.First(option => (option.ValidTargets & enemyMask) != 0 && option.SelectSingle);
        Check(acting.Submit(controller, move.Command, move.Argument, enemyMask), "The controller must be able to direct the enemy's attack against its original side.");
        Ff7BattleActionState action = StartAction(acting);
        Check(action.Command.ActorSlot == enemySlot && action.Command.ManipulationController == controller && action.Animation >= 0, "Controlled attack must use the physical enemy's original model.");
        AdvanceThroughContact(acting);
        Check(acting.LastHit is { } hit && hit.Source == enemySlot && hit.Target == enemySlot && !hit.Damage.Missed, "Controlled attack did not reach the selected enemy.");
        Check(acting.ControlledEnemySlot(controller) is null, "An admitted physical contact must release the enemy's Manipulate status.");
        Console.WriteLine("PASS installed resident Steal, Mug, Sneak Glove, Manipulate and HypnoCrown.");

        Ff7BattleSession Create(Ff7Progress progress, Ff7BattleSnapshot? snapshot = null, bool present = false)
            => new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, animations: present ? animations : null, systemMessages: messages, commandResources: commands);

        Ff7BattleSession Ready(Ff7Progress progress, uint seed, bool present = false)
        {
            Ff7BattleSnapshot first = Create(progress, present: present).Capture();
            first = first with
            {
                Random = Ff7BattleRng.BeginBattle(seed),
                Actors = first.Actors.Select(actor => actor with { Gauge = 0, AwaitingTurn = false, Actor = actor.Actor with { Level = actor.Actor.Slot < 3 ? (ushort)1 : (ushort)99, HitPoints = actor.Actor.Slot >= 4 ? 400u : actor.Actor.HitPoints, MaxHitPoints = actor.Actor.Slot >= 4 ? 400u : actor.Actor.MaxHitPoints } }).ToArray()
            };
            return Create(progress, MarkReady(first, controller), present);
        }

        Ff7Progress Party(byte accessory, bool mug = false, bool? fireLink = null, bool counterSteal = false)
        {
            return original.Progress with
            {
                Party = [0, 255, 255],
                Characters = original.Progress.Characters.Select(character =>
                {
                    if (character.Id != 0)
                    {
                        return character;
                    }
                    byte[] record = character.NativeRecord.ToArray();
                    record[30] = accessory;
                    uint first = fireLink is null ? (mug ? 40_000u << 8 : 0u) | 36u : 49u;
                    uint second = fireLink is null ? 42u : fireLink.Value ? 34u : uint.MaxValue;
                    if (counterSteal)
                    {
                        first = 100_000u << 8 | 24u;
                        second = 36u;
                    }
                    BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), first);
                    BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), second);
                    return character with { NativeRecord = record };
                }).ToArray()
            };
        }
    }

    private static Ff7BattleSnapshot MarkReady(Ff7BattleSnapshot snapshot, int controller)
    {
        return snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot == controller ? actor with { Gauge = ushort.MaxValue, AwaitingTurn = true } : actor).ToArray(), LastHit = null, Action = null };
    }

    private static Ff7BattleActorState Actor(Ff7BattleSession battle, int slot) => battle.Actors.Single(actor => actor.Actor.Slot == slot);

    private static Ff7BattleActionState StartAction(Ff7BattleSession battle)
    {
        for (int tick = 0; tick < 1600 && battle.Action is null; tick++)
        {
            battle.Advance();
        }
        return battle.Action ?? throw new InvalidOperationException("The selected command did not dispatch.");
    }

    private static void AdvanceThroughContact(Ff7BattleSession battle)
    {
        for (int tick = 0; tick < 1600 && (battle.LastHit is null || battle.Action is not null); tick++)
        {
            battle.Advance();
        }
        Check(battle.LastHit is not null, "The original selected command did not publish its contact.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
