using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleModuleSound(uint Sound, uint Flags, NativeBattleModuleAnchor? Anchor)
{
    public NativeGlobalSoundAllocation? Allocation { get; init; }
    public byte? Pan { get; init; }
    public uint? RawPan { get; init; }
    public uint Volume { get; init; } = 127;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PlaybackSampleIndex { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte> SelectedOgg { get; init; }

    internal NativeBattleModuleSound ResolvePan(NativeBattleCameraProjection? projection)
    {
        //5013A0's stereo path projects its point through5011B0 before46B2A0; explicit501740 pans already own that operand.
        if (Pan.HasValue || RawPan.HasValue)
        {
            return this;
        }
        if (Anchor is not { } anchor)
        {
            return this;
        }
        NativeBattleCameraProjection camera = projection ?? throw new NotSupportedException("Native5011B0 sound requires its current camera projection.");
        return this with { Pan = camera.ReadPan(new(anchor.X, anchor.Y, anchor.Z)) };
    }

    public static void ValidateSelectedOgg(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 58 or > 256 * 1024 || !bytes.StartsWith("OggS"u8) || bytes[4] != 0 ||
            bytes[5] != 2 || bytes[26] == 0 || bytes[27] != 30 || bytes.Length - 27 - bytes[26] < 30 ||
            !bytes[(27 + bytes[26])..].StartsWith("\u0001vorbis"u8))
        {
            throw new InvalidDataException("A selected battle sound requires a bounded Ogg Vorbis stream.");
        }
    }

    public (NativeGlobalSoundProcess Process, NativeBattleModuleSound Sound) Commit46B2A0(NativeGlobalSoundProcess? process)
    {
        if (Allocation is not null)
        {
            throw new InvalidDataException("Native46B2A0 sound receipt has already consumed its global allocation.");
        }
        NativeGlobalSoundProcess current = process ?? throw new NotSupportedException("Native46B2A0 requires its retained global sound process; explicitly migrate the standalone snapshot.");
        NativeGlobalSoundProcess next = current.RecordEffect(Sound, Flags, out NativeGlobalSoundAllocation allocation);
        return (next, this with { Allocation = allocation });
    }

    public byte ReadCommittedVoice()
    {
        NativeGlobalSoundAllocation allocation = Allocation ?? throw new NotSupportedException("Native battle sound playback requires its committed46B0F0 allocation receipt.");
        NativeGlobalSoundProcess.ValidateAllocation(Flags, allocation);
        return allocation.Voice;
    }
}
