using System.Buffers.Binary;

namespace Memoria.FF8.Assets;

/// <summary>Initializes the original Classic PC animation channels when no verified native records are available.</summary>
public static partial class NativeChocoboWorldExportProjection
{
    private const uint MedalBank = 0x4167FC;
    private const uint BattleBank = 0x416810;
    private const uint EventBank = 0x416CC4;
    private const uint StatusBank = 0x417248;
    private const uint TravelBank = 0x417324;
    private const int AnimationOffset = 128;
    private const int ChannelSize = 16;

    public static byte[] WithClassicAnimation(ReadOnlySpan<byte> nativeWorld, string? classicExecutable = null)
    {
        if (nativeWorld.Length != 512)
        {
            throw new InvalidDataException("A native Chocobo World journey requires a complete PC image.");
        }
        byte[] image = nativeWorld.ToArray();
        Span<byte> animation = image.AsSpan(AnimationOffset, 8 * ChannelSize);
        if (HasActiveChannel(animation) && HasVerifiedChannels(classicExecutable, nativeWorld))
        {
            return image;
        }
        InitializeChannels(image, animation);
        return image;
    }

    private static bool HasActiveChannel(ReadOnlySpan<byte> channels)
    {
        for (int offset = 0; offset < channels.Length; offset += ChannelSize)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(channels[offset..]) != 0)
            {
                return true;
            }
        }
        return false;
    }

    public static void InitializeChannels(ReadOnlySpan<byte> image, Span<byte> animation)
    {
        InitializeChannels(image, animation, display: null);
    }

    internal static void InitializeChannels(ReadOnlySpan<byte> image, Span<byte> animation, ChocoboWorldDisplayData? display)
    {
        if (image.Length != 512 || animation.Length != 128)
        {
            throw new ArgumentException("Expected a complete companion image and eight animation channels.");
        }
        for (int offset = 0; offset < animation.Length; offset += ChannelSize)
        {
            animation.Slice(offset, 14).Clear();
        }
        byte phase = image[47];
        byte step = image[52];
        switch (phase)
        {
            case 1:
                int facing = image[15] + 1;
                Set(animation, display, TravelBank, 0, facing, facing);
                Set(animation, display, TravelBank, 1, 15, 15);
                Set(animation, display, TravelBank, 2, 16, 16);
                break;
            case 2:
                (int main, int overlay) = EventClips(display, image[48], step, image[55]);
                Set(animation, display, EventBank, 0, main, step == 0 ? 1 : 0);
                Set(animation, display, EventBank, 1, overlay, 0);
                break;
            case 3:
                SetBattle(animation, display, step, image[54], image[509]);
                break;
            case 4:
            case 5:
            case 6:
                SetStatus(animation, display, image[54], image[0], image[7]);
                break;
            case 7:
                Set(animation, display, TravelBank, 0, 3, 3);
                Set(animation, display, TravelBank, 1, 15, 15);
                break;
            case >= 8 and <= 16:
                int rest = step == 1 ? 14 : phase - 3;
                int background = phase is 8 or 12 ? 17 : 18;
                Set(animation, display, TravelBank, 0, rest, rest);
                if (step == 1)
                {
                    Set(animation, display, TravelBank, 1, 15, 15);
                }
                Set(animation, display, TravelBank, 2, background, background);
                break;
            case 17:
                Set(animation, display, MedalBank, 0, 1, 1);
                break;
            case 20:
                Set(animation, display, StatusBank, 0, 30, 30);
                break;
            case 21:
                Set(animation, display, BattleBank, 0, 53, 0);
                Set(animation, display, BattleBank, 1, 54, 0);
                break;
            default:
                throw new NotSupportedException($"The Classic companion has no supported presentation for phase {phase}.");
        }
    }

    private static bool HasVerifiedChannels(string? executable, ReadOnlySpan<byte> nativeWorld)
    {
        if (executable is null)
        {
            return false;
        }
        try
        {
            return NativeChocoboWorldAnimationState.TryValidateImported(executable, nativeWorld, selectedBank: 0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void SetBattle(Span<byte> animation, ChocoboWorldDisplayData? display, int step, int savedEnemyClip, int flags)
    {
        int enemyClass = (flags & 4) != 0 ? 4 : (flags & 8) != 0 ? 5 : flags & 3;
        int idleEnemy = savedEnemyClip is 8 or 14 or 20 or 26 or 32 or 38 ? savedEnemyClip : 8 + enemyClass * 6;
        (int boko, int nextBoko) = step switch
        {
            3 or 4 => (3, 4),
            5 => (4, 2),
            8 => (5, 2),
            >= 9 and <= 12 => (7, 0),
            13 or 14 => (45, 46),
            >= 15 and <= 18 => (6, 0),
            _ => (2, 2)
        };
        (int enemy, int nextEnemy) = step switch
        {
            5 => (idleEnemy + 3, idleEnemy),
            6 or 7 => (idleEnemy + 1, idleEnemy + 2),
            8 => (idleEnemy + 2, idleEnemy),
            >= 9 and <= 12 => (idleEnemy + 4, idleEnemy),
            13 or 14 => (idleEnemy + 1, idleEnemy),
            >= 15 and <= 18 => (idleEnemy + 5, 0),
            _ => (idleEnemy, idleEnemy)
        };
        int badge = step is >= 15 and <= 18 ? 50 : step is >= 9 and <= 14 ? 51 : 0;
        Set(animation, display, BattleBank, 0, boko, nextBoko);
        Set(animation, display, BattleBank, 1, enemy, nextEnemy);
        Set(animation, display, BattleBank, 2, badge, badge);
        Set(animation, display, BattleBank, 3, 1, 1);
    }

    private static void SetStatus(Span<byte> animation, ChocoboWorldDisplayData? display, int page, int flags, int moveRange)
    {
        (int main, int overlay) = page switch
        {
            0 => (5, 0),
            1 => (6, 0),
            2 => (7, 0),
            3 => (19, 0),
            4 => (8, (flags & 128) == 0 ? 27 : 26),
            5 => ((flags & 16) != 0 ? 10 : 9, (flags & 16) != 0 ? 29 : 28),
            6 => (11 + moveRange, 0),
            _ => throw new InvalidDataException("The saved Chocobo World status page is outside the Classic range.")
        };
        Set(animation, display, StatusBank, 0, main, main);
        Set(animation, display, StatusBank, 1, overlay, overlay);
    }

    private static (int Main, int Overlay) EventClips(ChocoboWorldDisplayData? display, int kind, int step, int scene)
    {
        if (step == 0 || step == 7)
        {
            return (1, 0);
        }
        if (kind == 5 && step is 2 or 3 or 5)
        {
            return (14, 0);
        }
        if (display is not null)
        {
            return display.EventClips(kind, scene);
        }
        ReadOnlySpan<byte> script = kind switch
        {
            0 => [26, 0],
            1 => [2, 0, 3, 0, 25, 4],
            2 => [2, 0, 5, 0],
            3 => [2, 0, 5, 6],
            4 => [18, 0, 19, 0, 21, 0, 22, 0, 23, 0, 24, 0],
            5 => [12, 0, 13, 0, 14, 0],
            6 => [7, 0, 8, 0, 9, 0, 10, 0, 11, 0],
            8 => [16, 0, 17, 0],
            10 => [27, 28],
            11 => [29, 0, 22, 0],
            12 => [30, 0],
            13 => [31, 0, 32, 0, 33, 0],
            _ => []
        };
        if (script.IsEmpty)
        {
            return (1, 0);
        }
        int index = Math.Clamp(scene - 1, 0, script.Length / 2 - 1) * 2;
        return (script[index], script[index + 1]);
    }

    private static void Set(Span<byte> animation, ChocoboWorldDisplayData? display, uint resource, int channel, int clip, int next)
    {
        if (clip == 0)
        {
            return;
        }
        Span<byte> record = animation.Slice(channel * ChannelSize, ChannelSize);
        BinaryPrimitives.WriteUInt32LittleEndian(record, resource);
        record[8] = (byte)next;
        if (display is not null)
        {
            if (!NativeChocoboWorldAnimationState.StartChannel(record, display.Bank(resource), clip))
            {
                throw new InvalidDataException($"Invalid companion animation clip {clip}.");
            }
            return;
        }
        ReadOnlySpan<InitialClip> clips = resource switch
        {
            MedalBank => Medal,
            BattleBank => Battle,
            EventBank => Events,
            StatusBank => Status,
            TravelBank => Travel,
            _ => throw new InvalidDataException($"Unknown Classic companion animation bank {resource:X8}.")
        };
        foreach (InitialClip initial in clips)
        {
            if (initial.Clip != clip)
            {
                continue;
            }
            BinaryPrimitives.WriteUInt16LittleEndian(record[4..], initial.FrameId);
            BinaryPrimitives.WriteUInt16LittleEndian(record[6..], initial.NextWord);
            record[9] = initial.Frames;
            record[10] = initial.Hold;
            record[11] = initial.Clip;
            record[12] = unchecked((byte)initial.X);
            record[13] = unchecked((byte)initial.Y);
            return;
        }
        throw new InvalidDataException($"Classic companion animation clip {clip} has no verified initial frame.");
    }

    private readonly record struct InitialClip(byte Clip, ushort FrameId, ushort NextWord, byte Frames, byte Hold, sbyte X = 0, sbyte Y = 0);
}
