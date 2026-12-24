using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed partial class SettingsModelPreviewHost
{
    private static BattlePreview PrepareFf7Model(LgpArchive archive)
    {
        const int cloud = 0;
        const int busterSword = 0;
        const int idleClip = 0;
        Ff7BattleRenderer model = Ff7BattleRenderer.ForActorModel(archive);
        Ff7BattleActorVisual actor = new(Ff7BattleRenderer.PartyModelPrefix(cloud), Vector3.Zero, 0, idleClip, 0, busterSword);
        int frames = model.GetClipFrameCount(actor.ModelPrefix, actor.ClipIndex);
        BattleCameraBasis basis = BattleCameraBasis.Create(new(Vector3.Zero, new(-0.4f, 0.12f, 1)));
        Vector3 minimum = new(float.PositiveInfinity);
        Vector3 maximum = new(float.NegativeInfinity);
        for (int frame = 0; frame < frames; frame++)
        {
            var bounds = model.MeasureModelPreview(actor with { ClipFrame = frame }, basis);
            minimum = Vector3.Min(minimum, bounds.Minimum);
            maximum = Vector3.Max(maximum, bounds.Maximum);
        }
        Vector3 extents = (maximum - minimum) * 0.5f;
        if (!float.IsFinite(extents.LengthSquared()) || extents.X <= 0 || extents.Y <= 0)
        {
            throw new InvalidDataException("The selected FFVII battle model has no visible idle geometry.");
        }
        Vector3 midpoint = (minimum + maximum) * 0.5f;
        Vector3 center = basis.Right * midpoint.X + basis.Up * midpoint.Y + basis.Forward * midpoint.Z;
        var background = SettingsModelAppearance.Background;
        Vector4 clearColor = new(background.R / 255f, background.G / 255f, background.B / 255f, 1);
        const int framesPerSecond = Ff7BattleSession.LogicUpdatesPerSecond / Ff7BattleSession.LogicUpdatesPerPresentation;
        return new(seconds => (int)(seconds * framesPerSecond) % frames, RenderIdle);

        void RenderIdle(ITriangleRenderer renderer, int width, int height, int frame, bool closeUp)
        {
            const ushort focalLength = 512;
            const float fill = 0.84f;
            float distance = MathF.Max(extents.X * height / width, extents.Y) * (focalLength / 120f) / fill;
            Vector3 focus = closeUp ? center + basis.Up * (extents.Y * 0.47f) : center;
            Vector3 eye = focus - basis.Forward * (extents.Z + distance * (closeUp ? 0.56f : 1));
            SceneCameraPlacement camera = new(eye, focus) { FocalLength = focalLength };
            model.RenderModelPreview(renderer, width, height, actor with { ClipFrame = frame }, camera, clearColor);
        }
    }
}
