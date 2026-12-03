using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Saved PocketStation block1CFEFB8..1CFEFF7, retained with its original56D9F0 clear provenance.</summary>
// The legacy InitOutSha256 field identifies the original reset producer, independently of selected template contents.
public sealed record NativePocketStationState([property: JsonRequired] string InitOutSha256, [property: JsonRequired] ImmutableArray<byte> Raw)
{
    /// <summary>Nullable original FF8 name buffer1CFDC94..1CFDC9F; missing historical state is not a default name.</summary>
    public ImmutableArray<byte>? ChocoboName { get; init; }
    public uint WorldId => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(Raw.AsSpan(0x28, 4));
    [JsonIgnore]
    public int? AssociatedBokoId => (Raw[13] & 128) != 0 || (Flags & 2) != 0 ? (Raw[13] & 127) * 100 + ChocoboWorldPlayState.Decimal(Raw[12]) : null;
    public byte Flags => Raw[0];
    public byte Level => Raw[1];
    public byte AttackVariant => Raw[45];

    public void Validate()
    {
        if (InitOutSha256 != NativeInputConfiguration.OriginalInitHash || Raw.IsDefault || Raw.Length != 64)
        {
            throw new InvalidDataException("Native PocketStation state requires its original cleared64-byte saved block.");
        }
        if (ChocoboName is { } name && (name.IsDefault || name.Length != 12 || !name.Contains((byte)0)))
        {
            throw new InvalidDataException("Native Chocobo name requires its terminated12-byte saved buffer.");
        }
    }
}
