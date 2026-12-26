using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private Ff7BattleSummonAnimation? reviveAnimation;
    private const string Life2Directory = "ff7/data/battle/magic/aleiz/";
    private Ff7BattleEffectModel? life2Model;
    private Ff7BattleBillboardRenderer? life2Spark;

    private void DrawReviveModel(ITriangleRenderer renderer, Ff7BattlePrimaryReviveModelDraw draw, CameraView view)
    {
        Ff7BattleSummonAnimation animation = EffectActorAnimation(draw.Actor);
        DrawEffectActor(renderer, view, animation, draw.Position, draw.Yaw, draw.ScriptAge, draw.FadeOut, draw.Transparency);
    }

    private Ff7BattleSummonAnimation EffectActorAnimation(Ff7BattleEffectActor actor)
    {
        return actor switch
        {
            Ff7BattleEffectActor.Angel => reviveAnimation ??= Ff7BattleSummonAnimation.Load(MagicArchive(), "angeldat"),
            Ff7BattleEffectActor.ToySoldiers => toySoldierAnimation ??= Ff7BattleSummonAnimation.Load(MagicArchive(), "toydat"),
            Ff7BattleEffectActor.Mog => mogAnimation ??= Ff7BattleSummonAnimation.Load(MagicArchive(), "mogdat"),
            _ => throw new InvalidDataException("Unknown FFVII effect actor.")
        };
    }

    private void DrawEffectActor(ITriangleRenderer renderer, CameraView view, Ff7BattleSummonAnimation animation, Ff7BattleBraverPoint position, short yaw, int scriptAge, int fadeOut, int? actorTransparency = null, short pitch = 0, short roll = 0)
    {
        if (animation.Sequence is not { Clips.Count: 1, LoopFrom: 0 })
        {
            throw new InvalidDataException("FFVII effect actor requires a single looping model clip.");
        }
        int frame = scriptAge - animation.Sequence.HiddenFrames;
        if (frame < 0)
        {
            return;
        }
        int transparency = actorTransparency ?? (fadeOut >= 0 ? fadeOut * (4096 / 14) : animation.Sequence.FadeIn && frame <= 14 ? 4096 - frame * (4096 / 14) : 0);
        if (transparency < 4096)
        {
            Matrix4x4 world = BattleRigidPose.Rotation(new(pitch, yaw, roll)) * Matrix4x4.CreateTranslation(position.Position);
            DrawSummonPose(renderer, view, animation, animation.Bank, animation.Sequence.Clips[0], frame, world, transparency);
        }
    }

    private void DrawReviveParticle(ITriangleRenderer renderer, Ff7BattlePrimaryReviveParticleDraw draw, CameraView view)
    {
        Vector3 anchor = SpriteAnchor(draw.X, draw.Y, draw.Z, draw.Scale >> 4, view);
        SharedParticleStrip(draw.Clut, 0x40).Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f);
    }

    private void DrawLife2Mesh(ITriangleRenderer renderer, Ff7BattlePrimaryLife2MeshDraw draw, CameraView view)
    {
        life2Model ??= Ff7BattleEffectModel.Read(MagicArchive(), Life2Directory, "light_1.rsd", vertexScale: 100);
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, life2Model.Mesh, life2Model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawLife2Spark(ITriangleRenderer renderer, Ff7BattlePrimaryLife2SparkDraw draw, CameraView view)
    {
        life2Spark ??= LoadBillboard(Life2Directory + "hikari.s", ["hikari.tex"], 1, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: true);
        Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Scale >> 3, view);
        life2Spark.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Brightness / 255f, opacity: 128f / 255);
    }
}
