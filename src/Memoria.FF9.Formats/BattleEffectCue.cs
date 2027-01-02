using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>A visual effect request carried by a battle sequence instruction.</summary>
public readonly record struct BattleEffectCue(int Id, byte Bone = 0, byte SecondBone = 0, byte Parameter = 0, byte Flags = 0, int Delay = 0);

public enum BattleVisualOperation
{
    Wait,
    Calculate,
    Approach,
    AdvanceZ,
    Return,
    Animation,
    WaitAnimation,
    Effect,
    WaitLoaded,
    Start,
    Turn,
    Move,
    MoveBy,
    Hide,
    Show,
    Scale,
    Message,
    Title,
    CameraNumber,
    Camera,
    ForcedCamera,
    Fade,
    Idle,
    TexturePlay,
    TextureOnce,
    TextureStop,
    TargetBone,
    Shadow,
    Sound,
    Finish
}

public readonly record struct BattleVisualStep(BattleVisualOperation Operation, int Value = 0, int X = 0, int Y = 0, int Z = 0);

/// <summary>Presentation commands from one enemy battle sequence, with local motion indices resolved.</summary>
public sealed record BattleVisualSequence(IReadOnlyList<BattleEffectCue> Effects, IReadOnlyList<BattleVisualStep> Steps)
{
    public BattleEffectCue? Effect => Effects.Count > 0 ? Effects[0] : null;

    public static BattleVisualSequence Read(ReadOnlySpan<byte> file, int sequence)
    {
        if (file.Length < 8 || file.U16(0) != 4 || (uint)sequence >= file.U16(4))
        {
            throw new InvalidDataException("Invalid battle sequence directory.");
        }

        int count = file.U16(4);
        int animations = 8 + count * 2;
        int bases = animations + file.U16(6) * 4;
        if (bases + count > file.Length)
        {
            throw new InvalidDataException("Truncated battle animation directory.");
        }

        int offset = file.U16(8 + sequence * 2);
        if (offset == 0)
        {
            return new BattleVisualSequence([], []);
        }

        int end = file.Length;
        for (int i = 0; i < count; i++)
        {
            int other = file.U16(8 + i * 2);
            if (other > offset)
            {
                end = Math.Min(end, other + file.U16(0));
            }
        }

        List<BattleEffectCue> effects = [];
        List<BattleVisualStep> steps = [];
        for (int at = offset + file.U16(0); at < end;)
        {
            int opcode = file[at];
            int length = opcode switch
            {
                0 or 24 => 0,
                2 or 7 or 9 or 10 or 11 => 1,
                1 or 4 or 5 or 14 or 16 or 17 or 18 or 21 or 22 or 23 or 28 or 29 or 31 or 32 or 33 => 2,
                13 or 15 => 3,
                3 or 12 or 30 => 4,
                6 => 5,
                20 or 25 => 6,
                19 or 27 => 8,
                8 or 26 => 9,
                _ => throw new NotSupportedException($"Unsupported battle sequence opcode {opcode}.")
            };
            if (length == 0)
            {
                if (opcode == 0)
                {
                    steps.Add(new BattleVisualStep(BattleVisualOperation.WaitAnimation));
                }
                return new BattleVisualSequence(effects, steps);
            }
            if (length > end - at)
            {
                break;
            }

            switch (opcode)
            {
                case 1:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Wait, file[at + 1]));
                    break;
                case 2:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Calculate));
                    break;
                case 3:
                case 30:
                    steps.Add(new BattleVisualStep(opcode == 3 ? BattleVisualOperation.Approach : BattleVisualOperation.AdvanceZ, file[at + 1], Z: file.I16(at + 2)));
                    break;
                case 4:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Return, file[at + 1]));
                    break;
                case 5:
                    int local = file[at + 1];
                    int index = file[bases + sequence] + local;
                    if (local != 255 && index >= file.U16(6))
                    {
                        throw new InvalidDataException($"Missing battle animation {index}.");
                    }
                    int animation = local == 255 ? -1 : BinaryPrimitives.ReadInt32LittleEndian(file[(animations + index * 4)..]);
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Animation, animation));
                    break;
                case 6:
                case 8:
                case 26:
                    BattleEffectCue effect = opcode == 6
                        ? new BattleEffectCue(file.U16(at + 1), file[at + 3], Delay: file[at + 4] + 1)
                        : new BattleEffectCue(file.U16(at + 1), file[at + 3], file[at + 5], file[at + 7], (byte)(opcode == 26 ? 1 : 0));
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Effect, effects.Count));
                    effects.Add(effect);
                    break;
                case 7:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.WaitAnimation, 1));
                    break;
                case 9:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.WaitLoaded));
                    break;
                case 10:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Start));
                    break;
                case 11:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Finish));
                    break;
                case 12:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Scale, file.I16(at + 1), file[at + 3]));
                    break;
                case 13:
                case 15:
                    steps.Add(new BattleVisualStep(opcode == 13 ? BattleVisualOperation.Hide : BattleVisualOperation.Show, file.U16(at + 1)));
                    break;
                case 14:
                case 16:
                case 17:
                case 18:
                case 21:
                case 22:
                case 23:
                case 28:
                case 29:
                case 31:
                case 32:
                case 33:
                    BattleVisualOperation operation = opcode switch
                    {
                        14 => BattleVisualOperation.Message,
                        33 => BattleVisualOperation.Title,
                        16 => BattleVisualOperation.CameraNumber,
                        17 => BattleVisualOperation.Idle,
                        18 => BattleVisualOperation.Camera,
                        21 => BattleVisualOperation.TexturePlay,
                        22 => BattleVisualOperation.TextureOnce,
                        23 => BattleVisualOperation.TextureStop,
                        28 => BattleVisualOperation.TargetBone,
                        29 => BattleVisualOperation.Fade,
                        31 => BattleVisualOperation.Shadow,
                        32 => BattleVisualOperation.ForcedCamera,
                        _ => throw new InvalidOperationException()
                    };
                    steps.Add(new BattleVisualStep(operation, file[at + 1]));
                    break;
                case 25:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Sound, file.U16(at + 1), file[at + 3], file[at + 5]));
                    break;
                case 19:
                case 27:
                    steps.Add(new BattleVisualStep(opcode == 19 ? BattleVisualOperation.Move : BattleVisualOperation.MoveBy, file[at + 1], file.I16(at + 2), file.I16(at + 4), file.I16(at + 6)));
                    break;
                case 20:
                    steps.Add(new BattleVisualStep(BattleVisualOperation.Turn, file[at + 5], file.U16(at + 1), file.I16(at + 3)));
                    break;
            }

            at += length;
        }

        throw new InvalidDataException($"Truncated battle sequence {sequence}.");
    }
}
