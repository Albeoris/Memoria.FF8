using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private BattleRotationWords CurrentJointRotation(int slot, int selector)
    {
        string prefix = ActorModel(slot);
        int joint = animations!.JointSelector(prefix, selector);
        (int clip, int frame) = VisualPose(slot);
        return animations.JointRotation(prefix, clip, frame, ReadLiveLimit(slot), joint);
    }
}
