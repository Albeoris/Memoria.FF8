using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeEquipmentReactionBattleTests
{
    internal static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII equipment reactions: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(directory);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        using Ff7Session original = Ff7Session.NewGame(installation);
        using LgpArchive models = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(models, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));

        Ff7Progress sneak = Equip(0x1F, 0x31);
        var sneakStats = Ff7NativeBattlePlayerStats.Create(sneak.Characters[0], kernel, modifiers);
        Ff7EquipmentReaction opening = sneakStats.Reactions.Single();
        int openingSeed = Enumerable.Range(0, 256).First(index => (kernel[2].Data.Span[0xE1C + index] * 100 >> 8) < opening.RateOrUses);
        Ff7BattleSnapshot preOpening = Session(sneak).Capture() with { Intro = new() };
        preOpening.Random.Indices[preOpening.Random.Stream] = (byte)openingSeed;
        Ff7BattleSession started = Session(sneak, preOpening);
        started.Advance(waitForCommand: true);
        Ff7BattleSnapshot queued = started.Capture();
        Ff7BattleQueuedCommand? openingCommand = queued.Queue.Slots.OfType<Ff7BattleQueueEntry>().SingleOrDefault(entry => entry.Command.EquipmentReaction == Ff7EquipmentReactionTrigger.BattleStart)?.Command;
        Check(openingCommand is { Priority: 1, CommandId: 2, TargetMask: 0 } && openingCommand.Argument == opening.Argument, $"Sneak Attack must select its linked magic before the first turn (entry {opening}, active action {queued.Action?.Command}, conditions {queued.Actors[0].Actor.Conditions:X}, statuses {queued.Actors[0].Actor.Statuses:X}).");
        Ff7BattleSession restored = Session(sneak, RoundTrip(queued));
        int openingMp = restored.Actors[0].Actor.MagicPoints;
        ushort openingGauge = restored.Actors[0].Gauge;
        AdvanceUntil(restored, battle => battle.Actors[0].Actor.MagicPoints < openingMp && battle.Action is null);
        Check(restored.Actors[0].Actor.MagicPoints == openingMp - Cost(opening.Argument) && restored.Actors[0].Gauge == openingGauge, "A restored Sneak Attack must spend the linked MP once and preserve ATB.");
        Check(restored.Capture().Queue.Slots.All(slot => slot?.Command.EquipmentReaction is null), "Sneak Attack was requeued after its saved opening.");
        Ff7BattleSession originGuest = Session(sneak, guestSlots: new HashSet<int> { 0 });
        originGuest.Advance(waitForCommand: true);
        Check(originGuest.Capture().Queue.Slots.All(slot => slot?.Command.EquipmentReaction is null), "A guest was given a dormant resident Sneak Attack.");

        Ff7Progress grouped = Equip(31, 49, 23);
        Ff7BattleSnapshot openingAll = Session(grouped).Capture() with { Intro = new() };
        openingAll.Random.Indices[openingAll.Random.Stream] = (byte)openingSeed;
        Ff7BattleSession groupCast = Session(grouped, openingAll);
        AdvanceUntil(groupCast, battle => battle.Action is { Applied: true, Command.EquipmentReaction: Ff7EquipmentReactionTrigger.BattleStart });
        Check(groupCast.Action!.Command is { GroupTarget: true, TargetMask: 0x30 } && groupCast.Actors[0].AllUses?[27] == 0, "An empty Sneak Attack mask must use linked All to hit both enemies.");
        groupCast = Session(grouped, RoundTrip(groupCast.Capture()));
        AdvanceUntil(groupCast, battle => battle.Action is null);
        Check(groupCast.Actors[0].Actor.MagicPoints == openingAll.Actors[0].Actor.MagicPoints - Cost(27) && groupCast.Actors[0].AllUses?[27] == 0, "A restored opening group spell must pay once.");

        foreach (byte partner in (ReadOnlySpan<byte>)[49, 75])
        {
            long normal = OpeningDamage(partner, turbo: false, quadra: false);
            long boosted = OpeningDamage(partner, turbo: true, quadra: false);
            Check(normal > 0 && normal == boosted, $"Sneak Attack must pay the MP Turbo price without applying its damage bonus (materia {partner}, damage {normal} and {boosted}).");
            OpeningDamage(partner, turbo: true, quadra: true);
        }

        Ff7Progress fatal = Equip(0x20, 0x31);
        Ff7EquipmentReaction final = Ff7NativeBattlePlayerStats.Create(fatal.Characters[0], kernel, modifiers).Reactions.Single();
        Ff7BattleSession knockedOut = OpenEnemyImpact(fatal, 1, battle => battle.Capture().Actors[0].FinalAttackUses is not null);
        Ff7BattleSnapshot fatalQueue = knockedOut.Capture();
        Check(fatalQueue.Actors[0].Actor.HitPoints == 0 && fatalQueue.Actors[0].FinalAttackUses?.GetValueOrDefault(0) == final.RateOrUses - 1, "The KO must consume one allowance from the linked Final Attack entry.");
        Ff7BattleQueuedCommand deathCommand = fatalQueue.Queue.Slots.OfType<Ff7BattleQueueEntry>().Single(entry => entry.Command.EquipmentReaction == Ff7EquipmentReactionTrigger.OnDeath).Command;
        Check(deathCommand is { Priority: 0, CommandId: 2, TargetMask: 0 } && deathCommand.Argument == final.Argument, "The KO must queue Final Attack before the terminal outcome with the native retarget mask.");
        Ff7BattleSession savedDeath = Session(fatal, RoundTrip(fatalQueue));
        int savedMp = savedDeath.Actors[0].Actor.MagicPoints;
        AdvanceUntil(savedDeath, battle => battle.Outcome != Ff7BattleOutcome.Fighting);
        Check(savedDeath.Actors[0].Actor.MagicPoints == savedMp - Cost(final.Argument) && savedDeath.Capture().Actors[0].FinalAttackUses?.GetValueOrDefault(0) == final.RateOrUses - 1, "Final Attack must still cast once after cold restore, before defeat.");

        Ff7Progress repeated = Equip(32, 49, 35);
        Ff7BattleSnapshot pending = OpenEnemyImpact(repeated, 1, battle => battle.Actors[0].FinalAttackUses is not null).Capture();
        for (int index = 1; index < pending.Actors.Length; index++)
        {
            Ff7BattleActorState enemy = pending.Actors[index];
            pending.Actors[index] = enemy with { Actor = enemy.Actor with { HitPoints = 9999, MaxHitPoints = 9999 } };
        }
        Ff7BattleSession lastCast = Session(repeated, RoundTrip(pending));
        int observed = 0;
        for (int tick = 0; tick < 2400 && lastCast.Outcome == Ff7BattleOutcome.Fighting; tick++)
        {
            lastCast.Advance(waitForCommand: true);
            if (lastCast.Action is { Applied: true, Command: { Priority: 0, QuadraMagic: { } series } } && series.Remaining == 4 - observed)
            {
                observed++;
                if (observed == 2)
                {
                    lastCast = Session(repeated, RoundTrip(lastCast.Capture()));
                }
            }
        }
        Check(observed == 4 && lastCast.Outcome == Ff7BattleOutcome.Defeat, $"A knocked-out caster must complete all four Final Attack contacts before defeat. Observed {observed}.");
        Check(lastCast.Actors[0].QuadraMagicUses?[27] == 0 && lastCast.Actors[0].FinalAttackUses?[0] == final.RateOrUses - 1 && lastCast.Actors[0].Actor.MagicPoints == pending.Actors[0].Actor.MagicPoints - Cost(27), "Final Attack and Quadra each charge once for the restored series.");
        pending.Actors[0] = pending.Actors[0] with { Actor = pending.Actors[0].Actor with { MagicPoints = 0 } };
        Ff7BattleSession refused = Session(repeated, RoundTrip(pending));
        AdvanceUntil(refused, battle => battle.Outcome == Ff7BattleOutcome.Defeat);
        Check(refused.Actors[0].QuadraMagicUses?[27] == 0 && refused.Actors[0].FinalAttackUses?[0] == final.RateOrUses - 1 && refused.Actors[0].Actor.MagicPoints == 0 && refused.Actors.Where(actor => actor.Actor.Slot >= 4).All(actor => actor.Actor.HitPoints == 9999), "A zero-MP Final Attack must consume both charges without starting the series.");

        foreach (bool mixed in new[] { false, true })
        {
            Ff7Progress phoenix = Equip(0x20, 0x54) with { Party = [0, 1, 255] };
            byte allowance = Ff7NativeBattlePlayerStats.Create(phoenix.Characters[0], kernel, modifiers).Reactions.Single().RateOrUses;
            Ff7BattleSession lastStanding = OpenEnemyImpact(phoenix, 1, battle => battle.Capture().Actors[0].FinalAttackUses is not null, phoenixRescue: true, mixed: mixed);
            Ff7BattleSnapshot allDown = RoundTrip(lastStanding.Capture());
            Check(allDown.Actors.Where(actor => actor.Actor.Slot < 3).All(actor => actor.Actor.HitPoints == 0) && allDown.Queue.Slots.Any(entry => entry?.Command is { EquipmentReaction: Ff7EquipmentReactionTrigger.OnDeath, Argument: 0x42 }), "The last conscious resident must queue Phoenix before party defeat.");
            Ff7BattleSession rescued = Session(phoenix, allDown, mixed ? new HashSet<int> { 1 } : null);
            AdvanceUntil(rescued, battle => battle.Actors[0].Actor.HitPoints > 0);
            Check(rescued.Outcome != Ff7BattleOutcome.Defeat && rescued.Actors.Where(actor => actor.Actor.Slot < 3).All(actor => actor.Actor.HitPoints == actor.Actor.MaxHitPoints && (actor.Actor.Statuses & Ff7NativeBattleActionResolver.Death) == 0), "Final Attack + Phoenix must restore both party members, including an origin-bound guest.");
            Check(rescued.Actors[0].Actor.MagicPoints == 300 - Cost(0x42) && rescued.Actors[0].FinalAttackUses?[0] == allowance - 1, "Phoenix must charge MP and a Final Attack use once after resuming the all-KO snapshot.");
            if (!mixed)
            {
                ushort insufficient = checked((ushort)(Cost(0x42) - 1));
                Ff7BattleActorState[] exhausted = allDown.Actors.ToArray();
                exhausted[0] = exhausted[0] with { Actor = exhausted[0].Actor with { MagicPoints = insufficient } };
                Ff7BattleSession failed = Session(phoenix, allDown with { Actors = exhausted });
                AdvanceUntil(failed, battle => battle.Outcome == Ff7BattleOutcome.Defeat);
                Check(failed.Actors[0].Actor.MagicPoints == insufficient && failed.Actors.Where(actor => actor.Actor.Slot < 3).All(actor => actor.Actor.HitPoints == 0), "An unaffordable Final Attack must reach defeat without spending MP or reviving the party.");
            }
        }

        Ff7Progress counter = Equip(0x0D);
        Ff7BattleSession hit = OpenEnemyImpact(counter, 100, battle => battle.Capture().Queue.Slots.Any(slot => slot?.Command.EquipmentReaction == Ff7EquipmentReactionTrigger.OnHit));
        Ff7BattleQueuedCommand counterCommand = hit.Capture().Queue.Slots.OfType<Ff7BattleQueueEntry>().Single(entry => entry.Command.EquipmentReaction == Ff7EquipmentReactionTrigger.OnHit).Command;
        Check(counterCommand is { Priority: 1, CommandId: 1, TargetMask: 0x10 } && hit.Actors[0].Actor.HitPoints is > 0 and < 100, "Counter Attack must queue the native Attack against the living resident's attacker.");

        Ff7Progress magicCounter = Equip(25, 49, 23);
        Ff7BattleSession counterCast = OpenEnemyImpact(magicCounter, 100, battle => battle.Action is { Applied: true, Command.EquipmentReaction: Ff7EquipmentReactionTrigger.OnHit });
        Check(counterCast.Action!.Command is { CommandId: 2, Argument: 27, GroupTarget: false, TargetMask: 0x10 } && counterCast.Actors[0].AllUses?[27] == 1, "Magic Counter must target the attacker without spending linked All.");

        Ff7BattleSession Session(Ff7Progress progress, Ff7BattleSnapshot? snapshot = null, IReadOnlySet<int>? guestSlots = null)
        {
            return new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, animations: animations, guestEquipmentSlots: guestSlots);
        }

        long OpeningDamage(byte partner, bool turbo, bool quadra)
        {
            Ff7Progress progress = Equip(31, partner);
            byte[] record = progress.Characters[0].NativeRecord;
            record[28] = 4;
            // Keep the stat modifiers identical by moving the partner outside the support pair.
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 0xFFFFFF00u | 26);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(turbo ? 76 : 88), partner);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(80), 35);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(quadra ? 84 : 92), partner);
            Ff7BattleSnapshot start = Session(progress).Capture() with { Intro = new() };
            start.Random.Indices[start.Random.Stream] = (byte)openingSeed;
            start.Actors[0] = start.Actors[0] with { Actor = start.Actors[0].Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
            for (int index = 1; index < start.Actors.Length; index++)
            {
                Ff7BattleActorState enemy = start.Actors[index];
                start.Actors[index] = enemy with { Actor = enemy.Actor with { HitPoints = 9999, MaxHitPoints = 9999 } };
            }
            Ff7BattleSession battle = Session(progress, start);
            byte ability = kernel[8].Data.Span[partner * 20 + 14];
            int cost = Cost(ability);
            int expected = turbo ? cost + cost / 2 + 1 : cost;
            int casts = 0;
            for (int tick = 0; tick < 5600; tick++)
            {
                battle.Advance(waitForCommand: true);
                if (battle.Action is { Applied: true, Command: { EquipmentReaction: Ff7EquipmentReactionTrigger.BattleStart, QuadraMagic: { } series } } && series.Remaining == 4 - casts)
                {
                    casts++;
                    if (casts == 2)
                    {
                        battle = Session(progress, RoundTrip(battle.Capture()));
                    }
                }
                else if (battle.Action is null && battle.Actors[0].Actor.MagicPoints < 999)
                {
                    break;
                }
            }
            Ff7BattleActorState caster = battle.Actors[0];
            Check(battle.Action is null && caster.Actor.MagicPoints == 999 - expected, "An opening cast must complete and pay its adjusted cost once.");
            if (quadra)
            {
                Check(casts == 4 && caster.QuadraMagicUses?[ability] == 0 && caster.SummonUses?.ContainsKey(ability) != true, "An opening reaction must spend one Quadra charge and retain summon stock through a restored repeat.");
            }
            return battle.Actors.Where(actor => actor.Actor.Slot >= 4).Sum(actor => 9999L - actor.Actor.HitPoints);
        }

        Ff7Progress Equip(byte support, byte partner = byte.MaxValue, byte? secondSupport = null)
        {
            Ff7CharacterState[] characters = original.Progress.Characters.ToArray();
            Ff7CharacterState cloud = characters[0];
            byte[] record = cloud.NativeRecord.ToArray();
            ReadOnlyMemory<byte> weapons = kernel[5].Data;
            record[28] = (byte)Enumerable.Range(0, 32).First(index => (weapons.Span[index * 44 + 28], weapons.Span[index * 44 + 29]) is (6, 7) or (2, 3));
            record[30] = byte.MaxValue;
            record.AsSpan(64, 64).Fill(byte.MaxValue);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0xFFFFFF00u | support);
            if (partner != byte.MaxValue)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), partner);
            }
            if (secondSupport is byte second)
            {
                record[28] = 4;
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), second);
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(76), partner);
            }
            characters[0] = cloud with { NativeRecord = record };
            return original.Progress with { Party = [0, 255, 255], Characters = characters };
        }

        Ff7BattleSession OpenEnemyImpact(Ff7Progress progress, ushort hp, Func<Ff7BattleSession, bool> success, bool phoenixRescue = false, bool mixed = false)
        {
            IReadOnlySet<int>? guests = mixed ? new HashSet<int> { 1 } : null;
            Ff7BattleSession initial = Session(progress, guestSlots: guests);
            if (mixed)
            {
                initial.BindGuestVitals(new(Guid.NewGuid(), new('A', 64), 1, 1, 0, 0, 0, 400, 6, 14, 24, 17));
            }
            Ff7BattleSnapshot start = initial.Capture();
            start.Actors[0] = start.Actors[0] with { Actor = start.Actors[0].Actor with { HitPoints = hp } };
            if (phoenixRescue)
            {
                start.Actors[0] = start.Actors[0] with { Actor = start.Actors[0].Actor with { MagicPoints = 300, MaxMagicPoints = 300 } };
                start.Actors[1] = start.Actors[1] with { Actor = start.Actors[1].Actor with { HitPoints = 0, Statuses = start.Actors[1].Actor.Statuses | Ff7NativeBattleActionResolver.Death } };
            }
            SceneBattleAttack machineGun = initial.Data.Attacks.Single(attack => attack.Id == 0x110);
            Ff7BattleQueuedCommand command = new(2, 4, 0x20, (ushort)machineGun.Slot, 1, machineGun.Id);
            start = start with { Queue = Ff7BattleCommandQueue.Enqueue(start.Queue, command) };
            for (int seed = 0; seed < 8; seed++)
            {
                start.Random.Indices[start.Random.Stream] = (byte)seed;
                Ff7BattleSession attempt = Session(progress, start, guests);
                for (int tick = 0; tick < 600 && attempt.Outcome == Ff7BattleOutcome.Fighting; tick++)
                {
                    attempt.Advance(waitForCommand: true);
                    if (success(attempt))
                    {
                        return attempt;
                    }
                    if (attempt.LastHit is { Damage.Missed: true } && attempt.Action is null)
                    {
                        break;
                    }
                }
            }
            throw new InvalidOperationException("The original enemy action did not produce its expected equipment reaction.");
        }

        int Cost(int attack) => Ff7BattleAttack.Read(kernel[1].Data.Span.Slice(attack * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize)).CastingCost;
    }

    private static Ff7BattleSnapshot RoundTrip(Ff7BattleSnapshot snapshot)
    {
        return JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(snapshot))!;
    }

    private static void AdvanceUntil(Ff7BattleSession battle, Func<Ff7BattleSession, bool> predicate)
    {
        for (int index = 0; index < 600 && !predicate(battle); index++)
        {
            battle.Advance(waitForCommand: true);
        }
        Check(predicate(battle), "The original queued reaction did not complete.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
