using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleTrailEmitter(int Actor, byte Bone, short Offset, int Color, int Decrement, byte Duration, int? Last = null, Ff7BattleBraverTrail? Previous = null) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleTrailSegment(Ff7BattleBraverTrail Edge, int Color, int Decrement, int? Next = null) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleTrailDraw(Ff7BattleBraverTrail Start, int StartColor, Ff7BattleBraverTrail End, int EndColor);

public static partial class Ff7BattleSecondaryEffects
{
    public static Ff7BattleSecondaryState ScheduleTrail(Ff7BattleSecondaryState state, int actor, ReadOnlySpan<byte> operands)
    {
        ValidateActor(actor);
        if (operands.Length != 8 || operands[6] == 0)
        {
            throw new InvalidDataException("A battle trail requires eight operands and a nonzero color divisor.");
        }
        byte bone = operands[0] == 0xFF ? (byte)0 : operands[0];
        short offset = unchecked((short)-BinaryPrimitives.ReadInt16LittleEndian(operands[1..]));
        int color = operands[3] << 10 | operands[4] << 5 | operands[5];
        int divisor = operands[6];
        int decrement = ((color & 0xFF0000) / divisor & 0xFF0000) | ((color & 0xFF00) / divisor & 0xFF00) | (color & 0xFF) / divisor;
        if (color != 0 && decrement == 0)
        {
            throw new NotSupportedException("A non-fading FFVII battle trail would retain its secondary slots indefinitely.");
        }
        return Schedule(state, new Ff7BattleTrailEmitter(actor, bone, offset, color, decrement, operands[7]));
    }

    private static Ff7BattleTrailEmitter? AdvanceTrail(Ff7BattleSecondaryCallback?[] slots, int cursor, Ff7BattleTrailEmitter emitter, Func<int, int, Vector3, Vector3> actorPoint)
    {
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(actorPoint(emitter.Actor, emitter.Bone, Vector3.Zero));
        Ff7BattleBraverPoint tip = Ff7BattleBraverPoint.At(actorPoint(emitter.Actor, emitter.Bone, new(0, 0, emitter.Offset)));
        int? last = emitter.Last;
        if (emitter.Age >= 2 && emitter.Previous is { } previous)
        {
            Append(new(Quarter(previous.Base, origin), Quarter(previous.Tip, tip)));
        }
        Ff7BattleBraverTrail sample = new(origin, tip);
        Append(sample);
        return emitter.Age + 1 >= emitter.Duration ? null : emitter with { Last = last, Previous = sample, Age = emitter.Age + 1 };

        void Append(Ff7BattleBraverTrail edge)
        {
            int index = Insert(slots, cursor, new Ff7BattleTrailSegment(edge, emitter.Color, emitter.Decrement));
            if (last is int prior && slots[prior] is Ff7BattleTrailSegment segment && prior != index)
            {
                slots[prior] = segment with { Next = index };
            }
            last = emitter.Color != 0 ? index : null;
        }

        static Ff7BattleBraverPoint Quarter(Ff7BattleBraverPoint from, Ff7BattleBraverPoint to)
        {
            return new((short)(from.X + (to.X - from.X) / 4), (short)(from.Y + (to.Y - from.Y) / 4), (short)(from.Z + (to.Z - from.Z) / 4));
        }
    }

    private static Ff7BattleTrailSegment? FadeTrail(Ff7BattleTrailSegment segment)
    {
        if (segment.Color == 0)
        {
            return null;
        }
        Ff7BattleBraverPoint origin = segment.Edge.Base;
        Ff7BattleBraverPoint tip = segment.Edge.Tip;
        Ff7BattleBraverPoint shifted = new((short)(origin.X + ((tip.X - origin.X) >> 3)), (short)(origin.Y + ((tip.Y - origin.Y) >> 3)), (short)(origin.Z + ((tip.Z - origin.Z) >> 3)));
        return segment with { Edge = new(shifted, tip), Color = Math.Max(0, segment.Color - segment.Decrement), Age = segment.Age + 1 };
    }
}
