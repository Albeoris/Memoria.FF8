using static Memoria.FF8.Runtime.NativeBattleEffect322Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect322Controller
{
    private const uint CommonAddress = NativeBattleEffectFrameMemory.CommonAddress;
    internal static readonly NativeBattleEffectFrameMemory<NativeBattleEffect322Frame> MemoryAccess = new(
        NativeBattleEffect322Profile.Effect, OwnedRanges, Pools,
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

    public static NativeBattleModulePoolTask Read(NativeBattleEffect322Frame frame, uint address) => MemoryAccess.Read(frame, address);
    public static NativeBattleEffect322Frame Write(NativeBattleEffect322Frame frame, uint address, NativeBattleModulePoolTask task) => MemoryAccess.Write(frame, address, task);
    public static (NativeBattleEffect322Frame Frame, uint Address) Append(NativeBattleEffect322Frame frame, uint descriptor, uint callback) => MemoryAccess.Append(frame, descriptor, callback);
    public static NativeBattleEffectArena ReadBytes(NativeBattleEffect322Frame frame, uint address, int length) => MemoryAccess.ReadBytes(frame, address, length);
    public static NativeBattleEffect322Frame WriteBytes(NativeBattleEffect322Frame frame, uint address, NativeBattleEffectArena source, int length) => MemoryAccess.WriteBytes(frame, address, source, length);
    public static NativeBattleEffectArena CopyBytes(NativeBattleEffectArena source, int sourceOffset, NativeBattleEffectArena destination, int destinationOffset, int count) => NativeBattleEffectFrameMemory.CopyBytes(source, sourceOffset, destination, destinationOffset, count);
    public static NativeBattleVector Vector(NativeBattleEffectArena point, int offset = 0) => NativeBattleEffectFrameMemory.Vector(point, offset);
    public static NativeBattleEffectArena PointView(NativeBattleVector point) => NativeBattleEffectFrameMemory.PointView(point);
    public static NativeBattleEffectArena PutPoint(NativeBattleEffectArena target, int offset, NativeBattleVector point) => NativeBattleEffectFrameMemory.PutPoint(target, offset, point);
    public static NativeBattleEffect322Frame ClearDwords701200(NativeBattleEffect322Frame frame, uint address, int count) => MemoryAccess.ClearDwords701200(frame, address, count);
    public static NativeBattleEffect322Frame WriteCompletionByte(NativeBattleEffect322Frame frame, uint address, byte value) => MemoryAccess.WriteCompletionByte(frame, address, value);
    public static NativeBattleFileStaging RequireStaging(NativeBattleEffect322Frame frame) => MemoryAccess.RequireStaging(frame);
    public static (NativeBattleEffect322Frame Frame, uint Address) Allocate(NativeBattleEffect322Frame frame, int length) => MemoryAccess.Allocate(frame, length);
    public static NativeBattleEffect322Frame Release(NativeBattleEffect322Frame frame, int length) => MemoryAccess.Release(frame, length);
    public static NativeBattleEffectArena Context(NativeBattleEffect322Frame frame, uint address, int length) => MemoryAccess.ReadBytes(frame, address, length);
    public static NativeBattleEffect322Frame PublishContext(NativeBattleEffect322Frame frame, uint address, NativeBattleEffectArena context, int length) => MemoryAccess.WriteBytes(frame, address, context, length);
    public static NativeBattleGeometryRegisterStep Registers(NativeBattleEffect322Frame frame) => MemoryAccess.Registers(frame);
    public static NativeBattleEffect322Frame Publish(NativeBattleEffect322Frame frame, NativeBattleGeometryRegisterStep step) => MemoryAccess.Publish(frame, step);
    public static NativeBattleEffect322Frame LoadMatrix(NativeBattleEffect322Frame frame, NativeBattlePackedMatrix32 matrix, bool rotation = true, bool translation = true) => MemoryAccess.LoadMatrix(frame, matrix, rotation, translation);
    public static NativeBattleEffectArena PackedArena(NativeBattlePackedMatrix32 matrix) => NativeBattleEffectFrameMemory.PackedArena(matrix);
    public static NativeBattleEffectArena TaskView(NativeBattleModulePoolTask task, int offset, int length) => NativeBattleEffectFrameMemory.TaskView(task, offset, length);
    public static NativeBattleModulePoolTask CopyTask(NativeBattleModulePoolTask task, int offset, NativeBattleEffectArena source, int length) => NativeBattleEffectFrameMemory.CopyTask(NativeBattleEffect322Profile.Effect, task, offset, source, length);
    public static short Signed(NativeBattleModulePoolTask task, int offset) => NativeBattleEffectFrameMemory.Signed(task, offset);
    private static NativeBattleEffect322Frame WithPool(NativeBattleEffect322Frame frame, int index, NativeBattleEffectTaskPool pool) => MemoryAccess.WithPool(frame, index, pool);
}
