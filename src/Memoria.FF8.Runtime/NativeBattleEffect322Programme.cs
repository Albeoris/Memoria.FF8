using static Memoria.FF8.Runtime.NativeBattleEffect322Controller;

namespace Memoria.FF8.Runtime;

public static class NativeBattleEffect322Programme
{
    private static readonly NativeBattleActProgramme<NativeBattleEffect322Frame, NativeBattleEffect322Resources, NativeBattleEffect322Inputs> Programme = new(
        MemoryAccess, new(8, 0xC, 0x2505340, 0x1CCF0, 200, 0x2505334),
        readAct: static (resources, address) => resources.Act(address),
        readGeometry: static (resources, address) => resources.ReadGeometry(address),
        readGlobal: static (frame, address) => frame.State.ReadDword(address),
        readProjection: static (inputs, frame) => inputs.ReadProjection(frame),
        readColors: static inputs => inputs.Colors,
        submit: static (inputs, frame, batch, cursor) => inputs.Execute(frame, new NativeBattleEffect322DrawBatch(inputs.CapturePresentation ? NativeBattleEffect322Presentation.PreserveNativeDepths(batch) : batch, cursor)),
        readView: static (inputs, frame) => inputs.ReadView(frame));

    public static NativeBattleEffect322Frame Initialize(NativeBattleEffect322Frame frame, uint workspace, uint source, int clearBytes, NativeBattleEffect322Resources resources)
    {
        return Programme.Initialize(frame, workspace, source, clearBytes, resources);
    }

    public static NativeBattleEffect322Step Advance(NativeBattleEffect322Frame frame, uint workspace, int length, NativeBattleEffectArena caller16, NativeBattleEffect322Resources resources, NativeBattleEffect322Inputs inputs, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        (frame, int remaining) = Programme.Advance(frame, workspace, length, caller16, resources, inputs, pilotIdentity);
        return new(frame, remaining);
    }

    public static NativeBattleEffect322Frame DrawNode(NativeBattleEffect322Frame frame, NativeBattleGfAnimationSource source, NativeBattleGfAnimationNode node, NativeBattleEffectArena caller16, NativeBattleEffect322Resources resources, NativeBattleEffect322Inputs inputs, NativeBattlePilotVisualIdentity? pilotIdentity = null)
    {
        return Programme.DrawNode(frame, source, node, caller16, resources, inputs, pilotIdentity);
    }
}
