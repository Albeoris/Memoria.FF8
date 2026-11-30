using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Memoria.FF8;

internal static class AutoPlayCampaignManifest
{
    private static ReadOnlySpan<byte> Magic => "MFF8RUN\0"u8;
    private const int HeaderSize = 48;
    private const int MaximumJsonSize = 128 * 1024 * 1024;

    internal static byte[] Encode(ReadOnlySpan<byte> json)
    {
        if (json.Length == 0 || json.Length > MaximumJsonSize)
        {
            throw new InvalidDataException("Invalid decoded campaign manifest length.");
        }
        using MemoryStream result = new();
        Span<byte> header = stackalloc byte[HeaderSize];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(header[12..], json.Length);
        SHA256.HashData(json, header[16..]);
        result.Write(header);
        using (GZipStream payload = new(result, CompressionLevel.Optimal, leaveOpen: true))
        {
            payload.Write(json);
        }
        return result.Length < json.Length ? result.ToArray() : json.ToArray();
    }

    internal static bool IsEncoded(ReadOnlySpan<byte> content) => content.StartsWith(Magic);

    internal static string Decode(byte[] content)
    {
        if (!IsEncoded(content))
        {
            return DecodeText(content);
        }
        if (content.Length <= HeaderSize || BinaryPrimitives.ReadInt32LittleEndian(content.AsSpan(8)) != 1)
        {
            throw new InvalidDataException("Unsupported encoded campaign manifest version.");
        }
        int length = BinaryPrimitives.ReadInt32LittleEndian(content.AsSpan(12));
        if (length <= 0 || length > MaximumJsonSize)
        {
            throw new InvalidDataException("Invalid decoded campaign manifest length.");
        }
        byte[] json = new byte[length];
        using MemoryStream stream = new(content, HeaderSize, content.Length - HeaderSize, writable: false);
        using GZipStream payload = new(stream, CompressionMode.Decompress);
        payload.ReadExactly(json);
        if (payload.ReadByte() != -1 || !SHA256.HashData(json).AsSpan().SequenceEqual(content.AsSpan(16, 32)))
        {
            throw new InvalidDataException("The decoded campaign manifest does not match its checksum or length.");
        }
        return DecodeText(json);
    }

    private static string DecodeText(byte[] content)
    {
        using StreamReader reader = new(new MemoryStream(content, writable: false), Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
