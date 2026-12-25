using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string FullCureDirectory = "ff7/data/battle/magic/full/";
    private Ff7BattleEffectModel? fullCureRing;
    private Ff7BattleEffectModel? fullCureColumn;
    private Ff7BattleBillboardRenderer? fullCureLight;

    private void DrawFullCureModel(ITriangleRenderer renderer, Ff7BattlePrimaryFullCureModelDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw.Ring
            ? fullCureRing ??= Ff7BattleEffectModel.Read(MagicArchive(), FullCureDirectory, "sonic.rsd", vertexScale: 200)
            : fullCureColumn ??= Ff7BattleEffectModel.Read(MagicArchive(), FullCureDirectory, "full_1.rsd", vertexScale: 200);
        float scale = draw.Scale / 4096f;
        Matrix4x4 transform = draw.Ring
            ? new(scale, 0, 0, 0, 0, 0, scale, 0, 0, scale, 0, 0, 0, 0, 0, 1)
            : Matrix4x4.CreateScale(scale, 0.5f, scale);
        transform.Translation = draw.Position.Position;
        // Swapping the ring's Y and Z axes reverses its winding. Its groups do not request face culling.
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(cull: !draw.Ring), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawFullCureLight(ITriangleRenderer renderer, Ff7BattlePrimaryFullCureLightDraw draw, CameraView view)
    {
        if (fullCureLight is null)
        {
            BattleBillboardQuad light = new(0, 0, -32, -32, 0, 0, 0x2E, 0x7888, 63, 63);
            fullCureLight = new([[light]], [ReadMagicTexture(MagicArchive(), "light.tex")], _ => 0, TriangleBlend.AlphaAdd);
        }
        Vector3 anchor = SpriteAnchor(draw.X, draw.Y, draw.Z, 0, view);
        fullCureLight.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f, opacity: 128f / 255);
    }
}
