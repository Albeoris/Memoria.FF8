using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeLuckySevensTests
{
    public static void Run()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Lucky Sevens checks without FFVII resources.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        Ff7Progress progress = original.Progress with { Party = [0, 1, 2] };
        Ff7BattleSystemMessages messages = Ff7BattleSystemMessages.Load(installation);
        Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, systemMessages: messages, installation: installation);
        Ff7BattleSnapshot opening = Open().Capture() with { Intro = null, EquipmentOpeningProcessed = false };
        foreach (int count in new[] { 0, 1, 2, 3 })
        {
            Ff7BattleActorState[] actors = opening.Actors.Select(actor =>
            {
                int slot = actor.Actor.Slot;
                uint hp = slot >= 4 ? 999999u : slot < count ? 7777u : slot == 1 ? 7776u : 7778u;
                return actor with { Actor = actor.Actor with { HitPoints = hp, MaxHitPoints = hp }, Gauge = 123 };
            }).ToArray();
            Ff7BattleSession battle = Open(opening with { Actors = actors });
            if (count > 0)
            {
                Check(battle.ReadCommandResistanceProfile(0, new(Ff7BattleCommand.Attack, 0, 0x10, true, true)) == (0, 0), "All Lucky 7s must clear the weapon element and status operands.");
            }
            int strikes = 0;
            int hits = 0;
            int restored = 0;
            long bytes = 0;
            int ticks = 0;
            for (int tick = 0; tick < 5000; tick++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                battle.Advance(waitForCommand: true);
                bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                ticks++;
                if (battle.LastHit is { } hit && hit.Tick == battle.Tick)
                {
                    if (!hit.Damage.Missed)
                    {
                        Check(hit.Damage.Damage == 7777 && hit.Target >= 4, "A successful automatic strike did not use the installed player damage path.");
                        Check(battle.Message == messages.ReadPlainMessage(Ff7BattleSystemMessages.LuckySevens), "The native Lucky Sevens announcement is missing.");
                        hits++;
                    }
                }
                if (battle.Action is { Applied: false } action && action.StartedAt == battle.Tick)
                {
                    Check(count > 0 && action.Command is { Priority: 1, CommandId: 1, TargetMask: > 0 } && action.Command.ActorSlot == strikes % count, "Automatic strikes must use the ordinary Attack command in physical slot order.");
                    strikes++;
                    if (strikes is 1 or 37 or 64)
                    {
                        battle = Open(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(battle.Capture()))!);
                        restored++;
                        if (count == 1 && strikes == 1)
                        {
                            Ff7BattleSnapshot interrupted = battle.Capture();
                            Ff7BattleActorState owner = interrupted.Actors[0];
                            interrupted.Actors[0] = owner with { Actor = owner.Actor with { HitPoints = 7776 } };
                            Ff7BattleSession changed = Open(interrupted);
                            for (int step = 0; step < 32; step++)
                            {
                                changed.Advance(waitForCommand: true);
                            }
                            Check(changed.Capture().LuckySevensStrikes == 1 && changed.Message is null && changed.LastHit?.Damage.Damage != 7777, "Leaving 7777 HP must stop requeueing and clear the damage override.");
                        }
                    }
                }
                if (battle.Action is null && battle.Capture().Queue.Slots.All(entry => entry is null))
                {
                    break;
                }
            }
            Check(strikes == (count == 0 ? 0 : 64) && (count == 0 || hits > 0 && restored == 3), $"Expected one shared series for {count} qualifying actors, got {strikes} actions and {hits} contacts.");
            Check(battle.Actors.Where(actor => actor.Actor.Slot < 3).All(actor => actor.Gauge == 123), "Automatic attacks consumed the ordinary turn gauge.");
            Console.WriteLine($"Lucky Sevens with {count} owners, {strikes} strikes, {bytes / ticks} B per tick.");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
