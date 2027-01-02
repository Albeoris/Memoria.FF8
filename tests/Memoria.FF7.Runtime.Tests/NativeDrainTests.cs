using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeDrainTests
{
    public static void Run()
    {
        Flight(Ff7BattlePrimaryFamily.HpDrain, 7);
        Flight(Ff7BattlePrimaryFamily.MpDrain, 31);
        NativeSharedEffectTests.CheckItem(0x29, 126, 90, Age, CheckContact, setup: Prepare, finish: CheckTransfer, sourcePan: true, contactSound: 7);
        NativeSharedEffectTests.CheckItem(0x2A, 126, 90, Age, CheckContact, setup: Prepare, finish: CheckTransfer, sourcePan: true, contactSound: 31, restoresMp: true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x17, 126, 90, Age, [(532, 0x14D)], sourcePan: true, sourceContactSound: 7);
            NativeSceneEffectTests.CheckInstalled(installation, 0x41, 126, 90, Age, [(532, 0x200)], checkResult: battle => battle.LastHit is { Damage.Missed: false, Damage.Damage: > 0 } && battle.Actors[0].Actor.HitPoints == 9999, sourcePan: true, sourceContactSound: 31);
        }
    }

    private static void Flight(Ff7BattlePrimaryFamily family, ushort contact)
    {
        int calls = 0;
        int bones = 0;
        int[] counts = new int[6];
        Ff7BattlePrimaryContext context = new(ActorPoint, _ => default, _ => 999, Random, _ => 3, (slot, joint) => joint == 0 ? slot == 1 ? new(100, -500, 300) : new(2121, -320, -510) : throw new InvalidOperationException());
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleDrain(new(), 1, 0x10, family, owner: 9);
        for (int tick = 0; tick <= 110; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(9) == (tick < 110) && state.ImpactTargets == (tick == 90 ? 0x10 : 0), $"Drain changed contact or retirement at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 90 ? 1 : 0), "Drain changed the contact sound timing.");
            if (tick == 90)
            {
                Ff7BattlePrimaryPositionedSound sound = state.PositionedSounds.Single();
                Check(sound.Sound == contact && sound.Actor == 1 && sound.Point is null, "Drain projected the wrong sound source.");
            }
            foreach (Ff7BattlePrimaryDrainDraw draw in state.Draws.Cast<Ff7BattlePrimaryDrainDraw>())
            {
                counts[(int)draw.Layer]++;
                Check(draw.Family == family && draw.Owner == 9, "Drain lost the source family or owner.");
                if (draw.Layer == Ff7BattleDrainLayer.Model)
                {
                    int steps = Math.Min(20, tick);
                    Check(draw.Position == new Ff7BattleBraverPoint((short)(100 + steps * 101), (short)(-900 - steps * 11), (short)(300 - steps * 40)), "Drain rounded the flight endpoint.");
                    Check(draw.Frame == tick % 5 * 3 && draw.Scale == 12288 && draw.Weight == (tick < 20 ? tick * 12 : tick <= 51 ? 240 : (71 - tick) * 12), "Drain changed the model palette or fade.");
                }
                if (draw.Layer == Ff7BattleDrainLayer.Return && tick == 38)
                {
                    Check(draw.Position == new Ff7BattleBraverPoint(2120, -1620, -500) && draw.Scale == 256, "Drain missed its first return orb.");
                }
                if (draw.Layer == Ff7BattleDrainLayer.Return && draw.Scale == 6016 && tick is 69 or 72 or 78)
                {
                    Ff7BattleBraverPoint position = tick switch
                    {
                        69 => new(2004, -1512, -420),
                        72 => new(1312, -1911, -180),
                        _ => new(104, -1400, 300)
                    };
                    Check(draw.Position == position, $"Incorrect Drain return arc at tick {tick}.");
                }
                if (draw.Layer == Ff7BattleDrainLayer.Hit && tick == 87)
                {
                    Check(draw.Frame == 0 && draw.Scale == 8192, "Drain did not emit the original hit sprite immediately.");
                }
            }
        }
        Check(counts.SequenceEqual([71, 600, 180, 180, 570, 480]), $"Incorrect Drain layer counts {string.Join(',', counts)}.");
        Check(calls == 588 && bones == 60, $"Drain consumed {calls} random values and {bones} bone samples.");

        int Random()
        {
            calls++;
            return calls;
        }

        Vector3 ActorPoint(int slot, int bone, Vector3 offset)
        {
            Check(slot == 1 && bone == calls % 3 && offset == Vector3.Zero, "Drain must sample a random source bone.");
            bones++;
            return new(bone * 10, -250, 600);
        }
    }

    private static int? Age(Ff7BattlePrimaryState primary)
    {
        return primary.Slots.OfType<Ff7BattlePrimaryDrainController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckContact(Ff7BattleSession battle, Ff7BattlePrimaryState primary, int age)
    {
        if (age == 90)
        {
            Check(primary.Draws.OfType<Ff7BattlePrimaryDrainDraw>().Count(draw => draw.Layer == Ff7BattleDrainLayer.Hit) == 16, "Drain must show four bursts on the caster at contact.");
        }
    }

    private static void Prepare(Ff7BattleSnapshot initial, Ff7BattleCommand command, ushort item, ushort targets)
    {
        Ff7BattleActorState source = initial.Actors[0];
        initial.Actors[0] = source with { Actor = source.Actor with { HitPoints = 500, MaxHitPoints = 9999, MagicPoints = 10 } };
        int index = Array.FindIndex(initial.Actors, actor => (targets & 1 << actor.Actor.Slot) != 0);
        Ff7BattleActorState target = initial.Actors[index];
        initial.Actors[index] = target with { Actor = target.Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
    }

    private static void CheckTransfer(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        int index = Array.FindIndex(initial.Actors, actor => (targets & 1 << actor.Actor.Slot) != 0);
        Ff7BattleAiActor source = battle.Actors[0].Actor;
        Ff7BattleAiActor target = battle.Actors[index].Actor;
        bool mp = battle.Capture().Inventory.Single().ItemId == 0x2A;
        if (mp)
        {
            Check(source.MagicPoints > 10 && source.MagicPoints - 10 == 999 - target.MagicPoints && source.HitPoints == 500 && target.HitPoints == initial.Actors[index].Actor.HitPoints, "MP Drain must transfer only MP.");
        }
        else
        {
            Check(source.HitPoints > 500 && source.HitPoints - 500 == initial.Actors[index].Actor.HitPoints - target.HitPoints && source.MagicPoints == 10 && target.MagicPoints == 999, "HP Drain must transfer only HP.");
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
