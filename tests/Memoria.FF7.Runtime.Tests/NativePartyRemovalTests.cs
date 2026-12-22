using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativePartyRemovalTests
{
    public static void Run()
    {
        QueueCancellation();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed party removal scenarios without FFVII resources.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<SceneFormation> formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7Progress progress = original.Progress with { Party = [0, 1, 255], AvailableCharacters = 3 };
        HashSet<int> covered = [];
        HashSet<byte> lossEffects = [];
        int bindings = 0;
        long totalBytes = 0;
        int samples = 0;
        List<string> failures = [];
        foreach (SceneFormation formation in formations)
        {
            SceneBattleData data = SceneBattleData.Read(formation);
            foreach (SceneBattleAttack attack in data.Attacks.Where(attack => attack.Data.AdditionalEffect is 0x11 or 0x12))
            {
                foreach (SceneBattleEnemy enemy in data.Enemies.Where(enemy => enemy.Attacks.Any(command => command.AttackId == attack.Id)))
                {
                    covered.Add(formation.FormationId);
                    bindings++;
                    try
                    {
                        CheckRemoval(formation, enemy.FormationSlot + 4, attack, progress, false);
                        if (lossEffects.Add(attack.Data.AdditionalEffect))
                        {
                            CheckRemoval(formation, enemy.FormationSlot + 4, attack, progress with { Party = [0, 255, 255] }, true);
                        }
                    }
                    catch (Exception error)
                    {
                        failures.Add($"Formation {formation.FormationId}, actor {enemy.FormationSlot + 4}, attack {attack.Id:X} failed. {error.Message}");
                    }
                }
            }
        }
        Check(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Check(covered.Count == 18 && bindings == 28 && lossEffects.Count == 2, $"Expected 28 attacks in 18 formations, found {bindings} in {covered.Count}.");
        Console.WriteLine($"Passed {bindings} actor bindings in {covered.Count} formations. Removal callback allocated {totalBytes / samples} B on average.");

        void CheckRemoval(SceneFormation formation, int slot, SceneBattleAttack attack, Ff7Progress party, bool lastMember)
        {
            Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, party, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, installation: installation);
            Ff7BattleSession Restore(Ff7BattleSnapshot snapshot) => Open(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(snapshot))!);
            Ff7BattleSnapshot entry = Open().Capture();
            Ff7BattleQueuedCommand command = new(2, slot, 0x20, checked((ushort)attack.Slot), 1, attack.Id);
            Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), command);
            queue = Ff7BattleCommandQueue.StageReady(queue, 0, (byte)Ff7BattleCommand.Defend, 0, 1);
            Ff7BattleSession battle = Open(entry with { Queue = queue, Intro = null });
            for (int tick = 0; tick < 120 && battle.LastHit is null; tick++)
            {
                battle.Advance(waitForCommand: true);
            }
            Ff7BattleSnapshot pending = battle.Capture();
            bool withdrawal = attack.Data.AdditionalEffect == 0x12;
            Check(pending.PendingPartyRemoval == 1 && !pending.Actors[0].RemovedFromParty && pending.LastHit is { Target: 0, Damage.Missed: false }, $"Expected a pending membership callback, got {pending.LastHit}.");
            Check((pending.WithdrawnMask & 1) == (withdrawal ? 1 : 0), "Only withdrawal sets the escape flag before counters.");
            battle = Restore(pending);
            long before = GC.GetAllocatedBytesForCurrentThread();
            battle.Advance(waitForCommand: true);
            totalBytes += GC.GetAllocatedBytesForCurrentThread() - before;
            samples++;
            Ff7BattleSnapshot removed = battle.Capture();
            Check(removed.PendingPartyRemoval == 0 && removed.Actors[0] is { RemovedFromParty: true, Actor.Statuses: 0, Gauge: 0, AwaitingTurn: false }, "The membership callback must remove the actor without applying Death.");
            Check(removed.AiMasks is { } masks && ((masks.Allocated | masks.Targetable | masks.KnockedOut | masks.ScriptActive | masks.TurnEligible) & 1) == 0, "AI masks retained an expelled actor.");
            Check(!removed.Queue.Slots.Any(entry => entry?.Command.ActorSlot == 0) && !removed.Queue.Ready.Any(command => command?.ActorSlot == 0), "An expelled actor retained a command.");
            battle = Restore(removed);
            Check(battle.PlayerMenuCommands(0).Count == 0, "An expelled character must have no commands.");
            bool attached = false;
            bool moved = false;
            float startZ = battle.VisualPlacement(0).Position.Z;
            for (int tick = 0; tick < 1000 && (battle.Action is not null || lastMember && battle.Outcome == Ff7BattleOutcome.Fighting); tick++)
            {
                battle.Advance(waitForCommand: true);
                if (!attached && battle.Action?.AttachedTargetBone is not null)
                {
                    Ff7BattleSnapshot held = battle.Capture();
                    battle = Restore(held);
                    try
                    {
                        Open(held with { Action = held.Action! with { AttachedTargetBone = byte.MaxValue } });
                        throw new InvalidOperationException("An invalid attachment bone survived restoration.");
                    }
                    catch (InvalidDataException)
                    {
                        // Corrupt parent indices must fail before the first pose query.
                    }
                    Check(battle.RenderActorAttachment(0) is not null && battle.ActorModelOutput(0).Visible && battle.IsActorPresentationReady(0), "A removed actor must follow the attacking bone until the authored hide event.");
                    attached = true;
                }
                moved |= Math.Abs(battle.VisualPlacement(0).Position.Z - startZ) >= 400;
            }
            Check(battle.Action is null && !battle.ActorModelOutput(0).Visible && !battle.IsActorPresentationReady(0), "The original action did not finish with the actor hidden.");
            Check(attack.Data.HurtAction != 4 || attached, "The selected attack did not attach its victim.");
            Check(attack.Data.HurtAction != 3 || moved, "The departing actor did not move.");
            if (lastMember)
            {
                Check(battle.Outcome == (withdrawal ? Ff7BattleOutcome.Escaped : Ff7BattleOutcome.Defeat), $"Unexpected terminal result {battle.Outcome}.");
                return;
            }
            Check(battle.Outcome == Ff7BattleOutcome.Fighting, "One active member should keep the battle running.");
            Ff7BattleSnapshot after = battle.Capture();
            Ff7BattleCommandQueueState next = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), new(2, slot, 0xFF, 0, 0));
            Ff7BattleSession turn = Restore(after with { Queue = next });
            do
            {
                turn.Advance(waitForCommand: true);
            }
            while (turn.Tick % Ff7BattleSession.LogicUpdatesPerPresentation != 1);
            Ff7BattleSnapshot decided = turn.Capture();
            Check(decided.AiMasks is { } active && (active.Allocated & 1) == 0 && (active.Targetable & 1) == 0, "The next original AI turn restored an absent party member.");
            Check(!decided.Queue.Slots.Any(entry => entry?.Command is { CommandId: 0xFF } || entry?.Command is { CommandId: 0x20 } command && (command.TargetMask & 1) != 0), "The original AI did not run or still selected an absent member.");
            Ff7BattleActorState[] settled = after.Actors.Select(actor => actor.Actor.Slot >= 4 ? actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = 1 } } : actor).ToArray();
            Ff7BattleSession victory = Open(after with { Actors = settled, AiMasks = null, Outcome = Ff7BattleOutcome.Victory });
            Ff7VictoryProjection projection = victory.ProjectVictory(party, 1);
            Ff7CharacterState originalCharacter = party.Characters.Single(character => character.Id == 0);
            Ff7CharacterState removedCharacter = projection.Progress.Characters.Single(character => character.Id == 0);
            Check(projection.Progress.Party.SequenceEqual(party.Party) && removedCharacter.Experience == originalCharacter.Experience + projection.Reward.Experience / 2, "Field membership must be restored and the available reserve must receive half XP.");
        }
    }

    private static void QueueCancellation()
    {
        Ff7BattleCommandQueueState queue = Ff7BattleCommandQueueState.Create() with { ReadyRead = 14, ReadyWrite = 14 };
        foreach (int slot in new[] { 0, 1, 0, 2 })
        {
            queue = Ff7BattleCommandQueue.StageReady(queue, slot, (byte)Ff7BattleCommand.Attack, 0, 16);
        }
        Ff7BattleCommandQueueState remaining = Ff7BattleCommandQueue.CancelActor(queue, 0);
        remaining.Validate();
        Check(queue.Ready[14]?.ActorSlot == 0 && remaining.Ready[14]?.ActorSlot == 1 && remaining.Ready[15]?.ActorSlot == 2 && remaining.ReadyWrite == 0, "Cancellation must preserve the order of the wrapped readiness ring and the input queue.");
        Ff7BattleCommandQueueState promoted = Ff7BattleCommandQueue.PromoteReady(queue);
        Ff7BattleCommandQueueState cancelled = Ff7BattleCommandQueue.CancelActor(promoted, 0);
        cancelled.Validate();
        Check(promoted.Slots.Count(entry => entry is not null) == 4 && cancelled.Slots.Count(entry => entry is not null) == 2, "Cancellation must invalidate only matching queue entries.");
        Check(ReferenceEquals(cancelled, Ff7BattleCommandQueue.CancelActor(cancelled, 0)), "Cancelling an absent actor should not copy the queue.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
