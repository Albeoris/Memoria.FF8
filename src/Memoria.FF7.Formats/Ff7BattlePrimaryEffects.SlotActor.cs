using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleEffectActor
{
    Angel,
    ToySoldiers,
    Mog
}

public sealed record Ff7BattlePrimarySlotActor(int Source, ushort Targets, bool Mog, Ff7BattleBraverPoint? Position = null, short Yaw = 0, short StepX = 0, short StepZ = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySlotMuzzle(Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySlotActorDraw(bool Mog, Ff7BattleBraverPoint Position, short Yaw, int Frame, int Flash = -1) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSlotActor(Ff7BattlePrimaryState state, int source, ushort targets, bool mog, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimarySlotActor(source, targets, mog) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteSlotActor(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimarySlotMuzzle muzzle)
        {
            return FireSlotMuzzle(muzzle, pass);
        }
        Ff7BattlePrimarySlotActor actor = (Ff7BattlePrimarySlotActor)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = actor.Age;
        if (age == 0)
        {
            Vector3 center = context.TargetMaskCenter!(actor.Targets);
            if (actor.Mog)
            {
                short yaw = context.ActorRotation(actor.Source).Y;
                center.Z += yaw == 2048 ? 900 : -900;
                actor = actor with { Position = Ff7BattleBraverPoint.At(center), Yaw = (short)(yaw + 2048) };
            }
            else
            {
                Vector3 joint = context.JointPoint!(actor.Source, 0);
                short yaw = (short)((double)(float)Math.Atan2(joint.X - center.X, joint.Z - center.Z) * (180 / Math.PI) * 11.377778f);
                int sine = Ff7BattleSearchScopeEffect.Sine(2048 - yaw);
                int cosine = Ff7BattleSearchScopeEffect.Sine(3072 - yaw);
                actor = actor with
                {
                    Position = new((short)(joint.X - (330 * sine >> 12)), 0, (short)(joint.Z + (330 * cosine >> 12))),
                    Yaw = yaw,
                    StepX = (short)-(45 * sine >> 12),
                    StepZ = (short)(45 * cosine >> 12)
                };
            }
        }
        Ff7BattleBraverPoint position = actor.Position!;
        short facing = actor.Yaw;
        if (actor.Mog)
        {
            if (age == 36)
            {
                facing = (short)(facing + 2048);
            }
            if (age is 21 or 29 or 37 or 44 or 50)
            {
                pass.PositionedSounds.Add(new(611, -1, 64, Point: position));
            }
            if (age == 48)
            {
                int interval = Ff7BattleCureEffect.TargetInterval(Ff7BattleCureKind.Elixir, BitOperations.PopCount(actor.Targets));
                pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Cure, actor.Targets, interval, Ff7BattleCureKind.Elixir) { Owner = actor.Owner });
                pass.PositionedSounds.Add(new(8, -1, 64, Channel: 2, Point: Ff7BattleBraverPoint.At(context.TargetMaskCenter!(actor.Targets))));
            }
        }
        else
        {
            if (age is >= 26 and < 39)
            {
                position = position with { X = (short)(position.X + actor.StepX), Z = (short)(position.Z + actor.StepZ) };
            }
            if (age is 28 or 33 or 38 or 58)
            {
                pass.PositionedSounds.Add(new((ushort)(age == 58 ? 454 : 204), -1, 64, Point: position));
            }
            if (age == 58)
            {
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, facing, 0));
                pass.Allocate(new Ff7BattlePrimarySlotMuzzle(position, Ff7BattleEffectMatrix.Scale(basis, 16384, 16384, 16384)) { Owner = actor.Owner });
            }
            if (age == 60)
            {
                for (int target = 0; target < 10; target++)
                {
                    if ((actor.Targets & 1 << target) != 0)
                    {
                        pass.Contact(target);
                        pass.Hitmarks.Add(new(target, 0x29 | (context.NextCrt() & 1) << 8));
                    }
                }
            }
        }
        int start = actor.Mog ? 7 : 5;
        int exit = actor.Mog ? 50 : 70;
        if (age >= start && age < exit)
        {
            pass.Emit(new Ff7BattlePrimarySlotActorDraw(actor.Mog, position, facing, age - start));
        }
        if (age == exit)
        {
            pass.SecondaryCallbacks.Add(new Ff7BattleReviveFade(position, facing) { Actor = actor.Mog ? Ff7BattleEffectActor.Mog : Ff7BattleEffectActor.ToySoldiers });
        }
        return age == (actor.Mog ? 50 : 75) ? null : actor with { Age = age + 1, Position = position, Yaw = facing };
    }

    private static Ff7BattlePrimarySlotMuzzle? FireSlotMuzzle(Ff7BattlePrimarySlotMuzzle muzzle, PrimaryPass pass)
    {
        // The six cursors belong to the shared effect, including spent and half-finished flashes.
        ulong cursors = pass.SlotMuzzles ?? 0x010101010101;
        for (int index = 0; index < 6; index++)
        {
            int shift = index * 8;
            int value = (byte)(cursors >> shift);
            if (value == 0)
            {
                continue;
            }
            if (value == 1)
            {
                if ((pass.Context!.NextCrt() & 1) != 0 || muzzle.Age >= 3)
                {
                    value = (1 + pass.Context.NextCrt() % 6) << 5;
                }
            }
            else
            {
                Vector3 offset = Vector3.Transform(new Vector3(index * 90 - 200, -50, -110), muzzle.Basis.Matrix);
                pass.Emit(new Ff7BattlePrimarySlotActorDraw(false, Ff7BattleBraverPoint.At(muzzle.Position.Position + offset), 0, -1, value >> 5));
                value = (value & 15) == 1 ? 0 : value + 1;
            }
            cursors = (cursors & ~(255UL << shift)) | (ulong)(byte)value << shift;
        }
        pass.SlotMuzzles = cursors;
        return muzzle.Age == 4 ? null : muzzle with { Age = muzzle.Age + 1 };
    }
}
