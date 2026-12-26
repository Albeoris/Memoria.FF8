using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Memoria.FF9.Events;

/// <summary>Immutable field event binary. Script and function identifiers are local to this resource.</summary>
public sealed class EventProgram
{
    private readonly EventScript[] _scripts;

    private EventProgram(EventScript[] scripts, string fingerprint)
    {
        _scripts = scripts;
        Fingerprint = fingerprint;
    }

    public int Count => _scripts.Length;

    public string Fingerprint { get; }

    internal EventScript this[int id] => (uint)id < _scripts.Length ? _scripts[id] : throw new InvalidDataException($"Unknown event script {id}.");

    /// <summary>Bind the installed player's zero-result expression rule to a standalone literal store.</summary>
    public EventProgram SuppressMapByteAssignment(int scriptId, int operandOffset, int length)
    {
        EventScript script = this[scriptId];
        if (length != 7 || operandOffset <= 0 || !script.IsCodeOffset(operandOffset - 1) || operandOffset >= script.Bytes.Length - length)
        {
            throw new InvalidDataException("Invalid field expression guard range.");
        }

        // A short map-byte address and a signed word literal followed by assignment and the terminator.
        // Match the whole statement. Inline operands and longer expressions cannot inherit this rule.
        ReadOnlySpan<byte> expression = script.Bytes.AsSpan(operandOffset - 1, length + 1);
        if (expression is not [5, 0xd5, < EventMachine.MapVariableCount, 125, _, 0, 44, 127] ||
            script.Functions.Values.Any(offset => offset >= operandOffset && offset < operandOffset + length))
        {
            throw new InvalidDataException("Field expression guard does not identify a literal map byte assignment.");
        }

        EventScript[] scripts = (EventScript[])_scripts.Clone();
        scripts[scriptId] = script with { SuppressedStore = operandOffset };
        return new EventProgram(scripts, Fingerprint);
    }

    public static EventProgram Parse(ReadOnlySpan<byte> data)
    {
        const int headerSize = 128;
        const int descriptorSize = 8;
        if (data.Length < headerSize || !data.StartsWith("EV"u8))
        {
            throw new InvalidDataException("Missing event header.");
        }

        if (data[2] != 2)
        {
            throw new NotSupportedException($"Unsupported event version {data[2]}.");
        }

        var scripts = new EventScript[data[3]];
        ReadOnlySpan<byte> directory = data[headerSize..];
        int directorySize = scripts.Length * descriptorSize;
        if (scripts.Length == 0 || directory.Length < directorySize)
        {
            throw new InvalidDataException("Invalid event directory.");
        }

        for (int i = 0; i < scripts.Length; i++)
        {
            ReadOnlySpan<byte> descriptor = directory.Slice(i * descriptorSize, descriptorSize);
            int start = BinaryPrimitives.ReadUInt16LittleEndian(descriptor);
            int size = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[2..]);
            if (size == 0)
            {
                scripts[i] = new EventScript(i, descriptor[4], [], []);
                continue;
            }

            if (start < directorySize || size < 2 || start + size > directory.Length)
            {
                throw new InvalidDataException($"Invalid event script range at index {i}.");
            }

            ReadOnlySpan<byte> script = directory.Slice(start, size);
            int tableEnd = 2 + script[1] * 4;
            if (tableEnd > size)
            {
                throw new InvalidDataException($"Truncated function table in event script {i}.");
            }

            Dictionary<int, int> functions = [];
            for (int entry = 2; entry < tableEnd; entry += 4)
            {
                int tag = BinaryPrimitives.ReadUInt16LittleEndian(script[entry..]);
                // Function offsets are relative to the start of the function table.
                int target = 2 + BinaryPrimitives.ReadUInt16LittleEndian(script[(entry + 2)..]);
                if (target < tableEnd || target >= size)
                {
                    throw new InvalidDataException($"Invalid event function {i}:{tag}.");
                }

                // Repeated tags are legal. Dispatch selects the first matching function.
                functions.TryAdd(tag, target);
            }

            scripts[i] = new EventScript(i, descriptor[4], script.ToArray(), functions);
        }

        if (!scripts[0].Functions.ContainsKey(0))
        {
            throw new InvalidDataException("Event script zero has no initializer.");
        }

        return new EventProgram(scripts, Convert.ToHexString(SHA256.HashData(data)));
    }
}

internal sealed record EventScript(int Id, int LocalSize, byte[] Bytes, Dictionary<int, int> Functions)
{
    internal int SuppressedStore { get; init; } = -1;

    internal bool IsCodeOffset(int address)
    {
        return Bytes.Length > 0 && address >= 2 + Bytes[1] * 4 && address < Bytes.Length;
    }
}
