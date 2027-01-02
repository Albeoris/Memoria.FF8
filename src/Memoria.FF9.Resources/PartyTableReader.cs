using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

/// <summary>Recognizes the literal table layouts in the installed player's managed metadata.
/// Constructor references mark record boundaries. No game code or constructors are invoked.</summary>
internal sealed partial class PartyTableReader(PEReader pe)
{
    private readonly MetadataReader metadata = pe.GetMetadataReader();
    private byte[] code = [];
    private int index;
    private string method = "";

    public void Open(string type, string name = ".cctor", string? afterField = null, int? parameterCount = null)
    {
        method = type + "." + name;
        TypeDefinition definition = FindType(type);
        MethodDefinitionHandle handle = definition.GetMethods().Single(m =>
        {
            MethodDefinition candidate = metadata.GetMethodDefinition(m);
            return metadata.StringComparer.Equals(candidate.Name, name) && (!parameterCount.HasValue || candidate.GetParameters().Count == parameterCount);
        });
        code = pe.GetMethodBody(metadata.GetMethodDefinition(handle).RelativeVirtualAddress).GetILBytes() ?? throw Invalid();
        index = 0;
        if (afterField is not null)
        {
            FieldDefinitionHandle field = definition.GetFields().Single(f => metadata.StringComparer.Equals(metadata.GetFieldDefinition(f).Name, afterField));
            Span<byte> marker = stackalloc byte[5];
            marker[0] = (byte)Stsfld;
            BinaryPrimitives.WriteInt32LittleEndian(marker[1..], MetadataTokens.GetToken(field));
            int position = code.AsSpan().IndexOf(marker);
            if (position < 0)
            {
                throw Invalid();
            }
            index = position + marker.Length;
        }
    }

    private TypeDefinition FindType(string name)
    {
        foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
        {
            TypeDefinition type = metadata.GetTypeDefinition(handle);
            if (metadata.StringComparer.Equals(type.Name, name))
            {
                return type;
            }
        }
        throw Invalid();
    }

    private InvalidDataException Invalid()
    {
        return new InvalidDataException($"Unsupported party table in {method} at IL offset {index:X}.");
    }

    private ReadOnlySpan<byte> Take(int size)
    {
        if (size < 0 || index < 0 || size > code.Length - index)
        {
            throw Invalid();
        }
        int start = index;
        index += size;
        return code.AsSpan(start, size);
    }

    private int Word() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    private bool Next(ILOpCode op) => index < code.Length && code[index] == (byte)op;

    public void Expect(params ILOpCode[] ops)
    {
        foreach (ILOpCode op in ops)
        {
            if ((ushort)op > byte.MaxValue && Take(1)[0] != (byte)((ushort)op >> 8))
            {
                throw Invalid();
            }
            if (Take(1)[0] != (byte)op)
            {
                throw Invalid();
            }
        }
    }

    public void ExpectLocal(byte slot)
    {
        if (Take(1)[0] != slot)
        {
            throw Invalid();
        }
    }

    public int Number()
    {
        ILOpCode opcode = (ILOpCode)Take(1)[0];
        return opcode switch
        {
            >= Ldc_i4_m1 and <= Ldc_i4_8 => (int)opcode - (int)Ldc_i4_0,
            Ldc_i4_s => (sbyte)Take(1)[0],
            Ldc_i4 => Word(),
            _ => throw Invalid()
        };
    }

    public int[] IndexedConstants(string type, string methodName, string destination, int count)
    {
        Open(type);
        Dictionary<EntityHandle, int> values = [];
        while (index < code.Length && !Next(Ret))
        {
            int value = Number();
            values.Add(Token(Stsfld), value);
        }

        Open(type, methodName);
        Span<byte> header = stackalloc byte[5];
        header[0] = (byte)Switch;
        BinaryPrimitives.WriteInt32LittleEndian(header[1..], count);
        int table = code.AsSpan().IndexOf(header);
        if (table < 0)
        {
            throw Invalid();
        }
        index = table + header.Length;
        return SwitchValues(count, () =>
        {
            Expect(Ldarg_0);
            if (!values.TryGetValue(Token(Ldsfld), out int value))
            {
                throw Invalid();
            }
            Field(Stfld, destination);
            return value;
        });
    }

    public string[] Portraits()
    {
        Open("FF9UIDataTool", "AvatarSpriteName");
        Expect(Ldarg_0, Stloc_0, Ldloc_0, Switch);
        return SwitchValues(Word(), () =>
        {
            string value = Text() ?? throw Invalid();
            Expect(Ret);
            return value;
        });
    }

    private T[] SwitchValues<T>(int count, Func<T> read)
    {
        ReadOnlySpan<byte> offsets = Take(checked(count * 4));
        int origin = index;
        T[] result = new T[count];
        for (int i = 0; i < count; i++)
        {
            index = checked(origin + BinaryPrimitives.ReadInt32LittleEndian(offsets[(i * 4)..]));
            result[i] = read();
        }
        return result;
    }

    public string? Text()
    {
        if (Next(Ldnull))
        {
            Expect(Ldnull);
            return null;
        }
        Expect(Ldstr);
        int token = Word();
        if ((token >>> 24) != 0x70)
        {
            throw Invalid();
        }
        return metadata.GetUserString(MetadataTokens.UserStringHandle(token & 0xFFFFFF));
    }

    private EntityHandle Token(ILOpCode op)
    {
        Expect(op);
        return MetadataTokens.EntityHandle(Word());
    }

    public void Field(ILOpCode op, string name)
    {
        EntityHandle token = Token(op);
        if (token.Kind != HandleKind.FieldDefinition || !metadata.StringComparer.Equals(metadata.GetFieldDefinition((FieldDefinitionHandle)token).Name, name))
        {
            throw Invalid();
        }
    }

    public void Method(ILOpCode op, string name, string? owner = null)
    {
        EntityHandle token = Token(op);
        if (token.Kind == HandleKind.MethodDefinition)
        {
            MethodDefinition member = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            TypeDefinition type = metadata.GetTypeDefinition(member.GetDeclaringType());
            if (metadata.StringComparer.Equals(member.Name, name) && (owner is null || metadata.StringComparer.Equals(type.Name, owner)))
            {
                return;
            }
        }
        else if (token.Kind == HandleKind.MemberReference && owner is null && metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)token).Name, name))
        {
            return;
        }
        throw Invalid();
    }

    public void Constructor(string type)
    {
        Method(Newobj, ".ctor", type);
    }

    private int Count()
    {
        int count = Number();
        if (count < 0 || count > code.Length)
        {
            throw Invalid();
        }
        return count;
    }

    private int ArrayLength(string? type)
    {
        int count = Count();
        EntityHandle token = Token(Newarr);
        bool match = token.Kind switch
        {
            HandleKind.TypeDefinition => type is not null && metadata.StringComparer.Equals(metadata.GetTypeDefinition((TypeDefinitionHandle)token).Name, type),
            HandleKind.TypeReference => type is not null && metadata.StringComparer.Equals(metadata.GetTypeReference((TypeReferenceHandle)token).Name, type),
            HandleKind.TypeSpecification => type is null,
            _ => false
        };
        return match ? count : throw Invalid();
    }

    public T[] Rows<T>(string? type, Func<T> read, bool constructed = true)
    {
        T[] result = new T[ArrayLength(type)];
        for (int i = 0; i < result.Length; i++)
        {
            Expect(Dup);
            if (Number() != i)
            {
                throw Invalid();
            }
            result[i] = read();
            if (constructed && type is not null)
            {
                Constructor(type);
            }
            Expect(Stelem_ref);
        }
        return result;
    }

    public int[] Values(string type = "Byte")
    {
        int count = ArrayLength(type);
        if (Next(Dup) && code.Length - index >= 2 && code[index + 1] == (byte)Ldtoken)
        {
            return Blob(count, type switch { "Byte" or "SByte" => 1, "Int32" or "UInt32" => 4, "UInt64" => 8, _ => throw Invalid() });
        }
        int[] values = new int[count];
        while (Next(Dup))
        {
            Expect(Dup);
            int position = Number();
            if ((uint)position >= count)
            {
                throw Invalid();
            }
            values[position] = Number();
            Expect(type switch { "Byte" or "SByte" => Stelem_i1, "Int32" or "UInt32" => Stelem_i4, _ => Stelem_i2 });
        }
        return values;
    }

    public Dictionary<int, (int Group, int Material)[]> ArenaMaterials()
    {
        Open("GEOTEXHEADER");
        Dictionary<int, (int, int)[]> mappings = [];
        Method(Newobj, ".ctor");
        Expect(Stloc_0, Ldloc_0);
        while (!Next(Stsfld))
        {
            int number = Number();
            int[] groups = Values("Int32");
            int[] materials = Values("Int32");
            if (groups.Length != materials.Length || !mappings.TryAdd(number, groups.Zip(materials).ToArray()))
            {
                throw Invalid();
            }
            Constructor("BGObjIndex");
            Method(Callvirt, "Add");
            Expect(Ldloc_0);
        }
        Field(Stsfld, "bgObjMappings");
        return mappings;
    }

    public NamingEntry[] NamingEntries(int slotCount)
    {
        Open("NameSettingUI");
        int[] characters = Values("Int32");
        Field(Stsfld, "idChar");
        int[] slots = Values();
        Field(Stsfld, "slot");
        Expect(Ret);
        if (characters.Length == 0 || characters.Length != slots.Length || characters.Any(character => (uint)character >= slots.Length) || slots.Any(slot => (uint)slot >= slotCount))
        {
            throw Invalid();
        }
        return characters.Select(character => new NamingEntry(character, slots[character])).ToArray();
    }

    public string[] CharacterNames(string language)
    {
        Open("FF9TextTool", "CharacterDefaultName");
        string[] languages = ["US", "UK", "JP", "GR", "FR", "IT", "ES"];
        foreach (string current in languages)
        {
            ReadOnlySpan<byte> prefix = [(byte)Ldc_i4_s, 20, (byte)Newarr];
            int offset = code.AsSpan(index).IndexOf(prefix);
            if (offset < 0)
            {
                throw Invalid();
            }
            index += offset;
            string[] names = Rows("String", () => Text() ?? throw Invalid(), constructed: false);
            if (current == language)
            {
                return names;
            }
        }
        throw Invalid();
    }

    public string[,] TextMatrix()
    {
        int rows = Count();
        int columns = Count();
        Method(Newobj, ".ctor");
        if ((long)rows * columns > code.Length)
        {
            throw Invalid();
        }
        string[,] values = new string[rows, columns];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                Expect(Dup);
                if (Number() != row || Number() != column)
                {
                    throw Invalid();
                }
                values[row, column] = Text() ?? "";
                Method(Call, "Set");
            }
        }
        return values;
    }

    public int[] ByteMatrix(int rows, int columns)
    {
        if (Count() != rows || Count() != columns)
        {
            throw Invalid();
        }
        Method(Newobj, ".ctor");
        return Blob(checked(rows * columns), 1);
    }

    private int[] Blob(int count, int width)
    {
        Expect(Dup);
        EntityHandle handle = Token(Ldtoken);
        if (handle.Kind != HandleKind.FieldDefinition)
        {
            throw Invalid();
        }
        int rva = metadata.GetFieldDefinition((FieldDefinitionHandle)handle).GetRelativeVirtualAddress();
        if (rva == 0)
        {
            throw Invalid();
        }
        Method(Call, "InitializeArray");
        BlobReader raw = pe.GetSectionData(rva).GetReader(0, checked(count * width));
        int[] values = new int[count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = width switch { 1 => raw.ReadByte(), 4 => raw.ReadInt32(), 8 => checked((int)raw.ReadUInt64()), _ => throw Invalid() };
        }
        return values;
    }

    public int[][] Menu(int tranceNone)
    {
        int rows = Count();
        int columns = Count();
        if (rows != 20 || columns is not (2 or 3))
        {
            throw Invalid();
        }
        Method(Newobj, ".ctor");
        int[] values = columns == 3 ? Blob(rows * columns, 1) : new int[rows * columns];
        while (Next(Dup))
        {
            Expect(Dup);
            int row = Number();
            int column = Number();
            if ((uint)row >= rows || (uint)column >= columns)
            {
                throw Invalid();
            }
            int value;
            if (Next(Ldsfld))
            {
                Field(Ldsfld, "FF9COMMAND_TRANCE_NONE");
                value = tranceNone;
            }
            else
            {
                value = Number();
            }
            Method(Call, "Set");
            values[row * columns + column] = value;
        }
        return values.Chunk(columns).ToArray();
    }

    public int[] CharacterIds()
    {
        Open("ff9play", "FF9Play_GetCharID");
        Expect(Ldarg_0, Stloc_0, Ldloc_0, Switch);
        int count = Word();
        ReadOnlySpan<byte> offsets = Take(checked(count * 4));
        int origin = index;
        int[] characterIds = new int[count];
        for (int i = 0; i < count; i++)
        {
            index = checked(origin + BinaryPrimitives.ReadInt32LittleEndian(offsets[(i * 4)..]));
            characterIds[i] = Number();
            Expect(Ret);
        }
        return characterIds;
    }

    public void PartySetup(bool[] available, int[] slots, out int gil)
    {
        Open("ff9play", "FF9Play_Init");
        Method(Call, "get_Common");
        Field(Ldfld, "FF9");
        Expect(Stloc_1, Ldloc_1);
        Field(Ldfld, "party");
        Expect(Stloc_2, Ldc_i4_0);
        Method(Call, "FF9Play_SetFaceDirty");
        Expect(Ldc_i4_0, Stloc_0, Br);
        Word();
        Expect(Ldloc_0);
        Method(Call, "FF9Play_New");
        Expect(Ldloc_0, Ldc_i4_1, Add, Stloc_0, Ldloc_0);
        if (Number() != available.Length)
        {
            throw Invalid();
        }
        Expect(Blt);
        Word();
        while (!Next(Ldloc_1))
        {
            int value = Number();
            if (Next(Call))
            {
                Method(Call, "FF9Play_Add");
                if ((uint)value >= available.Length)
                {
                    throw Invalid();
                }
                available[value] = true;
            }
            else
            {
                int slot = Number();
                Method(Call, "FF9Play_SetParty");
                if ((uint)value >= slots.Length || (uint)slot >= available.Length)
                {
                    throw Invalid();
                }
                slots[value] = slot;
            }
        }
        Expect(Ldloc_1);
        Field(Ldfld, "party");
        gil = Number();
        Field(Stfld, "gil");
    }
}
