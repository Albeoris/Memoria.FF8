using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string Bolt2Directory = "ff7/data/battle/magic/thundera/";
    private readonly Ff7BattleEffectModel?[] fire2Models = new Ff7BattleEffectModel?[8];
    private readonly PcTexture[]?[] fire2Overrides = new PcTexture[]?[2];
    private readonly Ff7BattleBillboardRenderer?[] bolt2Sprites = new Ff7BattleBillboardRenderer?[4];
    private Ff7BattleEffectModel? ice2Crystal;
    private Ff7BattleEffectModel? bolt2Ring;

    private void DrawElementalMesh(ITriangleRenderer renderer, Ff7BattlePrimaryElementalMeshDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = draw.Family switch
        {
            Ff7BattlePrimaryFamily.Fire2 when (uint)draw.Model < 8 => fire2Models[draw.Model] ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/magic/faira", $"{draw.Model + 1}.rsd", vertexScale: 25),
            Ff7BattlePrimaryFamily.Ice2 when draw.Model == 0 => ice2Crystal ??= Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/magic/brizar", "brizar.rsd", vertexScale: 25),
            Ff7BattlePrimaryFamily.Bolt2 when draw.Model == 4 => bolt2Ring ??= Ff7BattleEffectModel.Read(MagicArchive(), Bolt2Directory, "thund_4.rsd", vertexScale: 25),
            _ => throw new InvalidDataException("FFVII elemental mesh has an unsupported resource.")
        };
        IReadOnlyList<PcTexture> textures = model.Textures;
        if (draw.OverrideTexture && draw.Family == Ff7BattlePrimaryFamily.Fire2)
        {
            int page = draw.Model >> 2;
            textures = fire2Overrides[page] ??= [ReadMagicTexture(MagicArchive(), $"faira0{page}.tex")];
        }
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, textures, transform, view, BeginEffectMaterial(), colorBlend: new ModelColorBlend(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawBolt2Sprite(ITriangleRenderer renderer, Ff7BattlePrimaryBolt2SpriteDraw draw, CameraView view)
    {
        Ff7BattleBillboardRenderer sprite = draw.Resource switch
        {
            0 => bolt2Sprites[0] ??= LoadBillboard("kami_2.s", [Bolt2Directory + "thunde00.tex"], 1, _ => 0, TriangleBlend.AlphaAdd),
            1 => bolt2Sprites[1] ??= LoadBillboard("spark_2.s", [Bolt2Directory + "thunde01.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            2 => bolt2Sprites[2] ??= LoadBillboard("spark_3.s", [Bolt2Directory + "thunde02.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            3 => bolt2Sprites[3] ??= LoadBillboard(Bolt2Directory + "elec_1.s", [Bolt2Directory + "thunde01.tex"], 8, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("FFVII Bolt2 sprite has an unsupported resource.")
        };
        // The small sparks adjust only camera-space Z. The two large sprites use a radial shift.
        Ff7BattleBraverPoint point = draw.Position;
        Vector3 anchor = draw.Resource is 1 or 2 ? view.Transform(point.Position) - new Vector3(0, 0, draw.Radius) : SpriteAnchor(point.X, point.Y, point.Z, draw.Radius, view);
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, scale: draw.Resource == 3 ? 3 : 2, flip: draw.Flip, brightness: draw.Brightness / 255f, opacity: 128f / 255);
    }
}
