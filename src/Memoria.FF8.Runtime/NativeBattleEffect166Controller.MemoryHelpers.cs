using static Memoria.FF8.Runtime.NativeBattleEffect166Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect166Controller
{
    private const uint CommonAddress = NativeBattleEffectFrameMemory.CommonAddress;
    private static readonly NativeBattleEffectFrameMemory<NativeBattleEffect166Frame> MemoryAccess = new(
        NativeBattleEffect166Profile.Effect, OwnedRanges, Pools,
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

    public static NativeBattleModulePoolTask Read(NativeBattleEffect166Frame frame, uint address) => MemoryAccess.Read(frame, address);
    public static NativeBattleEffect166Frame Write(NativeBattleEffect166Frame frame, uint address, NativeBattleModulePoolTask task) => MemoryAccess.Write(frame, address, task);
    public static (NativeBattleEffect166Frame Frame, uint Address) Append(NativeBattleEffect166Frame frame, uint descriptor, uint callback) => MemoryAccess.Append(frame, descriptor, callback);
    public static NativeBattleEffectArena ReadBytes(NativeBattleEffect166Frame frame, uint address, int length) => MemoryAccess.ReadBytes(frame, address, length);
    public static NativeBattleEffect166Frame WriteBytes(NativeBattleEffect166Frame frame, uint address, NativeBattleEffectArena source, int length) => MemoryAccess.WriteBytes(frame, address, source, length);
    public static NativeBattleEffectArena CopyBytes(NativeBattleEffectArena source, int sourceOffset, NativeBattleEffectArena destination, int destinationOffset, int count) => NativeBattleEffectFrameMemory.CopyBytes(source, sourceOffset, destination, destinationOffset, count);
    public static NativeBattleVector Vector(NativeBattleEffectArena point, int offset = 0) => NativeBattleEffectFrameMemory.Vector(point, offset);
    public static NativeBattleEffectArena PointView(NativeBattleVector point) => NativeBattleEffectFrameMemory.PointView(point);
    public static NativeBattleEffectArena PutPoint(NativeBattleEffectArena target, int offset, NativeBattleVector point) => NativeBattleEffectFrameMemory.PutPoint(target, offset, point);
    public static NativeBattleEffect166Frame ClearDwords701200(NativeBattleEffect166Frame frame, uint address, int count) => MemoryAccess.ClearDwords701200(frame, address, count);
    public static NativeBattleEffect166Frame WriteCompletionByte(NativeBattleEffect166Frame frame, uint address, byte value) => MemoryAccess.WriteCompletionByte(frame, address, value);
    public static NativeBattleFileStaging RequireStaging(NativeBattleEffect166Frame frame) => MemoryAccess.RequireStaging(frame);
    public static (NativeBattleEffect166Frame Frame, uint Address) Allocate(NativeBattleEffect166Frame frame, int length) => MemoryAccess.Allocate(frame, length);
    public static NativeBattleEffect166Frame Release(NativeBattleEffect166Frame frame, int length) => MemoryAccess.Release(frame, length);
    public static NativeBattleEffectArena Context(NativeBattleEffect166Frame frame, uint address, int length) => MemoryAccess.ReadBytes(frame, address, length);
    public static NativeBattleEffect166Frame PublishContext(NativeBattleEffect166Frame frame, uint address, NativeBattleEffectArena context, int length) => MemoryAccess.WriteBytes(frame, address, context, length);
    public static NativeBattleGeometryRegisterStep Registers(NativeBattleEffect166Frame frame) => MemoryAccess.Registers(frame);
    public static NativeBattleEffect166Frame Publish(NativeBattleEffect166Frame frame, NativeBattleGeometryRegisterStep step) => MemoryAccess.Publish(frame, step);
    public static NativeBattleEffect166Frame LoadMatrix(NativeBattleEffect166Frame frame, NativeBattlePackedMatrix32 matrix, bool rotation = true, bool translation = true) => MemoryAccess.LoadMatrix(frame, matrix, rotation, translation);
    public static NativeBattleEffectArena PackedArena(NativeBattlePackedMatrix32 matrix) => NativeBattleEffectFrameMemory.PackedArena(matrix);
    public static NativeBattleEffectArena TaskView(NativeBattleModulePoolTask task, int offset, int length) => NativeBattleEffectFrameMemory.TaskView(task, offset, length);
    public static NativeBattleModulePoolTask CopyTask(NativeBattleModulePoolTask task, int offset, NativeBattleEffectArena source, int length) => NativeBattleEffectFrameMemory.CopyTask(NativeBattleEffect166Profile.Effect, task, offset, source, length);
    public static short Signed(NativeBattleModulePoolTask task, int offset) => NativeBattleEffectFrameMemory.Signed(task, offset);
    private static NativeBattleEffect166Frame WithPool(NativeBattleEffect166Frame frame, int index, NativeBattleEffectTaskPool pool) => MemoryAccess.WithPool(frame, index, pool);
}
