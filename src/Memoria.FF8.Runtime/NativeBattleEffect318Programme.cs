using static Memoria.FF8.Runtime.NativeBattleEffect318Controller;

namespace Memoria.FF8.Runtime;

public static class NativeBattleEffect318Programme
{
    private static readonly NativeBattleActProgramme<NativeBattleEffect318Frame, NativeBattleEffect318Resources, NativeBattleEffect318Inputs> Programme = new(
        MemoryAccess, new(0x20, 0x24, 0x2505488, 0x19D8, 1032, 0x250541C),
        readAct: static (resources, address) => resources.Act(address),
        readGeometry: static (resources, address) => resources.ReadGeometry(address),
        readGlobal: static (frame, address) => frame.State.ReadDword(address),
        readProjection: static (inputs, frame) => inputs.ReadProjection(frame),
        readColors: static inputs => inputs.Colors,
        submit: static (inputs, frame, batch, cursor) => inputs.Execute(frame, new NativeBattleEffect318DrawBatch(batch, cursor)),
        actorPresentation: new(static frame => frame.CapturePresentation, static frame => frame.PilotIdentity, static (frame, identity) => frame with { PilotIdentity = identity }));

    public static NativeBattleEffect318Frame Initialize(NativeBattleEffect318Frame frame, uint workspace, uint source, int clearBytes, NativeBattleEffect318Resources resources)
    {
        return Programme.Initialize(frame, workspace, source, clearBytes, resources);
    }

    public static NativeBattleEffect318Step Advance(NativeBattleEffect318Frame frame, uint workspace, int length, NativeBattleEffectArena caller40, NativeBattleEffect318Resources resources, NativeBattleEffect318Inputs inputs)
    {
        (frame, int remaining) = Programme.Advance(frame, workspace, length, caller40, resources, inputs);
        return new(frame, remaining);
    }

    public static NativeBattleEffect318Frame DrawNode(NativeBattleEffect318Frame frame, NativeBattleGfAnimationSource source, NativeBattleGfAnimationNode node, NativeBattleEffectArena caller40, NativeBattleEffect318Resources resources, NativeBattleEffect318Inputs inputs)
    {
        return Programme.DrawNode(frame, source, node, caller40, resources, inputs);
    }
}
