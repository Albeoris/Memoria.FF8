using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string LightShellDirectory = "ff7/data/battle/special/koudan1/";
    private Ff7BattleBillboardRenderer?[]? lightShellSprites;
    private Ff7BattleEffectModel? lightShellFlash;
    private Vector3[]? lightShellVertices;

    private void DrawLightShell(ITriangleRenderer renderer, Ff7BattlePrimaryLightShellDraw draw, CameraView view)
    {
        Vector3 anchor = view.Transform(draw.Position.Position);
        float scale = draw.Scale / 4096f;
        if (draw.Resource == 0)
        {
            lightShellFlash ??= Ff7BattleEffectModel.Read(MagicArchive(), LightShellDirectory, "hikari.rsd", vertexScale: 25);
            lightShellVertices ??= new Vector3[lightShellFlash.Mesh.Vertices.Count];
            for (int i = 0; i < lightShellVertices.Length; i++)
            {
                Vector3 local = lightShellFlash.Mesh.Vertices[i];
                lightShellVertices[i] = anchor + new Vector3(local.X, -local.Z, -local.Y) * scale;
            }
            // The camera-space Y reflection reverses this single-sided disc's winding.
            DrawModel(renderer, lightShellFlash.Mesh, lightShellFlash.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(cull: false), colorBlend: new(0, 0, 0, draw.Weight), cameraPositions: lightShellVertices, effectBlendMode: 1);
            return;
        }
        lightShellSprites ??= new Ff7BattleBillboardRenderer?[18];
        Ff7BattleBillboardRenderer strip = lightShellSprites[draw.Resource] ??= LoadLightShellSprite(draw.Resource);
        strip.Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, scale, opacity: 128f / 255);
    }

    private Ff7BattleBillboardRenderer LoadLightShellSprite(int resource)
    {
        (string sprite, int page) = resource switch
        {
            1 => ("maru1.s", 0),
            2 => ("hosi1.s", 3),
            3 => ("wa1.s", 1),
            4 => ("bokasi.s", 1),
            >= 5 and <= 13 => ($"maru{resource - 3}.s", 0),
            >= 15 and <= 17 => ($"hikari{resource - 14}.s", 2),
            _ => throw new InvalidDataException("Unknown FFVII Light Shell sprite.")
        };
        return LoadBillboard(LightShellDirectory + sprite, [LightShellDirectory + $"koudan0{page}.tex"], resource >= 15 ? 6 : 1, _ => 0, TriangleBlend.AlphaAdd);
    }
}
