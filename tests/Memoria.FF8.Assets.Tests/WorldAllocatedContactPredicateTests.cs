using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class WorldAllocatedContactPredicateTests
{
    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(0xFF1A, false)]
    [InlineData(0xFF1B, false)]
    [InlineData(0xFF1C, true)]
    [InlineData(0xFF1D, true)]
    public void FootEventsUseThePublishedObjectEvenWhenSeveralCarsShareTheSameShape(ushort opcode, bool padded)
    {
        ushort[] words = [8, 0, 0, 0, 0xFF01, 0, 0xFF02, 0, 0xFF03, 1, 0xFF04, 0, 0xFF13, 0, 0xFF13, 0x014B, 0xFF13, 0x024B, 0xFF05, 0];
        byte[] coordinates = new byte[48];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(coordinates.AsSpan(16), -100);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(coordinates.AsSpan(32), 100);
        NativeTrainWorldAllocation allocation = NativeTrainWorldAllocationReader.Read(System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan()), coordinates, 0, 1);
        NativeWorldFootCameraState camera = new(0, 0, 0, 0, 0, -256, 0, -341, -341, -7168);
        NativeFootWorldRuntimeState foot = NativeFootWorldRuntimeState.CreateFirstNormalLoad(NativeSavedWorldState.CreateNewGame()) with
        {
            NormalObjects = new(1, allocation, 1, null, null, camera, null, null)
        };
        bool? Check(NativeFootWorldRuntimeState state, ushort shape = 75)
        {
            return WorldAllocatedContactPredicate.EvaluateFoot(default, opcode, shape, 0, state, (_, _) => throw new InvalidOperationException());
        }

        Assert.Null(Check(foot));
        Assert.False(Check(foot, 92));
        Assert.False(Check(foot with { PrimaryContact = -1, BroadContact = -1 }));
        Assert.Equal(padded, Check(foot with { PrimaryContact = -1, BroadContact = 2 }));
        Assert.True(Check(foot with { PrimaryContact = 2, BroadContact = 2 }));
        Assert.Equal(!padded, Check(foot with { PrimaryContact = 1, BroadContact = 1 }));
        Assert.Throws<InvalidDataException>(() => Check(foot with { PrimaryContact = 3, BroadContact = 3 }));
    }

    [Theory]
    [InlineData(512, true)]
    [InlineData(511, false)]
    [InlineData(1537, true)]
    [InlineData(3072, false)]
    public void BroadContactUsesTheOriginalSignedFacingComparison(int bodyYaw, bool expected)
    {
        Assert.Equal(expected, Evaluate(0xFF1D, 88, bodyYaw, -1, 0, [new(88, new(0, 0, -100))]));
    }

    [Fact]
    public void PrimaryAndBroadIndicesSelectDistinctActualObjects()
    {
        (byte Shape, NativeWorldPathPosition Position)[] objects = [new(88, new(100, 0, 0)), new(89, new(100, 0, 0))];
        Assert.True(Evaluate(0xFF1B, 88, 0, 0, 1, objects));
        Assert.False(Evaluate(0xFF1D, 88, 0, 0, 1, objects));
        Assert.True(Evaluate(0xFF1D, 89, 0, 0, 1, objects));
    }

    [Theory]
    [InlineData(0xFF1A, true)]
    [InlineData(0xFF1B, false)]
    [InlineData(0xFF1C, true)]
    [InlineData(0xFF1D, false)]
    public void OnlyTheNativeNonVehicleVariantsExcludeTheSevenIdentitySlots(ushort opcode, bool expected)
    {
        Assert.Equal(expected, Evaluate(opcode, 88, 0, 0, 0, [new(88, new(100, 0, 0))], [0, -1, -1, -1, -1, -1, -1]));
    }

    [Fact]
    public void MissingContactsAndSignedShapeBytesDoNotBecomeProximityMatches()
    {
        (byte Shape, NativeWorldPathPosition Position)[] objects = [new(255, new(100, 0, 0))];
        Assert.Null(Evaluate(0xFF1D, 65535, 0, -1, null, objects));
        Assert.False(Evaluate(0xFF1D, 65535, 0, -1, -1, objects));
        Assert.False(Evaluate(0xFF1D, 65535, 0, -1, 0, objects));
        Assert.Throws<InvalidDataException>(() => Evaluate(0xFF1D, 88, 0, -1, 1, objects));
    }

    [Theory]
    [InlineData(0xFF1A)]
    [InlineData(0xFF1B)]
    [InlineData(0xFF1C)]
    [InlineData(0xFF1D)]
    public void RailTailRejectsAnAbsentShapeWithoutDereferencingIt(ushort opcode)
    {
        WorldFieldSelectionInput input = new(0, 0, 362, 0);
        Assert.False(WorldAllocatedContactPredicate.Evaluate(input, opcode, 92, 0, 1, 1, 1, _ => 85, _ => throw new InvalidOperationException(), [], hasRailTail: true));
        Assert.Throws<NotSupportedException>(() => WorldAllocatedContactPredicate.Evaluate(input, opcode, 85, 0, 1, 1, 1, _ => 85, _ => throw new InvalidOperationException(), [], hasRailTail: true));
        Assert.Throws<InvalidDataException>(() => WorldAllocatedContactPredicate.Evaluate(input, opcode, 92, 0, 2, 2, 1, _ => 85, _ => throw new InvalidOperationException(), [], hasRailTail: true));
    }

    [Fact]
    public void FacingUsesNativeGraphicsZAndNormalizesTheYawSeam()
    {
        WorldFieldSelectionInput input = new(-18900, 47000, 1350, 48);
        NativeWorldPathPosition ship = new(-18900, 0, -46850);
        Assert.True(WorldAllocatedContactPredicate.Evaluate(input, 0xFF1D, 88, 3072, -1, 0, 1, _ => 88, _ => ship, []));
        Assert.True(Evaluate(0xFF1D, 88, 4095, -1, 0, [new(88, new(100, 0, 0))]));
    }

    [Fact]
    public void OriginalWhiteSeeDClauseSelectsItsPacketOnlyFromTheRetainedBroadContact()
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        WorldFieldSelectionInput input = new(-18900, 47000, 1350, 48);
        NativeWorldPathPosition ship = new(-18900, 0, -46850);
        bool? Predicate(ushort opcode, ushort operand, int broad)
        {
            if (opcode == 0xFF25)
            {
                return operand == 0;
            }
            if (opcode == 0xFF20)
            {
                return new WorldFieldInputContext(0, 0, false, -1, -1, -1, -1).Matches(operand);
            }
            Assert.Equal((ushort)0xFF1D, opcode);
            Assert.Equal((ushort)88, operand);
            return WorldAllocatedContactPredicate.Evaluate(input, opcode, operand, 3072, -1, broad, 1, _ => 88, _ => ship, []);
        }
        NativeWorldEventFlags flags = new(0, ulong.MaxValue);
        WorldFieldSelection? selected = assets.WorldEvents.SelectWorldEvent(input, _ => false, flags, (opcode, operand) => Predicate(opcode, operand, 0));
        Assert.NotNull(selected);
        Assert.Equal(17, selected.Entry.Index);
        Assert.Equal(853, selected.Entry.FieldId);
        Assert.Contains(selected.Predicates, predicate => predicate.Opcode == 0xFF1D && predicate.Operand == 88 && predicate.Passed == true);
    }

    private static bool? Evaluate(ushort opcode, ushort shape, int bodyYaw, int? primary, int? broad, IReadOnlyList<(byte Shape, NativeWorldPathPosition Position)> objects, int[]? excluded = null)
    {
        return WorldAllocatedContactPredicate.Evaluate(new(0, 0, 1350, 48), opcode, shape, bodyYaw, primary, broad, objects.Count, index => objects[index].Shape, index => objects[index].Position, excluded ?? []);
    }
}
