using System.Numerics;

namespace Memoria.Battle;

[Flags]
public enum CombatCondition : ulong
{
    None = 0,
    Death = 1UL << 0,
    Poison = 1UL << 1,
    Petrify = 1UL << 2,
    Blind = 1UL << 3,
    Silence = 1UL << 4,
    Berserk = 1UL << 5,
    Zombie = 1UL << 6,
    Sleep = 1UL << 7,
    Haste = 1UL << 8,
    Slow = 1UL << 9,
    Stop = 1UL << 10,
    Regen = 1UL << 11,
    Protect = 1UL << 12,
    Shell = 1UL << 13,
    Reflect = 1UL << 14,
    Aura = 1UL << 15,
    Curse = 1UL << 16,
    Doom = 1UL << 17,
    Invincible = 1UL << 18,
    GradualPetrify = 1UL << 19,
    Float = 1UL << 20,
    Confuse = 1UL << 21,
    Drain = 1UL << 22,
    Eject = 1UL << 23,
    Double = 1UL << 24,
    Triple = 1UL << 25,
    Defend = 1UL << 26,
    Vit0 = 1UL << 27,
    AngelWing = 1UL << 28,
    Mini = 1UL << 29,
    Venom = 1UL << 30,
    Virus = 1UL << 31,
    Trouble = 1UL << 32,
    EasyKill = 1UL << 33,
    LowHp = 1UL << 34,
    AutoLife = 1UL << 35,
    Trance = 1UL << 36,
    Heat = 1UL << 37,
    Freeze = 1UL << 38,
    Vanish = 1UL << 39,
    Jump = 1UL << 40,
    Sadness = 1UL << 41,
    Fury = 1UL << 42,
    Frog = 1UL << 43,
    Shield = 1UL << 44,
    Manipulate = 1UL << 45,
    Paralysis = 1UL << 46,
    DualDrain = 1UL << 47,
    DeathForce = 1UL << 48,
    Resist = 1UL << 49,
    LuckyGirl = 1UL << 50,
    Imprisoned = 1UL << 51,
    NearDeath = 1UL << 52
}

/// <summary>One reversible binding per native bit. Unrepresented bits belong to the owning record.</summary>
public sealed class ConditionMap
{
    private readonly CombatCondition[] decoded = new CombatCondition[64];
    private readonly ulong[] encoded = new ulong[64];

    public ConditionMap(params ReadOnlySpan<(ulong Mask, CombatCondition Condition)> entries)
    {
        foreach ((ulong mask, CombatCondition condition) in entries)
        {
            if (!BitOperations.IsPow2(mask) || !BitOperations.IsPow2((ulong)condition) || (NativeMask & mask) != 0 || (Supported & condition) != 0)
            {
                throw new ArgumentException("Each condition needs one distinct native and one distinct common bit.", nameof(entries));
            }
            decoded[BitOperations.TrailingZeroCount(mask)] = condition;
            encoded[BitOperations.TrailingZeroCount((ulong)condition)] = mask;
            NativeMask |= mask;
            Supported |= condition;
        }
    }

    public ulong NativeMask { get; }
    public CombatCondition Supported { get; }

    public CombatCondition Read(ulong native)
    {
        CombatCondition result = default;
        for (ulong bits = native & NativeMask; bits != 0; bits &= bits - 1)
        {
            result |= decoded[BitOperations.TrailingZeroCount(bits)];
        }
        return result;
    }

    public ulong Write(CombatCondition conditions)
    {
        ulong result = 0;
        for (ulong bits = (ulong)(conditions & Supported); bits != 0; bits &= bits - 1)
        {
            result |= encoded[BitOperations.TrailingZeroCount(bits)];
        }
        return result;
    }

    public ulong Merge(ulong original, CombatCondition updated, CombatCondition transferred)
    {
        return (original & ~Write(transferred)) | Write(updated & transferred);
    }
}
