using System.Numerics;
using Memoria.FF9.Events;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    int IEventHost.ReadSystem(int index)
    {
        return index switch
        {
            0 => Progress.Random.Byte(),
            1 => State.Camera,
            2 => State.UserControl ? 1 : 0,
            3 => 0,
            4 => State.CollisionAngle,
            6 => Progress.Gil,
            7 => Progress.Steps,
            8 => State.Signal,
            9 => State.Choice,
            10 => Progress.ExitX,
            11 => Progress.ExitZ,
            12 => State.ScreenX,
            13 => State.ScreenY,
            14 => State.Movie?.Frame ?? 0,
            15 => State.Movie == null ? 16 : State.Movie.Ended ? 1 : 0,
            16 => Progress.FrogCount,
            17 => Progress.TimerSeconds,
            18 => (int)Progress.CardCollection.Result,
            19 => Progress.Cards.Count,
            20 => Progress.PlaySeconds,
            21 => Progress.TimerVisible ? 1 : 0,
            22 => State.SoundPan,
            23 => State.SoundVolume,
            24 => Progress.LastBattle,
            26 => 0,
            27 => Progress.BattleResult,
            191 => Field.Id,
            >= 192 when World != null => ReadWorldParameter(World, index),
            _ => throw new NotSupportedException($"Unsupported system variable {index}.")
        };
    }

    int IEventHost.ReadObject(int id, int property)
    {
        FieldActor actor = Actor(id);
        return property switch
        {
            0 => (int)actor.Position.X,
            1 => (int)actor.Position.Y,
            2 => (int)actor.Position.Z,
            3 => actor.Direction,
            4 => actor.Flags,
            5 => id,
            6 => Machine.Find(id)?.Level ?? 0,
            7 => actor.Animation.Frame,
            _ => throw new NotSupportedException($"Unsupported field object property {property}.")
        };
    }

    void IEventHost.WriteObject(int id, int property, int value)
    {
        // Object operands are read-only. A compound assignment still leaves its
        // arithmetic result on the stack, available to the enclosing command.
        if (property is < 0 or > 7)
        {
            throw new NotSupportedException($"Unsupported field object property {property}.");
        }
    }

    int IEventHost.Evaluate(EventObject actor, int operation, int[] operands)
    {
        int value = operands[0];
        Vector3 position = Actor(actor.Id).Position;
        return operation switch
        {
            79 => (input.Buttons & ~State.LastButtons & value) != 0 ? 1 : 0,
            82 => Progress.Party.FindFieldMember(value)?.Hp ?? 0,
            83 => Progress.Party.FindFieldMember(value)?.MaxHp ?? 0,
            88 => (State.LastButtons & ~input.Buttons & value) != 0 ? 1 : 0,
            89 => (input.Buttons & value) != 0 ? 1 : 0,
            93 => (sbyte)(Angle(value - position.X, operands[1] - position.Z) >> 4),
            94 => Distance(value - position.X, operands[1] - position.Z),
            96 => Angle(Actor(value).Position.X - position.X, Actor(value).Position.Z - position.Z) >> 4,
            97 => Distance(Actor(value).Position.X - position.X, Actor(value).Position.Z - position.Z),
            100 => Progress.ItemCount(value),
            102 => Angle(value, operands[1]) >> 4,
            106 => AnimationLength(value),
            107 => Progress.Party.Contains(value) ? 1 : 0,
            109 => AddPartyMember(value),
            110 => Progress.Party.FindFieldMember(value)?.Mp ?? 0,
            111 => Progress.Party.FindFieldMember(value)?.MaxMp ?? 0,
            112 => Actor(value).Triangle,
            113 => Actor(value).Floor,
            _ => throw new NotSupportedException($"Unsupported event expression {operation}.")
        };
    }

    private int AddPartyMember(int index)
    {
        if (!Progress.Party.TryAdd(index))
        {
            return 1;
        }
        Machine.BindParty(Progress.Party.Slots);
        return 0;
    }

    private int Angle(float x, float z)
    {
        // Event bearings use integer deltas and a 10-bit octant ratio. The
        // engine discards the low four turn bits before steering toward it.
        int dx = (int)-x;
        int dz = (int)-z;
        int major = Math.Max(Math.Abs(dx), Math.Abs(dz));
        if (major == 0)
        {
            return 0;
        }
        int minor = Math.Min(Math.Abs(dx), Math.Abs(dz));
        int ratio = (int)((long)minor * 1024 / major);
        int angle = resources.AngleFromRatio(ratio);
        if (Math.Abs(dx) > Math.Abs(dz))
        {
            angle = 1024 - angle;
        }
        if (dz < 0)
        {
            angle = 2048 - angle;
        }
        return (dx <= 0 ? -angle : angle) & ~15;
    }

    private static int Distance(float x, float z)
    {
        return (int)MathF.Sqrt(x * x + z * z);
    }
}
