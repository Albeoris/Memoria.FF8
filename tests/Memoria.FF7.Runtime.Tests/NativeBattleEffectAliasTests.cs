using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleEffectAliasTests
{
    public static void Run()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII effect aliases. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneArchive scenes = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        using LgpArchive models = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(models, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleSession Open(int formation, Ff7Progress progress, Ff7BattleSnapshot? saved) => new(scenes.FindFormation(formation)!, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: saved, animations: animations);

        Item(0x09, 2, 0x31, 15, action => action.SmokeShot?.Frame);
        Item(0x0D, 2, 390, 29, action => action.Destroyed?.Frame);
        Item(0x35, 0x10, 9, 1, action => action.Fire?.Callback);
        Item(0x3A, 0x10, 138, 12, action => action.Smog?.Frame);
        EnemyAttack(37, 0x119, 0x40, 1, 0x31, 15, action => action.SmokeShot?.Frame);
        EnemyAttack(912, 0x3C5, 0x94, 0x10, 69, 29, action => action.Cure is { Kind: Ff7BattleCureKind.Elixir } cure ? cure.Frame : null);

        void Item(ushort item, ushort mask, ushort sound, int impact, Func<Ff7BattleActionState, int?> frame)
        {
            Ff7Progress progress = original.Progress with { Party = [0, 1, 255], Inventory = [new(item, 2)] };
            Ff7BattleSnapshot ready = Open(300, progress, null).Capture() with { Intro = null };
            ready.Actors[0] = ready.Actors[0] with { AwaitingTurn = true, Gauge = ushort.MaxValue };
            Ff7BattleActorState ally = ready.Actors[1];
            if (item == 0x09)
            {
                ready.Actors[1] = ally with { Actor = ally.Actor with { Statuses = 0x4000 } };
            }
            Ff7BattleSession battle = Open(300, progress, ready);
            Check(battle.Submit(0, Ff7BattleCommand.Item, item, mask), $"Unable to use item {item:X2}.");
            Observe($"Item {item:X2}", battle, saved => Open(300, progress, saved), mask, sound, impact, frame);
            Check(battle.Capture().Inventory.Single(entry => entry.ItemId == item).Quantity == 1, $"Item {item:X2} must be spent exactly once.");
            bool applied = item switch
            {
                0x09 => (battle.Actors[1].Actor.Statuses & 0x4000) == 0,
                0x0D => (battle.Actors[1].Actor.Statuses & Ff7NativeBattleStatuses.Fury) != 0,
                0x35 => battle.Actors[2].Actor.HitPoints < ready.Actors[2].Actor.HitPoints,
                0x3A => (battle.Actors[2].Actor.Statuses & 0x04000000) != 0,
                _ => false
            };
            Check(applied, $"The shared visual handler changed the gameplay result for item {item:X2}.");
        }

        void EnemyAttack(int formation, ushort id, byte selector, ushort mask, ushort sound, int impact, Func<Ff7BattleActionState, int?> frame)
        {
            Ff7Progress progress = original.Progress;
            Ff7BattleSession initial = Open(formation, progress, null);
            SceneBattleAttack attack = initial.Data.Attacks.Single(row => row.Id == id);
            Check(attack.Data.AttackEffect == selector, $"The original selector for {id:X} has changed.");
            Ff7BattleSnapshot start = initial.Capture() with { Intro = null };
            int index = Array.FindIndex(start.Actors, actor => actor.Actor.Slot == 4);
            Ff7BattleActorState enemy = start.Actors[index];
            start.Actors[index] = enemy with { Actor = enemy.Actor with { HitPoints = 100 } };
            Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.Enqueue(start.Queue, new(2, 4, 0x20, (ushort)attack.Slot, mask, attack.Id));
            Ff7BattleSession battle = Open(formation, progress, start with { Queue = queue });
            Observe($"Enemy attack {id:X}", battle, saved => Open(formation, progress, saved), mask, sound, impact, frame);
            if (id == 0x3C5)
            {
                Check(battle.Actors[index].Actor.HitPoints > 100, "The original enemy recovery must heal its target.");
            }
        }
    }

    private static void Observe(string name, Ff7BattleSession battle, Func<Ff7BattleSnapshot, Ff7BattleSession> open, ushort mask, ushort sound, int impact, Func<Ff7BattleActionState, int?> frame)
    {
        int entries = 0;
        int contacts = 0;
        int last = -1;
        Ff7BattleSession? restored = null;
        for (int tick = 0; tick < 1200; tick++)
        {
            SceneCameraPlacement camera = battle.RenderCameraOutput;
            short projected = battle.Action is { } source ? battle.ActorProjectedScreenX(source.Command.ActorSlot) : (short)160;
            battle.Advance(waitForCommand: true);
            restored?.Advance(waitForCommand: true);
            foreach (Ff7BattleSoundReceipt request in battle.DrainSoundRequests())
            {
                if (request.Sound != sound)
                {
                    continue;
                }
                byte expected = sound switch
                {
                    0x31 => Ff7NativeBattleSound.ProjectPointPan(camera, battle.VisualPlacement(battle.Action!.Command.ActorSlot).Position),
                    138 or 390 => Ff7NativeBattleSound.ActorPan(projected),
                    _ => Ff7NativeBattleSound.ProjectPointPan(camera, battle.VisualPlacement(BitOperations.TrailingZeroCount(mask)).Position with { Y = 0 })
                };
                Check(request.Pan == expected, $"{name} used an incorrect sound pan, expected {expected}, got {request.Pan}.");
                entries++;
            }
            restored?.DrainSoundRequests();
            if (battle.Action is { } action && frame(action) is int current && current != last)
            {
                last = current;
                restored ??= open(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!);
                if (battle.PrimaryEffects is { ImpactTargets: not 0 } primary)
                {
                    Check(current == impact && primary.ImpactTargets == mask, $"{name} contacted {primary.ImpactTargets:X} at callback {current}, expected {mask:X} at {impact}.");
                    contacts++;
                }
            }
            if (last >= 0 && battle.Action is null)
            {
                break;
            }
        }
        Check(restored is not null && battle.Action is null && contacts == 1 && entries == 1, $"{name} must release after one impact and one entry sound. Last callback {last}, contacts {contacts}, sounds {entries}.");
        Check(JsonSerializer.Serialize(battle.Capture()) == JsonSerializer.Serialize(restored!.Capture()), $"{name} must finish identically after restoration during the effect.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
