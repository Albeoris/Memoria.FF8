using System.Numerics;

namespace Memoria.FF7.Formats;

public enum Ff7BattleCastingKind
{
    Limit,
    Magic,
    EnemySkill,
    Summon
}

public sealed record Ff7BattleLimitPreparationEntry(int Actor, int Bone, Ff7BattleCastingKind Kind = Ff7BattleCastingKind.Limit) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleLimitPreparationEmitter(Ff7BattleBraverPoint Position, Ff7BattleCastingKind Kind = Ff7BattleCastingKind.Limit) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleLimitPreparationMesh(Ff7BattleBraverPoint Position, Ff7BattleCastingKind Kind = Ff7BattleCastingKind.Limit) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleSummonSparkEmitter(Ff7BattleBraverPoint Position) : Ff7BattleSecondaryCallback;
public sealed record Ff7BattleSummonSpark(Ff7BattleBraverPoint Position, byte Palette, short X, short Y) : Ff7BattleSecondaryCallback
{
    public int Fraction => 4096 - Age * 512;
    public int Scale => 2560 + (-1280 * Fraction >> 12);

    public Vector3 CameraOffset(int depth)
    {
        int arc = Ff7BattleSearchScopeEffect.Sine(Fraction / 2);
        int dx = (X * Fraction >> 12) + (Y * arc >> 11);
        int dy = (Y * Fraction >> 12) + (-X * arc >> 11);
        int dz = (512 - depth) * Fraction >> 12;
        return new(dx, -dy, dz);
    }
}

public sealed record Ff7BattleLimitPreparationDraw(Ff7BattleBraverPoint Position, int Frame, Ff7BattleCastingKind Kind = Ff7BattleCastingKind.Limit)
{
    private int Phase => Kind == Ff7BattleCastingKind.EnemySkill ? 14 - Frame : Frame;
    public int TransverseScale => Kind == Ff7BattleCastingKind.Limit ? Frame * 0x600 : Phase * 0x400;
    public int VerticalScale => Kind == Ff7BattleCastingKind.Limit ? Math.Min(Frame, 8) * 0xC00 : Ff7BattleSearchScopeEffect.Sine(Phase << 7) + 4096;
    public int Transparency => (Kind == Ff7BattleCastingKind.EnemySkill ? Math.Abs(Frame - 8) : Math.Max(0, Frame - 8)) * 512;
}

public static partial class Ff7BattleSecondaryEffects
{
    public static Ff7BattleSecondaryState ScheduleE0(Ff7BattleSecondaryState state, int source, int resolvedBone)
    {
        return ScheduleCasting(state, source, resolvedBone, Ff7BattleCastingKind.Limit);
    }

    public static Ff7BattleSecondaryState ScheduleCasting(Ff7BattleSecondaryState state, int source, int resolvedBone, Ff7BattleCastingKind kind)
    {
        ValidateActor(source);
        ArgumentOutOfRangeException.ThrowIfNegative(resolvedBone);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)kind, (uint)Ff7BattleCastingKind.Summon);
        return Schedule(state, new Ff7BattleLimitPreparationEntry(source, resolvedBone, kind) { Age = 1 });
    }

    public static Ff7BattleSecondaryState ScheduleLimitPreparation(Ff7BattleSecondaryState state, Vector3 frozenSource)
    {
        return Schedule(state, new Ff7BattleLimitPreparationEmitter(Ff7BattleBraverPoint.At(frozenSource)));
    }

    private static ushort CastingSound(Ff7BattleCastingKind kind)
    {
        return kind switch
        {
            Ff7BattleCastingKind.Limit => 0x24,
            Ff7BattleCastingKind.Magic => 0x0D,
            Ff7BattleCastingKind.EnemySkill => 0x1F0,
            Ff7BattleCastingKind.Summon => 0x1E9,
            _ => throw new InvalidDataException("Unknown FFVII casting effect.")
        };
    }

    private static Ff7BattleSummonSpark CreateSummonSpark(Ff7BattleSummonSparkEmitter emitter, int random)
    {
        ReadOnlySpan<byte> palettes = [2, 7, 9, 13, 14];
        int angle = random & 4095;
        int x = Ff7BattleSearchScopeEffect.Sine(angle) * 200 >> 12;
        int y = Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 200 >> 12;
        return new(emitter.Position, palettes[(emitter.Age + 1) % 5], (short)x, (short)y);
    }
}
