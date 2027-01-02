using System.Buffers.Binary;
using System.Numerics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Memoria.FF9.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

/// <summary>Reads world controller and camera descriptors from the installed player's literal initializers.</summary>
internal sealed partial class WorldLiteralReader
{
    private readonly PEReader pe;
    private readonly MetadataReader metadata;
    private readonly TypeDefinition world;
    private readonly byte[] initializer;
    private byte[] code;
    private int cursor;

    public WorldLiteralReader(PEReader pe)
    {
        this.pe = pe;
        metadata = pe.GetMetadataReader();
        world = Type("ff9");
        code = initializer = Method(world, ".cctor");
    }

    private TypeDefinition Type(string name)
    {
        TypeDefinitionHandle handle = metadata.TypeDefinitions.Single(h => metadata.StringComparer.Equals(metadata.GetTypeDefinition(h).Name, name));
        return metadata.GetTypeDefinition(handle);
    }

    private MethodDefinitionHandle MethodHandle(TypeDefinition type, string name)
    {
        return type.GetMethods().Single(h => metadata.StringComparer.Equals(metadata.GetMethodDefinition(h).Name, name));
    }

    private byte[] Method(TypeDefinition type, string name)
    {
        MethodDefinition method = metadata.GetMethodDefinition(MethodHandle(type, name));
        return pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes() ?? throw Invalid();
    }

    private InvalidDataException Invalid()
    {
        return new InvalidDataException($"Unsupported world descriptor near IL offset {cursor:X}.");
    }

    private ReadOnlySpan<byte> Take(int length)
    {
        if (length < 0 || cursor < 0 || cursor > code.Length - length)
        {
            throw Invalid();
        }
        int first = cursor;
        cursor += length;
        return code.AsSpan(first, length);
    }

    private int Word() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    private bool Next(ILOpCode op) => (uint)cursor < code.Length && code[cursor] == (byte)op;

    private void Expect(ILOpCode op)
    {
        if (Take(1)[0] != (byte)op)
        {
            throw Invalid();
        }
    }

    private int Integer()
    {
        ILOpCode op = (ILOpCode)Take(1)[0];
        return op switch
        {
            >= Ldc_i4_m1 and <= Ldc_i4_8 => (int)op - (int)Ldc_i4_0,
            Ldc_i4_s => (sbyte)Take(1)[0],
            Ldc_i4 => Word(),
            _ => throw Invalid()
        };
    }

    private float Float()
    {
        Expect(Ldc_r4);
        float value = BitConverter.Int32BitsToSingle(Word());
        return float.IsFinite(value) ? value : throw Invalid();
    }

    private int Token(TypeDefinition type, string field)
    {
        return MetadataTokens.GetToken(type.GetFields().Single(h => metadata.StringComparer.Equals(metadata.GetFieldDefinition(h).Name, field)));
    }

    private void Find(ILOpCode op, int token)
    {
        Span<byte> marker = stackalloc byte[5];
        marker[0] = (byte)op;
        BinaryPrimitives.WriteInt32LittleEndian(marker[1..], token);
        int delta = code.AsSpan(cursor).IndexOf(marker);
        if (delta < 0)
        {
            throw Invalid();
        }
        cursor += delta + marker.Length;
    }

    public float RayStartOffset()
    {
        code = initializer;
        cursor = 0;
        Find(Stsfld, Token(world, "rayStartOffsetY"));
        cursor -= 10;
        float offset = Float();
        return offset > 0 ? offset : throw Invalid();
    }

    private void StartArray(string type)
    {
        code = initializer;
        cursor = 0;
        TypeDefinitionHandle handle = metadata.TypeDefinitions.Single(h => metadata.StringComparer.Equals(metadata.GetTypeDefinition(h).Name, type));
        Find(Newarr, MetadataTokens.GetToken(handle));
    }

    private void CheckField(string name)
    {
        Expect(Stfld);
        EntityHandle token = MetadataTokens.EntityHandle(Word());
        if (token.Kind != HandleKind.FieldDefinition || !metadata.StringComparer.Equals(metadata.GetFieldDefinition((FieldDefinitionHandle)token).Name, name))
        {
            throw Invalid();
        }
    }

    private int ReadField(string name)
    {
        Expect(Ldloc_s);
        Take(1);
        int number = Integer();
        CheckField(name);
        return number;
    }

    private void BeginRow(int row)
    {
        Expect(Dup);
        if (Integer() != row)
        {
            throw Invalid();
        }
        Expect(Newobj);
        Take(4);
        Expect(Stloc_s);
        Take(1);
    }

    private int[] Blob(string destination, int count, int width)
    {
        code = initializer;
        cursor = 0;
        Find(Stsfld, Token(world, destination));
        cursor -= 15;
        Expect(Ldtoken);
        EntityHandle token = MetadataTokens.EntityHandle(Word());
        if (token.Kind != HandleKind.FieldDefinition)
        {
            throw Invalid();
        }
        int rva = metadata.GetFieldDefinition((FieldDefinitionHandle)token).GetRelativeVirtualAddress();
        if (rva == 0)
        {
            throw Invalid();
        }
        BlobReader raw = pe.GetSectionData(rva).GetReader(0, checked(width * count));
        int[] values = new int[count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = width switch
            {
                1 => raw.ReadByte(),
                2 => raw.ReadUInt16(),
                _ => throw Invalid()
            };
        }
        return values;
    }

    public WorldMotionProfile[] Controllers()
    {
        StartArray("s_moveCHRControl");
        WorldMotionProfile[] profiles = new WorldMotionProfile[12];
        for (int i = 0; i < profiles.Length; i++)
        {
            BeginRow(i);
            int kind = ReadField("type");
            bool cliffs = ReadField("flg_gake") != 0;
            int speed = ReadField("speed_move");
            int rotation = ReadField("speed_rotation");
            int vertical = ReadField("speed_updown");
            int roll = ReadField("speed_roll");
            ReadField("speed_rollback");
            bool flying = ReadField("flg_fly") != 0;
            bool highCamera = ReadField("flg_upcam") != 0;
            int range = ReadField("fetchdist");
            int music = ReadField("music");
            int sound = ReadField("se");
            bool encounters = ReadField("encount") != 0;
            int radius = ReadField("radius");
            ReadField("camrot");
            ReadField("pad2");
            Expect(Ldloc_s);
            Take(1);
            if (Integer() != 2)
            {
                throw Invalid();
            }
            Expect(Newarr);
            Take(4);
            ulong mask = 0;
            while (Next(Dup))
            {
                Expect(Dup);
                int half = Integer();
                if (half is not (0 or 1))
                {
                    throw Invalid();
                }
                mask |= (ulong)(uint)Integer() << ((1 - half) * 32);
                Expect(Stelem_i4);
            }
            CheckField("limit");
            Expect(Ldloc_s);
            Take(1);
            Expect(Stelem_ref);
            if ((uint)kind > (uint)WorldMotionKind.Script || speed < 0 || rotation < 0 || vertical < 0 || roll < 0 || radius < 0)
            {
                throw Invalid();
            }
            profiles[i] = new WorldMotionProfile(i, (WorldMotionKind)kind, speed, rotation, vertical, roll, mask, cliffs, flying, highCamera, range, radius, encounters, music, sound);
        }

        // Camera group overrides are paired with the controller index.
        for (int i = 0; i < profiles.Length - 1; i++)
        {
            Find(Ldsfld, Token(world, "w_moveCHRControl"));
            int slot = Integer();
            Expect(Ldelem_ref);
            int camera = Integer();
            CheckField("type_cam");
            if (i == 0 && slot != 0)
            {
                i--;
                continue;
            }
            if (slot != i || (uint)camera >= 5)
            {
                throw Invalid();
            }
            profiles[i] = profiles[i] with { Camera = camera };
        }
        return profiles;
    }

    public WorldActorProfile[] Actors()
    {
        StartArray("s_moveCHRStatus");
        WorldActorProfile[] actors = new WorldActorProfile[22];
        for (int i = 0; i < actors.Length; i++)
        {
            BeginRow(i);
            int slice = ReadField("slice_type");
            int size = ReadField("shadow_size");
            int opacity = ReadField("shadow_amp");
            int fly = ReadField("flg_fly");
            int controller = ReadField("control");
            ReadField("cache");
            int bone = ReadField("shadow_bone");
            int offset = ReadField("shadow_offset");
            ReadField("id");
            foreach (string field in new[] { "slice_height", "ground_height" })
            {
                Expect(Ldloc_s);
                Take(1);
                Float();
                CheckField(field);
            }
            Expect(Ldloc_s);
            Take(1);
            Expect(Stelem_ref);
            if ((uint)slice >= 4 || (uint)controller >= 12)
            {
                throw Invalid();
            }
            actors[i] = new WorldActorProfile(controller, slice, fly, size, opacity, bone, offset);
        }
        return actors;
    }

    public WorldCameraTable Cameras()
    {
        StartArray("s_cameraPosstat");
        WorldCameraPose[] poses = new WorldCameraPose[10];
        for (int i = 0; i < poses.Length; i++)
        {
            Expect(Dup);
            if (Integer() != i)
            {
                throw Invalid();
            }
            Expect(Ldelema);
            Take(4);
            Take(2);
            Take(6);
            float perspective = CameraField("cameraPers");
            float distance = CameraField("cameraDistance");
            float height = -CameraField("cameraHight");
            float correction = -CameraField("cameraCorrect");
            float aim = -CameraField("aimHight");
            poses[i] = new WorldCameraPose(perspective, distance, height, correction, aim);
            ILOpCode local = (ILOpCode)Take(1)[0];
            if (local == Ldloc_s)
            {
                Take(1);
            }
            else if (local is < Ldloc_0 or > Ldloc_3)
            {
                throw Invalid();
            }
            Expect(Stobj);
            Take(4);
        }

        Expect(Stsfld);
        Take(4);
        if (Integer() != 5 || Integer() != 3)
        {
            throw Invalid();
        }
        Expect(Newobj);
        Take(4);
        WorldCameraChoice[] groups = new WorldCameraChoice[15];
        for (int i = 0; i < groups.Length; i++)
        {
            Expect(Dup);
            if (Integer() != i / 3 || Integer() != i % 3)
            {
                throw Invalid();
            }
            Expect(Newobj);
            Take(4);
            Expect(Stloc_s);
            Take(1);
            groups[i] = new WorldCameraChoice(ReadField("down"), ReadField("up"), ReadField("fly"));
            Expect(Ldloc_s);
            Take(1);
            Expect(Call);
            Take(4);
        }
        int[] areas = Blob("w_cameraArea2Place", 64, 1);
        if (poses.Any(pose => pose.Distance <= 0 || pose.Perspective <= 0) || areas.Any(place => (uint)place >= 3) || groups.Any(group => (uint)group.Low >= poses.Length || (uint)group.High >= poses.Length || (uint)group.Overhead >= poses.Length))
        {
            throw Invalid();
        }
        return new WorldCameraTable(poses, groups, areas);
    }

    private float CameraField(string name)
    {
        Expect(Ldloca_s);
        Take(1);
        float value = Float();
        CheckField(name);
        return value;
    }

    public WorldDestination[][] Destinations()
    {
        code = initializer;
        cursor = 0;
        Find(Stsfld, Token(world, "w_musicSet"));
        if (Integer() != 2 || Integer() != 64)
        {
            throw Invalid();
        }
        Expect(Newobj);
        Take(4);
        WorldDestination[][] maps = [new WorldDestination[64], new WorldDestination[64]];
        for (int map = 0; map < maps.Length; map++)
        {
            for (int index = 0; index < maps[map].Length; index++)
            {
                Expect(Dup);
                if (Integer() != map || Integer() != index)
                {
                    throw Invalid();
                }
                Expect(Ldloca_s);
                byte local = Take(1)[0];
                if (BinaryPrimitives.ReadUInt16BigEndian(Take(2)) != (ushort)Initobj)
                {
                    throw Invalid();
                }
                int token = Word();
                EntityHandle type = MetadataTokens.EntityHandle(token);
                if (type.Kind != HandleKind.TypeDefinition || !metadata.StringComparer.Equals(metadata.GetTypeDefinition((TypeDefinitionHandle)type).Name, "navipos"))
                {
                    throw Invalid();
                }
                int x = Coordinate("vx");
                int y = Coordinate("vy");
                int targetX = Coordinate("tx");
                int targetZ = Coordinate("ty");
                maps[map][index] = new WorldDestination(index, new Vector2(x, y), new Vector2(targetX, targetZ));
                Expect(Ldloc_s);
                if (Take(1)[0] != local)
                {
                    throw Invalid();
                }
                Expect(Call);
                Take(4);

                int Coordinate(string name)
                {
                    Expect(Ldloca_s);
                    if (Take(1)[0] != local)
                    {
                        throw Invalid();
                    }
                    int value = Integer();
                    CheckField(name);
                    return value;
                }
            }
        }
        Expect(Stsfld);
        if (Word() != Token(world, "w_naviLocationPos"))
        {
            throw Invalid();
        }
        return maps;
    }

    public WorldWeather[] Weather()
    {
        TypeDefinition weather = Type("sw_weatherColor");
        code = Method(weather, ".ctor");
        int token = Token(weather, "Color");
        cursor = 0;
        WorldWeather[] result = new WorldWeather[4];
        for (int i = 0; i < result.Length; i++)
        {
            // The player selects the third color record for each regional lighting group.
            int row = i * 4 + 2;
            Vector3 fog = Color(row, "fogDW");
            Vector3 sky = Color(row, "skyBgColor");
            Vector3 skyFog = Color(row, "skyFogColor");
            Vector3 bias = Color(row, "chrBIAS", 4096);
            result[i] = new WorldWeather(fog, sky, skyFog, bias, Field(row, "offsetX"), Field(row, "scaleY"), Field(row, "lightColorFactor"))
            {
                Ambient = Color(row, "fogUP"),
                Light0 = Color(row, "light0", 4096),
                Light1 = Color(row, "light1", 4096),
                Light2 = Color(row, "light2", 4096),
                ShadowFactor = Field(row, "fogAMP") / 4096
            };
        }
        return result;

        float Field(int row, string field) => Read(row, field, true).X;

        Vector3 Color(int row, string field, int maximum = 255) => Read(row, field, false) / maximum;

        Vector3 Read(int row, string field, bool scalar)
        {
            cursor = 0;
            int destination = Token(Type("sw_weatherColorElement"), field);
            while (cursor < code.Length)
            {
                Find(Ldfld, token);
                if ((uint)cursor >= code.Length || (code[cursor] < (byte)Ldc_i4_0 || code[cursor] > (byte)Ldc_i4))
                {
                    continue;
                }
                int index = Integer();
                if (index > row && scalar)
                {
                    // Scalar members omitted from a zero-initialized weather record retain zero.
                    return Vector3.Zero;
                }
                if (index != row)
                {
                    continue;
                }
                Expect(Ldelema);
                Take(4);
                // Scalar fields immediately store one literal. Colors construct a four-component value.
                if (Next(Ldc_r4))
                {
                    float value = Float();
                    Expect(Stfld);
                    if (Word() == destination && scalar)
                    {
                        return new Vector3(value);
                    }
                    continue;
                }
                int red = Integer();
                if (Next(Stfld))
                {
                    Expect(Stfld);
                    if (Word() == destination && scalar)
                    {
                        return new Vector3(red);
                    }
                    continue;
                }
                int green = Integer();
                int blue = Integer();
                Integer();
                Expect(Newobj);
                Take(4);
                if (Next(Call))
                {
                    Take(5);
                }
                Expect(Stfld);
                if (Word() == destination && !scalar)
                {
                    return new Vector3(red, green, blue);
                }
            }
            throw Invalid();
        }
    }

    public Dictionary<int, WorldSound> Sounds()
    {
        code = Method(world, "w_musicGetID");
        cursor = 0;
        Dictionary<int, WorldSound> sounds = [];
        ReadSwitch(0, 6, 1, 0x800000);
        ReadBranch(39, 0x800000);
        ReadSwitch(30, 13, 1, 0);
        ReadBranch(6, 0);
        ReadBranch(7, 0);
        ReadSwitch(20, 14, 2, 0);
        return sounds;

        void ReadSwitch(int first, int count, int channels, int attributes)
        {
            Find(Switch, count);
            int after = cursor + count * 4;
            int[] targets = new int[count];
            for (int i = 0; i < targets.Length; i++)
            {
                targets[i] = checked(after + Word());
            }
            int skip = -1;
            if (Next(Br))
            {
                Expect(Br);
                skip = Word() + cursor;
            }
            int resume = cursor;
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] != skip)
                {
                    cursor = targets[i];
                    ReadSound(first + i, channels, attributes);
                }
            }
            cursor = resume;
        }

        void ReadBranch(int selector, int attributes)
        {
            ReadOnlySpan<byte> prefix = [(byte)Ldloc_1, selector > 8 ? (byte)Ldc_i4_s : (byte)((int)Ldc_i4_0 + selector)];
            int offset = code.AsSpan(cursor).IndexOf(prefix);
            if (offset < 0)
            {
                throw Invalid();
            }
            cursor += offset + 1;
            if (Integer() != selector)
            {
                throw Invalid();
            }
            Expect(Conv_i8);
            Expect(Beq);
            int target = Word() + cursor;
            int resume = cursor;
            cursor = target;
            ReadSound(selector, 1, attributes);
            cursor = resume;
        }

        void ReadSound(int selector, int channels, int attributes)
        {
            if (channels == 2)
            {
                Expect(Ldloc_0);
                attributes = Integer();
                CheckField("attr");
            }

            int[] ids = new int[channels];
            for (int i = 0; i < channels; i++)
            {
                Expect(Ldloc_0);
                Expect(Ldfld);
                Take(4);
                if (Integer() != i)
                {
                    throw Invalid();
                }
                ids[i] = Integer();
                Expect(Stelem_i4);
            }
            sounds.Add(selector, new WorldSound(attributes, ids));
        }
    }

    public int[] Sink() => Blob("w_movementSinkArray", 36, 2);

    public WorldLandmarks Landmarks(PartyTableReader tables)
    {
        tables.Open("ff9", afterField: "w_worldLocDistance");
        int[] x = tables.Values("Int32");
        tables.Field(Stsfld, "w_worldLocX");
        int[] z = tables.Values("Int32");
        tables.Field(Stsfld, "w_worldLocZ");
        int[] sound = tables.Values();
        tables.Field(Stsfld, "w_worldLocSENum");
        if (x.Length != 3 || z.Length != 3 || sound.Length != 3)
        {
            throw Invalid();
        }
        WorldSoundSource[] sources = new WorldSoundSource[3];
        for (int i = 0; i < sources.Length; i++)
        {
            sources[i] = new WorldSoundSource(x[i], z[i], sound[i]);
        }
        code = initializer;
        cursor = 0;
        Find(Stsfld, Token(world, "w_effectModelRot"));
        Vector3 mill = Location("w_effectMillPos");
        Find(Stsfld, Token(world, "w_effectMillRot"));
        Vector3 twister = Location("w_effectTwisPos");
        Vector3 core = Location("w_effectLastPos");
        Vector3 storm = Location("w_effectLastPos1");
        return new WorldLandmarks(mill, twister, core, storm, sources, Blob("w_musicSet", 8, 1), tables.TreeOcclusion(core));

        Vector3 Location(string field)
        {
            Vector3 position = new(Coordinate(), Coordinate(), Coordinate());
            Expect(Newobj);
            Take(4);
            Expect(Stsfld);
            if (Word() != Token(world, field))
            {
                throw Invalid();
            }
            return position / WorldGrid.FixedPointScale;
        }

        int Coordinate()
        {
            int value = Integer();
            Expect(Call);
            Take(4);
            return value;
        }
    }

    public WorldFormTable Forms()
    {
        int[] schedule = Blob("w_worldFormDataTyming", 11, 2);
        int[] states = Blob("w_worldFormData", 77, 1);
        code = Method(world, "w_worldChangeBlockSet");
        cursor = 0;
        Find(Switch, 11);
        int origin = cursor + 11 * 4;
        int[][] groups = new int[13][];
        int call = MetadataTokens.GetToken(MethodHandle(world, "mw_worldSetFormBit"));
        for (int i = 0; i < 11; i++)
        {
            int target = origin + Word();
            int resume = cursor;
            cursor = target;
            groups[i] = ReadGroup(i);
            cursor = resume;
        }

        // Two independent bits in world event state enable the remaining groups on either disc.
        Find(Call, MetadataTokens.GetToken(MethodHandle(world, "byte_gEventGlobal")));
        foreach ((int bit, int group) in new[] { (128, 12), (64, 7) })
        {
            int offset = code.AsSpan(cursor).IndexOf((byte)And);
            if (offset < 0)
            {
                throw Invalid();
            }
            cursor += offset - (bit > sbyte.MaxValue ? 5 : 2);
            if (Integer() != bit)
            {
                throw Invalid();
            }
            Expect(And);
            Expect(Brfalse);
            Take(4);
            groups[group] = ReadGroup(group);
        }
        return new WorldFormTable(schedule, states, groups);

        int[] ReadGroup(int group)
        {
            List<int> indices = [];
            while (Next(Ldc_i4_s) || (uint)cursor < code.Length && code[cursor] >= (byte)Ldc_i4_0 && code[cursor] <= (byte)Ldc_i4_8)
            {
                int column = Integer();
                int row = Integer();
                Expect(Call);
                if (Word() != call || (uint)column >= WorldGrid.Columns || (uint)row >= WorldGrid.Rows)
                {
                    throw Invalid();
                }
                indices.Add(column + row * WorldGrid.Columns);
            }
            if (indices.Count > 0)
            {
                Expect(Ldsfld);
                if (Word() != Token(world, "w_worldFormFlag") || Integer() != group || Integer() != 1)
                {
                    throw Invalid();
                }
                Expect(Stelem_i1);
            }
            return indices.ToArray();
        }
    }
}
