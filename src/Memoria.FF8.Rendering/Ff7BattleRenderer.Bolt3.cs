using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string Bolt3SingleDirectory = "ff7/data/battle/magic/thunder3/";
    private const string Bolt3AreaDirectory = "ff7/data/battle/magic/thunder4/";
    private readonly Ff7BattleEffectModel?[] bolt3Stones = new Ff7BattleEffectModel?[2];
    private readonly Ff7BattleEffectModel?[] bolt3Rings = new Ff7BattleEffectModel?[2];
    private readonly Ff7BattleBillboardRenderer?[] bolt3Sprites = new Ff7BattleBillboardRenderer?[6];
    private Ff7BattleEffectModel? bolt3Orb;
    private PcTexture[]? bolt3Alternate;

    private void DrawBolt3Mesh(ITriangleRenderer renderer, Ff7BattlePrimaryBolt3MeshDraw draw, CameraView view)
    {
        string directory = draw.Area ? Bolt3AreaDirectory : Bolt3SingleDirectory;
        int bank = draw.Area ? 1 : 0;
        Ff7BattleEffectModel model = draw.Resource switch
        {
            1 or 2 => bolt3Stones[bank] ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "stone.rsd", vertexScale: 25),
            4 when !draw.Area => bolt3Orb ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "thundg_2.rsd", vertexScale: 100),
            5 or 6 => bolt3Rings[bank] ??= Ff7BattleEffectModel.Read(MagicArchive(), directory, "thund_3.rsd", vertexScale: 25),
            _ => throw new InvalidDataException("FFVII Bolt3 has an unknown model.")
        };
        IReadOnlyList<PcTexture> textures = draw.AlternateTexture
            ? bolt3Alternate ??= [ReadMagicTexture(MagicArchive(), Bolt3SingleDirectory + "thundg01.tex")]
            : model.Textures;
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), nativeUvOffset: draw.UvOffset, effectBlendMode: draw.Resource == 1 ? 4 : 1);
        if (draw.Resource is 1 or 2 && shadow is not null)
        {
            Matrix4x4 shape = Matrix4x4.CreateScale(0.25f) * Matrix4x4.CreateTranslation(draw.Position.X, 0, draw.Position.Z);
            DrawGroundShadow(renderer, shadow, shape, draw.Weight, view);
        }
    }

    private void DrawBolt3Sprite(ITriangleRenderer renderer, Ff7BattlePrimaryBolt3SpriteDraw draw, CameraView view)
    {
        string directory = draw.Area ? Bolt3AreaDirectory : Bolt3SingleDirectory;
        int bank = draw.Area ? 1 : 0;
        Ff7BattleBillboardRenderer sprite = draw.Resource switch
        {
            0 => bolt3Sprites[bank] ??= LoadBillboard(directory + "kami_7.s", [directory + "thundg02.tex"], 1, _ => 0, TriangleBlend.AlphaAdd),
            3 => bolt3Sprites[2 + bank] ??= LoadBillboard(directory + "spark_4.s", [directory + "thundg03.tex"], 7, _ => 0, TriangleBlend.AlphaAdd),
            4 or 5 when draw.Area => bolt3Sprites[draw.Resource] ??= LoadBillboard($"elec_y{draw.Resource - 3}.s", [directory + $"thundg0{draw.Resource - 4}.tex"], 2, _ => 0, TriangleBlend.AlphaAdd),
            _ => throw new InvalidDataException("FFVII Bolt3 has an unknown billboard.")
        };
        Vector3 anchor;
        float width;
        float height;
        if (draw.Resource is 4 or 5)
        {
            anchor = new(0, 296, view.NativeFocal * 8);
            width = draw.Mirror ? -1.5f : 1.5f;
            height = 1.25f;
        }
        else
        {
            anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, draw.Radius, view);
            width = draw.Resource == 0 ? 0x2500 / 4096f : draw.Area ? 3 : 2;
            height = width;
        }
        sprite.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, width, brightness: draw.Brightness / 255f, opacity: 128f / 255, verticalScale: height);
    }
}
