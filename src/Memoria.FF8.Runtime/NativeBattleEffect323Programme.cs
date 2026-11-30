using static Memoria.FF8.Runtime.NativeBattleEffect323Controller;

namespace Memoria.FF8.Runtime;

public static class NativeBattleEffect323Programme
{
    private static readonly NativeBattleActProgramme<NativeBattleEffect323Frame, NativeBattleEffect323Resources, NativeBattleEffect323Inputs> Programme = new(
        MemoryAccess, new(8, 0xC, 0x25052A8, 0x1754, 208, 0x25052A4),
        readAct: static (resources, address) => resources.Act(address),
        readGeometry: static (resources, address) => resources.ReadGeometry(address),
        readGlobal: static (frame, address) => frame.State.ReadDword(address),
        readProjection: static (inputs, frame) => inputs.ReadProjection(frame),
        readColors: static inputs => inputs.Colors,
        submit: static (inputs, frame, batch, cursor) => inputs.Execute(frame, new NativeBattleEffect323DrawBatch(inputs.CapturePresentation ? NativeBattleEffect323Presentation.PreserveNativeDepths(batch) : batch, cursor)),
        readView: static (inputs, frame) => inputs.ReadView(frame),
        useAlternateEuler: true);

    public static NativeBattleEffect323Frame Initialize(NativeBattleEffect323Frame frame, uint workspace, uint source, int clearBytes, NativeBattleEffect323Resources resources)
    {
        return Programme.Initialize(frame, workspace, source, clearBytes, resources);
    }

    public static NativeBattleEffect323Step Advance(NativeBattleEffect323Frame frame, uint workspace, int length, NativeBattleEffectArena caller16, NativeBattleEffect323Resources resources, NativeBattleEffect323Inputs inputs, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        (frame, int remaining) = Programme.Advance(frame, workspace, length, caller16, resources, inputs, pilotIdentity);
        return new(frame, remaining);
    }

    public static NativeBattleEffect323Frame DrawNode(NativeBattleEffect323Frame frame, NativeBattleGfAnimationSource source, NativeBattleGfAnimationNode node, NativeBattleEffectArena caller16, NativeBattleEffect323Resources resources, NativeBattleEffect323Inputs inputs, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return Programme.DrawNode(frame, source, node, caller16, resources, inputs, pilotIdentity);
    }
}
