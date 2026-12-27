using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class BattleLoadoutModelPreview
{
    private const int Width = 300;
    private const int Height = 350;
    private BattleRenderer? renderer;
    private readonly CrossoverFf8BattleActorVisual[] idle;
    private readonly Vector3 front = Vector3.Normalize(new Vector3(0.24f, 0.12f, 1));
    private readonly Vector3 up;
    private readonly Vector3 extents;
    private readonly Vector3 target;
    private PixelImage? image;
    private int renderedFrame = -1;

    private BattleLoadoutModelPreview(CrossoverFf8BattleActorVisual[] idle)
    {
        this.idle = idle;
        Vector3 right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, front));
        up = Vector3.Cross(front, right);
        Vector3 minimum = new(float.PositiveInfinity);
        Vector3 maximum = new(float.NegativeInfinity);
        foreach (CrossoverFf8BattleActorVisual pose in idle)
        {
            foreach (Vector3 point in BattleRenderer.MeasureModelPreview(pose))
            {
                Vector3 viewPoint = new(Vector3.Dot(point, right), Vector3.Dot(point, up), Vector3.Dot(point, front));
                minimum = Vector3.Min(minimum, viewPoint);
                maximum = Vector3.Max(maximum, viewPoint);
            }
        }
        extents = (maximum - minimum) * 0.5f;
        if (!float.IsFinite(extents.LengthSquared()) || extents.LengthSquared() <= 0)
        {
            throw new InvalidDataException("The selected battle model has no visible idle geometry.");
        }
        Vector3 midpoint = (minimum + maximum) * 0.5f;
        target = right * midpoint.X + up * midpoint.Y + front * midpoint.Z;
    }

    private BattleCamera FrameCamera(int width, int height, bool closeUp = false)
    {
        const float fieldOfView = 0.48f;
        const float fill = 0.84f;
        float distance = MathF.Max(extents.X * height / width, extents.Y) / (fill * MathF.Tan(fieldOfView / 2));
        Vector3 focus = closeUp ? target + up * (extents.Y * 0.47f) : target;
        return new(focus + front * (extents.Z + distance * (closeUp ? 0.56f : 1)), focus, fieldOfView);
    }

    internal static BattleLoadoutModelPreview Prepare(BattleAssets resources, int character, int costume, int weaponId)
    {
        return new(PrepareMotion(resources, character, costume, weaponId, CrossoverMotion.Battle, 0));
    }

    internal const byte HitSequence = 4;
    internal static byte KnockoutSequence => NativeBattleGraphicsModels.PlayerStandingSequence(2);

    internal static CrossoverFf8BattleActorVisual[] PrepareMotion(BattleAssets resources, int character, int costume, int weaponId, CrossoverMotion motion, byte attack)
    {
        BattleModel body = resources.LoadPlayerForWeapon(character, costume, weaponId);
        BattleModel? weapon = resources.ResolvePlayerRenderWeapon(character, weaponId, body);
        bool independentWeapon = weapon?.NativeWeaponUsesBodySkeleton == false;
        NativeBattlePoseSource source = body.NativePoseSource ?? throw new InvalidDataException("The selected battle model lacks its native idle animation bank.");
        NativeBattleGraphicsResource resource = resources.LoadPlayerSequences(character, weaponId, body).NativeResource with
        {
            PoseSource = source,
            AnimationFrames = FrameCounts(body),
            LinkedPoseSource = independentWeapon ? weapon!.NativePoseSource : null,
            LinkedAnimationFrames = independentWeapon ? FrameCounts(weapon!) : []
        };
        BattlePartyActorModel owner = new(new("loadout-preview"));
        NativeGlobalRandomState random = new(0);
        NativeBattleGraphicsModel model = new(0)
        {
            Transform = new(default, default, 0, 0, 4096),
            SequenceState = new() { Locals = NativeBattleSequenceState.ColdProcessLocals() },
            LinkedTransform = independentWeapon ? new(default, default) : null
        };
        model = NativeBattleGraphicsModels.CompleteLoad(model, checked((byte)character), 0, true, ref random);
        model = NativeBattleGraphicsModels.SelectSequence(model, NativeBattleGraphicsModels.PlayerStandingSequence(0));
        var inputs = new NativeBattleSequenceInputs(0, 0);
        model = NativeBattleSequenceMachine.Advance(owner, model, resource, inputs).Model;
        byte? clip = motion switch
        {
            CrossoverMotion.Attack => NativeBattleSequenceDependencies.ReadPlayerAttackPose(resource, attack),
            CrossoverMotion.Knockout => NativeBattleSequenceDependencies.ReadPlayerReactionPose(resource, KnockoutSequence, knockedOut: true),
            CrossoverMotion.Hit => NativeBattleSequenceDependencies.ReadPlayerReactionPose(resource, HitSequence, knockedOut: false),
            _ => null
        };
        if (clip is byte selected && (selected >= resource.AnimationFrames.Length || resource.AnimationFrames[selected] == 0 || independentWeapon && selected >= resource.LinkedAnimationFrames.Length))
        {
            throw new InvalidDataException($"The selected player motion has no body or weapon clip {selected}.");
        }
        byte frameCount = clip.HasValue ? resource.AnimationFrames[clip.Value] : model.SequenceState?.PoseLimit115 ?? throw new InvalidDataException("The selected player sequence did not initialize its clip.");
        body = CapturePreviewModel(body);
        weapon = weapon is null ? null : CapturePreviewModel(weapon);
        Matrix4x4 placement = Matrix4x4.CreateRotationX(MathF.PI) * Matrix4x4.CreateScale(0.01f);
        CrossoverFf8BattleActorVisual[] frames = new CrossoverFf8BattleActorVisual[frameCount];
        NativeBattlePoseProgress progress = new(clip.GetValueOrDefault(), 0, frameCount, 0);
        NativeBattlePoseProgress? linked = clip is byte index && independentWeapon ? new(index, 0, resource.LinkedAnimationFrames[index], 0) : null;
        for (int frame = 0; frame < frameCount; frame++)
        {
            if (clip.HasValue)
            {
                // Sample only the selected clip. Combat side effects belong to the host.
                progress = progress.Advance();
                linked = linked?.Advance();
                NativeBattleSequenceState state = model.SequenceState! with
                {
                    Pose = progress.Pose,
                    PoseFrame114 = progress.Frame,
                    PoseFlags109 = progress.Flags,
                    PoseLimit115 = progress.Limit,
                    LinkedPose = linked,
                    DecodedPose = null,
                    LinkedDecodedPose = null
                };
                model = NativeBattleBodyBoneMatrices.Publish508F60(model with { SequenceState = state }, source, resource.LinkedPoseSource);
            }
            else if (frame > 0)
            {
                model = NativeBattleSequenceMachine.Advance(owner, model, resource, inputs).Model;
            }
            model = model with { GeometryWorldMatrix = NativeBattlePoseMatrices.PublishGeometryWorldMatrix502AB0(model, source) };
            frames[frame] = new(body, weapon, model, placement);
        }
        return frames;
    }

    private static ImmutableArray<byte> FrameCounts(BattleModel model)
    {
        return model.Animations.Select(animation => checked((byte)animation.Frames.Count)).ToImmutableArray();
    }

    private static BattleModel CapturePreviewModel(BattleModel model)
    {
        if (model.EditableOverride is not null && model.Meshes.All(mesh => mesh.Vertices.All(vertex => vertex.NativePosition.HasValue)))
        {
            // Animation-only overrides are already represented by the rewritten native pose source.
            model = model with { EditableOverride = null };
        }
        return model.Textures is ResourceTextureList textures ? model with { Textures = textures.Snapshot() } : model;
    }

    internal PixelImage Render(float seconds)
    {
        int frame = IdleFrame(seconds);
        image ??= new(Width, Height);
        if (frame != renderedFrame)
        {
            renderer ??= new(Width * BattleRenderer.ModelPreviewSampleScale, Height * BattleRenderer.ModelPreviewSampleScale);
            renderer.RenderModelPreview(idle[frame], FrameCamera(Width, Height), image);
            renderedFrame = frame;
        }
        return image;
    }

    internal int IdleFrame(float seconds)
    {
        return (int)(seconds * ModelExchange.FramesPerSecond) % idle.Length;
    }

    internal void Render(ITriangleRenderer renderer, int width, int height, int frame, bool closeUp)
    {
        var background = SettingsModelAppearance.Background;
        Vector4 clearColor = new(background.R / 255f, background.G / 255f, background.B / 255f, 1);
        BattleRenderer.RenderModelPreview(renderer, width, height, idle[frame], FrameCamera(width, height, closeUp), clearColor);
    }

    internal int CurrentFrame => renderedFrame;
}
