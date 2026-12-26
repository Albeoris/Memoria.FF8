using System.Buffers.Binary;
using System.Text;

namespace Memoria.Unity.Formats;

public readonly record struct UnityDxbcSignature(string Semantic, uint SemanticIndex, uint SystemValue, uint ComponentType, uint Register, byte Mask, byte ReadWriteMask);
public readonly record struct UnityDxbcSlots(byte Textures, byte ConstantBuffers, byte Samplers, byte UnorderedAccess);

/// <summary>Shader model 4 container serialized by the Unity 5.2 player, including the optional level 9 translation.</summary>
public sealed partial record UnityDxbc(
    string Profile,
    UnityDxbcSlots Slots,
    IReadOnlyList<UnityDxbcSignature> Inputs,
    IReadOnlyList<UnityDxbcSignature> Outputs,
    IReadOnlyList<UnityDxbcInstruction> Instructions,
    ulong FeatureFlags,
    UnityLevel9Shader? Level9) : UnityShaderCode(Profile)
{
    internal static UnityDxbc Read(UnityShaderProgram program)
    {
        bool level9 = program.Backend == "d3d11_9x";
        bool vertex = program.Stage == "vp";
        string profile = (vertex ? "vs" : "ps") + (level9 ? "_4_0_level_9_1" : "_4_0");
        ReadOnlySpan<char> source = program.Body.Span.Trim();
        int end = source.IndexOf('\n');
        if (end < 0 || !source[..end].TrimEnd().SequenceEqual(profile))
        {
            throw Invalid();
        }

        source = source[(end + 1)..];
        const string prefix = "root12:";
        end = source.IndexOf('\n');
        if (end < 0 || !source.StartsWith(prefix, StringComparison.Ordinal) || source[..end].TrimEnd().Length != prefix.Length + 8)
        {
            throw Invalid();
        }
        byte[] counts = Unpack(source.Slice(prefix.Length, 8));
        if (counts.Length != 4)
        {
            throw Invalid();
        }
        UnityDxbcSlots slots = new(counts[0], counts[1], counts[2], counts[3]);
        byte[] data = Unpack(source[(end + 1)..]);

        if (data.Length < 32 || !data.AsSpan(0, 4).SequenceEqual("DXBC"u8) || Word(data, 20) != 1 || Word(data, 24) != data.Length)
        {
            throw Invalid();
        }
        int count = Word(data, 28);
        if (count is < 3 or > 5 || 32 + 4 * count > data.Length)
        {
            throw Invalid();
        }
        int offset = 32 + 4 * count;
        Dictionary<string, ReadOnlyMemory<byte>> parts = [];
        for (int i = 0; i < count; i++)
        {
            int start = Word(data, 32 + 4 * i);
            if (start != offset || start > data.Length - 8)
            {
                throw Invalid();
            }
            string tag = Encoding.ASCII.GetString(data, start, 4);
            int size = Word(data, start + 4);
            if (tag is not ("ISGN" or "OSGN" or "SHDR" or "Aon9" or "SFI0") || size < 0 || size > data.Length - start - 8 || size % 4 != 0 ||
                !parts.TryAdd(tag, data.AsMemory(start + 8, size)))
            {
                throw Invalid();
            }
            offset = start + 8 + size;
        }
        if (offset != data.Length || !parts.TryGetValue("ISGN", out var inputs) || !parts.TryGetValue("OSGN", out var outputs) ||
            !parts.TryGetValue("SHDR", out var model4) || parts.TryGetValue("Aon9", out var model2) != level9)
        {
            throw Invalid();
        }
        ulong flags = 0;
        if (parts.TryGetValue("SFI0", out var feature))
        {
            if (feature.Length != 8)
            {
                throw Invalid();
            }
            flags = BinaryPrimitives.ReadUInt64LittleEndian(feature.Span);
        }
        return new UnityDxbc(profile, slots, Signature(inputs.Span), Signature(outputs.Span), ReadInstructions(model4.Span, vertex, slots), flags, level9 ? ReadLevel9(model2.Span, vertex) : null);
    }

    private static byte[] Unpack(ReadOnlySpan<char> text)
    {
        int nibbles = 0;
        foreach (char c in text)
        {
            if (c is not ('\n' or '\r'))
            {
                if (c is < 'a' or > 'p')
                {
                    throw Invalid();
                }
                nibbles++;
            }
        }
        if ((nibbles & 1) != 0)
        {
            throw Invalid();
        }
        byte[] result = new byte[nibbles / 2];
        int i = 0;
        int previous = 0;
        foreach (char c in text)
        {
            if (c is '\n' or '\r')
            {
                continue;
            }
            if ((i & 1) == 0)
            {
                previous = (c - 'a') << 4;
            }
            else
            {
                result[i / 2] = (byte)(previous + c - 'a');
            }
            i++;
        }
        return result;
    }

    private static UnityDxbcSignature[] Signature(ReadOnlySpan<byte> table)
    {
        int count = Word(table, 0);
        if (Word(table, 4) != 8 || count < 0 || count > (table.Length - 8) / 24)
        {
            throw Invalid();
        }
        UnityDxbcSignature[] result = new UnityDxbcSignature[count];
        for (int i = 0; i < count; i++)
        {
            int pos = 8 + 24 * i;
            int name = Word(table, pos);
            if (name < 8 + 24 * count || name >= table.Length)
            {
                throw Invalid();
            }
            int length = table[name..].IndexOf((byte)0);
            if (length <= 0 || (table[pos + 20] & 0xf0) != 0 || (table[pos + 21] & 0xf0) != 0)
            {
                throw Invalid();
            }
            string semantic = Encoding.ASCII.GetString(table.Slice(name, length));
            result[i] = new(semantic, (uint)Word(table, pos + 4), (uint)Word(table, pos + 8), (uint)Word(table, pos + 12), (uint)Word(table, pos + 16), table[pos + 20], table[pos + 21]);
        }
        return result;
    }

    private static int Word(ReadOnlySpan<byte> data, int index)
    {
        if (index < 0 || index > data.Length - 4)
        {
            throw Invalid();
        }
        return BinaryPrimitives.ReadInt32LittleEndian(data[index..]);
    }

    private static InvalidDataException Invalid() => new("Malformed Unity Direct3D shader container.");
}
