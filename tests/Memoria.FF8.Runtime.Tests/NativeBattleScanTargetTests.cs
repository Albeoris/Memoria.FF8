using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleScanTargetTests
{
    [Theory]
    [InlineData(0, 0x84D4B0u)]
    [InlineData(2, 0x850B40u)]
    [InlineData(4, 0x84D4B0u)]
    public void First_callback_uses_contact_group_stride_after_sound_and_actual_model_updates(byte branchFlags, uint expectedChild)
    {
        var fixture = Fixture(branchFlags);
        List<string> calls = [];
        NativeBattleScanTargetInputs inputs = fixture.Inputs with
        {
            Sound501330 = (current, descriptor, flags, pan) =>
            {
                calls.Add("sound");
                Assert.Equal(0x15D0B3Cu, descriptor);
                Assert.Equal(0u, flags);
                Assert.Equal((byte)128, pan);
                Assert.Equal((ushort)0x1234, Task(current, fixture.Address).ReadWord(0x48));
                return current with { Scan = current.Scan with { Memory = current.Scan.Memory with { SoundPendingFlags = 0x20 } } };
            },
            ReadPoseSource = owner =>
            {
                Assert.Equal(OriginalOwner(6), owner);
                calls.Add("geometry");
                return fixture.Inputs.ReadPoseSource(owner);
            }
        };
        NativeBattleScanTargetStep result = NativeBattleScanTarget.Advance84D230(fixture.Frame, fixture.Address, inputs);
        Assert.Equal(new[] { "sound", "geometry", "geometry" }, calls);
        Assert.Equal(0, result.Result);
        Assert.Equal(0x20u, result.Frame.Scan.Memory.SoundPendingFlags);
        Assert.Equal((ushort)132, Task(result.Frame, fixture.Address).ReadWord(0x30));
        Assert.Equal((ushort)32, Task(result.Frame, fixture.Address).ReadWord(0x48));
        Assert.Equal((ushort)1, Task(result.Frame, fixture.Address).ReadWord(0x24));
        Assert.Equal((byte)1, Task(result.Frame, fixture.Address).ReadByte(0x29));
        Assert.Equal((byte)1, Task(result.Frame, fixture.Address).ReadByte(0x28));
        NativeBattleModulePoolTask child = result.Frame.Scan.Effect.Pools[2].Slots[0];
        Assert.Equal(expectedChild, child.Callback);
        Assert.Equal(fixture.Address, child.ReadDword(0x18));
        Assert.Equal((byte)6, child.ReadByte(0x2D));
        Assert.Equal((byte)1, child.ReadByte(0x2A));
        NativeBattleScanPresentationMemory presentation = result.Frame.Scan.Memory.Scan!.Presentation;
        Assert.Equal((ushort)0, presentation.Result269D938);
        Assert.Equal((ushort)0, presentation.Exit269CE2C);
        Assert.Equal(0x1D972C0u + 6u * 156, presentation.PrimaryModel269CE30);
        Assert.Equal(1u, presentation.Selection269A1BC.ReadDword(24));
        Assert.Equal(0u, presentation.Selection269A1BC.ReadDword(0));
    }

    [Fact]
    public void Child_wait_preserves_root_gate_and_completion_uses_header_group_pointer_exactly_once()
    {
        var fixture = Fixture(2);
        int sounds = 0;
        List<BattleContactOccurrence> contacts = [];
        NativeBattleScanTargetInputs inputs = fixture.Inputs with
        {
            Sound501330 = (current, _, _, _) =>
            {
                sounds++;
                return current;
            },
            ApplyContact506690 = (current, contact) =>
            {
                Assert.Equal((byte)0, new NativeBattleEffectHierarchy(current.Scan.Effect.Pools).Read(current.Scan.Effect.Pools[0].BankAddress).ReadByte(0x63));
                contacts.Add(contact);
                return current with { Scan = current.Scan with { Memory = current.Scan.Memory with { SoundPendingFlags = 0x40 } } };
            }
        };
        NativeBattleScanTargetFrame frame = NativeBattleScanTarget.Advance84D230(fixture.Frame, fixture.Address, inputs).Frame;
        NativeBattleScanTargetStep waited = NativeBattleScanTarget.Advance84D230(frame, fixture.Address, inputs);
        Assert.Equal(0, waited.Result);
        Assert.Equal((byte)1, new NativeBattleEffectHierarchy(waited.Frame.Scan.Effect.Pools).Read(waited.Frame.Scan.Effect.Pools[0].BankAddress).ReadByte(0x63));
        Assert.Empty(contacts);
        Assert.Equal(1, sounds);
        NativeBattleEffectHierarchy hierarchy = new(waited.Frame.Scan.Effect.Pools);
        NativeBattleEffectHierarchyStep retiredChild = hierarchy.Advance(2, (current, address) => new(current.Complete8DC530(address), 2));
        frame = waited.Frame with { Scan = waited.Frame.Scan with { Effect = waited.Frame.Scan.Effect with { Pools = retiredChild.Hierarchy.Pools } } };
        NativeBattleScanTargetStep completed = NativeBattleScanTarget.Advance84D230(frame, fixture.Address, inputs);
        Assert.Equal(2, completed.Result);
        Assert.Equal(new[] { new BattleContactOccurrence(2) }, contacts);
        Assert.Equal(1, sounds);
        Assert.Equal(0x40u, completed.Frame.Scan.Memory.SoundPendingFlags);
        Assert.Equal((byte)2, Task(completed.Frame, fixture.Address).ReadByte(0x29));
        Assert.Equal((byte)1, Task(completed.Frame, fixture.Address).ReadByte(0x26));
        Assert.Equal((byte)0, new NativeBattleEffectHierarchy(completed.Frame.Scan.Effect.Pools).Read(completed.Frame.Scan.Effect.Pools[0].BankAddress).ReadByte(0x28));
    }

    [Fact]
    public void Negative_signed_group_uses_prior_contact_and_header_without_unsigned_conversion()
    {
        var fixture = Fixture(2);
        NativeBattleEffectHierarchy hierarchy = new(fixture.Frame.Scan.Effect.Pools);
        hierarchy = hierarchy.Write(fixture.Address, hierarchy.Read(fixture.Address).WriteByte(0x2A, 0xFF));
        NativeBattleScanTargetFrame frame = fixture.Frame with { Scan = fixture.Frame.Scan with { Effect = fixture.Frame.Scan.Effect with { Parameters = fixture.Frame.Scan.Effect.Parameters! with { Header = new BattleActionHeaderReference(1) }, Pools = hierarchy.Pools } } };
        NativeBattleScanTargetStep first = NativeBattleScanTarget.Advance84D230(frame, fixture.Address, fixture.Inputs);
        Assert.Equal(0x850B40u, first.Frame.Scan.Effect.Pools[2].Slots[0].Callback);
        Assert.Equal((byte)4, first.Frame.Scan.Effect.Pools[2].Slots[0].ReadByte(0x2D));
        hierarchy = new(first.Frame.Scan.Effect.Pools);
        NativeBattleEffectHierarchyStep retired = hierarchy.Advance(2, (current, address) => new(current.Complete8DC530(address), 2));
        frame = first.Frame with { Scan = first.Frame.Scan with { Effect = first.Frame.Scan.Effect with { Pools = retired.Hierarchy.Pools } } };
        BattleContactOccurrence? contact = null;
        NativeBattleScanTargetStep last = NativeBattleScanTarget.Advance84D230(frame, fixture.Address, fixture.Inputs with
        {
            ApplyContact506690 = (current, index) =>
            {
                contact = index;
                return current;
            }
        });
        Assert.Equal(new BattleContactOccurrence(0), contact);
        Assert.Equal(2, last.Result);
    }

    [Fact]
    public void Private_target_fork_preserves_real_hierarchy_and_selection()
    {
        var fixture = Fixture(0);
        NativeBattleScanTargetFrame frame = NativeBattleScanTarget.Advance84D230(fixture.Frame, fixture.Address, fixture.Inputs).Frame;
        NativeBattleScanTargetFrame clone = NativeBattleStorageSnapshots.Fork(frame);
        NativeBattleScanTargetStep left = NativeBattleScanTarget.Advance84D230(frame, fixture.Address, fixture.Inputs);
        Assert.Equal((ushort)1, Task(clone, fixture.Address).ReadWord(0x24));
        NativeBattleScanTargetStep right = NativeBattleScanTarget.Advance84D230(clone, fixture.Address, fixture.Inputs);
        Assert.Equal(NativeBattleTestSnapshots.Json(left), NativeBattleTestSnapshots.Json(right));
        Assert.Equal((ushort)2, Task(left.Frame, fixture.Address).ReadWord(0x24));
        BattleModelOwner target = OriginalOwner(6);
        Assert.Equal(target, right.Frame.Scan.Effect.ScanSelectedModel);
        Assert.Equal(1u, Assert.Single(right.Frame.Scan.Effect.ScanSelectionValues).Value);
        Assert.Equal(target, right.Frame.Scan.Effect.Pools[2].Slots[0].ReadExecutionReference<BattleExecutionReference.Model>(0x2D, 1).Owner);
    }

    [Fact]
    public void Phase_two_is_noop_but_counter_wrap_is_not_blocked_by_a_pause_adapter()
    {
        var fixture = Fixture(0);
        NativeBattleEffectHierarchy hierarchy = new(fixture.Frame.Scan.Effect.Pools);
        hierarchy = hierarchy.Write(fixture.Address, hierarchy.Read(fixture.Address).WriteWord(0x24, ushort.MaxValue).WriteByte(0x29, 2));
        NativeBattleScanTargetFrame frame = fixture.Frame with { Scan = fixture.Frame.Scan with { Effect = fixture.Frame.Scan.Effect with { Pools = hierarchy.Pools } } };
        NativeBattleScanTargetStep result = NativeBattleScanTarget.Advance84D230(frame, fixture.Address, fixture.Inputs with { Sound501330 = (_, _, _, _) => throw new InvalidDataException() });
        Assert.Equal((ushort)0, Task(result.Frame, fixture.Address).ReadWord(0x24));
        Assert.Equal((byte)2, Task(result.Frame, fixture.Address).ReadByte(0x29));
        Assert.Equal(0, result.Result);
    }

    private static NativeBattleModulePoolTask Task(NativeBattleScanTargetFrame frame, uint address) => new NativeBattleEffectHierarchy(frame.Scan.Effect.Pools).Read(address);

    private static (NativeBattleScanTargetFrame Frame, uint Address, NativeBattleScanTargetInputs Inputs) Fixture(byte branchFlags)
    {
        NativeBattleActionPacketsState packets = OriginalPackets();
        (packets, _) = packets.Prepare(new(OriginalOwner(2), 2, 11, 0, 50, 40, null));
        (packets, _) = packets.AppendContact(Contact(4, 0));
        (packets, _) = packets.AppendContact(Contact(5, branchFlags));
        packets = packets.WritePlayerRepeatMode(new BattleActionHeaderReference(0), 2);
        (packets, _) = packets.Publish(2);
        (packets, _) = packets.Prepare(new(OriginalOwner(2), 2, 11, 0, 50, 40, null));
        (packets, _) = packets.AppendContact(Contact(6, 0));
        packets = packets.WritePlayerRepeatMode(new BattleActionHeaderReference(1), 1);
        (packets, _) = packets.Publish(1);
        NativeBattleOriginalEffectState effect = new(40, 39, new(40, 0x84D030, 0x84D010), new(OriginalOwner(2), 1, BattleModelTargets.From([OriginalOwner(4)]), new BattleActionHeaderReference(0), 0, 0), null);
        NativeBattleEffectMemory memory = NativeBattleEffectMemory.FromColdProcess() with { Scan = NativeBattleScanProcess.FromColdProcess() };
        NativeBattleScanFrame scan = NativeBattleScanController.Initialize84D030(memory, effect, packets);
        NativeBattleEffectHierarchy hierarchy = new(scan.Effect.Pools);
        uint root = hierarchy.Address(0, 0);
        hierarchy = hierarchy.Write(root, hierarchy.Read(root).WriteByte(0x2A, 1).WriteByte(0x63, 1));
        NativeBattleEffectHierarchyAppend target = hierarchy.Append8DC540(1, 0x84D230, 0x58, root, (pointer, group, actor) => NativeBattleCureController.SelectActors(effect.Parameters!, packets, pointer, group, actor));
        hierarchy = target.Hierarchy.Write(target.Address, target.Hierarchy.Read(target.Address).WriteWord(0x48, 0x1234));
        scan = scan with { Effect = scan.Effect with { Pools = hierarchy.Pools }, Memory = scan.Memory with { Scan = scan.Memory.Scan! with { Presentation = scan.Memory.Scan!.Presentation with { Result269D938 = 9, Exit269CE2C = 10 } } } };
        byte[] skeleton = new byte[64];
        skeleton[0] = 1;
        BinaryPrimitives.WriteInt16LittleEndian(skeleton.AsSpan(2), 4096);
        BinaryPrimitives.WriteInt16LittleEndian(skeleton.AsSpan(16), -1);
        NativeBattlePoseSource source = new(skeleton.ToImmutableArray(), new byte[] { 1, 0, 0, 0, 8, 0, 0, 0, 1, 0, 0, 0 }.ToImmutableArray());
        NativeBattleGraphicsModel targetModel = new(2)
        {
            ModelId4 = 0,
            HasLinkedModelRing140 = false,
            Transform = new(default, new(100, 0, 0), 0, 0, 4096),
            GeometryWorldMatrix = NativeBattleCuragaMatrices.Identity8DD770() with { X = 100 },
            SequenceState = new() { DecodedPose = new(new(2, 0, 0), [new(default, new(1024, 1024, 1024))], false) }
        };
        targetModel = NativeBattleBodyBoneMatrices.Publish508C90(targetModel, source);
        BattleActorModels models = OriginalModels(Enumerable.Range(0, 7).Select(index => (index, index == 6 ? targetModel : new NativeBattleGraphicsModel(0)))).Models;
        NativeBattleScanTargetInputs inputs = new(packets, _ => source, _ => throw new InvalidDataException(), (current, _, _, _) => current, (_, _) => throw new InvalidDataException("Contact is not reached in this fixture callback."));
        return (new(scan, models), target.Address, inputs);
    }

    private static NativeBattleContactPacket Contact(byte actor, byte flags) => new(new(OriginalOwner(actor), 1, flags, 0, 0, 0, 0), null);
}
