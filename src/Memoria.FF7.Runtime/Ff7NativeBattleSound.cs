using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleAuthoredSound(ushort Sound, byte Pan);

public sealed record Ff7BattleDelayedSound(ushort Sound, int Delay);

public sealed record Ff7BattleImpactPresentation(int Source, int Target, int Sound, int ReactionEffect, int Hitmark)
{
    public short? ModelAction { get; init; }
    public bool PostActionKnockedOut { get; init; }
    public bool? PostActionFrog { get; init; }
    public bool? PostActionSmall { get; init; }
}

public sealed record Ff7BattleSoundState(Ff7BattleDelayedSound[] Pending, long Sequence = 0, bool EscapePlayed = false)
{
    public static Ff7BattleSoundState Empty { get; } = new([]);
    public Ff7BattleAuthoredSound[] DueEffects { get; init; } = [];
    public Ff7BattleImpactPresentation[] PreparedImpacts { get; init; } = [];
    public Ff7BattleImpactPresentation[] DueImpacts { get; init; } = [];
    public Ff7BattleImpactPresentation[] PendingHitmarks { get; init; } = [];
}

public sealed record Ff7BattleSoundReceipt(long Sequence, ushort Sound, byte Pan, int Channel = 1, bool RawPan = false)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? ChannelGain { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte ChannelGainDuration { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ReleaseQueueBank { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PlayCached { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleSoundRouting Routing { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool StopStream => Channel == 1 && Routing == Ff7BattleSoundRouting.Single;

    internal bool IsValidRequest()
    {
        if (Channel is < 1 or > 5 || !RawPan && Pan > 127 || Routing > Ff7BattleSoundRouting.PreloadedChannel)
        {
            return false;
        }
        if (Routing != Ff7BattleSoundRouting.Single && (PlayCached || ChannelGain.HasValue || ReleaseQueueBank.HasValue))
        {
            return false;
        }
        if (ChannelGain is byte gain)
        {
            return gain <= 127 && Sound == 0 && Pan == 64 && !RawPan && !PlayCached && ReleaseQueueBank is null;
        }
        if (ChannelGainDuration != 0)
        {
            return false;
        }
        return ReleaseQueueBank is null || ReleaseQueueBank is >= 0 and <= 15 && Channel == 1 && Pan == 64 && !RawPan && !PlayCached;
    }
}

public readonly record struct Ff7BattleSoundUpdate(Ff7BattleSoundState State, IReadOnlyList<Ff7BattleSoundReceipt> Sounds);

public static class Ff7NativeBattleSound
{
    public static Ff7BattleSoundUpdate Impact(Ff7BattleSoundState state, int sound, int impactEffect, int sourceSlot, short targetScreenX)
    {
        if (sound == -1)
        {
            return new(state, []);
        }

        int selected = impactEffect == -1 && sourceSlot >= 4 ? 5 : sound;
        return Emit(state, unchecked((ushort)selected), ActorPan(targetScreenX));
    }

    public static Ff7BattleSoundUpdate Escape(Ff7BattleSoundState state)
    {
        return state.EscapePlayed ? new(state, []) : Emit(state with { EscapePlayed = true }, 0x185, 64);
    }

    public static Ff7BattleSoundUpdate Emit(Ff7BattleSoundState state, ushort sound, byte pan, int channel = 1, bool playCached = false, Ff7BattleSoundRouting routing = default)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pan, (byte)127);
        return EmitCore(state, sound, pan, channel, false, playCached, routing);
    }

    internal static Ff7BattleSoundUpdate Emit(Ff7BattleSoundState state, ReadOnlySpan<Ff7BattleSummonSound> frame)
    {
        Ff7BattleSoundReceipt[] requests = new Ff7BattleSoundReceipt[frame.Length];
        long sequence = state.Sequence;
        for (int i = 0; i < frame.Length; i++)
        {
            Ff7BattleSummonSound cue = frame[i];
            sequence = checked(sequence + 1);
            requests[i] = cue.ReleaseBank is int bank
                ? new(sequence, cue.Sound, 64) { ReleaseQueueBank = bank }
                : new(sequence, cue.Sound, 64, Math.Max(1, cue.Channel)) { PlayCached = cue.Channel == 0, Routing = cue.Channel == 0 ? default : Ff7BattleSoundRouting.PreloadedChannel };
        }
        return new(state with { Sequence = sequence }, requests);
    }

    public static Ff7BattleSoundUpdate EmitRawPan(Ff7BattleSoundState state, ushort sound, byte pan, int channel, bool playCached = false, Ff7BattleSoundRouting routing = default) => EmitCore(state, sound, pan, channel, true, playCached, routing);

    public static Ff7BattleSoundUpdate Release(Ff7BattleSoundState state, ushort sound, int queueBank)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(queueBank);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(queueBank, 15);
        long sequence = checked(state.Sequence + 1);
        return new(state with { Sequence = sequence }, new Ff7BattleSoundReceipt[] { new(sequence, sound, 64) { ReleaseQueueBank = queueBank } });
    }

    public static Ff7BattleSoundUpdate SetChannelGain(Ff7BattleSoundState state, int channel, byte gain, byte duration = 0)
    {
        ValidateChannel(channel);
        long sequence = checked(state.Sequence + 1);
        return new(state with { Sequence = sequence }, new Ff7BattleSoundReceipt[] { new(sequence, 0, 64, channel) { ChannelGain = Math.Min(gain, (byte)127), ChannelGainDuration = duration } });
    }

    private static Ff7BattleSoundUpdate EmitCore(Ff7BattleSoundState state, ushort sound, byte pan, int channel, bool rawPan, bool playCached, Ff7BattleSoundRouting routing)
    {
        ValidateChannel(channel);
        long sequence = checked(state.Sequence + 1);
        return new(state with { Sequence = sequence }, new Ff7BattleSoundReceipt[] { new(sequence, sound, pan, channel, rawPan) { PlayCached = playCached, Routing = routing } });
    }

    private static void ValidateChannel(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, 5);
    }

    public static int WeaponImpactSound(ReadOnlySpan<byte> weapon, bool critical, bool missed, bool berserk)
    {
        if (weapon.Length != 44)
        {
            throw new InvalidDataException("FFVII weapon impact sound requires its complete original record.");
        }

        int index = missed ? 2 : critical ? 1 : 0;
        if (berserk)
        {
            return index == 2 ? 5 : 363 + index;
        }

        return weapon[36 + index] | ((weapon[11] & (1 << index)) != 0 ? 0x100 : 0);
    }

    public static byte ProjectPointPan(SceneCameraPlacement camera, Vector3 point)
    {
        return PointPan(ProjectScreenX(camera, point, actor: false));
    }

    internal static short ProjectScreenX(SceneCameraPlacement camera, Vector3 point, bool actor)
    {
        Vector3 projected = BattleCameraBasis.Create(camera).Transform(point);
        if (projected.Z == 0 || actor && projected.Z < 0)
        {
            return -1;
        }
        return unchecked((short)(int)(160 + projected.X * (camera.FocalLength ?? 512) / projected.Z));
    }

    public static byte PointPan(short projectedScreenX)
    {
        return (byte)(Math.Clamp((int)projectedScreenX, 0, 319) * 128 / 320);
    }

    public static byte ActorPan(short projectedScreenX)
    {
        return (byte)((projectedScreenX / 5 * 2) & 0x7F);
    }

    public static int SelectChannel(uint compressedByteLength, bool loop)
    {
        return compressedByteLength > 0x20000 && !loop ? 0 : 1;
    }
}
