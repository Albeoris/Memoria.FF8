using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattlePackedCommandDeliveriesTests
{
    [Fact]
    public void RepeatedPublicationSharesUnchangedPagesAndRetainsOldModesOnChange()
    {
        var source = NativeBattleCommandPages<NativeBattleLogicalCommandReference>.Create(Enumerable.Range(0, 520).Select(index => Command(index)).ToArray());
        NativeBattlePrimitiveDrawMode mode = new(0);
        NativeBattlePackedCommandDeliveries.Builder builder = new();
        var original = Publish(null, mode);
        var current = Publish(original, mode);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            current = Publish(current, mode);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Same(original, current);
        Assert.Equal(0, bytes);
        NativeBattlePrimitiveDrawMode changed = new(0);
        var next = Publish(current, changed);
        Assert.Same(mode, original.Read(256).DrawMode);
        Assert.Same(changed, next.Read(256).DrawMode);
        Assert.Equal(1, next.ReadPass(256));
        Assert.True(next.Read(256).Command.HasSameOwner(source[0]));

        NativeBattlePackedCommandDeliveries Publish(NativeBattlePackedCommandDeliveries? previous, NativeBattlePrimitiveDrawMode currentMode)
        {
            builder.Begin(source, false, previous);
            builder.AddRepeated(0, 256, 0x68, 0, mode);
            builder.AddRepeated(0, 520, 0x68, 1, currentMode);
            builder.Add(1, 0x68, 2, mode);
            var result = builder.Freeze();
            builder.Reset();
            return result;
        }
    }

    [Fact]
    public void ValueAndJsonReadsPreserveSourceIdentityPassAndDrawMode()
    {
        NativeBattleLogicalCommandReference first = Command(0);
        NativeBattleLogicalCommandReference second = Command(1);
        NativeBattlePrimitiveDrawMode firstMode = new(0);
        NativeBattlePrimitiveDrawMode secondMode = new(1);
        NativeBattleResolvedCommandList commands = Build(first, second, firstMode, secondMode);
        NativeBattleLogicalResolvedCommand[] expected = new NativeBattleLogicalResolvedCommand[519];
        for (int index = 0; index < expected.Length; index++)
        {
            expected[index] = new(index % 2 == 0 ? first : second, index % 2 == 0 && index < 512 ? firstMode : secondMode, (byte)(index / 256));
        }

        int read = 0;
        foreach (NativeBattleLogicalResolvedCommand delivered in commands.Values)
        {
            NativeBattleLogicalResolvedCommand wanted = expected[read];
            Assert.True(delivered.Command.HasSameOwner(wanted.Command));
            Assert.Same(wanted.DrawMode, delivered.DrawMode);
            Assert.Equal(wanted.Pass, delivered.Pass);
            Assert.Equal(wanted.Pass, commands.ReadPass(read));
            read++;
        }
        Assert.Equal(expected.Length, read);
        Assert.Equal(commands, commands.MapPayloads(command => command, mode => mode));
        string json = JsonSerializer.Serialize(commands);
        Assert.Equal(JsonSerializer.Serialize(NativeBattleResolvedCommandList.Create(expected)), json);
        NativeBattleResolvedCommandList restored = JsonSerializer.Deserialize<NativeBattleResolvedCommandList>(json);
        Assert.Equal(json, JsonSerializer.Serialize(restored));
    }

    [Fact]
    public void ValueReadsLeaveReferencePagesUnallocated()
    {
        NativeBattleLogicalCommandReference first = Command(0);
        NativeBattleLogicalCommandReference second = Command(1);
        NativeBattleResolvedCommandList commands = Build(first, second, new(0), new(1));
        long before = GC.GetAllocatedBytesForCurrentThread();
        int passTotal = 0;
        int index = 0;
        foreach (NativeBattleLogicalResolvedCommand item in commands.Values)
        {
            passTotal += item.Pass + commands.ReadPass(index++) + commands.ReadValue(index - 1).Pass;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(810, passTotal);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void ReplaySummaryMatchesTheDeliveredCopiesAndTextureSnapshotBounds()
    {
        NativeBattleLogicalCommandReference textured = Command(0, 0x24);
        NativeBattleLogicalCommandReference copy = Command(1, 0x80);
        NativeBattleCommandPages<NativeBattleLogicalCommandReference> source = NativeBattleCommandPages<NativeBattleLogicalCommandReference>.Create([textured, copy]);
        NativeBattlePrimitiveDrawMode unavailable = new(0);
        NativeBattlePrimitiveDrawMode retained = new(0) { TexturePixelSnapshot = 7 };
        NativeBattlePackedCommandDeliveries.Builder builder = new(source, true);
        builder.Add(0, 0x24, 0, unavailable);
        builder.Add(1, 0x80, 1, unavailable);
        builder.Add(0, 0x24, 1, retained);
        NativeBattleResolvedCommandList commands = new(builder.Freeze());
        Assert.True(commands.MayReferenceSceneSource);
        Assert.Equal(1, commands.FirstSceneCopy());
        Assert.False(commands.HasOrderedTextureSnapshots(7));
        Assert.True(commands.HasOrderedTextureSnapshots(8));

        NativeBattleResolvedCommandList filtered = BattlePresentationProcess.ExcludeSceneCopyCommands(commands);
        Assert.Equal(2, filtered.Length);
        Assert.Equal(-1, filtered.FirstSceneCopy());
        Assert.False(filtered.HasOrderedTextureSnapshots(7));
        Assert.True(filtered.HasOrderedTextureSnapshots(8));

        NativeBattlePackedCommandDeliveries.Builder incompleteBuilder = new(source, false);
        incompleteBuilder.Add(0, 0x24, 1, unavailable);
        NativeBattleResolvedCommandList incomplete = new(incompleteBuilder.Freeze());
        Assert.False(incomplete.MayReferenceSceneSource);
        Assert.Equal(-1, incomplete.FirstSceneCopy());
        Assert.False(incomplete.HasOrderedTextureSnapshots(8));
    }

    [Fact]
    public void RepeatedDeliveryCrossesPagesWithoutLosingCommandOrderOrPass()
    {
        NativeBattleLogicalCommandReference[] inputs = Enumerable.Range(0, 520).Select(index => Command(index, 0x24)).ToArray();
        NativeBattleCommandPages<NativeBattleLogicalCommandReference> source = NativeBattleCommandPages<NativeBattleLogicalCommandReference>.Create(inputs);
        NativeBattlePrimitiveDrawMode mode = new(0) { TexturePixelSnapshot = 5 };
        NativeBattlePackedCommandDeliveries.Builder builder = new(source, false);
        builder.Add(1, 0x24, 0, mode);
        builder.AddRepeated(2, 511, 0x24, 0, mode);
        builder.AddRepeated(0, 513, 0x24, 1, mode);
        NativeBattleResolvedCommandList commands = new(builder.Freeze());
        Assert.Equal(1023, commands.Length);
        for (int index = 0; index < commands.Length; index++)
        {
            NativeBattleLogicalResolvedCommand item = commands.ReadValue(index);
            Assert.True(item.Command.HasSameOwner(inputs[index < 510 ? index + 1 : index - 510]));
            Assert.Equal(index < 510 ? 0 : 1, item.Pass);
            Assert.Same(mode, item.DrawMode);
        }
        Assert.False(commands.HasOrderedTextureSnapshots(5));
        Assert.True(commands.HasOrderedTextureSnapshots(6));
    }

    [Fact]
    public void ByRefRowsStayStableAfterReadingOtherPagesAndMappingSnapshotOwners()
    {
        NativeBattleLogicalCommandReference first = Command(0);
        NativeBattleLogicalCommandReference second = Command(1);
        NativeBattlePrimitiveDrawMode firstMode = new(0);
        NativeBattlePrimitiveDrawMode secondMode = new(1);
        NativeBattleResolvedCommandList held = Build(first, second, firstMode, secondMode);
        ref readonly NativeBattleLogicalResolvedCommand before = ref held[255];
        ref readonly NativeBattleLogicalResolvedCommand nextPage = ref held[256];
        ref readonly NativeBattleLogicalResolvedCommand finalPage = ref held[518];

        NativeBattleLogicalCommandReference replacement = Command(2);
        NativeBattlePrimitiveDrawMode replacementMode = new(3);
        NativeBattleResolvedCommandList mapped = held.MapPayloads(command => command.HasSameOwner(second) ? replacement : command, mode => ReferenceEquals(mode, secondMode) ? replacementMode : mode);

        Assert.True(Unsafe.AreSame(in before, in held[255]));
        Assert.True(Unsafe.AreSame(in nextPage, in held[256]));
        Assert.True(Unsafe.AreSame(in finalPage, in held[518]));
        Assert.True(before.Command.HasSameOwner(second));
        Assert.Same(secondMode, before.DrawMode);
        Assert.True(mapped[255].Command.HasSameOwner(replacement));
        Assert.Same(replacementMode, mapped[255].DrawMode);
        Assert.True(mapped[256].Command.HasSameOwner(first));
        Assert.Same(firstMode, mapped[256].DrawMode);
    }

    private static NativeBattleLogicalCommandReference Command(int offset, byte opcode = 0x68)
    {
        return new NativeBattleLogicalCommand(new("bank", 0, offset), 0, opcode, [(uint)opcode << 24, 0], 0, [], null);
    }

    private static NativeBattleResolvedCommandList Build(NativeBattleLogicalCommandReference first, NativeBattleLogicalCommandReference second, NativeBattlePrimitiveDrawMode firstMode, NativeBattlePrimitiveDrawMode secondMode)
    {
        NativeBattleCommandPages<NativeBattleLogicalCommandReference> source = NativeBattleCommandPages<NativeBattleLogicalCommandReference>.Create([first, second]);
        NativeBattlePackedCommandDeliveries.Builder builder = new(source, false);
        for (int index = 0; index < 519; index++)
        {
            builder.Add(index % 2, 0x68, (byte)(index / 256), index % 2 == 0 && index < 512 ? firstMode : secondMode);
        }
        return new(builder.Freeze());
    }
}
