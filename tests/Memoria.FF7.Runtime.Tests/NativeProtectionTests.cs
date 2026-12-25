using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeProtectionTests
{
    public static void Run()
    {
        Verify(Ff7BattlePrimaryFamily.Barrier, 15, 0x2C, 94, 17, 25, 172, 9216, 17280, Ff7NativeBattleStatuses.Barrier);
        Verify(Ff7BattlePrimaryFamily.MBarrier, 16, 0x2D, 67, 16, 23, 48, 2048, 30846, Ff7NativeBattleStatuses.MagicBarrier);
        Verify(Ff7BattlePrimaryFamily.Reflect, 17, 0x2E, 72, 24, 31, 48, 1024, 13504, Ff7NativeBattleStatuses.Reflect);
        Verify(Ff7BattlePrimaryFamily.Wall, 18, null, 68, 16, 31, 64, 18432, 6144, Ff7NativeBattleStatuses.Barrier | Ff7NativeBattleStatuses.MagicBarrier);
    }

    private static void Verify(Ff7BattlePrimaryFamily family, ushort magic, ushort? item, ushort sound, int impact, int finalAge, int packetCount, int initialScale, int finalScale, uint status)
    {
        int step = family == Ff7BattlePrimaryFamily.Barrier ? 4 : 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => new(0, 1024, 0), _ => 999, () => throw new InvalidOperationException(), JointPoint: (slot, joint) => joint == 0 ? new(125 + slot * 250, -700, 900) : throw new InvalidOperationException())
        {
            BaseCollisionRadius = _ => 126
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleProtection(new(), 1, family, owner: 5);
        int draws = 0;
        Ff7BattlePrimaryProtectionDraw? last = null;
        for (int tick = 0; tick <= finalAge; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < finalAge) && state.ImpactTargets == (tick == impact ? 1 : 0), $"{family} contact or lifetime differs at {tick}.");
            foreach (Ff7BattlePrimaryProtectionDraw packet in state.Draws.Cast<Ff7BattlePrimaryProtectionDraw>())
            {
                if (draws == 0)
                {
                    Check(packet.Anchor.Position == new Ff7BattleBraverPoint(-1, -700, 900) && packet.Scale == initialScale, $"{family} did not use the unscaled target radius.");
                }
                Check(packet.Owner == 5 && packet.Start + packet.Age == tick && packet.Anchor.Family == family, $"{family} layer out of order.");
                last = packet;
                draws++;
            }
            if (tick == 18 && family == Ff7BattlePrimaryFamily.Barrier)
            {
                Ff7BattlePrimaryProtectionDraw[] packets = state.Draws.Cast<Ff7BattlePrimaryProtectionDraw>().ToArray();
                Check(packets.Select(draw => draw.Reflection).SequenceEqual(new byte[] { 0, 0, 1, 1, 3, 3, 2, 2 }), "Barrier mirrored its quadrants out of sequence.");
                Check(packets.All(draw => draw.DepthScale == 10368 && draw.Scale == 10368 && draw.Weight == 223), "The two Barrier meshes must expand and fade together.");
            }
        }
        Check(draws == packetCount && last?.Scale == finalScale && last.Weight == (family == Ff7BattlePrimaryFamily.Wall ? 15 : 31), $"Incorrect final {family} packet.");

        state = Ff7BattlePrimaryEffects.ScheduleProtection(new(), 5, family);
        for (int tick = 0; tick <= finalAge + step; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int expected = (tick == impact ? 1 : 0) | (tick == impact + step ? 4 : 0);
            Check(state.ImpactTargets == expected, $"Unexpected {family} target mask {state.ImpactTargets} at {tick}.");
        }
        Check(!state.HasCallbacks, $"{family} retained a callback.");

        int? startTick = null;
        NativeSharedEffectTests.CheckMagic(magic, item, sound, impact, Age, VerifyInstalled, step, VerifyProtection, fixedPan: step == 0 ? (byte)64 : null);

        int? Age(Ff7BattlePrimaryState primary)
        {
            if (!primary.Draws.Any(draw => draw is Ff7BattlePrimaryProtectionDraw))
            {
                startTick = null;
                return null;
            }
            // Staggered targets can still make contact after the first target's layers retire.
            startTick ??= primary.Tick;
            return primary.Tick - startTick;
        }

        void VerifyInstalled(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryProtectionDraw>().All(draw => draw.Anchor.Family == family), $"Wrong protection effect for {family}.");
        }

        void VerifyProtection(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
        {
            foreach (Ff7BattleActorState actor in battle.Actors)
            {
                if ((targets & (1 << actor.Actor.Slot)) != 0)
                {
                    Check((actor.Actor.Statuses & status) == status, $"{family} did not protect slot {actor.Actor.Slot}.");
                }
            }
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
