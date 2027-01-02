using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private void DrawSuperNovaEarth(ITriangleRenderer renderer, Ff7BattlePrimarySuperNovaEarthDraw draw, CameraView view)
    {
        if (draw.Resource == 37)
        {
            Ff7BattleParticlePoint point = draw.Position;
            SuperNovaSprite(37).Draw(renderer, draw.Frame, view.Transform(new(point.X, point.Y, point.Z)), view.Width, view.Height, view.Focal);
            return;
        }
        Ff7BattleEffectModel model = SuperNovaModel(draw.Resource);
        DrawModel(renderer, model.Mesh, model.Textures, draw.Transform(), view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Resource == 38 ? 1 : null);
    }
}
