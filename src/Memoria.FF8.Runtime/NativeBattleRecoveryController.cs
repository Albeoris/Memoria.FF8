using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>811F70/7F7CB0/7F2810: one original recovery controller with physical pools, ordered callbacks and header/contact selectors.</summary>
public static class NativeBattleRecoveryController
{
    public static NativeBattleRecoveryFrame Initialize(NativeBattleEffectMemory memory, NativeBattleOriginalEffectState effect, NativeBattleActionPacketsState packets, NativeBattleRecoveryResources resources)
    {
        NativeBattleRecoveryProfile profile = NativeBattleRecoveryProfile.ForEffect(resources.Effect);
        effect.Validate();
        packets.Validate();
        RequireResources(effect, resources, profile);
        NativeBattleEffectParameters parameters = effect.Parameters ?? throw new InvalidDataException("Native recovery entry requires50AFC0 parameters.");
        NativeBattleEffectHierarchy hierarchy = new(Enumerable.Range(0, 4).Select(index => NativeBattleEffectTaskPool.Initialize(profile.Descriptors[index], profile.Banks[index], new ushort[] { 100, 88, 676, 64 }[index], new ushort[] { 2, 4, 4, 10 }[index])).ToImmutableArray());
        NativeBattleEffectHierarchyAppend root = hierarchy.Append8DC540(0, profile.MainCallback, 100);
        hierarchy = root.Hierarchy;
        NativeBattleActionHeaderSlot header = packets.ReadHeader(parameters.Header);
        BattleContactCursor firstContact = header.FirstContact;
        BattleModelOwner target = packets.ReadContact(firstContact).Primary.Recipient;
        int targets = header.ReadContactCount();
        byte groups = header.ReadRepeatModeMinusOne();
        int maximum = NativeBattleEffectRootTask.LastContactPosition(targets);
        if (maximum < groups)
        {
            maximum = groups;
        }
        NativeBattleEffectTaskActors actors = new(header.Source, target, packets.ModelAliases);
        NativeBattleModulePoolTask task = actors.WriteTo(hierarchy.Read(root.Address).WriteDword(0x0C, 0x1D99A78).WriteByte(0x29, 0)).WriteContactCount(0x5A, targets).WriteWord(0x58, groups).WriteTraversalPosition(0x2F, maximum);
        hierarchy = hierarchy.Write(root.Address, task);
        int source = effect.ResourcePointers.SingleOrDefault(pointer => pointer.GlobalAddress == profile.InitializerGlobal)?.ArenaOffset ?? throw new NotSupportedException("Native recovery entry requires its actual initializer pointer, including texture-skip entries.");
        if (source > NativeBattleEffectArena.Length - 2 * profile.DrawBankBytes)
        {
            throw new InvalidDataException("Native recovery entry draw/auxiliary banks leave the571870 arena.");
        }
        if ((parameters.Flags79 & 1) == 0)
        {
            NativeBattleEffectTextureState textures = memory.Textures ?? throw new NotSupportedException("Native recovery entry requires the retained505E30 texture queue.");

            (textures, _) = textures.EnqueueArenaTim505E30(memory.Arena ?? throw new NotSupportedException("Native recovery entry requires its loaded571870 arena."), source);
            memory = memory with { Textures = textures };
        }
        return new(memory, effect with { Pools = hierarchy.Pools, ReturnedDescriptor = profile.Descriptors[0] }, new(source, null, null, checked(source + 2 * profile.DrawBankBytes), null));
    }

    public static NativeBattleRecoveryControllerStep Advance(NativeBattleRecoveryFrame frame, NativeBattleRecoveryControllerInputs inputs, NativeBattleRecoveryResources resources, Func<NativeBattleRecoveryFrame, uint, NativeBattleRecoveryLeafStep>? advanceLeaf = null)
    {
        if (frame.Effect.ReturnedDescriptor == 0)
        {
            return new(frame, [], []);
        }
        NativeBattleRecoveryProfile profile = NativeBattleRecoveryProfile.ForEffect(resources.Effect);
        RequireResources(frame.Effect, resources, profile);
        RequireController(frame.Effect, profile);
        NativeBattleEffectParameters parameters = frame.Effect.Parameters!;
        inputs.Camera.Validate();
        NativeBattleRecoveryFrame current = frame with { State = frame.State with { CopiedCamera = inputs.Camera } };
        NativeBattleEffectHierarchy hierarchy = new(frame.Effect.Pools);
        ImmutableArray<BattleContactOccurrence>.Builder contacts = ImmutableArray.CreateBuilder<BattleContactOccurrence>();
        ImmutableArray<NativeBattleModuleSound>.Builder sounds = ImmutableArray.CreateBuilder<NativeBattleModuleSound>();
        NativeBattleEffectTaskActors Select(uint pointer, sbyte group, int target) => NativeBattleCureController.SelectActors(parameters, inputs.Packets, pointer, group, target);
        NativeBattleEffectHierarchyStep main = hierarchy.Advance(0, (state, address) =>
        {
            NativeBattleModulePoolTask task = state.Read(address);
            if (task.Callback != profile.MainCallback)
            {
                throw new NotSupportedException("Native Mega-Potion/Elixir/Megalixir main pool has an unsupported callback.");
            }
            bool odd = (task.ReadWord(0x5C) & 1) != 0;
            current = current with { State = current.State with { PrimaryDrawCursor = checked(current.State.SourceArenaOffset + (odd ? 0 : profile.DrawBankBytes)), SecondaryDrawCursor = checked(current.State.SourceArenaOffset + (odd ? profile.DrawBankBytes : 2 * profile.DrawBankBytes)) } };
            task = NativeBattleEffectModelHelpers.UpdateCaster8DC740(task, parameters, inputs.ReadModel, inputs.ReadPoseSource);
            state = state.Write(address, task);
            switch (unchecked((sbyte)task.ReadByte(0x29)))
            {
                case 0:
                case 1:
                case 7:
                case 8:
                    state = Next(state, address);
                    break;
                case 2:
                    if (task.ReadByte(0x28) == 0)
                    {
                        int first = current.State.AuxiliaryCursor;
                        int second = checked(first + profile.EmitterBytes);
                        int end = checked(second + profile.GeometryBytes);
                        NativeBattleEffectArena arena = current.Memory.Arena ?? throw new NotSupportedException("Native recovery node-pool clear requires its retained effect arena.");
                        arena = arena.Write(first, new byte[profile.EmitterBytes]);
                        arena = arena.Write(second, new byte[profile.GeometryBytes]);
                        current = current with { Memory = current.Memory with { Arena = arena }, State = current.State with { Emitters = first, Geometry = second, AuxiliaryCursor = end, EmitterScanCursor = 0, GeometryScanCursor = 0, EmitterResetWord = 0, GeometryResetWord = 0 } };
                        state = state.Append8DC540(3, profile.FadeInCallback, 64, address, Select).Hierarchy;
                        state = Next(state, address);
                    }
                    break;
                case 3:
                    NativeBattleEffectHierarchyAppend target = state.Append8DC540(1, profile.TargetCallback, 88, address, Select);
                    state = target.Hierarchy;
                    if (target.Address != 0)
                    {
                        // The wait flag belongs to the admitted child. A full physical pool
                        // retains this occurrence for a later pass while live children retire.
                        state.Read(address).WriteByte(0x63, 1);
                        state = Next(state, address);
                    }
                    break;
                case 4:
                    if (task.ReadByte(0x63) == 0)
                    {
                        if (task.ReadTraversalPosition(0x2B) < task.ReadContactCount(0x5A) - 1)
                        {
                            task = task.WriteTraversalPosition(0x2B, checked(task.ReadTraversalPosition(0x2B) + 1)).WriteTraversalPosition(0x2E, checked(task.ReadTraversalPosition(0x2E) + 1)).WriteByte(0x29, unchecked((byte)(task.ReadByte(0x29) - 1)));
                        }
                        else
                        {
                            task = task.WriteWord(0x60, profile.RootWait).WriteByte(0x29, unchecked((byte)(task.ReadByte(0x29) + 1)));
                        }
                        state = state.Write(address, task);
                    }
                    break;
                case 5:
                    task = task.WriteWord(0x60, unchecked((ushort)(task.ReadWord(0x60) - 1)));
                    state = state.Write(address, task);
                    if (unchecked((short)task.ReadWord(0x60)) <= 0)
                    {
                        state = state.Append8DC540(3, profile.FadeOutCallback, 64, address, Select).Hierarchy;
                        state = Next(state, address);
                    }
                    break;
                case 6:
                    if (task.ReadWord(0x5E) == 0)
                    {
                        state = Next(state, address);
                    }
                    break;
                case 9:
                    state = state.Write(address, task.WriteByte(0x26, (byte)(task.ReadByte(0x26) | 1)));
                    state = Next(state, address);
                    break;
                case 10:
                    break;
                default:
                    throw new InvalidDataException("Native recovery main signed phase exceeds its eleven original callbacks.");
            }
            state = state.Write(address, state.Read(address).WriteWord(0x5E, 0));
            current = current with { State = current.State with { PassEmitterCount = 0, PassGeometryCount = 0 } };
            int survivors = 0;
            for (int pool = 1; pool < 4; pool++)
            {
                int selected = pool;
                NativeBattleEffectHierarchyStep children = state.Advance(pool, (childState, childAddress) =>
                {
                    if (selected == 1)
                    {
                        return AdvanceChild(childState, childAddress);
                    }
                    current = current with { Effect = current.Effect with { Pools = childState.Pools } };
                    NativeBattleRecoveryLeafStep leaf = (advanceLeaf ?? throw new NotSupportedException($"Native recovery callback0x{childState.Read(childAddress).Callback:X} requires its original private context/rendering contract."))(current, childAddress);
                    current = leaf.Frame;
                    return new(new(current.Effect.Pools), leaf.Result);
                });
                state = children.Hierarchy;
                survivors = unchecked((ushort)(survivors + children.Survivors));
                state = state.Write(address, state.Read(address).WriteWord(0x5E, (ushort)survivors));
            }
            task = state.Read(address);
            task = task.WriteWord(0x5C, unchecked((ushort)(task.ReadWord(0x5C) + 1))).WriteWord(0x24, unchecked((ushort)(task.ReadWord(0x24) + 1)));
            state = state.Write(address, task);
            bool complete = (task.ReadByte(0x26) & 1) != 0 && task.ReadByte(0x28) == 0;
            return new(complete ? state.Complete8DC530(address) : state, complete ? 2 : 0);
        });
        NativeBattleOriginalEffectState effect = current.Effect with { Pools = main.Hierarchy.Pools, ReturnedDescriptor = main.Survivors == 0 ? 0u : profile.Descriptors[0] };
        return new(current with { Effect = effect }, contacts.ToImmutable(), sounds.ToImmutable());

        NativeBattleEffectHierarchyCallback AdvanceChild(NativeBattleEffectHierarchy state, uint address)
        {
            NativeBattleModulePoolTask task = state.Read(address);
            if (task.Callback != profile.TargetCallback)
            {
                throw new NotSupportedException("Native Mega-Potion/Elixir/Megalixir child pool has an unsupported callback.");
            }
            BattleModelOwner target = task.ReadExecutionReference<BattleExecutionReference.Model>(0x2D, 1).Owner;
            if (inputs.ReadForeignTarget?.Invoke(target) is { } foreign)
            {
                task = NativeBattleEffectModelHelpers.UpdateTarget8DC610(task, foreign);
            }
            else
            {
                task = NativeBattleEffectModelHelpers.UpdateTarget8DC610(task, inputs.ReadModel, inputs.ReadPoseSource);
                NativeBattleGraphicsModel model = inputs.ReadModel(target);
                NativeBattleSequenceState pose = model.SequenceState ?? throw new NotSupportedException("Native8DC870 requires the target's current decoded pose.");
                NativeBattlePoseSource source = inputs.ReadPoseSource(target);
                task = NativeBattleEffectModelHelpers.UpdateBounds8DC870(task, source, source.Sample(pose.Pose ?? throw new NotSupportedException("Native8DC870 requires its selected pose."), pose.PoseFrame114 ?? throw new NotSupportedException("Native8DC870 requires its decoded frame."), pose.PoseFlags109));
            }
            state = state.Write(address, task);
            switch (unchecked((sbyte)task.ReadByte(0x29)))
            {
                case 0:
                    NativeBattleEffectHierarchyAppend append = state.Append8DC540(2, profile.GenericCallback, 676, address, Select);
                    state = append.Hierarchy;
                    if (append.Address == 0)
                    {
                        throw new NotSupportedException("Native recovery context producer returned null before its original field writes.");
                    }
                    state = state.Write(append.Address, state.Read(append.Address).WriteDword(0x30, profile.DirectoryAddress).WriteWord(0x298, 0).WriteWord(0x29C, 0).WriteWord(0x29E, 45));
                    state = Next(state, address);
                    break;
                case 1:
                    if (task.ReadWord(0x24) == (resources.Counters?.TargetRelease ?? profile.TargetReleaseCounter))
                    {
                        uint root = task.ReadDword(0x10);
                        state = state.Write(root, state.Read(root).WriteByte(0x63, 0));
                        state = Next(state, address);
                    }
                    break;
                case 2:
                    if (unchecked((short)task.ReadWord(0x24)) >= (resources.Counters?.Contact ?? profile.ContactCounter))
                    {
                        BattleActionHeaderReference header = parameters.Header.Advance(unchecked((sbyte)task.ReadByte(0x2A)));
                        BattleContactOccurrence contact = inputs.Packets.ReadContact(inputs.Packets.ReadHeader(header).FirstContact.Advance(task.ReadTraversalPosition(0x2B))).Occurrence ?? throw new InvalidDataException("Effect contact has no occurrence reference.");
                        if (inputs.ApplyContact is { } applyContact)
                        {
                            current = applyContact(current, contact);
                        }
                        contacts.Add(contact);
                        state = state.Write(address, task.WriteByte(0x26, (byte)(task.ReadByte(0x26) | 1)));
                        state = Next(state, address);
                    }
                    break;
                case 3:
                    break;
                default:
                    throw new InvalidDataException("Native recovery target signed phase exceeds its four original callbacks.");
            }
            task = state.Read(address);
            if (unchecked((short)task.ReadWord(0x24)) == profile.SoundCounter)
            {
                sounds.Add(new(resources.Sound, 0, null) { Pan = 128 });
            }
            task = state.Read(address).WriteWord(0x24, unchecked((ushort)(task.ReadWord(0x24) + 1)));
            state = state.Write(address, task);
            bool complete = (task.ReadByte(0x26) & 1) != 0 && task.ReadByte(0x28) == 0;
            return new(complete ? state.Complete8DC530(address) : state, complete ? 2 : 0);
        }
    }

    private static NativeBattleEffectHierarchy Next(NativeBattleEffectHierarchy hierarchy, uint address)
    {
        NativeBattleModulePoolTask task = hierarchy.Read(address);
        return hierarchy.Write(address, task.WriteByte(0x29, unchecked((byte)(task.ReadByte(0x29) + 1))));
    }

    private static void RequireResources(NativeBattleOriginalEffectState effect, NativeBattleRecoveryResources resources, NativeBattleRecoveryProfile profile)
    {
        if (effect.Binding.Effect != profile.Effect || effect.Binding.Entry != profile.Entry || effect.Binding.Initializer != profile.Initializer || resources.Effect != profile.Effect)
        {
            throw new InvalidDataException("Native recovery resources require their own original effect/entry/initializer.");
        }
    }

    private static void RequireController(NativeBattleOriginalEffectState effect, NativeBattleRecoveryProfile profile)
    {
        effect.Validate();
        if (effect.Parameters is null || effect.ReturnedDescriptor != profile.Descriptors[0] || effect.Pools.Length != 4)
        {
            throw new InvalidDataException("Native recovery main requires its executed original four-pool entry.");
        }
        ushort[] strides = [100, 88, 676, 64];
        int[] counts = [2, 4, 4, 10];
        for (int index = 0; index < 4; index++)
        {
            NativeBattleEffectTaskPool pool = effect.Pools[index];
            if (pool.DescriptorAddress != profile.Descriptors[index] || pool.BankAddress != profile.Banks[index] || pool.Stride != strides[index] || pool.Slots.Length != counts[index])
            {
                throw new InvalidDataException("Native recovery pool does not match its selected physical descriptor/bank/stride/count.");
            }
        }
    }
}
