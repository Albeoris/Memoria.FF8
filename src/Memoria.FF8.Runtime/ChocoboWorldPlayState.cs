using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

[Flags]
public enum ChocoboWorldButtons : byte
{
    None = 0,
    Action = 1,
    Right = 2,
    Left = 4,
    Down = 8,
    Up = 16
}

public enum ChocoboWorldPhase
{
    Travel, Battle, Event, WeaponChoice, Medal, Rest, Status, Victory, OpponentChoice
}

public enum ChocoboWorldOpponentChoice
{
    Accept, Decline, Waiting = 255
}

public sealed record ChocoboWorldDisplayFrame(ImmutableArray<byte> Channels, ImmutableArray<uint> Ground, byte GroundScrollParity, byte DamageDisplayAge);

/// <summary>The saved companion image and the process state needed to resume the same simulation tick.</summary>
public sealed record ChocoboWorldPlayState
{
    public required ImmutableArray<byte> World { get; init; }
    public required uint RandomSeed { get; init; }
    [JsonIgnore] public int BokoReadiness => World[47] == 3 ? Word(502) : 0;
    [JsonIgnore] public int EnemyReadiness => World[47] == 3 ? Word(510) : 0;
    [JsonIgnore] public int EnemyKind => World[47] == 3 ? CombatantKind(World[509]) : 0;
    [JsonIgnore] public int EnemyHp => World[47] == 3 ? Decimal(World[508]) : 0;
    [JsonIgnore] public int EnemyWeapon => World[47] == 3 ? Word(506) : 0;
    public int BokoMisses { get; init; }
    public int EnemyMisses { get; init; }
    public int AnimationTicks { get; init; }
    public int BokoVictoryTicks { get; init; }
    public bool PreviousFind { get; init; }
    public int IdleTicks { get; init; }
    public bool TravelAccelerated { get; init; }
    public ImmutableArray<uint>? ScrollingGround { get; init; }
    public byte GroundScrollParity { get; init; }
    public byte DamageDisplayAge { get; init; } = byte.MaxValue;
    [JsonIgnore] public ChocoboWorldPhase Phase => World[47] switch
    {
        1 or 7 => ChocoboWorldPhase.Travel,
        2 when EventKind is 5 or 8 && World[52] is 2 or 3 or 5 => ChocoboWorldPhase.WeaponChoice,
        2 => ChocoboWorldPhase.Event,
        3 => ChocoboWorldPhase.Battle,
        4 or 5 or 6 => ChocoboWorldPhase.Status,
        >= 8 and <= 16 => ChocoboWorldPhase.Rest,
        17 => ChocoboWorldPhase.Medal,
        20 => ChocoboWorldPhase.OpponentChoice,
        21 => ChocoboWorldPhase.Victory,
        _ => throw new NotSupportedException($"Unsupported companion phase {World[47]}.")
    };
    [JsonIgnore] public ChocoboWorldOpponentChoice OpponentChoice => (ChocoboWorldOpponentChoice)World[53];
    [JsonIgnore] public int BokoId => 100 * Decimal(World[13]) + Decimal(World[12]);
    [JsonIgnore] public int OpponentBokoId => 100 * Decimal(World[505]) + Decimal(World[504]);
    [JsonIgnore] public int Level => World[1] == 0 ? 100 : Decimal(World[1]);
    [JsonIgnore] public int Hp => Decimal(World[World[47] == 3 ? 500 : 2]);
    [JsonIgnore] public int MaxHp => Decimal(World[3]);
    [JsonIgnore] public int X => Word(16) >> 10;
    [JsonIgnore] public int Y => Word(18) >> 10;
    [JsonIgnore] public int Facing => World[15];
    [JsonIgnore] public int Weapon => Word(4);
    [JsonIgnore] public int OfferedWeapon => World[56] << 8 | World[57];
    [JsonIgnore] public bool OfferedWeaponSelected => World[60] != 0;
    [JsonIgnore] public int EventKind => World[48];
    [JsonIgnore] public int MedalGrid => Word(50) & 511;
    [JsonIgnore] public int StatusPage => World[54];
    [JsonIgnore] public bool EventWait => (World[0] & 128) == 0;
    [JsonIgnore] public bool MogStandby => (World[0] & 16) != 0;
    [JsonIgnore] public int MoveRange => World[7];
    [JsonIgnore] public ImmutableArray<int> ClassCounts => [Decimal(World[20]), Decimal(World[21]), Decimal(World[22]), Decimal(World[23])];
    [JsonIgnore] public int EnemyTimer => EnemyReadiness >> 10;
    [JsonIgnore] public int BokoTimer => BokoReadiness >> 10;
    [JsonIgnore] public bool AcceptsBattleInput => World[47] == 3 && World[52] == 2;
    [JsonIgnore] public ChocoboWorldButtons ExpectedDirection => (ChocoboWorldButtons)World[53];
    internal ushort Word(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(World.AsSpan(offset, 2));
    internal static int Decimal(byte bcd) => 10 * (bcd >> 4) + (bcd & 15);
    internal static byte Packed(int value) => (byte)((value / 10 << 4) + value % 10);

    internal static int? ReadinessChannel(int phase, int step) => (phase, step) switch
    {
        (2, 1) => 0,
        (3, 4 or 5 or 9 or 10 or 14 or 17 or 18) => 0,
        (3, 7 or 8 or 16) => 1,
        (>= 8 and <= 16, 1) => 0,
        (21, _) => 1,
        _ => null
    };

    internal static int CombatantKind(int flags) => (flags & 4) != 0 ? 4 : (flags & 8) != 0 ? 5 : flags & 3;

    private static bool IsPacked(byte value) => (value & 15) <= 9 && value >> 4 <= 9;

    public void Validate()
    {
        if (World.IsDefault || World.Length != 512 || World[6] > 6 || MoveRange > 5 || Facing > 3 || X >= 18 || Y >= 18 || World[45] > 3 || MaxHp == 0 || Hp > MaxHp || World[13] > 9 || BokoMisses is < 0 or > 8 || EnemyMisses is < 0 or > 8 || BokoReadiness is < 0 or > 0x27FF || EnemyReadiness is < 0 or > 0x27FF || AnimationTicks < 0 || BokoVictoryTicks is < 0 or > 45 || IdleTicks is < 0 or > 900)
        {
            throw new InvalidDataException("Invalid Chocobo World journey state.");
        }
        foreach (int offset in new int[] { 1, 2, 3, 4, 5, 12, 13, 20, 21, 22, 23 })
        {
            if (!IsPacked(World[offset]))
            {
                throw new InvalidDataException("Invalid packed decimal in Chocobo World state.");
            }
        }
        if (ScrollingGround is { } ground && (ground.IsDefault || ground.Length != 8))
        {
            throw new InvalidDataException("A scrolling Chocobo World background requires eight rows.");
        }
        if (GroundScrollParity > 1 || DamageDisplayAge is > 6 and < byte.MaxValue)
        {
            throw new InvalidDataException("Invalid Chocobo World display counters.");
        }
        _ = Phase;
        if (World[47] == 2 && (EventKind > 13 || World[49] >= 8 || World[62] > 3 || World[52] is 4 or > 7))
        {
            throw new InvalidDataException("Invalid Chocobo World encounter state.");
        }
        if (World[47] == 3 && (World[52] > 18 || World[501] > 15 || World[509] > 15 || !IsPacked(World[500]) || !IsPacked(World[508])))
        {
            throw new InvalidDataException("Invalid Chocobo World combatant state.");
        }
        if (World[47] == 17 && (World[53] is < 1 or > 9 || (World[52] >> 4) >= World[53] || (World[52] & 15) is 5 or > 7 || World.AsSpan(55, World[53]).IndexOfAnyInRange((byte)9, byte.MaxValue) >= 0))
        {
            throw new InvalidDataException("Invalid Chocobo World medal board.");
        }
        if (World[47] is >= 4 and <= 6 && (World[54] > 6 || World[52] is not (2 or 3)))
        {
            throw new InvalidDataException("Invalid Chocobo World status state.");
        }
        if (World[47] is >= 8 and <= 16 && (World[52] > 1 || World[53] > 96 || Word(54) > 900))
        {
            throw new InvalidDataException("Invalid Chocobo World rest state.");
        }
        if (World[47] == 20 && ((World[52], World[53], World[54]) is not ((0, 255, 0) or (1, 0 or 1, >= 1 and <= 8)) || !IsPacked(World[504]) || World[505] > 9))
        {
            throw new InvalidDataException("Invalid Chocobo World opponent choice.");
        }
        if (World.AsSpan(24, 16).IndexOfAnyInRange((byte)18, byte.MaxValue) >= 0 || AcceptsBattleInput && ExpectedDirection is not (ChocoboWorldButtons.Left or ChocoboWorldButtons.Right))
        {
            throw new InvalidDataException("Invalid Chocobo World map or battle input phase.");
        }
    }
}

public sealed record ChocoboWorldIdentityChange(int PreviousBokoId, uint LastPreviousRevision);

public sealed record ChocoboWorldJourney(ChocoboWorldPlayState Play, NativePocketStationState? Home, bool IsAway, ImmutableArray<byte> AssociatedMirror)
{
    public uint? DeviceId { get; init; }
    public ChocoboWorldIdentityChange? IdentityChange { get; init; }
    [JsonIgnore] public ImmutableArray<byte> NativeWorld => Play.World;

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Play);
        Play.Validate();
        Home?.Validate();
        if (IdentityChange is { } change && (change.PreviousBokoId is < 0 or > 999 || change.PreviousBokoId == Play.BokoId || change.LastPreviousRevision >= BinaryPrimitives.ReadUInt32LittleEndian(NativeWorld.AsSpan(8, 4))))
        {
            throw new InvalidDataException("Invalid Chocobo World identity change.");
        }
        if (AssociatedMirror.IsDefault || AssociatedMirror.Length != 64 || ((AssociatedMirror[0] & 2) != 0) != IsAway || Home is not null && (Home.Flags & 2) != 0)
        {
            throw new InvalidDataException("Invalid Chocobo World association.");
        }
    }
}
