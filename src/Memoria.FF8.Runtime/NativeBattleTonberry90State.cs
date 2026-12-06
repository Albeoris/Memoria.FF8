using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattlePackedMatrix32([property: JsonRequired] ImmutableArray<byte> Bytes, [property: JsonRequired] ImmutableArray<bool> Known)
{
    public static NativeBattlePackedMatrix32 FromMatrix(NativeBattleActionMatrix matrix, ushort? padding)
    {
        byte[] bytes = new byte[32];
        bool[] known = new bool[32];
        WriteMatrix(matrix, padding, bytes, known);
        return new(ImmutableCollectionsMarshal.AsImmutableArray(bytes), ImmutableCollectionsMarshal.AsImmutableArray(known));
    }

    internal static void WriteMatrix(NativeBattleActionMatrix matrix, ushort? padding, Span<byte> bytes, Span<bool> known)
    {
        matrix.Validate();
        known.Fill(true);
        for (int index = 0; index < 9; index++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes[(index * 2)..], matrix.Rotation[index]);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(bytes[18..], padding.GetValueOrDefault());
        if (padding is null)
        {
            known[18] = false;
            known[19] = false;
        }
        BinaryPrimitives.WriteInt32LittleEndian(bytes[20..], matrix.X);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[24..], matrix.Y);
        BinaryPrimitives.WriteInt32LittleEndian(bytes[28..], matrix.Z);
    }

    public NativeBattleActionMatrix ReadMatrix()
    {
        Validate();
        return ReadMatrix(Bytes.AsSpan(), Known.AsSpan());
    }

    internal static NativeBattleActionMatrix ReadMatrix(ReadOnlySpan<byte> bytes, ReadOnlySpan<bool> known)
    {
        if (bytes.Length != 32 || known.Length != 32)
        {
            throw new InvalidDataException("Native packed matrix requires its complete raw bytes and knownness.");
        }
        for (int index = 0; index < 32; index++)
        {
            if (index is not (18 or 19) && !known[index])
            {
                throw new NotSupportedException("Native matrix consumer requires its actual rotation and translation bytes.");
            }
        }
        short[] rotation = new short[9];
        for (int index = 0; index < rotation.Length; index++)
        {
            rotation[index] = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(index * 2));
        }
        return new(ImmutableCollectionsMarshal.AsImmutableArray(rotation), BinaryPrimitives.ReadInt32LittleEndian(bytes[20..]), BinaryPrimitives.ReadInt32LittleEndian(bytes[24..]), BinaryPrimitives.ReadInt32LittleEndian(bytes[28..]), 4096);
    }

    public void Validate()
    {
        if (Bytes.IsDefault || Bytes.Length != 32 || Known.IsDefault || Known.Length != 32)
        {
            throw new InvalidDataException("Native packed matrix requires its complete raw bytes and knownness.");
        }
    }
}

public sealed partial record NativeBattleTonberry90State([property: JsonRequired] NativeBattleEffectArena Globals, [property: JsonRequired] uint? DirectorAddress1547168)
{
    public const uint GlobalAddress = 0x259EEA8;
    public const int GlobalLength = 0x5EF0;

    public static NativeBattleTonberry90State FromColdProcess() => new(NativeBattleEffectArena.Clear(), 0x25A3DF0) { CameraAddress1547510 = 0x25A3D00 };

    public void Validate()
    {
        Globals.Validate();
        Globals.ValidateExtent(GlobalLength);
        if (CreatureModelState is { } model && (model.TaskAddress == 0 || model.ResourceAddress == 0 || model.DecodedPose is { Bones.IsDefault: true }))
        {
            throw new InvalidDataException("Native Tonberry creature requires its actual initialized model identity and decoded pose bytes.");
        }
        if (Io is { } io)
        {
            if (io.Script.IsDefault || io.Script.Length != 0x40)
            {
                throw new InvalidDataException("Native Tonberry IO requires its complete retained script.");
            }
            io.Banks?.Validate();
        }
    }

    public NativeBattleTonberry90IoState? Io { get; init; }
    public uint? CameraAddress1547510 { get; init; }
    public byte[] Read(uint address, int length) => Globals.Read(Offset(address, length), length);
    public NativeBattleTonberry90State Write(uint address, ReadOnlySpan<byte> bytes)
    {
        Globals.Write(Offset(address, bytes.Length), bytes);
        return this;
    }
    public uint ReadDword(uint address) => BinaryPrimitives.ReadUInt32LittleEndian(Globals.Read(Offset(address, 4), 4));
    public ushort ReadWord(uint address) => BinaryPrimitives.ReadUInt16LittleEndian(Globals.Read(Offset(address, 2), 2));
    public NativeBattleTonberry90State WriteDword(uint address, uint value)
    {
        Span<byte> encoded = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(encoded, value);
        Globals.Write(Offset(address, 4), encoded);
        return this;
    }

    private static int Offset(uint address, int length)
    {
        if (address < GlobalAddress || length < 0 || length > GlobalLength || (ulong)address - GlobalAddress > (uint)(GlobalLength - length))
        {
            throw new InvalidDataException("Native Tonberry global access leaves its addressed process owner.");
        }
        return checked((int)(address - GlobalAddress));
    }
}

public sealed partial record NativeBattleEffectMemory
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleTonberry90State? Tonberry90
    {
        get => effectState.Tonberry90;
        init => effectState = effectState with { Tonberry90 = value };
    }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattlePackedMatrix32? SharedEffectView2793E58
    {
        get => effectState.SharedEffectView2793E58;
        init => effectState = effectState with { SharedEffectView2793E58 = value };
    }
}

public sealed record NativeBattleTonberry90Frame(NativeBattleEffectMemory Memory, NativeBattleOriginalEffectState Effect, NativeCrtRandomState Random);
public sealed record NativeBattleTonberry90TaskStep(NativeBattleTonberry90Frame Frame, bool Complete);
public sealed record NativeBattleTonberry90Inputs(NativeBattleActionPacketsState Packets, NativeBattlePackedMatrix32 CameraMatrix, Func<BattleModelOwner, NativeBattleGraphicsModel> ReadModel, Func<BattleModelOwner, NativeBattlePoseSource> ReadPoseSource, Func<NativeBattleTonberry90Frame, uint, NativeBattleTonberry90Frame> InitializeTarget, Func<NativeBattleTonberry90Frame, uint, NativeBattleTonberry90TaskStep> AdvanceLeaf, Func<NativeBattleTonberry90Frame, BattleContactOccurrence, NativeBattleTonberry90Frame> ApplyContact, Func<NativeBattleTonberry90Frame, NativeBattleChoco97Operation, NativeBattleTonberry90Frame> Execute)
{
    public Func<BattleModelOwner, NativeBattleEffectActorGeometry?>? ReadForeign { get; init; }
}
