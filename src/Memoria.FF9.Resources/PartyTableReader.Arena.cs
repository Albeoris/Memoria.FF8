using System.Buffers.Binary;
using System.Numerics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

/// <summary>Extracts the installed arena controller's literal properties. Branches
/// identify groups of records. None of the player code is invoked.</summary>
internal sealed partial class PartyTableReader
{
    private void Locate(ReadOnlySpan<byte> prefix)
    {
        int relative = code.AsSpan(index).IndexOf(prefix);
        if (relative < 0)
        {
            throw Invalid();
        }
        index += relative;
    }

    private float FloatValue()
    {
        Expect(Ldc_r4);
        float value = BitConverter.Int32BitsToSingle(Word());
        return float.IsFinite(value) ? value : throw Invalid();
    }

    private void LocateField(ILOpCode operation, string name, string owner = "battlebg")
    {
        TypeDefinition type = FindType(owner);
        FieldDefinitionHandle field = type.GetFields().Single(handle => metadata.StringComparer.Equals(metadata.GetFieldDefinition(handle).Name, name));
        Span<byte> match = stackalloc byte[5];
        match[0] = (byte)operation;
        BinaryPrimitives.WriteInt32LittleEndian(match[1..], MetadataTokens.GetToken(field));
        Locate(match);
        Field(operation, name);
    }

    private void LocateCall(string type, string name)
    {
        MethodDefinitionHandle method = FindType(type).GetMethods().Single(handle => metadata.StringComparer.Equals(metadata.GetMethodDefinition(handle).Name, name));
        Span<byte> match = stackalloc byte[5];
        match[0] = (byte)Call;
        BinaryPrimitives.WriteInt32LittleEndian(match[1..], MetadataTokens.GetToken(method));
        Locate(match);
        Method(Call, name, type);
    }

    private void Branch(ILOpCode operation)
    {
        Expect(operation);
        int delta = Word();
        if ((uint)(index + delta) >= code.Length)
        {
            throw Invalid();
        }
    }

    private string NextString()
    {
        Locate([(byte)Ldstr]);
        return Text() ?? throw Invalid();
    }

    private float Scalar()
    {
        Locate([(byte)Ldloca_s, 5, (byte)Ldc_r4]);
        Take(2);
        float value = FloatValue();
        Token(Stfld);
        return value;
    }

    private Vector3 Anchor()
    {
        return new Vector3(Scalar(), -Scalar(), Scalar());
    }

    private float ClockValue()
    {
        Locate([(byte)Ldloc_s, 11, (byte)Ldc_r4]);
        Take(2);
        return FloatValue();
    }

    public ArenaProfiles ReadArenaProfiles()
    {
        ArenaProfiles profile = new();
        ReadArenaScroll(profile);
        Open("battlebg", "SetDefaultShader");
        Locate([(byte)Ldc_i4_s, 16, (byte)Newarr]);
        profile.NativeScale.UnionWith(Values("Int32"));
        Locate([(byte)Ldloc_0, (byte)Ldc_r4]);
        Expect(Ldloc_0);
        profile.ExpandedScale = FloatValue();
        if (FloatValue() != profile.ExpandedScale || FloatValue() != profile.ExpandedScale)
        {
            throw Invalid();
        }

        Open("battlebg", "nf_InitBattleBG");
        LocateField(Ldsfld, "nf_BbgNumber");
        int arena = Number();
        Branch(Bne_un);
        Expect(Ldloc_2);
        int part = Number();
        Branch(Bne_un);
        profile.SpecialObject = (arena, part, NextString());

        Open("battlebg", "SetMaterailShader");
        for (int i = 0; i < 2; i++)
        {
            List<(int Arena, string Group, int Material)> keys = [];
            do
            {
                LocateField(Ldsfld, "nf_BbgNumber");
                int id = Number();
                Branch(Bne_un);
                Expect(Ldloc_2);
                int material = Next(Brtrue) ? 0 : Number();
                Branch(Next(Brtrue) ? Brtrue : Bne_un);
                Expect(Ldarg_1);
                string group = Text() ?? throw Invalid();
                Method(Callvirt, "Contains");
                keys.Add((id, group, material));
                if (!Next(Brtrue))
                {
                    break;
                }
                Branch(Brtrue);
            }
            while (true);
            Branch(Brfalse);
            Expect(Ldloc_3);
            string shader = Text() ?? throw Invalid();
            foreach (var key in keys)
            {
                profile.Materials.Add(key, shader);
            }
        }

        Open("battlebg", "nf_BattleBG");
        Locate([(byte)Stloc_s, 14, (byte)Ldloc_s, 14]);
        Take(2);
        (int dome, int rings) = TrackRange();
        (int hanging, int floating) = TrackRange();
        int sparks = TrackKey();
        int pendulum = TrackKey();
        Branch(Br);
        profile.Motion.Add((pendulum, 0), Pendulum(false));

        for (int i = 0; i < 3; i++)
        {
            float roll = i == 1 ? 0 : ClockValue();
            float yaw = i == 1 ? 0 : ClockValue();
            float phase = i == 1 ? 0 : ClockValue();
            float speed;
            if (i == 1)
            {
                speed = ClockValue();
            }
            else
            {
                Expect(Add);
                speed = FloatValue();
            }
            float scale = WaveArgument();
            float x = Scalar();
            Expect(Ldloca_s);
            ExpectLocal(5);
            int y = Number();
            Expect(Ldloc_2);
            int divisor = Number();
            Expect(Div, Add, Conv_r4);
            Token(Stfld);
            Vector3 center = new(x, -y, Scalar());
            int direction = i == 0 ? -1 : 1;
            int start = i == 0 ? 4095 : 0;
            profile.Motion.Add((floating, i), new ArenaMotion(center, start, start, yaw * direction, roll * direction)
            {
                WaveRate = speed,
                WaveScale = scale,
                WavePhase = phase,
                HeightDivisor = divisor
            });
        }
        profile.Motion.Add((hanging, 0), Pendulum(true));
        Locate([(byte)Ldloc_s, 11, (byte)Conv_i4]);
        Take(3);
        int period = Number();
        profile.Motion.Add((dome, 0), new ArenaMotion(Vector3.Zero, YawRate: 1f / period));

        Locate([(byte)Ldc_i4_2, (byte)Mul, (byte)Neg, (byte)Conv_r4]);
        int multiplier = -Number();
        float spin = ClockValue() * multiplier;
        profile.Motion.Add((rings, 0), new ArenaMotion(Anchor(), RollRate: spin, PerFrame: true));
        float orbit = ClockValue() * multiplier;
        Locate([(byte)Ldloca_s, 4, (byte)Ldc_r4]);
        Take(2);
        float tilt = FloatValue();
        profile.Motion.Add((rings, 1), new ArenaMotion(Anchor(), Roll: tilt, YawRate: orbit, PerFrame: true, Inverse: true));
        for (int i = 0; i < 2; i++)
        {
            LocateField(Ldsfld, "nf_BbgTick");
            int offset = 0;
            if (i == 0)
            {
                offset = Number();
                Expect(Add);
            }
            int interval = Number();
            Expect(And);
            Branch(Brtrue);
            Method(Call, "rand");
            int heading = Number();
            Expect(And);
            Token(Stsfld);
            Expect(Ldloca_s);
            ExpectLocal(4);
            Token(Ldsfld);
            Method(Call, "rand");
            int noise = Number();
            profile.Motion.Add((sparks, i), new ArenaMotion(Vector3.Zero)
            {
                PhaseOffset = offset,
                IntervalMask = interval,
                HeadingMask = heading,
                NoiseMask = noise
            });
        }
        return profile;
    }

    private (int First, int Last) TrackRange()
    {
        Expect(Ldloc_s);
        ExpectLocal(14);
        int start = Number();
        Expect(Sub, Switch);
        int count = Word();
        if (count < 2 || count > 256)
        {
            throw Invalid();
        }
        Take(count * 4);
        return (start, start + count - 1);
    }

    private int TrackKey()
    {
        Expect(Ldloc_s);
        ExpectLocal(14);
        int key = Number();
        Branch(Beq);
        return key;
    }

    private ArenaMotion Pendulum(bool rotated)
    {
        float speed = ClockValue();
        float scale = WaveArgument();
        Expect(Ldloc_2);
        int divisor = Number();
        Expect(Div, Stloc_2);
        float heading = 0;
        if (rotated)
        {
            Locate([(byte)Ldloca_s, 4, (byte)Ldc_r4]);
            Take(2);
            heading = FloatValue();
        }
        return new ArenaMotion(Anchor(), Yaw: heading) { RollDivisor = divisor, WaveRate = speed, WaveScale = scale };
    }

    private float WaveArgument()
    {
        Expect(Mul, Conv_i4);
        if (Number() != 4095)
        {
            throw Invalid();
        }
        Expect(And, Stloc_2, Ldloc_2, Conv_r4);
        float period = FloatValue();
        Expect(Div);
        float span = FloatValue();
        Expect(Mul);
        Method(Call, "Sin");
        if (period != 4096 || FloatValue() != period)
        {
            throw Invalid();
        }
        Expect(Mul, Conv_i4, Stloc_2);
        return span / period;
    }

    private void ReadArenaScroll(ArenaProfiles profile)
    {
        Open("GEOTEXHEADER", "InitTextureAnim");
        LocateField(Ldfld, "bbgnumber", "GEOTEXHEADER");
        profile.ObjectTextures = Number();
        Branch(Bne_un);
        LocateField(Ldfld, "bbgnumber", "GEOTEXHEADER");
        LocateField(Ldfld, "bbgnumber", "GEOTEXHEADER");
        if (Number() != profile.ObjectTextures)
        {
            throw Invalid();
        }
        Branch(Bne_un);
        for (int i = 0; i < 2; i++)
        {
            LocateField(Ldfld, "bbgnumber", "GEOTEXHEADER");
            int arena = Number();
            Branch(Bne_un);
            Expect(Ldarg_0);
            Field(Ldfld, "extraTexAimMaterials");
            Expect(Ldloc_2, Ldarg_0);
            Field(Ldfld, "_mrs");
            int group = Number();
            Expect(Ldelem_ref);
            Method(Callvirt, "get_materials");
            int material = Number();
            Expect(Ldelem_ref, Stelem_ref);
            profile.SecondaryScroll.Add(arena, (group, material));
        }

        Open("battlebg", "geoBGTexAnimService");
        LocateField(Ldsfld, "nf_BbgNumber");
        int reversed = Number();
        Branch(Bne_un);
        Expect(Ldloc_s);
        ExpectLocal(6);
        profile.ReversedScroll = (reversed, Number());
        Branch(Bne_un);
        Expect(Ldloc_s);
        ExpectLocal(16);
        if (FloatValue() != -1)
        {
            throw Invalid();
        }
        Expect(Mul, Stloc_s);
        ExpectLocal(16);
        foreach (int arena in profile.SecondaryScroll.Keys)
        {
            LocateField(Ldsfld, "nf_BbgNumber");
            if (Number() != arena)
            {
                throw Invalid();
            }
            Branch(Bne_un);
        }
    }
}
