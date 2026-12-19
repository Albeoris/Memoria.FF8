using System.Collections;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

[CollectionBuilder(typeof(NativeBattleResolvedCommandList), nameof(NativeBattleResolvedCommandList.Create))]
[JsonConverter(typeof(NativeBattleResolvedCommandListJsonConverter))]
public readonly record struct NativeBattleResolvedCommandList : IReadOnlyList<NativeBattleLogicalResolvedCommand>
{
    private readonly NativeBattleCommandPages<NativeBattleLogicalResolvedCommand> pages;
    private readonly NativeBattlePackedCommandDeliveries? packed;

    internal NativeBattleResolvedCommandList(NativeBattleCommandPages<NativeBattleLogicalResolvedCommand> pages)
    {
        this.pages = pages;
    }

    internal NativeBattleResolvedCommandList(NativeBattlePackedCommandDeliveries packed)
    {
        this.packed = packed;
    }

    public static NativeBattleResolvedCommandList Empty { get; } = new(NativeBattleCommandPages<NativeBattleLogicalResolvedCommand>.Empty);
    public bool IsDefault => packed is null && pages.IsDefault;
    public bool IsEmpty => Length == 0 && !IsDefault;
    public bool IsDefaultOrEmpty => Length == 0;
    public int Length => packed?.Length ?? pages.Length;
    public int Count => Length;
    internal NativeBattleCommandPages<NativeBattleLogicalResolvedCommand> Pages => pages;
    internal NativeBattlePackedCommandDeliveries? Packed => packed;
    public ref readonly NativeBattleLogicalResolvedCommand this[int index] => ref (packed is not null ? ref packed.ReadReference(index) : ref pages[index]);
    NativeBattleLogicalResolvedCommand IReadOnlyList<NativeBattleLogicalResolvedCommand>.this[int index] => ReadValue(index);

    public NativeBattleLogicalResolvedCommand ReadValue(int index) => packed is not null ? packed.Read(index) : pages[index];
    public byte ReadPass(int index) => packed is not null ? packed.ReadPass(index) : pages[index].Pass;
    [JsonIgnore]
    public ValueEnumerable Values => new(this);
    internal bool MayReferenceSceneSource => packed?.MayReferenceSceneSource ?? true;

    internal int FirstSceneCopy()
    {
        if (packed is not null)
        {
            return packed.FirstSceneCopy;
        }
        for (int index = 0; index < Length; index++)
        {
            if (pages[index].Command.Opcode == 0x80)
            {
                return index;
            }
        }
        return -1;
    }

    internal bool HasOrderedTextureSnapshots(int snapshots)
    {
        if (packed is not null)
        {
            return (uint)packed.RequiredTextureSnapshots <= (uint)snapshots;
        }
        foreach (ref readonly NativeBattleLogicalResolvedCommand item in pages)
        {
            if (item.Pass != 0 && RequiresTextureSnapshot(item.Command.Opcode) &&
                (item.DrawMode.TexturePixelSnapshot is not int index || (uint)index >= (uint)snapshots))
            {
                return false;
            }
        }
        return true;
    }

    internal static bool RequiresTextureSnapshot(byte opcode) => (opcode & 0xE4) == 0x24 || opcode is 0x64 or 0x66;

    public static NativeBattleResolvedCommandList Create(ReadOnlySpan<NativeBattleLogicalResolvedCommand> values) => new(NativeBattleCommandPages<NativeBattleLogicalResolvedCommand>.Create(values));

    public static NativeBattleResolvedCommandList From(IEnumerable<NativeBattleLogicalResolvedCommand> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values is NativeBattleResolvedCommandList frozen)
        {
            return frozen;
        }
        NativeBattleCommandPages<NativeBattleLogicalResolvedCommand>.Builder builder = new();
        foreach (NativeBattleLogicalResolvedCommand value in values)
        {
            builder.Add(value);
        }
        return new(builder.Freeze());
    }

    public Enumerator GetEnumerator() => new(this);
    IEnumerator<NativeBattleLogicalResolvedCommand> IEnumerable<NativeBattleLogicalResolvedCommand>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public readonly struct ValueEnumerable
    {
        private readonly NativeBattleResolvedCommandList commands;

        internal ValueEnumerable(NativeBattleResolvedCommandList commands)
        {
            this.commands = commands;
        }

        public ValueEnumerator GetEnumerator() => new(commands);
    }

    public struct ValueEnumerator
    {
        private readonly NativeBattleResolvedCommandList commands;
        private int index;

        internal ValueEnumerator(NativeBattleResolvedCommandList commands)
        {
            this.commands = commands;
            index = -1;
        }

        public readonly NativeBattleLogicalResolvedCommand Current => commands.ReadValue(index);

        public bool MoveNext()
        {
            if (index < commands.Length)
            {
                index++;
            }
            return index < commands.Length;
        }
    }

    public struct Enumerator : IEnumerator<NativeBattleLogicalResolvedCommand>
    {
        private readonly NativeBattleResolvedCommandList commands;
        private int index;

        internal Enumerator(NativeBattleResolvedCommandList commands)
        {
            this.commands = commands;
            index = -1;
        }

        public readonly ref readonly NativeBattleLogicalResolvedCommand Current => ref commands[index];
        readonly NativeBattleLogicalResolvedCommand IEnumerator<NativeBattleLogicalResolvedCommand>.Current => commands.ReadValue(index);
        readonly object IEnumerator.Current => commands.ReadValue(index);

        public bool MoveNext()
        {
            if (index < commands.Length)
            {
                index++;
            }
            return index < commands.Length;
        }

        void IEnumerator.Reset() => index = -1;

        public readonly void Dispose()
        {
        }
    }

    internal NativeBattleResolvedCommandList MapPayloads(Func<NativeBattleLogicalCommandReference, NativeBattleLogicalCommandReference> mapCommand, Func<NativeBattlePrimitiveDrawMode, NativeBattlePrimitiveDrawMode> mapMode)
    {
        if (packed is not null)
        {
            NativeBattleCommandPages<NativeBattleLogicalResolvedCommand>.Builder? changed = null;
            for (int index = 0; index < Length; index++)
            {
                NativeBattleLogicalResolvedCommand item = ReadValue(index);
                NativeBattleLogicalResolvedCommand mapped = new(mapCommand(item.Command), mapMode(item.DrawMode), item.Pass);
                if (changed is null && (!item.Command.HasSameOwner(mapped.Command) || !ReferenceEquals(item.DrawMode, mapped.DrawMode)))
                {
                    changed = new();
                    for (int prior = 0; prior < index; prior++)
                    {
                        changed.Add(ReadValue(prior));
                    }
                }
                changed?.Add(mapped);
            }
            return changed is not null ? new(changed.Freeze()) : this;
        }
        return new(pages.Map(
            item => new(mapCommand(item.Command), mapMode(item.DrawMode), item.Pass),
            static (original, mapped) => original.Command.HasSameOwner(mapped.Command) && ReferenceEquals(original.DrawMode, mapped.DrawMode)));
    }
}

internal sealed class NativeBattleResolvedCommandListJsonConverter : JsonConverter<NativeBattleResolvedCommandList>
{
    public override NativeBattleResolvedCommandList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Native resolved commands require a JSON array.");
        }
        NativeBattleCommandPages<NativeBattleLogicalResolvedCommand>.Builder commands = new();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return new(commands.Freeze());
            }
            commands.Add(JsonSerializer.Deserialize<NativeBattleLogicalResolvedCommand>(ref reader, options));
        }
        throw new JsonException("Native resolved command array is incomplete.");
    }

    public override void Write(Utf8JsonWriter writer, NativeBattleResolvedCommandList value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (NativeBattleLogicalResolvedCommand command in value.Values)
        {
            JsonSerializer.Serialize(writer, command, options);
        }
        writer.WriteEndArray();
    }
}
