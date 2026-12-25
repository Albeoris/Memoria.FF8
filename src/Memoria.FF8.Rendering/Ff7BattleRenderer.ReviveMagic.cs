using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleSummonAnimation? reviveAnimation;

    private void DrawReviveModel(ITriangleRenderer renderer, Ff7BattlePrimaryReviveModelDraw draw, CameraView view)
    {
        Ff7BattleSummonAnimation animation = reviveAnimation ??= Ff7BattleSummonAnimation.Load(MagicArchive(), "angeldat");
        if (animation.Sequence is not { Clips.Count: 1, LoopFrom: 0 })
        {
            throw new InvalidDataException("FFVII revival magic requires a single looping model clip.");
        }
        int frame = draw.ScriptAge - animation.Sequence.HiddenFrames;
        if (frame < 0)
        {
            return;
        }
        int transparency = draw.FadeOut >= 0 ? draw.FadeOut * (4096 / 14) : animation.Sequence.FadeIn && frame <= 14 ? 4096 - frame * (4096 / 14) : 0;
        if (transparency != 4096)
        {
            Matrix4x4 world = BattleRigidPose.WorldTransform(draw.Position.Position, draw.Yaw * (MathF.Tau / 4096), null);
            DrawSummonPose(renderer, view, animation, animation.Bank, animation.Sequence.Clips[0], frame, world, transparency);
        }
    }

    private void DrawReviveParticle(ITriangleRenderer renderer, Ff7BattlePrimaryReviveParticleDraw draw, CameraView view)
    {
        Vector3 anchor = SpriteAnchor(draw.X, draw.Y, draw.Z, draw.Scale >> 4, view);
        SharedParticleStrip(draw.Clut, 0x40).Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
    }
}
