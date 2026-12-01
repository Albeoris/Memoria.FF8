using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed class SettingsFieldModelPreview
{
    private const int Idle = 0;
    private const float ActorDirection = 0;
    private static readonly IReadOnlyDictionary<int, int> BackgroundStates = new Dictionary<int, int>();
    private readonly FieldAssets stage;
    private readonly float framesPerSecond;
    private readonly int idleFrames;
    private readonly float groundOffset;
    private FieldRenderer? fieldRenderer;

    private SettingsFieldModelPreview(FieldModel model, string executableHash)
    {
        framesPerSecond = model.EditableOverride?.NativeFramesPerSecond ?? ModelExchange.FramesPerSecond;
        idleFrames = model.Animations[Idle].Frames.Count;
        Vector3[] posed = model.Pose(Idle, 0);
        groundOffset = -posed.Min(point => point.Z);
        stage = CreateStage(model, executableHash, posed);
    }

    public static SettingsFieldModelPreview? TryCreate(GameAssets assets)
    {
        try
        {
            if (assets.NativeExecutableHash is not string executableHash || !NativeFieldRuntimeProfile.IsSupportedImage(executableHash))
            {
                return null;
            }
            // The main-character library supplies the model, while this native ONE supplies Squall's idle clip.
            ModelCatalogEntry source = assets.GetFieldModelSource("bghall_1", 0);
            if (source.ModelLibraryResource != "field/main_chr/d000.mch")
            {
                return null;
            }
            FieldModel model = assets.LoadFieldModelSource(source, applyModelOverride: true);
            if (model.Faces.Count == 0 || model.Vertices.Count == 0 || model.Animations.Count <= Idle || model.Animations[Idle].Frames.Count == 0)
            {
                return null;
            }
            return new SettingsFieldModelPreview(model, executableHash);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Render(ITriangleRenderer renderer, int width, int height, float seconds, bool shadows)
    {
        if (fieldRenderer is null || fieldRenderer.OutputWidth != width || fieldRenderer.OutputHeight != height)
        {
            UiColor background = SettingsModelAppearance.Background;
            fieldRenderer = new FieldRenderer(stage, width, height, allocateSoftwareFramebuffer: false) { ClearColor = new(background.R, background.G, background.B, background.A) };
        }
        fieldRenderer.TriangleRenderer = renderer;
        fieldRenderer.NativeFieldShadows = shadows;
        float frame = IdleFrame(seconds);
        float firstFrame = MathF.Floor(frame);
        ActorVisual actor = new(0, 0, 0, 0, 0, ActorDirection, Idle, frame, true,
            RootTranslationZ: groundOffset, PolygonColor: EventEngine.NativeFieldActorInitialPolygonColor,
            GroundShadowRadius601To608: NativeActorShadowAllocation.DefaultRadius601To608, GroundShadowLevel609: NativeActorShadowAllocation.DefaultLevel609,
            GroundShadowCentre: Vector3.Zero, AnimationBlend: new FieldAnimationBlend(firstFrame, firstFrame + 1, frame - firstFrame, TerminalFrame: idleFrames, Loop: true));
        fieldRenderer.Render(BackgroundStates, [actor], TimeSpan.Zero);
    }

    public float IdleFrame(float seconds) => idleFrames == 1 ? 0 : seconds * framesPerSecond % idleFrames;

    private FieldAssets CreateStage(FieldModel model, string executableHash, Vector3[] posed)
    {
        const float drawingHeight = 224;
        const float verticalFill = 0.68f;
        const float elevation = 26 * MathF.PI / 180;
        float sine = MathF.Sin(elevation);
        float cosine = MathF.Cos(elevation);
        Vector3 right = Vector3.UnitX;
        Vector3 down = new(0, -sine, -cosine);
        Vector3 forward = new(0, cosine, -sine);
        Matrix4x4 modelToField = new ActorVisual(0, 0, 0, 0, 0, ActorDirection, Idle, 0, true).ModelToField();
        Vector3[] points = posed.Select(point => Vector3.Transform(point + new Vector3(0, 0, groundOffset), modelToField)).ToArray();
        float left = points.Min(point => Vector3.Dot(right, point));
        float rightEdge = points.Max(point => Vector3.Dot(right, point));
        float top = points.Min(point => Vector3.Dot(down, point));
        float bottom = points.Max(point => Vector3.Dot(down, point));
        float height = bottom - top;
        if (!float.IsFinite(height) || height <= 0)
        {
            throw new InvalidDataException("The field preview requires finite posed geometry.");
        }
        float distance = Math.Clamp(height * 6, 480, 12000);
        float focal = Math.Clamp(MathF.Round(drawingHeight * verticalFill * distance / height), 1, ushort.MaxValue);
        Vector3 translation = new(-(left + rightEdge) / 2, -(top + bottom) / 2, distance);
        FieldCamera camera = new(right, down, forward, translation, new Vector2(0, -5), focal);
        return new FieldAssets(0, model.Name, [], [], [], camera, new FieldWalkmesh([]), [model]) { NativeExecutableHash = executableHash };
    }
}
