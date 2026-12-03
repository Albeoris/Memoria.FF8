using System.Buffers.Binary;

namespace EvilForest.FF8;

public enum GroupKind
{
    Door,
    Area,
    Module,
    Actor,
}

public enum GroupEncoding
{
    Packed,
    BytePair,
}

public enum Storage
{
    Result,
    Byte,
    Word,
    Long,
    SavedByte,
    SavedWord,
    SavedLong,
}

internal readonly record struct Word(Opcode Opcode, int? Parameter = null)
{
    public static Word Decode(uint value)
    {
        int opcode = (int)(value >> 24);
        return opcode == 0 ? new Word((Opcode)value) : new Word((Opcode)opcode, ((int)value << 8) >> 8);
    }

    public uint Encode()
    {
        int opcode = (int)Opcode;
        if (Parameter is not int parameter)
        {
            if (opcode is < 0 or > 0x00ff_ffff)
            {
                throw new InvalidDataException($"Opcode {opcode} does not fit the unparameterized JSM encoding.");
            }
            return (uint)opcode;
        }
        if (opcode is < 1 or > 255 || parameter is < -0x80_0000 or > 0x7f_ffff)
        {
            throw new InvalidDataException($"Opcode {Opcode} or its operand {parameter} does not fit the parameterized JSM encoding.");
        }
        return (uint)(opcode << 24) | ((uint)parameter & 0x00ff_ffff);
    }

    public static int BranchTarget(int position, int displacement)
    {
        return unchecked((ushort)(position + (short)displacement));
    }
}

internal sealed record ScriptPointer(int Position, bool Callable);
internal sealed record FieldGroup(GroupKind Kind, int FirstScript, int ScriptCount);

internal sealed record JsmFile(FieldGroup[] Groups, ScriptPointer[] Scripts, ScriptPointer End, Word[] Code, GroupEncoding Encoding, int? RawAreas, int? RawDoors)
{
    public bool HasClassicOpcodeProfile => Encoding == GroupEncoding.Packed && RawAreas is null && RawDoors is null;

    public static JsmFile Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8)
        {
            throw new InvalidDataException("Incomplete JSM header.");
        }
        int scriptsOffset = BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]);
        int codeOffset = BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]);
        if (scriptsOffset < 8 || scriptsOffset % 2 != 0 || scriptsOffset > codeOffset || codeOffset > bytes.Length || (bytes.Length - codeOffset) % 4 != 0)
        {
            throw new InvalidDataException("Invalid JSM group, script or code table offset.");
        }

        int groupCount = (scriptsOffset - 8) / 2;
        int areaCount = bytes[0];
        int doorCount = bytes[1];
        if (areaCount + doorCount + bytes[2] + bytes[3] != groupCount)
        {
            areaCount = groupCount - doorCount - bytes[2] - bytes[3];
            if (areaCount < 0 && groupCount == bytes[2] + bytes[3])
            {
                areaCount = 0;
                doorCount = 0;
            }
            if (areaCount < 0 || areaCount > byte.MaxValue)
            {
                throw new InvalidDataException("The JSM group table contradicts the category counts.");
            }
        }
        GroupEncoding encoding = GroupEncoding.Packed;
        if (!DirectoryMatches(bytes, scriptsOffset, codeOffset, encoding))
        {
            encoding = GroupEncoding.BytePair;
            if (!DirectoryMatches(bytes, scriptsOffset, codeOffset, encoding))
            {
                throw new InvalidDataException("The JSM script directory matches neither native group encoding.");
            }
        }
        int[] counts = [doorCount, areaCount, bytes[2], bytes[3]];
        var groups = new List<FieldGroup>();
        int index = 8;
        foreach (GroupKind kind in Enum.GetValues<GroupKind>())
        {
            for (int count = 0; count < counts[(int)kind]; count++)
            {
                ushort group = BinaryPrimitives.ReadUInt16LittleEndian(bytes[index..]);
                int firstScript = encoding == GroupEncoding.Packed ? group >> 7 : group & 255;
                groups.Add(new FieldGroup(kind, firstScript, GroupScriptCount(group, encoding)));
                index += 2;
            }
        }
        int scriptCount = groups.Sum(group => group.ScriptCount);
        int scriptsEnd = scriptsOffset + (scriptCount + 1) * 2;
        if (scriptsEnd > codeOffset)
        {
            throw new InvalidDataException("Incomplete JSM script pointer table.");
        }
        int codeLength = (bytes.Length - codeOffset) / 4;
        if (codeLength > 65536)
        {
            throw new InvalidDataException("JSM code exceeds the original WORD address space.");
        }

        var scripts = new ScriptPointer[scriptCount];
        int previous = 0;
        for (int number = 0; number < scripts.Length; number++)
        {
            ScriptPointer script = DecodePointer(BinaryPrimitives.ReadUInt16LittleEndian(bytes[(scriptsOffset + number * 2)..]));
            if (script.Position < previous || script.Position > codeLength)
            {
                throw new InvalidDataException($"JSM script pointer {number} is outside the ordered code table.");
            }
            scripts[number] = script;
            previous = script.Position;
        }
        ScriptPointer end = DecodePointer(BinaryPrimitives.ReadUInt16LittleEndian(bytes[(scriptsEnd - 2)..]));
        if (end.Position < previous || end.Position > codeLength)
        {
            throw new InvalidDataException("JSM terminator is outside the ordered code table.");
        }

        var operations = new Word[codeLength];
        for (int position = 0; position < operations.Length; position++)
        {
            operations[position] = Word.Decode(BinaryPrimitives.ReadUInt32LittleEndian(bytes[(codeOffset + position * 4)..]));
        }
        int? rawAreas = areaCount != bytes[0] ? bytes[0] : null;
        int? rawDoors = doorCount != bytes[1] ? bytes[1] : null;
        return new JsmFile(groups.ToArray(), scripts, end, operations, encoding, rawAreas, rawDoors);
    }

    public byte[] Write()
    {
        int scriptsOffset = 8 + Groups.Length * 2;
        int scriptDataLength = (Scripts.Length + 1) * 2;
        int codeOffset = Align4(scriptsOffset + scriptDataLength);
        if (codeOffset > ushort.MaxValue || Code.Length > 65536)
        {
            throw new InvalidDataException("JSM tables are too large for their native address space.");
        }

        var bytes = new byte[codeOffset + Code.Length * 4];
        foreach (IGrouping<GroupKind, FieldGroup> groups in Groups.GroupBy(group => group.Kind))
        {
            if (groups.Count() > byte.MaxValue)
            {
                throw new InvalidDataException($"Too many {groups.Key} groups for a JSM file.");
            }
            bytes[CountOffset(groups.Key)] = (byte)groups.Count();
        }
        if (RawAreas is int rawAreas)
        {
            bytes[0] = checked((byte)rawAreas);
        }
        if (RawDoors is int rawDoors)
        {
            bytes[1] = checked((byte)rawDoors);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), (ushort)scriptsOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), (ushort)codeOffset);
        for (int index = 0; index < Groups.Length; index++)
        {
            FieldGroup group = Groups[index];
            if (group.FirstScript < 0 || group.FirstScript > (Encoding == GroupEncoding.Packed ? 511 : 255)
                || group.ScriptCount < 1 || group.ScriptCount > (Encoding == GroupEncoding.Packed ? 128 : 256))
            {
                throw new InvalidDataException($"Group {index} cannot represent its script base or script count in the native directory.");
            }
            int descriptor = Encoding == GroupEncoding.Packed
                ? (group.FirstScript << 7) | (group.ScriptCount - 1)
                : ((group.ScriptCount - 1) << 8) | group.FirstScript;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8 + index * 2), (ushort)descriptor);
        }
        for (int index = 0; index < Scripts.Length; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(scriptsOffset + index * 2), EncodePointer(Scripts[index]));
        }
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(scriptsOffset + scriptDataLength - 2), EncodePointer(End));
        for (int index = 0; index < Code.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(codeOffset + index * 4), Code[index].Encode());
        }
        return bytes;
    }

    public (int Group, int Local)[] ScriptOwners()
    {
        var owners = new (int Group, int Local)[Scripts.Length];
        int ordinal = 0;
        foreach (int group in Enumerable.Range(0, Groups.Length).OrderBy(index => Groups[index].FirstScript))
        {
            for (int local = 0; local < Groups[group].ScriptCount; local++)
            {
                owners[ordinal++] = (group, local);
            }
        }
        return owners;
    }

    public int[] NativeGroups()
    {
        return Enumerable.Range(0, Groups.Length)
            .OrderBy(index => Groups[index].Kind switch
            {
                GroupKind.Actor => 0,
                GroupKind.Door => 1,
                GroupKind.Module => 2,
                GroupKind.Area => 3,
                _ => throw new InvalidDataException("Unknown JSM group kind.")
            })
            .ToArray();
    }

    public Dictionary<(int Group, int Label), int> RequestTargets()
    {
        var targets = new Dictionary<(int Group, int Label), int>();
        var ambiguous = new HashSet<(int Group, int Label)>();
        var owners = ScriptOwners();
        for (int script = 0; script < Scripts.Length; script++)
        {
            int position = Scripts[script].Position;
            if (position < Code.Length && Code[position] is { Opcode: Opcode.LBL, Parameter: int label })
            {
                var target = (owners[script].Group, label);
                if (!targets.TryAdd(target, script))
                {
                    ambiguous.Add(target);
                }
            }
        }
        foreach (var target in ambiguous)
        {
            targets.Remove(target);
        }
        return targets;
    }

    private static bool DirectoryMatches(ReadOnlySpan<byte> bytes, int scriptsOffset, int codeOffset, GroupEncoding encoding)
    {
        int scriptCount = 0;
        for (int offset = 8; offset < scriptsOffset; offset += 2)
        {
            scriptCount += GroupScriptCount(BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]), encoding);
        }
        int scriptsEnd = scriptsOffset + (scriptCount + 1) * 2;
        if (Align4(scriptsEnd) != codeOffset)
        {
            return false;
        }
        return bytes[scriptsEnd..codeOffset].IndexOfAnyExcept((byte)0) < 0;
    }

    private static int GroupScriptCount(ushort descriptor, GroupEncoding encoding)
    {
        return (encoding == GroupEncoding.Packed ? descriptor & 127 : descriptor >> 8) + 1;
    }

    private static int Align4(int value)
    {
        return (value + 3) & ~3;
    }

    private static ScriptPointer DecodePointer(ushort value)
    {
        return new ScriptPointer(value & 0x7fff, (value & 0x8000) != 0);
    }

    private static ushort EncodePointer(ScriptPointer pointer)
    {
        if (pointer.Position is < 0 or > 0x7fff)
        {
            throw new InvalidDataException($"Script starts or ends outside the 15-bit directory at {pointer.Position}.");
        }
        return (ushort)(pointer.Position | (pointer.Callable ? 0x8000 : 0));
    }

    private static int CountOffset(GroupKind kind)
    {
        return kind switch
        {
            GroupKind.Area => 0,
            GroupKind.Door => 1,
            GroupKind.Module => 2,
            GroupKind.Actor => 3,
            _ => throw new InvalidDataException("Unknown JSM group kind.")
        };
    }
}
