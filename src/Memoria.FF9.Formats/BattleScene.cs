using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

[Flags]
public enum BattleSceneFlags : ushort
{
    None = 0,
    SpecialStart = 0x0001,
    BackAttack = 0x0002,
    NoGameOver = 0x0004,
    NoExperience = 0x0008,
    NoVictoryPose = 0x0010,
    NoEscape = 0x0020,
    NoCloseAttacks = 0x0040,
    NoMagic = 0x0080,
    ReverseAttack = 0x0100,
    FixedCamera1 = 0x0200,
    FixedCamera2 = 0x0400,
    AfterEvent = 0x0800,
    MessageEvent = 0x1000,
    FieldMusic = 0x2000
}

/// <summary>Scene tables in a version 7 battle database. Values precede all battle script changes.</summary>
public sealed record BattleScene(BattleSceneFlags Flags, IReadOnlyList<BattlePattern> Patterns, IReadOnlyList<BattleMonster> Monsters, IReadOnlyList<BattleAttack> Attacks)
{
    public static BattleScene Read(ReadOnlySpan<byte> data)
    {
        const int headerSize = 8;
        if (data.Length < headerSize)
        {
            throw new InvalidDataException("Truncated battle scene header.");
        }
        if (data[0] != 7)
        {
            throw new NotSupportedException($"Unsupported battle scene version {data[0]}.");
        }
        int patternCount = data[1];
        int monsterCount = data[2];
        int attackCount = data[3];
        BattleSceneFlags flags = (BattleSceneFlags)BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        int monsterOffset = headerSize + patternCount * BattlePattern.Size;
        int attackOffset = monsterOffset + monsterCount * BattleMonster.Size;
        if (patternCount == 0 || monsterCount == 0 || data.Length < attackOffset + attackCount * BattleAttack.Size)
        {
            throw new InvalidDataException("Missing or incomplete battle scene tables.");
        }

        BattlePattern[] patterns = new BattlePattern[patternCount];
        for (int i = 0; i < patterns.Length; i++)
        {
            patterns[i] = BattlePattern.Read(data.Slice(headerSize + i * BattlePattern.Size, BattlePattern.Size), monsterCount);
        }
        BattleMonster[] monsters = new BattleMonster[monsterCount];
        for (int i = 0; i < monsters.Length; i++)
        {
            monsters[i] = new BattleMonster(data.Slice(monsterOffset + i * BattleMonster.Size, BattleMonster.Size));
        }
        BattleAttack[] attacks = new BattleAttack[attackCount];
        for (int i = 0; i < attacks.Length; i++)
        {
            attacks[i] = BattleAttack.Read(data.Slice(attackOffset + i * BattleAttack.Size, BattleAttack.Size));
        }
        // The player reads only the counted records, even when the file has trailing data.
        return new BattleScene(flags, patterns, monsters, attacks);
    }
}

public sealed record BattlePattern(byte Rate, byte Camera, uint AbilityPoints, IReadOnlyList<BattleSpawn> Spawns)
{
    internal const int Size = 56;

    internal static BattlePattern Read(ReadOnlySpan<byte> record, int monsterCount)
    {
        int count = record[1];
        if (count is < 1 or > 4)
        {
            throw new InvalidDataException($"Invalid battle formation size {count}.");
        }
        // All four slots are stored. Only the active prefix refers to the current monster table.
        BattleSpawn[] spawns = new BattleSpawn[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> slot = record.Slice(8 + i * 12, 12);
            if (slot[0] >= monsterCount)
            {
                throw new InvalidDataException($"Battle slot {i} references missing monster type {slot[0]}.");
            }
            spawns[i] = new BattleSpawn(slot[0], slot[1], slot[2], slot.I16(4), slot.I16(6), slot.I16(8), slot.I16(10));
        }
        return new BattlePattern(record[0], record[2], BinaryPrimitives.ReadUInt32LittleEndian(record[4..]), spawns);
    }
}

public sealed record BattleSpawn(byte MonsterIndex, byte Flags, byte Pease, int X, int Y, int Z, int Rotation)
{
    public bool Targetable => (Flags & 1) != 0;
    public bool Multiple => (Flags & 2) != 0;
}

public sealed record BattleAttack(uint Command, byte Program, byte Power, byte Element, byte Rate, byte Category, byte AddedStatus, byte MpCost, byte Type, int SecondaryVisualId, int NameId)
{
    internal const int Size = 16;

    public int Cursor => (int)(Command & 15);
    public bool DefaultCursor => (Command & (1u << 4)) != 0;
    public int SubWindow => (int)(Command >> 5 & 7);
    public int VisualId => (int)(Command >> 8 & 511);
    public int SoundId => (int)(Command >> 17 & 4095);
    public bool TargetsDead => (Command & (1u << 29)) != 0;
    public bool DefaultCamera => (Command & (1u << 30)) != 0;
    public bool DefaultDead => (Command & (1u << 31)) != 0;

    internal static BattleAttack Read(ReadOnlySpan<byte> record)
    {
        return new BattleAttack(BinaryPrimitives.ReadUInt32LittleEndian(record), record[4], record[5], record[6], record[7], record[8], record[9], record[10], record[11], record.U16(12), record.U16(14));
    }
}
