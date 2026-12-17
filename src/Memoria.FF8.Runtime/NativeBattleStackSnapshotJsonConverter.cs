using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Losslessly stores a large immutable stack observation history without a JSON node for every recorded operand.</summary>
public sealed class NativeBattleStackSnapshotJsonConverter : JsonConverter<NativeBattleStackBytes>
{
    private const int MinimumRowBytes = 23;
    private const int MinimumPackedObservations = 256;
    // Both the list and every validated observation child are immutable. The payload does not retain its weak key.
    private static readonly ConditionalWeakTable<ImmutableList<NativeBattleStackObservation>, Packed> Cache = new();

    public override NativeBattleStackBytes Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        Snapshot saved = JsonSerializer.Deserialize<Snapshot>(ref reader, options) ?? throw new JsonException("Missing stack snapshot.");
        ImmutableList<NativeBattleStackObservation> observations = saved.Observations?.Rows ?? throw new JsonException("Missing stack observations.");
        NativeBattleStackBytes result = new(saved.FrameOwner, saved.FirstOffset, saved.Bytes, saved.Known, saved.Pointers, observations);
        result.Validate();
        return result;
    }

    public override void Write(Utf8JsonWriter writer, NativeBattleStackBytes value, JsonSerializerOptions options)
    {
        value.Validate();
        writer.WriteStartObject();
        writer.WriteString(Name("FrameOwner", options), value.FrameOwner);
        writer.WriteNumber(Name("FirstOffset", options), value.FirstOffset);
        writer.WritePropertyName(Name("Bytes", options));
        JsonSerializer.Serialize(writer, value.Bytes, options);
        writer.WritePropertyName(Name("Known", options));
        JsonSerializer.Serialize(writer, value.Known, options);
        writer.WritePropertyName(Name("Pointers", options));
        JsonSerializer.Serialize(writer, value.Pointers, options);
        writer.WritePropertyName(Name("Observations", options));
        if (value.Observations.Count < MinimumPackedObservations)
        {
            JsonSerializer.Serialize(writer, value.Observations, options);
            writer.WriteEndObject();
            return;
        }
        Packed packed = Cache.GetValue(value.Observations, Pack);
        writer.WriteStartObject();
        writer.WriteNumber(Name("Version", options), 1);
        writer.WriteNumber(Name("Count", options), value.Observations.Count);
        writer.WritePropertyName(Name("Phases", options));
        JsonSerializer.Serialize(writer, packed.Phases, options);
        writer.WritePropertyName(Name("Pointers", options));
        JsonSerializer.Serialize(writer, packed.Pointers, options);
        writer.WritePropertyName(Name("Data", options));
        ImmutableBytesJsonConverter.WriteBase64(writer, packed.Data);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static string Name(string name, JsonSerializerOptions options) => options.PropertyNamingPolicy?.ConvertName(name) ?? name;

    private static Packed Pack(ImmutableList<NativeBattleStackObservation> observations)
    {
        Dictionary<string, int> phases = new(StringComparer.Ordinal);
        Dictionary<NativeBattleStackPointer, int> pointers = new();
        int length = 0;
        foreach (NativeBattleStackObservation row in observations)
        {
            if (!phases.ContainsKey(row.Phase))
            {
                phases.Add(row.Phase, phases.Count);
            }
            if (row.Pointer is { } pointer && !pointers.ContainsKey(pointer))
            {
                pointers.Add(pointer, pointers.Count);
            }
            length = checked(length + MinimumRowBytes + row.Literal.Length);
        }
        byte[] data = new byte[length];
        int cursor = 0;
        foreach (NativeBattleStackObservation row in observations)
        {
            // Validate requires consecutive orders starting at one; the exact order is therefore its row position.
            data[cursor++] = checked((byte)row.Operation);
            WriteInt(row.Offset);
            WriteInt(row.Length);
            WriteInt(unchecked((int)row.Instruction));
            WriteInt(phases[row.Phase]);
            data[cursor++] = checked((byte)row.Literal.Length);
            row.Literal.AsSpan().CopyTo(data.AsSpan(cursor));
            cursor += row.Literal.Length;
            WriteInt(row.Pointer is { } pointer ? pointers[pointer] : -1);
            byte mask = 255;
            if (row.RegisterKnownBytes is { } known)
            {
                mask = 0;
                for (int index = 0; index < 4; index++)
                {
                    if (known[index])
                    {
                        mask |= checked((byte)(1 << index));
                    }
                }
            }
            data[cursor++] = mask;
        }
        if (cursor != data.Length)
        {
            throw new InvalidDataException("Stack observation encoding length mismatch.");
        }
        return new(data, phases.OrderBy(pair => pair.Value).Select(pair => pair.Key).ToImmutableArray(), pointers.OrderBy(pair => pair.Value).Select(pair => pair.Key).ToImmutableArray());

        void WriteInt(int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(cursor, 4), value);
            cursor += 4;
        }
    }

    private static ImmutableList<NativeBattleStackObservation> Decode(Payload payload)
    {
        if (payload.Version != 1 || payload.Count < 0 || payload.Data is null || payload.Phases.IsDefault || payload.Pointers.IsDefault || payload.Count > payload.Data.Length / MinimumRowBytes || (long)payload.Data.Length > (long)payload.Count * (MinimumRowBytes + 8))
        {
            throw new JsonException("Invalid stack observation payload extent or version.");
        }
        if (payload.Phases.Any(string.IsNullOrWhiteSpace) || payload.Phases.Distinct(StringComparer.Ordinal).Count() != payload.Phases.Length || payload.Pointers.Any(pointer => pointer is null) || payload.Pointers.Distinct().Count() != payload.Pointers.Length)
        {
            throw new JsonException("Invalid stack observation tables.");
        }
        foreach (NativeBattleStackPointer pointer in payload.Pointers)
        {
            pointer.Validate();
        }
        int cursor = 0;
        ImmutableList<NativeBattleStackObservation>.Builder rows = ImmutableList.CreateBuilder<NativeBattleStackObservation>();
        for (int index = 0; index < payload.Count; index++)
        {
            Require(MinimumRowBytes);
            NativeBattleStackOperation operation = (NativeBattleStackOperation)payload.Data[cursor++];
            int offset = ReadInt();
            int length = ReadInt();
            uint instruction = unchecked((uint)ReadInt());
            int phase = ReadInt();
            int literalLength = payload.Data[cursor++];
            if (!Enum.IsDefined(operation) || (uint)phase >= (uint)payload.Phases.Length || literalLength > 8)
            {
                throw new JsonException("Invalid stack observation row.");
            }
            Require(literalLength + 5);
            ImmutableArray<byte> literal = ImmutableCollectionsMarshal.AsImmutableArray(payload.Data.AsSpan(cursor, literalLength).ToArray());
            cursor += literalLength;
            int pointer = ReadInt();
            byte mask = payload.Data[cursor++];
            if (pointer < -1 || pointer >= payload.Pointers.Length || mask != 255 && mask > 15)
            {
                throw new JsonException("Invalid stack observation pointer or mask.");
            }
            ImmutableArray<bool>? known = mask == 255 ? null : ImmutableArray.Create((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, (mask & 8) != 0);
            rows.Add(new(index + 1L, operation, offset, length, instruction, payload.Phases[phase], literal, pointer < 0 ? null : payload.Pointers[pointer]) { RegisterKnownBytes = known });
        }
        if (cursor != payload.Data.Length)
        {
            throw new JsonException("Trailing stack observation payload bytes.");
        }
        return rows.ToImmutable();

        void Require(int count)
        {
            if (count < 0 || cursor > payload.Data.Length - count)
            {
                throw new JsonException("Truncated stack observation payload.");
            }
        }

        int ReadInt()
        {
            Require(4);
            int value = BinaryPrimitives.ReadInt32LittleEndian(payload.Data.AsSpan(cursor, 4));
            cursor += 4;
            return value;
        }
    }

    private sealed record Packed(byte[] Data, ImmutableArray<string> Phases, ImmutableArray<NativeBattleStackPointer> Pointers);
    private sealed record Payload([property: JsonRequired] int Version, [property: JsonRequired] int Count, [property: JsonRequired] ImmutableArray<string> Phases, [property: JsonRequired] ImmutableArray<NativeBattleStackPointer> Pointers, [property: JsonRequired] byte[] Data);
    private sealed record History(ImmutableList<NativeBattleStackObservation> Rows);
    private sealed record Snapshot([property: JsonRequired] string FrameOwner, [property: JsonRequired] int FirstOffset, [property: JsonRequired] ImmutableArray<byte> Bytes, [property: JsonRequired] ImmutableArray<bool> Known, [property: JsonRequired] ImmutableArray<NativeBattleStackPointerCell> Pointers, [property: JsonRequired, JsonConverter(typeof(HistoryConverter))] History Observations);

    private sealed class HistoryConverter : JsonConverter<History>
    {
        public override History Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                return new(JsonSerializer.Deserialize<ImmutableList<NativeBattleStackObservation>>(ref reader, options) ?? throw new JsonException("Missing stack observations."));
            }
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("Expected stack observation rows or their encoded payload.");
            }
            Payload payload = JsonSerializer.Deserialize<Payload>(ref reader, options) ?? throw new JsonException("Missing stack observation payload.");
            return new(Decode(payload));
        }

        public override void Write(Utf8JsonWriter writer, History value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value.Rows, options);
    }
}
