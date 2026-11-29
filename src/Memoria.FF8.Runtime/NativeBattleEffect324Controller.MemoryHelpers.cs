using static Memoria.FF8.Runtime.NativeBattleEffect324Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect324Controller
{
    private const uint CommonAddress = NativeBattleEffectFrameMemory.CommonAddress;
    private static readonly NativeBattleEffectFrameMemory<NativeBattleEffect324Frame> MemoryAccess = new(
        NativeBattleEffect324Profile.Effect, OwnedRanges, Pools,
        getPools: static frame => frame.Effect.Pools,
        withPools: static (frame, pools) => frame with { Effect = frame.Effect with { Pools = pools } },
        getMemory: static frame => frame.Memory,
        withMemory: static (frame, memory) => frame with { Memory = memory },
        getStaging: static frame => frame.Staging,
        withStaging: static (frame, staging) => frame with { Staging = staging },
        readBank: static (frame, address) => frame.State.ReadBank(address),
        withBank: static (frame, address, bank) => frame with { State = frame.State with { FixedBanks = frame.State.FixedBanks.SetItem(address, bank) } },
        readView: static (frame, address, length) => frame.State.ReadView(address, length),
        writeView: static (frame, address, source, length) => frame with { State = frame.State.WriteView(address, source, length) });

    public static NativeBattleModulePoolTask Read(NativeBattleEffect324Frame frame, uint address) => MemoryAccess.Read(frame, address);
    public static NativeBattleEffect324Frame Write(NativeBattleEffect324Frame frame, uint address, NativeBattleModulePoolTask task) => MemoryAccess.Write(frame, address, task);
    public static (NativeBattleEffect324Frame Frame, uint Address) Append(NativeBattleEffect324Frame frame, uint descriptor, uint callback) => MemoryAccess.Append(frame, descriptor, callback);
    public static NativeBattleEffectArena ReadBytes(NativeBattleEffect324Frame frame, uint address, int length) => MemoryAccess.ReadBytes(frame, address, length);
    public static NativeBattleEffect324Frame WriteBytes(NativeBattleEffect324Frame frame, uint address, NativeBattleEffectArena source, int length) => MemoryAccess.WriteBytes(frame, address, source, length);
    public static NativeBattleEffectArena CopyBytes(NativeBattleEffectArena source, int sourceOffset, NativeBattleEffectArena destination, int destinationOffset, int count) => NativeBattleEffectFrameMemory.CopyBytes(source, sourceOffset, destination, destinationOffset, count);
    public static NativeBattleVector Vector(NativeBattleEffectArena point, int offset = 0) => NativeBattleEffectFrameMemory.Vector(point, offset);
    public static NativeBattleEffectArena PointView(NativeBattleVector point) => NativeBattleEffectFrameMemory.PointView(point);
    public static NativeBattleEffectArena PutPoint(NativeBattleEffectArena target, int offset, NativeBattleVector point) => NativeBattleEffectFrameMemory.PutPoint(target, offset, point);
    public static NativeBattleEffect324Frame ClearDwords701200(NativeBattleEffect324Frame frame, uint address, int count) => MemoryAccess.ClearDwords701200(frame, address, count);
    public static NativeBattleEffect324Frame WriteCompletionByte(NativeBattleEffect324Frame frame, uint address, byte value) => MemoryAccess.WriteCompletionByte(frame, address, value);
    public static NativeBattleFileStaging RequireStaging(NativeBattleEffect324Frame frame) => MemoryAccess.RequireStaging(frame);
    public static (NativeBattleEffect324Frame Frame, uint Address) Allocate(NativeBattleEffect324Frame frame, int length) => MemoryAccess.Allocate(frame, length);
    public static NativeBattleEffect324Frame Release(NativeBattleEffect324Frame frame, int length) => MemoryAccess.Release(frame, length);
    public static NativeBattleEffectArena Context(NativeBattleEffect324Frame frame, uint address, int length) => MemoryAccess.ReadBytes(frame, address, length);
    public static NativeBattleEffect324Frame PublishContext(NativeBattleEffect324Frame frame, uint address, NativeBattleEffectArena context, int length) => MemoryAccess.WriteBytes(frame, address, context, length);
    public static NativeBattleGeometryRegisterStep Registers(NativeBattleEffect324Frame frame) => MemoryAccess.Registers(frame);
    public static NativeBattleEffect324Frame Publish(NativeBattleEffect324Frame frame, NativeBattleGeometryRegisterStep step) => MemoryAccess.Publish(frame, step);
    public static NativeBattleEffect324Frame LoadMatrix(NativeBattleEffect324Frame frame, NativeBattlePackedMatrix32 matrix, bool rotation = true, bool translation = true) => MemoryAccess.LoadMatrix(frame, matrix, rotation, translation);
    public static NativeBattleEffectArena PackedArena(NativeBattlePackedMatrix32 matrix) => NativeBattleEffectFrameMemory.PackedArena(matrix);
    public static NativeBattleEffectArena TaskView(NativeBattleModulePoolTask task, int offset, int length) => NativeBattleEffectFrameMemory.TaskView(task, offset, length);
    public static NativeBattleModulePoolTask CopyTask(NativeBattleModulePoolTask task, int offset, NativeBattleEffectArena source, int length) => NativeBattleEffectFrameMemory.CopyTask(NativeBattleEffect324Profile.Effect, task, offset, source, length);
    public static short Signed(NativeBattleModulePoolTask task, int offset) => NativeBattleEffectFrameMemory.Signed(task, offset);
    private static NativeBattleEffect324Frame WithPool(NativeBattleEffect324Frame frame, int index, NativeBattleEffectTaskPool pool) => MemoryAccess.WithPool(frame, index, pool);
}
