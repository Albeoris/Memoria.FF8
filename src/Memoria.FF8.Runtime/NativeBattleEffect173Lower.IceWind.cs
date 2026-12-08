using static Memoria.FF8.Runtime.NativeBattleEffect173Controller;
using static Memoria.FF8.Runtime.NativeBattleEffect173Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect173Lower
{
    private static NativeBattleEffect173Frame BirthIceCloud(NativeBattleEffect173Frame frame, NativeBattleEffect173Inputs inputs, NativeBattleIceWind wind)
    {
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Ice wind cloud requires its selected targets.");
        BattleModelOwner[] targets = parameters.TargetActors.Enumerate().ToArray();
        if (targets.Length == 0)
        {
            return frame;
        }
        NativeBattleIceCloud cloud = wind.Cloud;
        BattleModelOwner caster = frame.State.ReadActor(CasterGlobal);
        NativeBattleActionMatrix world = inputs.ReadWorld(frame, caster).ReadMatrix();
        var (forwardX, _, forwardZ) = NativeBattleGfMatrices.RotateLong56C600(world, 0, 0, wind.ForwardOffset);
        var direction = NativeBattleActionGeometryRules.NormalizeVector56BC50(-forwardX / 2, 0, -forwardZ / 2);
        NativeBattleActionMatrix sweep = NativeBattleGfMatrices.Euler56CD50(new(0, cloud.Sweep, 0));
        var (vx, vy, vz) = NativeBattleGfMatrices.RotateLong56C600(sweep, direction.X, direction.Y, direction.Z);
        int depth = Math.Max(1, cloud.Spread * cloud.Depth >> 12);
        for (int birth = 0; birth < cloud.Count; birth++)
        {
            int free = L173Free(frame);
            if (free < 0)
            {
                break;
            }
            NativeBattleEffect173PointStep point = inputs.Point502170(frame, targets[birth % targets.Length], wind.TargetBone, 0, NativeBattleEffectArena.Clear());
            frame = point.Frame;
            uint address = L173Records + (uint)(free * 24);
            NativeBattleEffectArena row = L173Word(L173Put(frame.State.ReadView(address, 24), 0, 2), 4, 0);
            row = L173Word(row, 6, L173Random(ref frame) % cloud.SizeRange + cloud.Size);
            row = CopyBytes(point.Output8, 0, row, 8, 8);
            row = L173Word(row, 8, L173S(row, 8) + L173Random(ref frame) % cloud.Spread - cloud.Spread / 2);
            row = L173Word(row, 10, L173S(row, 10) + L173Random(ref frame) % cloud.Spread - cloud.Spread / 2);
            row = L173Word(row, 12, L173S(row, 12) + L173Random(ref frame) % depth - depth / 2);
            int speed = cloud.Speed + L173Random(ref frame) % cloud.SpeedRange;
            row = L173Word(row, 16, (vx * speed >> 12) + L173Random(ref frame) % 20 - 10);
            int rise = L173Random(ref frame) % cloud.RiseRange;
            row = L173Word(row, 18, (vy * speed >> 12) + rise + L173Random(ref frame) % 20 - 10);
            row = L173Word(row, 20, (vz * speed >> 12) + L173Random(ref frame) % 20 - 10);
            frame = frame with { State = frame.State.WriteView(address, row, 24) };
            NativeBattlePilotVisualLifetimes.Allocated(frame.State.Storage, address, 0);
        }
        return frame;
    }

    private static NativeBattleEffect173Frame BirthIceCrystal(NativeBattleEffect173Frame frame, NativeBattleEffect173Resources resources, NativeBattleEffect173Inputs inputs, NativeBattleIceWind wind, int age)
    {
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Ice wind crystals require their selected targets.");
        BattleModelOwner[] targets = parameters.TargetActors.Enumerate().ToArray();
        if (targets.Length == 0)
        {
            return frame;
        }
        NativeBattleIceCrystals crystals = wind.Crystals;
        NativeBattleEffect173PointStep point = inputs.Point502170(frame, targets[age % targets.Length], wind.TargetBone, 0, NativeBattleEffectArena.Clear());
        frame = point.Frame;
        // The native emitter consumes its distance draw before selecting a target-relative position.
        _ = L173Random(ref frame);
        (frame, uint child) = Append(frame, CommonDescriptor, 0x5D90B0);
        if (child == 0)
        {
            throw new InvalidDataException("Ice wind crystal births exceed the original task capacity.");
        }
        frame = NativeBattleEffect173Programme.Initialize8FB0(frame, child + ProgrammeWorkspaceOffset, ProgrammeAddress, ProgrammeWorkspaceLength, resources);
        NativeBattleModulePoolTask spawned = Read(frame, child);
        for (int axis = 0; axis < 3; axis++)
        {
            int offset = axis * 2;
            spawned = spawned.WriteWord(16 + offset, unchecked((ushort)(L173S(point.Output8, offset) + L173Random(ref frame) % crystals.Spread - crystals.Spread / 2)));
        }
        spawned = spawned.WriteWord(26, (ushort)(L173Random(ref frame) % crystals.SpinRange));
        spawned = spawned.WriteWord(24, (ushort)(L173Random(ref frame) % crystals.ScaleRange + crystals.Scale));
        return Write(frame, child, spawned);
    }
}
