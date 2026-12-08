using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect173Profile;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect173Controller
{
    private static NativeBattleEffect173Step AdvanceIceWind(NativeBattleEffect173Frame frame, uint address, NativeBattleEffect173Resources resources, NativeBattleEffect173Inputs inputs, NativeBattleIceWind wind)
    {
        if ((inputs.ReadFlags(frame) & 0x201) != 0)
        {
            return new(frame, 0);
        }
        int age = Signed(Read(frame, address), 12);
        NativeBattleEffectParameters parameters = frame.Effect.Parameters ?? throw new NotSupportedException("Ice wind requires its prepared action.");
        if (age == 1)
        {
            frame = InitializeCommonBank(frame);
            frame = inputs.Execute(frame, new NativeBattleEffect173Sound501330(SoundAddress, 0, 128, wind.Sound));
        }
        if (age == wind.CloudTick)
        {
            frame = AppendRequired(frame, 0x5D80C0).Frame;
        }
        if (age == wind.CrystalTick)
        {
            frame = AppendRequired(frame, 0x5D8E20).Frame;
        }
        if (age == wind.TrailTick)
        {
            frame = StartIceTrails(frame, parameters.TargetActors, resources, inputs, wind);
        }
        if (age == wind.ContactTick)
        {
            NativeBattleActionHeaderSlot header = inputs.ReadPackets(frame).ReadHeader(parameters.Header);
            frame = inputs.Execute(frame, new NativeBattleEffect173AllContacts506BA0(header.FirstContact, header.ReadContactCount()));
        }
        if (age <= wind.FlashRiseUntil || age >= wind.FlashFadeFrom)
        {
            int amount = (age <= wind.FlashRiseUntil ? age : wind.EndTick - age) * wind.FlashStep;
            frame = inputs.Execute(frame, new NativeBattleEffect173Stage5713E0(amount, 0x502020));
        }
        frame = Write(frame, address, Read(frame, address).WriteWord(12, (ushort)(age + 1)));
        if (age == wind.EndTick)
        {
            frame = inputs.Execute(frame, new NativeBattleEffect173Stage5713E0(0, 0));
            return new(frame, 2);
        }
        return new(frame, 0);
    }

    private static NativeBattleEffect173Frame StartIceTrails(NativeBattleEffect173Frame frame, BattleModelTargets targets, NativeBattleEffect173Resources resources, NativeBattleEffect173Inputs inputs, NativeBattleIceWind wind)
    {
        (frame, uint temporary) = Allocate(frame, 172);
        frame = WriteBytes(frame, temporary, NativeBattleEffectArena.Clear().Write(0, resources.ReadStatic(MeshSourcesAddress, 4)), 4);
        frame = WriteBytes(frame, temporary + 36, NativeBattleEffectArena.Clear(), 4);
        frame = NativeBattleEffect173Lower.InitializeCentroids7980(frame, temporary, resources);
        frame = Release(frame, 172);
        var spots = ImmutableArray.CreateBuilder<NativeBattleVector>();
        foreach (BattleModelOwner target in targets.Enumerate())
        {
            NativeBattleEffect173PointStep point = inputs.Point502170(frame, target, wind.TargetBone, 0, NativeBattleEffectArena.Clear());
            frame = point.Frame;
            NativeBattleVector center = Vector(point.Output8);
            short low = (inputs.ReadFloorY ?? throw new NotSupportedException("Ice trail requires its target floor service."))(target);
            spots.Add(center with { Y = low });
        }
        frame = frame with { State = frame.State with { IceTrailSpots = spots.ToImmutable() } };
        (frame, uint child) = AppendRequired(frame, 0x5D83E0);
        NativeBattleModulePoolTask task = Read(frame, child).WriteWord(12, 0).WriteWord(14, 0)
            .WriteWord(24, unchecked((ushort)((CasterRotation(frame, inputs) - 2048) & 4095)))
            .WriteWord(28, (ushort)wind.Trail.Scale);
        return Write(frame, child, task);
    }
}
