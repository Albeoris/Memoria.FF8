using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public enum NativeBattleSequenceReferenceKind
{
    OriginalSlot,
    FirstMatchingModel,
    AllMatchingModels
}

public readonly record struct NativeBattleSequenceReference(NativeBattleSequenceReferenceKind Kind, byte Operand);

/// <summary>Reads possible source-formation model operands without evaluating a sequence.</summary>
public static class NativeBattleSequenceDependencies
{
    public static ImmutableArray<NativeBattleSequenceReference> Read(NativeBattleGraphicsResource resource)
    {
        HashSet<NativeBattleSequenceReference> dependencies = [];
        Scan(resource, null, (opcode, position, end, _, _) =>
        {
            if (NativeBattleSequenceEncoding.ModelReference(opcode, position < end ? resource.SequenceSection[position] : (byte)0) is { } reference)
            {
                dependencies.Add(reference);
            }
        });
        return dependencies.OrderBy(reference => reference.Kind).ThenBy(reference => reference.Operand).ToImmutableArray();
    }

    internal static void ReadSounds(NativeBattleGraphicsResource resource, byte sequence, byte model, ImmutableArray<uint> actorSounds, HashSet<uint> effects)
    {
        Scan(resource, sequence, (opcode, position, _, _, _) =>
        {
            if (opcode is not (0x97 or 0x98 or 0xB5 or 0xB6 or 0xB8))
            {
                return;
            }
            NativeBattleSequenceSound sound = new(resource.SequenceSection[position], opcode is not (0x98 or 0xB8), resource.SequenceSection[position + 1], 0) { OverrideOnContact4 = opcode is 0x97 or 0x98 };
            if (NativeBattleSequenceAudio.ReadEffect(sound, model, actorSounds, overridden: false) is uint effect)
            {
                effects.Add(effect);
            }
            if (sound.OverrideOnContact4 && NativeBattleSequenceAudio.ReadEffect(sound, model, actorSounds, overridden: true) is uint alternate)
            {
                effects.Add(alternate);
            }
        });
    }

    /// <summary>Finds the body clip playing at a physical contact, or at projectile launch for a ranged attack.</summary>
    public static byte ReadPlayerAttackPose(NativeBattleGraphicsResource resource, byte sequence) => ReadPlayerAttackTiming(resource, sequence).Pose;

    public static (byte Pose, int? Contact) ReadPlayerAttackTiming(NativeBattleGraphicsResource resource, byte sequence) => ReadPlayerPose(resource, sequence, null);

    /// <summary>Magic and item sequences hold the delivery pose across their B9 timed waits.</summary>
    public static byte ReadPlayerHeldPose(NativeBattleGraphicsResource resource, byte sequence) => ReadPlayerPose(resource, sequence, 0xB9).Pose;

    /// <summary>Victory may hold or repeat the same clip. A multi-clip script requires its native playback owner.</summary>
    public static byte ReadPlayerVictoryPose(NativeBattleGraphicsResource resource, byte sequence)
    {
        HashSet<byte?> poses = [];
        Scan(resource, sequence, (_, _, _, pose, _) =>
        {
            if (pose.HasValue)
            {
                poses.Add(pose);
            }
        }, trackPose: true);
        return UniquePlayerPose(sequence, poses);
    }

    /// <summary>A2 restores the previous stance after a hit. A3 makes the down pose the new stance.</summary>
    public static byte ReadPlayerReactionPose(NativeBattleGraphicsResource resource, byte sequence, bool knockedOut) => ReadPlayerPose(resource, sequence, knockedOut ? (byte)0xA3 : (byte)0xA2).Pose;

    private static (byte Pose, int? Contact) ReadPlayerPose(NativeBattleGraphicsResource resource, byte sequence, byte? poseOpcode)
    {
        HashSet<byte?> candidates = [];
        HashSet<byte?> launches = [];
        HashSet<int?> contacts = [];
        Scan(resource, sequence, (opcode, _, _, pose, frame) =>
        {
            // An already active stance can restore its state without selecting a new clip.
            if (poseOpcode.HasValue ? opcode == poseOpcode && pose.HasValue : opcode is 0xAA or 0xB2 or 0xB7)
            {
                candidates.Add(pose);
                contacts.Add(frame);
            }
            else if (poseOpcode is null && opcode == 0xB0)
            {
                launches.Add(pose);
            }
        }, trackPose: true, trackFrame: poseOpcode is null);
        // A projectile launch identifies the pose but does not establish a hit frame.
        return (UniquePlayerPose(sequence, candidates.Count == 0 ? launches : candidates), contacts.Count == 1 ? contacts.Single() : null);
    }

    private static byte UniquePlayerPose(byte sequence, HashSet<byte?> poses)
    {
        if (poses.Count != 1 || poses.Single() is not byte selected)
        {
            throw new NotSupportedException($"Player sequence {sequence} does not identify a unique body pose.");
        }
        return selected;
    }

    private static void Scan(NativeBattleGraphicsResource resource, byte? selected, Action<byte, int, int, byte?, int?> visit, bool trackPose = false, bool trackFrame = false)
    {
        resource.Validate();
        int count = BinaryPrimitives.ReadUInt16LittleEndian(resource.SequenceSection.AsSpan());
        if (count > byte.MaxValue)
        {
            throw new InvalidDataException("Native sequence directory exceeds the BYTE sequence selector.");
        }

        Dictionary<(int Offset, int End, byte? Pose), int?> visited = [];
        Stack<(int Offset, int End, byte? Pose, int? Frame)> pending = new();
        if (selected is byte index)
        {
            PushSequence(index);
        }
        else
        {
            for (int sequence = 1; sequence <= count; sequence++)
            {
                PushSequence((byte)sequence);
            }
        }

        while (pending.TryPop(out var path))
        {
            if (path.Offset < 2 + count * 2 || path.End > resource.SequenceSection.Length || path.Offset > path.End)
            {
                throw new InvalidDataException("Native sequence dependency cursor exceeds its original program.");
            }
            if (path.Offset == path.End)
            {
                continue;
            }
            int? frame = path.Frame;
            var key = (path.Offset, path.End, path.Pose);
            if (visited.TryGetValue(key, out int? previous))
            {
                if (!previous.HasValue || previous == frame)
                {
                    continue;
                }
                // Converging branches (including loops) can agree on the pose without agreeing on its frame.
                frame = null;
            }
            visited[key] = frame;

            int position = path.Offset;
            byte opcode = NativeBattleSequenceEncoding.ReadOpcode(resource.SequenceSection, ref position);
            int next = NativeBattleSequenceEncoding.NextOffset(resource, opcode, path.Offset, position);
            if (next > path.End)
            {
                throw new InvalidDataException("Native sequence operands exceed their original program.");
            }
            byte? pose = path.Pose;
            if (trackPose)
            {
                pose = opcode switch
                {
                    < 0x80 => opcode,
                    0xA0 => resource.SequenceSection[position],
                    _ => pose
                };
            }
            if (trackFrame && pose is byte clip && !resource.AnimationFrames.IsDefault && clip < resource.AnimationFrames.Length && resource.AnimationFrames[clip] > 0)
            {
                int last = resource.AnimationFrames[clip] - 1;
                // The short selector waits for completion. A0 publishes the first frame immediately.
                // B9 stores the operand minus one in the BYTE wait counter. BA advances only the pose.
                frame = opcode switch
                {
                    < 0x80 => last,
                    0xA0 => path.Pose != pose || last == 0 ? 0 : null,
                    0xA1 or 0xA9 or 0xBA when frame.HasValue => Math.Min(last, frame.Value + 1),
                    0xB9 when frame.HasValue => Math.Min(last, frame.Value + unchecked((byte)(resource.SequenceSection[position] - 1)) + 1),
                    _ => frame
                };
            }
            else
            {
                frame = null;
            }
            visit(opcode, position, path.End, pose, frame);
            if (selected.HasValue && opcode is 0xA7 or 0xAC)
            {
                PushSequence(resource.SequenceSection[position], pose, frame);
            }
            if (NativeBattleScriptExpressions.IsBranch(opcode))
            {
                int branch = checked(path.Offset + NativeBattleScriptExpressions.ReadRelativeOffset(opcode, resource.SequenceSection.AsSpan()[position..next]));
                if (branch != path.End)
                {
                    int branchEnd = FindProgramEnd(branch, path.End);
                    pending.Push((branch, branchEnd, pose, frame));
                }
                if (NativeBattleScriptExpressions.IsUnconditionalBranch(opcode))
                {
                    continue;
                }
            }
            if (opcode == 0xB4 && (resource.SequenceSection[position + 1] & 8) != 0)
            {
                // A suppressed contact does not consume its optional bone operand.
                pending.Push((next - 1, path.End, pose, frame));
            }
            if (opcode is not (0xA2 or 0xA7 or 0xAC))
            {
                pending.Push((next, path.End, pose, frame));
            }
        }

        void PushSequence(byte sequence, byte? pose = null, int? frame = null)
        {
            if (sequence != 0 && resource.Contains(sequence))
            {
                pending.Push((resource.SequenceStart(sequence), resource.SequenceEnd(sequence), pose, frame));
            }
        }

        int FindProgramEnd(int offset, int currentEnd)
        {
            if (offset >= currentEnd)
            {
                int end = resource.SequenceSection.Length;
                for (int sequence = 1; sequence <= count; sequence++)
                {
                    int start = resource.SequenceStart((byte)sequence);
                    if (start > offset)
                    {
                        end = Math.Min(end, start);
                    }
                }
                return end;
            }
            return currentEnd;
        }
    }
}

internal static class NativeBattleSequenceEncoding
{
    private static readonly byte[] OperandWidths = BuildOperandWidths();

    public static byte ReadOpcode(ImmutableArray<byte> program, ref int position)
    {
        if ((uint)position >= program.Length)
        {
            throw new InvalidDataException("Native sequence cursor exceeds its original bounded program.");
        }
        byte opcode = program[position++];
        int width = OperandWidths[opcode];
        if (width != byte.MaxValue && position > program.Length - width)
        {
            throw new InvalidDataException("Native sequence operands exceed their original bounded program.");
        }
        return opcode;
    }

    public static int NextOffset(NativeBattleGraphicsResource resource, byte opcode, int origin, int position)
    {
        int width = OperandWidths[opcode];
        if (width != byte.MaxValue)
        {
            return position + width;
        }

        ImmutableArray<byte> source = resource.SequenceSection;
        return opcode switch
        {
            0x97 or 0x98 or 0xB5 or 0xB6 or 0xB8 when position + 1 < source.Length => position + SoundOperandWidth(source[position + 1]),
            0x99 or 0xB1 => NativeBattleAuxiliaryState.SkipSoundParticleProgram(source, position + 1),
            0x9F => NativeBattleAuxiliaryState.SkipSoundParticleProgram(source, position),
            0xAB => NativeBattleRenzokukenRules.ReadBlockEnd(source.AsSpan(), origin),
            0xB0 or 0xB4 => NativeBattleSequenceParticles.ReadOperandEnd(new(source, position)),
            _ => throw new NotSupportedException($"Native sequence opcode{opcode:X2} has no bounded dependency contract.")
        };
    }

    public static int SoundOperandWidth(byte attribute) => (attribute & 2) != 0 ? 3 : 2;

    public static NativeBattleSequenceReference? ModelReference(byte opcode, byte operand)
    {
        return opcode switch
        {
            0x90 when operand >= 16 => new(NativeBattleSequenceReferenceKind.FirstMatchingModel, operand),
            0x90 when operand >= 3 => new(NativeBattleSequenceReferenceKind.OriginalSlot, operand),
            0x92 when operand < NativeBattleModelBoundary.CellCount => new(NativeBattleSequenceReferenceKind.OriginalSlot, operand),
            0x93 when operand >= 16 => new(NativeBattleSequenceReferenceKind.AllMatchingModels, operand),
            0x93 or 0x9E => new(NativeBattleSequenceReferenceKind.OriginalSlot, operand),
            _ => null
        };
    }

    private static byte[] BuildOperandWidths()
    {
        byte[] widths = new byte[256];
        for (int opcode = 0x80; opcode < widths.Length; opcode++)
        {
            widths[opcode] = opcode switch
            {
                >= 0xC0 => NativeBattleScriptExpressions.OperandWidth((byte)opcode),
                0x80 or 0x81 or 0x83 or 0x84 or 0x90 or 0x92 or 0x9A or 0xA0 or 0xA5 or 0xA7 or 0xA8 or 0xAC or 0xAF or 0xB9 or 0xBC or 0xBE or 0xBF => 1,
                0x91 or 0x93 or 0x9B or 0x9E or 0xBD => 2,
                0x96 => 3,
                0xAD => 4,
                0xAE => 5,
                0xA6 => 9,
                0x97 or 0x98 or 0x99 or 0x9F or 0xAB or 0xB0 or 0xB1 or 0xB4 or 0xB5 or 0xB6 or 0xB8 => byte.MaxValue,
                _ => 0
            };
        }
        return widths;
    }
}
