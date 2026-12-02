using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed class FieldModelAuthorPreview(FieldModel model)
{
    private FieldSpringBoneSimulation? simulation;
    private int currentFrame = -1;
    private int activeSlot = -1;
    private int activeRevision = -1;
    private int stationaryTick;

    public FieldModel Model { get; } = model;
    public ModelPreviewBounds Bounds { get; } = ModelPreviewRenderer.Measure(model, 0);
    public float FramesPerSecond => Model.EditableOverride?.NativeFramesPerSecond ?? ModelExchange.FramesPerSecond;

    public ActorVisual Sample(int slot, float phase, bool loop, bool springsEnabled = true, int revision = 0, float elapsed = 0)
    {
        int terminal = Model.Animations[slot].Frames.Count;
        phase = Math.Clamp(phase, 0, loop ? MathF.BitDecrement(terminal) : terminal - 1);
        int target = (int)MathF.Floor(phase);
        float fraction = phase - target;
        ActorVisual actor = ModelPreviewRenderer.FieldPreviewActor(slot, phase) with
        {
            AnimationBlend = new(target, target + 1, fraction, TerminalFrame: terminal, Loop: loop)
        };
        if (!springsEnabled || Model.SpringBones.Count == 0)
        {
            simulation = null;
            return actor;
        }
        // A large timeline seek starts a new simulation at its target instead of replaying the whole action.
        bool reset = simulation is null || slot != activeSlot || revision != activeRevision || target < currentFrame && !loop || target - currentFrame > EventEngine.SimulationFps;
        int tick = (int)MathF.Floor(elapsed * EventEngine.SimulationFps);
        if (reset)
        {
            int initialFrame = target > EventEngine.SimulationFps || revision != activeRevision && slot == activeSlot ? target : 0;
            simulation = new(Model.GetSpringBoneParents(), Model.SpringBones);
            currentFrame = initialFrame - 1;
            stationaryTick = tick;
        }
        activeSlot = slot;
        activeRevision = revision;
        FieldSpringBoneSimulation spring = simulation!;
        int toAdvance = target >= currentFrame ? target - currentFrame : terminal - currentFrame + target;
        if (terminal == 1)
        {
            toAdvance += Math.Clamp(tick - stationaryTick, 0, EventEngine.SimulationFps);
            stationaryTick = tick;
        }
        for (int step = 0; step < toAdvance; step++)
        {
            currentFrame = (currentFrame + 1) % terminal;
            FieldAnimationBlend sample = new(currentFrame, currentFrame, 1, TerminalFrame: terminal, Loop: loop);
            spring.Step(Model.ReadPresentationBoneTransforms(slot, currentFrame, null, 0, sample), actor.ModelToField(), 1f / EventEngine.SimulationFps);
        }
        return actor with { SpringBones = new(spring, spring.Capture()) };
    }
}
