using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string HyperJumpDirectory = "ff7/data/battle/limit3/h_jump/";
    private Ff7BattleEffectModel?[]? hyperJumpModels;
    private AnimatedEffectMesh?[]? hyperJumpDomes;
    private Ff7BattleExplosionMesh? hyperJumpBurst;
    private PixelImage? hyperJumpTexture;

    private void DrawHyperJump(ITriangleRenderer renderer, Ff7BattlePrimaryHyperJumpModelDraw draw, CameraView view)
    {
        int resource = draw.Resource;
        Matrix4x4 transform = draw.Basis.Matrix;
        transform.Translation = draw.Position.Position;
        if (resource is 5 or 6)
        {
            hyperJumpDomes ??= new AnimatedEffectMesh?[2];
            if (hyperJumpDomes[resource - 5] is not { } dome)
            {
                var shell = Ff7BattleEffectModel.Read(MagicArchive(), HyperJumpDirectory, resource == 5 ? "domu1.rsd" : "domu3.rsd", vertexScale: 25);
                dome = new(shell, Ff7PcExecutableData.LoadBattleHyperJumpAnimation(EffectInstallation(), shell.Mesh, resource));
                hyperJumpDomes[resource - 5] = dome;
            }
            DrawCidAnimatedMesh(renderer, dome, draw.Phase / 20f, transform, view, 1);
            return;
        }
        if (resource is 3 or 4 && draw.Phase == 0)
        {
            return;
        }
        hyperJumpModels ??= new Ff7BattleEffectModel?[5];
        string name = resource switch
        {
            0 => "force.rsd",
            1 => "kou.rsd",
            2 => "hikari.rsd",
            3 => "wa.rsd",
            4 => "wa1.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Hyper Jump mesh.")
        };
        var model = hyperJumpModels[resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), HyperJumpDirectory, name, vertexScale: resource == 1 ? 200 : 25);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: 1);
    }

    private void DrawHyperJump(ITriangleRenderer renderer, Ff7BattlePrimaryHyperJumpBurstDraw draw, CameraView view)
    {
        Ff7BattleExplosionMesh mesh = hyperJumpBurst ??= Ff7PcExecutableData.LoadBattleHyperJumpBurst(EffectInstallation());
        if (hyperJumpTexture is null)
        {
            PcTexture page = hyperJumpDomes?[0]?.Model.Textures[0] ?? ReadMagicTexture(MagicArchive(), HyperJumpDirectory + "domu1.tex");
            int palette = (mesh.Clut >> 6) - BinaryPrimitives.ReadInt32LittleEndian(page.Header.Span[0xE0..]);
            hyperJumpTexture = Ff7TextureDecoder.Decode(page, paletteOverride: palette);
        }
        Matrix4x4 transform = Matrix4x4.CreateScale(3) * Matrix4x4.CreateTranslation(draw.Position.Position);
        TriangleMaterial material = new(hyperJumpTexture, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        DrawEffectFragments(renderer, view, mesh, draw.Fragments, transform, draw.Rotation.Matrix, 1, material, new(hyperJumpTexture.Width, hyperJumpTexture.Height));
    }
}
