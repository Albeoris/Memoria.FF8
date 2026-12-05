using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeGuardScorpionRifleTests
{
    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed Guard Scorpion Rifle: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7Progress progress = original.Progress with { Party = [0, 1, 255] };
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation formation = SceneArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path).FindFormation(324)!;
        IReadOnlyList<short> materia = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        using LgpArchive models = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(models, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        const int attacker = 4;
        const int target = 0;

        foreach ((ushort attackId, byte animation, ushort impactSound) in new (ushort, byte, ushort)[] { (0x11A, 3, 35), (0x11D, 9, 15) })
        {
            Ff7BattleSession initial = Restore(null);
            initial.BindGuestVitals(new(Guid.NewGuid(), new('A', 64), target, target, 0, 0, 400, 400, 6, 14, 24, 17));
            SceneBattleAttack rifle = initial.Data.Attacks.Single(attack => attack.Id == attackId);
            Check(initial.Data.Enemies.Single().Attacks.Single(mapping => mapping.AttackId == attackId).ActionAnimation == animation && rifle.Data.ImpactSound == impactSound, "The original Rifle action or impact row changed.");
            Ff7BattleSnapshot source = initial.Capture();
            Ff7BattleQueuedCommand command = new(2, attacker, 0x20, (ushort)rifle.Slot, 1 << target, attackId);
            Ff7BattleSession battle = Restore(source with { Queue = Ff7BattleCommandQueue.Enqueue(source.Queue, command) });
            Ff7BattleSession? cold = null;
            long? scheduled = null;
            List<long> volleys = [];
            List<ushort> sounds = [];
            for (int tick = 0; tick < 800; tick++)
            {
                long previous = battle.PresentationTick;
                battle.Advance(waitForCommand: true);
                Ff7BattleSoundReceipt[] receipts = battle.DrainSoundRequests();
                if (cold is not null)
                {
                    cold.Advance(waitForCommand: true);
                    Ff7BattleSecondaryState liveEffects = battle.SecondaryEffects!;
                    Ff7BattleSecondaryState coldEffects = cold.SecondaryEffects!;
                    Check(receipts.SequenceEqual(cold.DrainSoundRequests()) && liveEffects.DrawOrder.SequenceEqual(coldEffects.DrawOrder) && liveEffects.Muzzles.SequenceEqual(coldEffects.Muzzles), "Rifle's retained shot or sound callback changed after restoring combat state.");
                }
                if (battle.PresentationTick == previous || battle.SecondaryEffects is not { } effects)
                {
                    continue;
                }
                Ff7BattleGunEmitter[] emitters = effects.Slots.OfType<Ff7BattleGunEmitter>().ToArray();
                if (scheduled is null && emitters.Length != 0)
                {
                    Check(battle.Action?.Animation == animation && emitters.Select(emitter => emitter.Bone).SequenceEqual([9, 14]) && emitters.All(emitter => emitter is { Actor: attacker, Offset: 1300, Delay: 8, Duration: 10 }), "The original Rifle did not schedule its paired actor-joint emitters.");
                    Check(effects.Slots.OfType<Ff7BattleDelayedSoundCallback>().Single() is { Delay: 8, Sound: 16 }, "The original Rifle did not schedule its matching D8 sound.");
                    scheduled = battle.PresentationTick;
                    cold = Restore(battle.Capture());
                }
                if (effects.Muzzles.Count != 0)
                {
                    Check(effects.Muzzles is [var first, var second] && first.Origin != second.Origin && effects.Sparks.Count == 2, "Both Rifle muzzles must render at distinct original joints and each produce a ground spark.");
                    if (volleys.Count == 0)
                    {
                        Check(receipts is [{ Sound: 16 }], "Rifle must start its authored sound with its first volley.");
                    }
                    volleys.Add(battle.PresentationTick);
                }
                sounds.AddRange(receipts.Select(receipt => receipt.Sound));
                if (scheduled is not null && battle.Action is null && !effects.HasCallbacks)
                {
                    break;
                }
            }
            Check(scheduled is long start && volleys.SequenceEqual(Enumerable.Range(8, 10).Select(offset => start + offset)), "Rifle must fire two barrels per presentation callback for ten callbacks after its original delay.");
            ushort[] expectedSounds = [16, impactSound];
            Check(sounds.SequenceEqual(expectedSounds), $"Rifle {attackId:X} did not publish its original shot and impact sounds: {string.Join(',', sounds)}.");
            Check(battle.Action is null && battle.SecondaryEffects is { HasCallbacks: false } && battle.DisplayedHit is { Target: target } hit && hit.AttackId == attackId && !hit.Damage.Missed, "Rifle did not finish its callbacks and publish the selected guest's contact.");
        }

        Ff7BattleSession Restore(Ff7BattleSnapshot? snapshot) => new(formation, progress, kernel, materia, 1, requestFlags: 4, snapshot: snapshot, animations: animations);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
