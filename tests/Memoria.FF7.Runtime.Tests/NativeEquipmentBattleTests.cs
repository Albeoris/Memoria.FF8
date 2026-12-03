using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeEquipmentBattleTests
{
    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed native equipment combat: MEMORIA_FF7_GAME_DIR unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(candidate => candidate.FormationId == 300);
        const uint poison = Ff7NativeBattleActionResolver.Poison;
        const ushort fire = 1;
        const uint barriers = Ff7NativeBattleStatuses.Barrier | Ff7NativeBattleStatuses.MagicBarrier;
        const uint doom = Ff7NativeBattleStatuses.DeathSentence;

        Ff7BattleSession timed = Create(Party(26, 25));
        Check((Actor(timed, 0).Actor.Statuses & barriers) == barriers && Actor(timed, 0).Timers is { Barrier: 127, MagicBarrier: 127 }, "Protect Ring must start two ordinary timed barriers.");
        Check((Actor(timed, 1).Actor.Statuses & doom) != 0 && Actor(timed, 1).Timers.DeathSentence == 60, "Curse Ring must start the native countdown.");
        Ff7BattleSnapshot timerState = timed.Capture();
        timerState = timerState with { Actors = timerState.Actors.Select(actor => actor.Actor.Slot == 1 ? actor with { Timers = actor.Timers with { DeathSentence = 33 } } : actor).ToArray() };
        Ff7BattleSession cold = Create(Party(26, 25), JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(timerState)));
        Check(Actor(cold, 1).Timers.DeathSentence == 33, "Restoration must retain the live accessory countdown.");

        Ff7BattleSession projected = Create(Party(10, 28), guestSlots: new HashSet<int> { 1 });
        Check((Actor(projected, 1).Actor.Statuses & Ff7NativeBattleStatuses.Reflect) == 0, "Dormant FFVII Reflect Ring must be excluded before guest binding.");
        projected.BindGuestVitals(new(Guid.NewGuid(), new('A', 64), 1, 1, 0, 0, 380, 400, 6, 14, 24, 17));
        Ff7BattleDamageActor neutral = new(25, 30, 30, 20, 0, 0, 0, 0, 0);
        Ff7BattleDamageAction flame = new(0x26, 0, 255) { FixedDamage = 32, AlwaysHits = true };
        Ff7BattleGuestContactContext resident = projected.GuestContactContext(1, 0, new(neutral, flame, fire), false);
        Ff7BattleGuestContactContext guest = projected.GuestContactContext(0, 1, new(neutral, flame, fire), false);
        Check((resident.TargetVitals.StatusImmunities & poison) != 0, "FFVIII attacks against a resident must carry the resident's Star Pendant immunity.");
        Check((guest.TargetVitals.StatusImmunities & Ff7NativeBattleStatuses.Reflect) == 0, "An FFVIII target must not inherit dormant accessory status protection.");

        Ff7BattleSession mixed = Create(Party(22, 22), guestSlots: new HashSet<int> { 1 });
        mixed.BindGuestVitals(new(Guid.NewGuid(), new('B', 64), 1, 1, 0, 0, 380, 400, 6, 14, 24, 17));
        Check(Flame(mixed, 1, 0).Damage == -32, "FFVIII elemental damage must heal the resident wearing Tetra Elemental.");
        Check(Flame(mixed, 0, 1).Damage == 32, "An FFVIII target must not absorb damage through dormant FFVII Tetra Elemental.");
        Ff7BattleSession resistant = Create(Party(19, byte.MaxValue));
        Check(Flame(resistant, 1, 0).Damage == 0, "Fire Ring must nullify incoming fire.");
        Ff7BattleSession armoured = Create(Party(byte.MaxValue, byte.MaxValue, armor: 25));
        Check(Flame(armoured, 1, 0).Damage == 16, "Dragon Armlet must halve incoming fire.");

        Ff7BattleSession linked = Create(Party(byte.MaxValue, byte.MaxValue, linkedPoison: true));
        Ff7BattleSnapshot queued = QueueAttack(linked.Capture());
        bool applied = false;
        for (uint seed = 1; seed <= 128 && !applied; seed++)
        {
            Ff7BattleSnapshot attempt = queued with { Random = Ff7BattleRng.BeginBattle(seed) };
            Ff7BattleSession result = Create(Party(byte.MaxValue, byte.MaxValue, linkedPoison: true), attempt);
            Ff7BattleSession control = Create(Party(byte.MaxValue, byte.MaxValue), attempt);
            RunAttack(result);
            RunAttack(control);
            applied = result.LastHit is { Source: 0, Target: 1, Damage.Missed: false } && (Actor(result, 1).Actor.Statuses & poison) != 0;
            if (applied)
            {
                Check((Actor(control, 1).Actor.Statuses & poison) == 0, "Plain Buster Sword must not confer the linked Poison status.");
                Ff7BattleSession protectedTarget = Create(Party(byte.MaxValue, 10, linkedPoison: true), attempt);
                RunAttack(protectedTarget);
                Check(protectedTarget.LastHit is { Source: 0, Target: 1, Damage.Missed: false } && (Actor(protectedTarget, 1).Actor.Statuses & poison) == 0, "Star Pendant must block the weapon's admitted status while preserving the physical hit.");
            }
        }
        Check(applied, "A native Attack must admit an original linked Added Effect + Poison weapon status roll.");
        Console.WriteLine("PASS installed native equipment combat, timed accessories and mixed-party ownership.");

        Ff7BattleDamageResult Flame(Ff7BattleSession battle, int source, int target)
        {
            Ff7BattleGuestContactContext contact = battle.GuestContactContext(source, target, new(neutral, flame, fire), false);
            Ff7BattleRng random = new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle(1));
            return Ff7NativeBattleActionResolver.ResolveGuestContact(contact.Source, contact.SourceVitals, contact.Target, contact.TargetVitals, contact.Attack, null, random).Damage;
        }

        Ff7BattleSession Create(Ff7Progress progress, Ff7BattleSnapshot? snapshot = null, IReadOnlySet<int>? guestSlots = null)
            => new(formation, progress, kernel, modifiers, 1, snapshot: snapshot, guestEquipmentSlots: guestSlots);

        Ff7Progress Party(byte firstAccessory, byte secondAccessory, bool linkedPoison = false, byte armor = 0)
        {
            return original.Progress with
            {
                Party = [0, 1, 255],
                Characters = original.Progress.Characters.Select(character =>
                {
                    if (character.Id is not (0 or 1))
                    {
                        return character;
                    }
                    byte[] record = character.NativeRecord.ToArray();
                    record[30] = character.Id == 0 ? firstAccessory : secondAccessory;
                    if (character.Id == 0)
                    {
                        record[28] = 0;
                        record[29] = armor;
                        if (linkedPoison)
                        {
                            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 30);
                            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 60);
                        }
                    }
                    return character with { NativeRecord = record };
                }).ToArray()
            };
        }
    }

    private static Ff7BattleSnapshot QueueAttack(Ff7BattleSnapshot snapshot)
    {
        Ff7BattleActorState[] actors = snapshot.Actors.Select(actor => actor with { Gauge = 0, AwaitingTurn = false }).ToArray();
        return snapshot with { Actors = actors, Queue = Ff7BattleCommandQueue.Enqueue(snapshot.Queue, new(2, 0, (byte)Ff7BattleCommand.Attack, 0, 2)) };
    }

    private static void RunAttack(Ff7BattleSession battle)
    {
        for (int tick = 0; tick < 240 && battle.LastHit is null; tick++)
        {
            battle.Advance();
        }
    }

    private static Ff7BattleActorState Actor(Ff7BattleSession battle, int slot) => battle.Actors.Single(actor => actor.Actor.Slot == slot);

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
