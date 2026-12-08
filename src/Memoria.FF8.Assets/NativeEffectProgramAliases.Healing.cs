using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static partial class NativeEffectProgramAliases
{
    private static NativeBattleCuraSceneResource SelectAura(NativeBattleCuraSceneResource stock, byte[] program, string digest)
    {
        ReadOnlySpan<byte> original = stock.Data.AsSpan();
        byte[] selected = ReadProgramData(program, digest, "layouts.aura", original.Length, original.Length);
        int count = BinaryPrimitives.ReadInt32LittleEndian(original);
        int mesh = BinaryPrimitives.ReadInt32LittleEndian(original[8..]);
        if (count != 1 || mesh < 12 || mesh > original.Length - 12)
        {
            throw new InvalidDataException("A recovery aura requires one bounded original scene mesh.");
        }
        int vertexCount = BinaryPrimitives.ReadInt32LittleEndian(original[(mesh + 4)..]);
        int frameCount = BinaryPrimitives.ReadInt32LittleEndian(original[(mesh + 8)..]);
        int start = mesh + 12;
        int end = checked(start + vertexCount * frameCount * 8);
        if (vertexCount < 1 || frameCount < 1 || end > original.Length || !selected.AsSpan(0, start).SequenceEqual(original[..start]) || !selected.AsSpan(end).SequenceEqual(original[end..]))
        {
            throw new InvalidDataException("A recovery aura must preserve the original scene topology and packet groups.");
        }
        for (int vertex = start; vertex < end; vertex += 8)
        {
            if (!selected.AsSpan(vertex + 2, 2).SequenceEqual(original.Slice(vertex + 2, 2)) ||
                !selected.AsSpan(vertex + 6, 2).SequenceEqual(original.Slice(vertex + 6, 2)))
            {
                throw new InvalidDataException("A recovery aura may only change horizontal vertex coordinates.");
            }
        }
        return stock with { Data = [.. selected] };
    }

    private static byte[] ReadProgramData(byte[] program, string digest, string field, int minimumBytes, int maximumBytes)
    {
        ValidateProgramSource(program);
        if (!Convert.ToHexString(SHA256.HashData(program)).Equals(digest, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The selected effect data requires its exact program source.");
        }
        string prefix = $"data {field} ";
        string[] fields = new UTF8Encoding(false, true).GetString(program).Split('\n').Where(line => line.StartsWith(prefix, StringComparison.Ordinal)).Take(2).ToArray();
        ReadOnlySpan<char> value = fields.Length == 1 ? fields[0].AsSpan(prefix.Length).TrimEnd('\r') : [];
        if (value.Length < 2 * minimumBytes || value.Length > 2 * maximumBytes || (value.Length & 1) != 0)
        {
            throw new InvalidDataException($"The program source must contain one bounded {field} data field.");
        }
        byte[] data = new byte[value.Length / 2];
        if (Convert.FromHexString(value, data, out int consumed, out int written) != System.Buffers.OperationStatus.Done || consumed != value.Length || written != data.Length)
        {
            throw new InvalidDataException($"The {field} data field must contain complete hexadecimal bytes.");
        }
        return data;
    }

    public static void ValidateProgramSource(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 64 or > 128 * 1024 || !bytes.StartsWith("# effect program, compiled by Fujin"u8))
        {
            throw new InvalidDataException("The selected source file must be a bounded Fujin effect document.");
        }
    }
}
