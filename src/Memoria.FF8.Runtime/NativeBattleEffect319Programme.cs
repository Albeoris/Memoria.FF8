using static Memoria.FF8.Runtime.NativeBattleEffect319Controller;

namespace Memoria.FF8.Runtime;

public static class NativeBattleEffect319Programme
{
    private static readonly NativeBattleActProgramme<NativeBattleEffect319Frame, NativeBattleEffect319Resources, NativeBattleEffect319Inputs> Programme = new(
        MemoryAccess, new(0x20, 0x24, 0x2505410, 0xAEC, 560, 0x25053A4),
        readAct: static (resources, address) => resources.Act(address),
        readGeometry: static (resources, address) => resources.ReadGeometry(address),
        readGlobal: static (frame, address) => frame.State.ReadDword(address),
        readProjection: static (inputs, frame) => inputs.ReadProjection(frame),
        readColors: static inputs => inputs.Colors,
        submit: static (inputs, frame, batch, cursor) => inputs.Execute(frame, new NativeBattleEffect319DrawBatch(batch, cursor)),
        actorPresentation: new(static frame => frame.CapturePresentation, static frame => frame.PilotIdentity, static (frame, identity) => frame with { PilotIdentity = identity }));

    public static NativeBattleEffect319Frame Initialize(NativeBattleEffect319Frame frame, uint workspace, uint source, int clearBytes, NativeBattleEffect319Resources resources)
    {
        return Programme.Initialize(frame, workspace, source, clearBytes, resources);
    }

    public static NativeBattleEffect319Step Advance(NativeBattleEffect319Frame frame, uint workspace, int length, NativeBattleEffectArena caller40, NativeBattleEffect319Resources resources, NativeBattleEffect319Inputs inputs)
    {
        (frame, int remaining) = Programme.Advance(frame, workspace, length, caller40, resources, inputs);
        return new(frame, remaining);
    }

    public static NativeBattleEffect319Frame DrawNode(NativeBattleEffect319Frame frame, NativeBattleGfAnimationSource source, NativeBattleGfAnimationNode node, NativeBattleEffectArena caller40, NativeBattleEffect319Resources resources, NativeBattleEffect319Inputs inputs)
    {
        return Programme.DrawNode(frame, source, node, caller40, resources, inputs);
    }
}
