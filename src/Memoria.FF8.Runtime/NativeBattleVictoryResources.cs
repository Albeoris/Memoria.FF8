using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleVictoryResourceBinding(NativeBattleFileStaging Staging, NativeBattleGraphicsModel Model, uint NextRow);

public static class NativeBattleVictoryResources
{
    public const int FileId = 766;
    public const byte ResidentSequence = 18;
    public const byte AlternateSequence = 1;
    private const string BankPrefix = "victory-";

    public static string Bank(int section) => BankPrefix + section;

    public static bool IsVictoryPose(NativeBattleGraphicsModel model) => model.Sequence == ResidentSequence || model.ActiveAnimationBank?.StartsWith(BankPrefix, StringComparison.Ordinal) == true;

    public static NativeBattleVictoryModelSection? Section(ImmutableArray<NativeBattleVictoryModelSection> sections, int? style) => sections.FirstOrDefault(entry => entry.Model == style);

    public static NativeBattleGraphicsResource ReadAnimationBank(NativeBattleArchiveFile file, NativeBattleGraphicsResource original, int section)
    {
        int start = file.Section(section);
        ReadOnlySpan<byte> bank = file.Bytes.AsSpan(start, file.Section(section + 1) - start);
        int count = BinaryPrimitives.ReadInt32LittleEndian(bank);
        if (count is not (2 or 3))
        {
            throw new InvalidDataException("A victory bank requires its original body-only or paired animation directory.");
        }
        int body = NativeBattleDatDirectory.Section(bank, 0);
        int sequence = NativeBattleDatDirectory.Section(bank, 1);
        int end = BinaryPrimitives.ReadInt32LittleEndian(bank[(4 + count * 4)..]);
        int linked = count == 3 ? NativeBattleDatDirectory.Section(bank, 2) : end;
        if (end < linked || end > bank.Length)
        {
            throw new InvalidDataException("The selected victory animation bank exceeds its resource extent.");
        }
        NativeBattleGraphicsResource resource = original.BindAnimationBytes(bank[body..sequence].ToArray().ToImmutableArray(), count == 3 && original.LinkedPoseSource is not null ? bank[linked..end].ToArray().ToImmutableArray() : []);
        return (resource with { SequenceSection = bank[sequence..linked].ToArray().ToImmutableArray(), SequenceSectionAddress = null }).ApplyAnimationBankOverrides(Bank(section));
    }

    public static NativeBattleGraphicsModel UseAnimationBank(NativeBattleGraphicsModel model)
    {
        NativeBattleSequenceState state = model.SequenceState ?? throw new InvalidDataException("A victory bank requires its current sequence header.");
        return model with { Flags2 = (ushort)((model.Flags2 ?? throw new InvalidDataException("A victory bank requires the current model flags.")) | 8), SequenceState = state.WriteScriptWord(7, alternate: false, NativeBattleScriptValue.Scalar(state.Default2)) with { Default2 = 1 } };
    }

    public static NativeBattleVictoryResourceBinding Bind5022C0(NativeBattleFileStaging staging, NativeBattleModelCpuResources cpu, NativeBattleGraphicsModel model, uint row, uint directory, bool? independentLinked = null)
    {
        (NativeBattleGraphicsModel modelResult, uint next) = Bind5022C0(staging.ReadDat(directory), cpu, model, row, directory, address => staging.ReadResourcePointer(address), (address, pointer) => staging = staging.WriteResourcePointer(address, pointer), independentLinked);
        return new(staging, modelResult, next);
    }

    public static (NativeBattleGraphicsModel Model, uint NextRow) Bind5022C0(ImmutableArray<byte> bytes, NativeBattleModelCpuResources cpu, NativeBattleGraphicsModel model, uint row, uint directory, Func<uint, NativeBattleResourcePointer?> readPointer, Action<uint, NativeBattleResourcePointer?> writePointer, bool? independentLinked = null)
    {
        int animations = NativeBattleDatDirectory.Section(bytes.AsSpan(), 0);
        int sequences = NativeBattleDatDirectory.Section(bytes.AsSpan(), 1);
        int linked = NativeBattleDatDirectory.Section(bytes.AsSpan(), 2);
        writePointer(checked(row + 8), new(null, checked(directory + (uint)animations), sequences - animations));
        writePointer(checked(row + 12), new(null, checked(directory + (uint)sequences), linked - sequences));
        NativeBattleResourceRowReference source = model.ActiveStagedResourceRow100 is uint active ? new(null, active) : new(model.ActiveResourceRow100 ?? throw new NotSupportedException("Native5022C0 requires its actual current resource row."), null);
        Copy(source, row, 12);
        uint next = checked(row + 16);
        uint? linkedRow = model.LinkedStagedResourceRow;
        bool hasLinkedAnimationSection = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan()) == 3;
        if (hasLinkedAnimationSection && model.EquipmentPresentationRole != NativeBattleEquipmentPresentationRole.FreeHands && (independentLinked ?? (model.LinkedTransform is not null)))
        {
            NativeBattleResourceRowReference linkedSource = linkedRow is uint previous ? new(null, previous) : new(model.LinkedTextureResourceIndex ?? throw new NotSupportedException("Native5022C0 requires the actual linked object's resource row."), null);
            writePointer(checked(next + 8), new(null, checked(directory + (uint)linked), bytes.Length - linked));
            Copy(linkedSource, next, 4);
            linkedRow = next;
            next = checked(next + 16);
        }
        NativeBattleSequenceState? state = model.SequenceState;
        if ((model.ModelId4 ?? throw new NotSupportedException("Native5022C0 requires its model BYTE4.")) < 16)
        {
            model = UseAnimationBank(model);
            state = model.SequenceState;
        }
        model = model with { Flags2 = (ushort)((model.Flags2 ?? throw new NotSupportedException("Native5022C0 requires model WORD2.")) | 8), ActiveResourceRow100 = null, ActiveStagedResourceRow100 = row, LinkedStagedResourceRow = linkedRow, SequenceState = state };
        return (model with { ActiveAnimationDirectory = directory, ActiveAnimationBank = null }, next);

        void Copy(NativeBattleResourceRowReference original, uint destination, byte mask)
        {
            NativeBattleResourceRowBinding.CopyFields502270<NativeBattleResourceRowReference, NativeBattleResourcePointer?>(original, new(null, destination), mask, Read, (target, field, pointer) => writePointer(checked(target.StagingAddress!.Value + (uint)field * 4), pointer?.WithNativeAddressEncoding()));
        }

        NativeBattleResourcePointer? Read(NativeBattleResourceRowReference owner, int field)
        {
            if (owner.StagingAddress is uint address)
            {
                return readPointer(checked(address + (uint)field * 4));
            }
            int[] offsets = [12, 16, 20, 44];
            if (owner.CpuRow is not int alias || cpu.Rows.IsDefault || (uint)alias >= (uint)cpu.Rows.Length || cpu.Rows[alias] is not { } original)
            {
                throw new InvalidDataException("Native resource rebinding requires a CPU alias within the owned resource rows.");
            }
            if (!original.Fields.TryGetValue(offsets[field], out NativeBattleModelCpuReference? reference))
            {
                return null;
            }
            return reference is null ? new(null, 0) : new(reference, null);
        }
    }

    public static NativeBattleGraphicsResource Resolve(NativeBattleFileStaging staging, NativeBattleModelCpuResources cpu, NativeBattleGraphicsModel model, NativeBattleGraphicsResource original)
    {
        return ResolveOwned(model, original, staging.ReadResourcePointer, Read);

        byte[] Read(NativeBattleResourcePointer pointer, int length)
        {
            return NativeBattleModelResourceView.Open(cpu, staging, pointer, length).Read(0, length);
        }
    }

    public static NativeBattleGraphicsResource Resolve(NativeBattleGraphicsModel model, NativeBattleGraphicsResource original, Func<uint, NativeBattleResourcePointer?> readPointer, Func<NativeBattleResourcePointer, int, byte[]> read)
    {
        // A caller-supplied reader may reuse its storage.
        return ResolveOwned(model, original, readPointer, (pointer, length) => read(pointer, length).AsSpan().ToArray());
    }

    // Only the engine's detached byte reads can transfer ownership directly to an immutable pose.
    internal static NativeBattleGraphicsResource ResolveOwned(NativeBattleGraphicsModel model, NativeBattleGraphicsResource original, Func<uint, NativeBattleResourcePointer?> readPointer, Func<NativeBattleResourcePointer, int, byte[]> readOwned)
    {
        uint row = model.ActiveStagedResourceRow100 ?? throw new InvalidOperationException("No staged resource row is selected.");
        NativeBattlePoseSource pose = new(Skeleton(row), Block(checked(row + 8))) { ActionBoneAliases = original.PoseSource?.ActionBoneAliases ?? [], RetargetBinding = original.PoseSource?.RetargetBinding };
        NativeBattlePoseSource? linked = original.EquipmentPresentationRole == NativeBattleEquipmentPresentationRole.FreeHands ? null : model.LinkedStagedResourceRow is uint linkedRow ? new(Skeleton(linkedRow), Block(checked(linkedRow + 8))) : original.LinkedPoseSource;
        NativeBattleGraphicsResource resource = original with { SequenceSection = Block(checked(row + 12)), PoseSource = pose, AnimationFrames = NativeBattlePoseDecoder.ReadFrameCounts(pose.Animations.AsSpan()), LinkedPoseSource = linked, LinkedAnimationFrames = linked is null ? [] : NativeBattlePoseDecoder.ReadFrameCounts(linked.Animations.AsSpan()) };
        resource = resource.ApplyAnimationBankOverrides(model.ActiveAnimationBank, model.ActiveAnimationDirectory);
        resource.Validate();
        return resource;

        ImmutableArray<byte> Skeleton(uint pointerRow)
        {
            NativeBattleResourcePointer pointer = readPointer(pointerRow) ?? throw new NotSupportedException("Native staged skeleton pointer remains unknown.");
            byte count = Read(pointer, 1)[0];
            return Read(pointer, checked(16 + 48 * count));
        }

        ImmutableArray<byte> Block(uint address)
        {
            NativeBattleResourcePointer pointer = readPointer(address) ?? throw new NotSupportedException("Native staged resource pointer remains unknown.");
            return Read(pointer, pointer.Length ?? throw new NotSupportedException("Native staged animation/sequence extent is not owned after its pointer bytes changed."));
        }

        ImmutableArray<byte> Read(NativeBattleResourcePointer pointer, int length) => ImmutableCollectionsMarshal.AsImmutableArray(readOwned(pointer, length));
    }
}
