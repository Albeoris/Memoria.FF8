using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeMultiHitMagicTests
{
    private const byte Comet2 = 0x2E;
    private const byte Remove = 0x1A;
    private const byte Fire = 0x1B;
    private const ushort StartingMp = 999;

    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII Comet2 and Remove: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        Ff7CharacterState cloud = initial.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record[28] = 4;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 60_000u << 8 | 0x40);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 30_000u << 8 | 0x3B);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 0x17);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(76), 0x31);
        Ff7Progress progress = initial.Progress with
        {
            Party = [0, 1, 255],
            FullCombatEnabled = true,
            Characters = initial.Progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = record } : character).ToArray()
        };
        initial = initial with { Progress = progress };
        Ff7SessionSave twoEnemies = Enter(installation, initial, formation: 300, mixed: false);
        Ff7SessionSave oneEnemy = Enter(installation, initial, formation: 302, mixed: false);
        Ff7SessionSave mixedParty = Enter(installation, initial, formation: 300, mixed: true);
        CheckComet2(installation, twoEnemies);
        CheckGroupedFire(installation, twoEnemies);
        CheckMixedComet2(installation, mixedParty);
        CheckMixedRemove(installation, mixedParty);
        CheckRemove(installation, oneEnemy, immune: true);
        CheckRemove(installation, oneEnemy, immune: false);
        Console.WriteLine("PASS installed FFVII Comet2 and Fire contact popups, MP debit, mixed targeting and Remove reward suppression");
    }

    private static Ff7SessionSave Enter(Ff7Installation installation, Ff7SessionSave initial, ushort formation, bool mixed)
    {
        using Ff7Session host = Ff7Session.Restore(installation, initial);
        host.Host.StartEncounter(new FieldHostRequest(1L << 40, host.Host.Process.Actors[0].Entity, 7, 0, new FieldBattleCommand(formation)), 0);
        if (mixed)
        {
            host.Battle!.BindGuestVitals(new(Guid.Parse("E9DFC169-D8EF-4F5C-A918-E2EB89F00EDE"), new string('1', 64), 1, 1, 0, 0, 9999, 9999, 20, 10, 10, 10));
        }
        Ff7SessionSave entry = host.Capture();
        Ff7BattleSnapshot battle = entry.Battle!;
        Ff7BattleActorState caster = battle.Actors[0];
        battle.Actors[0] = caster with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = caster.Actor with { HitPoints = 9999, MaxHitPoints = 9999, MagicPoints = StartingMp, MaxMagicPoints = StartingMp, Level = 99, Magic = 99 } };
        return entry with { Battle = battle with { Intro = null } };
    }

    private static void CheckComet2(Ff7Installation installation, Ff7SessionSave entry)
    {
        Ff7BattleSnapshot snapshot = entry.Battle!;
        Ff7BattleActorState[] actors = snapshot.Actors.Select(actor => actor.Actor.Slot < 4 ? actor : actor with { Actor = actor.Actor with { HitPoints = 9999, MaxHitPoints = 9999 } }).ToArray();
        bool splitAcrossEnemies = false;
        foreach (uint seed in new uint[] { 1, 2, 3, 4 })
        {
            using Ff7Session host = Ff7Session.Restore(installation, entry with { Battle = snapshot with { Actors = actors, Random = Ff7BattleRng.BeginBattle(seed) } });
            Ff7BattleSession battle = host.Battle!;
            Ff7BattleHit hit = Cast(battle, Comet2, 4);
            uint[] losses = battle.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => 9999u - actor.Actor.HitPoints).ToArray();
            Check(!hit.Damage.Missed && hit.Damage.Damage > 0 && battle.Action?.PendingDamagePopups is { Length: 4 } pending && pending.Sum(contact => contact.Damage.Damage) == losses.Sum(loss => (long)loss),
                $"Comet2 must capture exactly its four resolved contacts before showing popups. Seed={seed}, final hit={hit.Damage}.");
            if (seed == 1)
            {
                Check(!battle.DamagePopups().Any(), "Numerical contact must wait for the presentation release.");
                using Ff7Session cold = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(host.Capture()))!);
                var ordered = battle.Action!.PendingDamagePopups!.Value;
                int shown = 0;
                long lastTick = -1;
                for (int tick = 0; tick < 2000 && battle.Action is not null; tick++)
                {
                    battle.Advance(waitForCommand: true);
                    cold.Battle!.Advance(waitForCommand: true);
                    Check(battle.DisplayedHit == cold.Battle.DisplayedHit, "Cold continuation changed a Comet2 popup or its release time.");
                    if (battle.DisplayedHit is not { AttackId: Comet2 } displayed || displayed.Tick == lastTick)
                    {
                        continue;
                    }
                    Check(shown < ordered.Length && displayed == ordered[shown] with { Tick = displayed.Tick }, "Comet2 changed the order, targets or values of the damage rows.");
                    Check(lastTick < 0 || displayed.Tick - lastTick == 32, "Comet2 must release one damage row every eight presentation updates.");
                    Check(battle.DamagePopups().Single().Hit == displayed && cold.Battle.DamagePopups().Single().Hit == displayed, "Comet2 must display each released row once.");
                    shown++;
                    lastTick = displayed.Tick;
                }
                Check(shown == 4 && battle.Action is null && cold.Battle!.Action is null, "Comet2 must finish after four timed popups on both continuations.");
            }
            splitAcrossEnemies |= losses.All(loss => loss != 0);
        }
        Check(splitAcrossEnemies, "The original Comet2 records must choose independently among eligible enemies.");
    }

    private static void CheckGroupedFire(Ff7Installation installation, Ff7SessionSave entry)
    {
        using Ff7Session host = Ff7Session.Restore(installation, entry);
        Ff7BattleSession battle = host.Battle!;
        Cast(battle, Fire, 4, group: true);
        Check(battle.Action?.PendingDamagePopups is { Length: 2 } pending && pending.Select(hit => hit.Target).SequenceEqual(new[] { 4, 5 }), "Native All must preserve one contact on each selected enemy.");
        for (int tick = 0; tick < 2000 && battle.Capture().ReleasedDamagePopups is not { Length: 2 }; tick++)
        {
            battle.Advance(waitForCommand: true);
        }
        Check(battle.DamagePopups().Where(popup => popup.Hit.AttackId == Fire).Select(popup => popup.Hit.Target).Order().SequenceEqual(new[] { 4, 5 }), "Display both native group hits once, on their individual targets.");
    }

    private static void CheckMixedComet2(Ff7Installation installation, Ff7SessionSave entry)
    {
        bool damagedGuest = false;
        foreach (uint seed in new uint[] { 1, 2, 3, 4 })
        {
            using Ff7Session host = Ff7Session.Restore(installation, entry with { Battle = entry.Battle! with { Random = Ff7BattleRng.BeginBattle(seed) } });
            Ff7BattleSession battle = host.Battle!;
            Ff7BattleActorState guest = battle.Actors.Single(actor => actor.Actor.Slot == 1);
            Ff7BattleHit hit = Cast(battle, Comet2, 1);
            Ff7BattleActorState after = battle.Actors.Single(actor => actor.Actor.Slot == 1);
            Check(hit.Target < 2 && after.Actor.MagicPoints == 0, "An allied Comet2 cast must keep contacts on the selected side and spend only resident MP.");
            damagedGuest |= after.Actor.HitPoints < guest.Actor.HitPoints;
        }
        Check(damagedGuest, "Ordinary native Comet2 messages and contacts must apply compatible damage to a bound guest when its side is selected.");
    }

    private static void CheckMixedRemove(Ff7Installation installation, Ff7SessionSave entry)
    {
        using Ff7Session host = Ff7Session.Restore(installation, entry);
        Ff7BattleSession battle = host.Battle!;
        Ff7BattleGuestVitalsBinding binding = battle.GuestVitals!;
        Ff7BattleHit hit = Cast(battle, Remove, binding.HostSlot);
        Ff7BattleActorState guest = battle.Actors.Single(actor => actor.Actor.Slot == binding.HostSlot);
        Check(hit.Target == binding.HostSlot && hit.Damage.Damage == 0 && guest.Actor.MagicPoints == 0, "Remove must resolve its status contact on the guest without numeric damage or a guest MP charge.");
        Check(guest.Actor.HitPoints == (hit.Damage.Missed ? binding.InitialHp : 0) && !guest.RemovedFromParty && battle.GuestVitals == binding, "Remove must respect the hit result and keep party ownership on the guest.");
    }

    private static void CheckRemove(Ff7Installation installation, Ff7SessionSave entry, bool immune)
    {
        Ff7BattleSnapshot snapshot = entry.Battle!;
        if (immune)
        {
            snapshot = snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot >= 4 ? actor with { StatusProtection = Ff7NativeBattleActionResolver.Death } : actor).ToArray() };
        }
        using Ff7Session host = Ff7Session.Restore(installation, entry with { Battle = snapshot });
        Ff7BattleSession battle = host.Battle!;
        Ff7BattleActorState target = battle.Actors.Single(actor => actor.Actor.Slot >= 4);
        Ff7BattleHit hit = Cast(battle, Remove, target.Actor.Slot);
        bool removed = (battle.Capture().WithdrawnMask.GetValueOrDefault() & 1 << target.Actor.Slot) != 0;
        Ff7BattleActorState after = battle.Actors.Single(actor => actor.Actor.Slot == target.Actor.Slot);
        Check(hit.Damage.Damage == 0 && removed != immune && after.Actor.HitPoints == (immune ? target.Actor.HitPoints : 0),
            $"Remove must settle Death without numeric damage only when admitted. Protected={immune}, received={hit.Damage}, HP={after.Actor.HitPoints}, withdrawn={removed}.");
        if (immune)
        {
            Check((after.Actor.Statuses & Ff7NativeBattleActionResolver.Death) == 0 && battle.Outcome == Ff7BattleOutcome.Fighting, "An immune target survives without a withdrawal or a death fact.");
            return;
        }
        Check((after.Actor.Statuses & Ff7NativeBattleActionResolver.Death) != 0, "A removed enemy must retain the admitted Death status.");
        for (int tick = 0; tick < 2000 && battle.Outcome == Ff7BattleOutcome.Fighting; tick++)
        {
            battle.Advance(waitForCommand: true);
        }
        Check(battle.Outcome == Ff7BattleOutcome.Victory, "Removing the last enemy must complete the original encounter.");
        Ff7BattleReward reward = battle.PreviewVictory();
        Check(reward.Experience == 0 && reward.AbilityPoints == 0 && reward.Gil == 0 && reward.Items.Length == 0, "A removed enemy gives no experience, AP, gil, or loot.");
    }

    private static Ff7BattleHit Cast(Ff7BattleSession battle, byte attack, int target, bool group = false)
    {
        Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == Ff7BattleCommand.Magic && candidate.Argument == attack);
        ushort targets = group ? (ushort)(option.ValidTargets & 0x3F0) : (ushort)(1 << target);
        Check(option.UnsupportedReason is null && option.Cost > 0 && battle.Submit(0, option.Command, attack, targets, group), $"Native Magic option 0x{attack:X2} must submit through the ordinary command queue.");
        for (int tick = 0; tick < 2000; tick++)
        {
            battle.Advance(waitForCommand: true);
            if (battle.LastHit is { Source: 0 } hit && hit.AttackId == attack)
            {
                Check(battle.Actors[0].Actor.MagicPoints == StartingMp - option.Cost, $"Native Magic option 0x{attack:X2} must debit MP exactly once per cast.");
                return hit;
            }
        }
        throw new InvalidOperationException($"Native Magic option 0x{attack:X2} did not reach a contact.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
