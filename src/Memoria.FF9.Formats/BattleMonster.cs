using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

public sealed record BattleElementDefense(byte Immune, byte Absorb, byte Half, byte Weak);
public sealed record BattleIcon(byte Bone, sbyte Y, sbyte Z);
public sealed record BattleShadow(int Width, int Depth, byte Bone, byte SecondBone, int OffsetX, int OffsetZ);

/// <summary>One monster type shared by any number of active formation slots.</summary>
public sealed class BattleMonster
{
    internal const int Size = 116;

    public uint ImmuneStatuses { get; }
    public uint PermanentStatuses { get; }
    public uint InitialStatuses { get; }
    public int MaxHp { get; }
    public int MaxMp { get; }
    public int Gil { get; }
    public int Experience { get; }
    public IReadOnlyList<byte> DropItems { get; }
    public IReadOnlyList<byte> StealItems { get; }
    public int Radius { get; }
    public int ModelId { get; }
    public IReadOnlyList<int> MotionIds { get; }
    public IReadOnlyList<int> Meshes { get; }
    public int Flags { get; }
    public int AbilityPoints { get; }
    public byte Dexterity { get; }
    public byte Strength { get; }
    public byte Magic { get; }
    public byte Spirit { get; }
    public byte Trance { get; }
    public byte Capacity { get; }
    public byte MaxCapacity { get; }
    public BattleElementDefense Elements { get; }
    public byte Level { get; }
    public byte Category { get; }
    public byte HitRate { get; }
    public byte Defense { get; }
    public byte Evasion { get; }
    public byte MagicDefense { get; }
    public byte MagicEvasion { get; }
    public byte BlueMagicId { get; }
    public IReadOnlyList<byte> CameraBones { get; }
    public int DeathSoundId { get; }
    public byte PhysicalAttackIndex { get; }
    public byte MessageCount { get; }
    public IReadOnlyList<BattleIcon> Icons { get; }
    public int StartSoundId { get; }
    public BattleShadow Shadow { get; }
    public byte Card { get; }

    internal BattleMonster(ReadOnlySpan<byte> record)
    {
        ImmuneStatuses = BinaryPrimitives.ReadUInt32LittleEndian(record);
        PermanentStatuses = BinaryPrimitives.ReadUInt32LittleEndian(record[4..]);
        InitialStatuses = BinaryPrimitives.ReadUInt32LittleEndian(record[8..]);
        MaxHp = record.U16(12);
        MaxMp = record.U16(14);
        Gil = record.U16(16);
        Experience = record.U16(18);
        DropItems = record.Slice(20, 4).ToArray();
        StealItems = record.Slice(24, 4).ToArray();
        Radius = record.U16(28);
        ModelId = record.U16(30);
        int[] motions = new int[6];
        for (int i = 0; i < motions.Length; i++)
        {
            motions[i] = record.U16(32 + i * 2);
        }
        MotionIds = motions;
        Meshes = new[] { record.U16(44), record.U16(46) };
        Flags = record.U16(48);
        AbilityPoints = record.U16(50);
        Dexterity = record[52];
        Strength = record[53];
        Magic = record[54];
        Spirit = record[55];
        Trance = record[57];
        Capacity = record[58];
        MaxCapacity = record[59];
        Elements = new BattleElementDefense(record[60], record[61], record[62], record[63]);
        Level = record[64];
        Category = record[65];
        HitRate = record[66];
        Defense = record[67];
        Evasion = record[68];
        MagicDefense = record[69];
        MagicEvasion = record[70];
        BlueMagicId = record[71];
        CameraBones = record.Slice(72, 4).ToArray();
        DeathSoundId = record.U16(76);
        PhysicalAttackIndex = record[78];
        MessageCount = record[79];
        BattleIcon[] icons = new BattleIcon[6];
        for (int i = 0; i < icons.Length; i++)
        {
            icons[i] = new BattleIcon(record[80 + i], (sbyte)record[86 + i], (sbyte)record[92 + i]);
        }
        Icons = icons;
        StartSoundId = record.U16(98);
        Shadow = new BattleShadow(record.U16(100), record.U16(102), record[104], record[110], record.I16(106), record.I16(108));
        Card = record[105];
    }
}
