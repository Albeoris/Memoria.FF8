using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string StigmaDirectory = "ff7/data/battle/special/lasboss1/";
    private Ff7BattleEffectModel?[]? stigmaModels;
    private Ff7BattleBillboardRenderer?[]? stigmaSprites;
    private Vector3[]? stigmaLightVertices;

    private void DrawStigmaModel(ITriangleRenderer renderer, Ff7BattlePrimaryStigmaModelDraw draw, CameraView view)
    {
        (string descriptor, int multiplier) = draw.Part switch
        {
            Ff7BattleStigmaPart.Beam => ("lezer_1.rsd", 50),
            Ff7BattleStigmaPart.Pulse => ("lezer_2.rsd", 25),
            Ff7BattleStigmaPart.Light => ("light_1.rsd", 25),
            Ff7BattleStigmaPart.Rays => ("senkou.rsd", 50),
            _ => throw new InvalidDataException("FFVII Stigma has an unknown model.")
        };
        stigmaModels ??= new Ff7BattleEffectModel?[4];
        Ff7BattleEffectModel model = stigmaModels[(int)draw.Part] ??= Ff7BattleEffectModel.Read(MagicArchive(), StigmaDirectory, descriptor, vertexScale: multiplier);
        if (draw.Part == Ff7BattleStigmaPart.Light)
        {
            Vector3 anchor = SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, -400, view);
            DrawBillboardLight(renderer, view, model, ref stigmaLightVertices, anchor, draw.Scale / 4096f, 255);
            return;
        }
        Matrix4x4 transform = draw.Basis!.Matrix;
        transform.Translation = draw.Position.Position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: draw.Part == Ff7BattleStigmaPart.Rays ? 1 : null);
    }

    private void DrawStigmaSprite(ITriangleRenderer renderer, Ff7BattlePrimaryStigmaSpriteDraw draw, CameraView view)
    {
        if (draw.Part == Ff7BattleStigmaPart.Flash)
        {
            byte red = (byte)((60 - draw.Frame) * 4);
            byte other = (byte)(Math.Max(0, 60 - draw.Frame * 3) * 4);
            DrawScreenPulse(renderer, red, other, other, view);
            return;
        }
        (string sprite, string texture, int frames, bool pageOrigin) = draw.Part switch
        {
            Ff7BattleStigmaPart.Spark => (StigmaDirectory + "hikari1.s", "smoke3.tex", 1, true),
            Ff7BattleStigmaPart.Arc => ("plazma_1.s", "plazma_1.tex", 4, false),
            Ff7BattleStigmaPart.Plasma => ("plazma_2.s", "plazma_2.tex", 8, true),
            Ff7BattleStigmaPart.Vortex => (StigmaDirectory + "smoke2.s", "smoke3.tex", 7, true),
            Ff7BattleStigmaPart.Smoke => (StigmaDirectory + "smoke1.s", "smoke1.tex", 2, false),
            Ff7BattleStigmaPart.SmokeTail => ("smoke1b.s", "smoke2.tex", 4, false),
            _ => throw new InvalidDataException("FFVII Stigma has an unknown sprite.")
        };
        stigmaSprites ??= new Ff7BattleBillboardRenderer?[6];
        // The first smoke strip addresses the second strip's palette. The loaded page contains the same used colors.
        Ff7BattleBillboardRenderer resource = stigmaSprites[draw.Part - Ff7BattleStigmaPart.Spark] ??= LoadBillboard(sprite, [texture], frames, _ => 0, TriangleBlend.AlphaAdd, nativePageOrigin: pageOrigin, paletteOverride: draw.Part == Ff7BattleStigmaPart.Smoke ? 0 : null);
        DrawBlastSprite(renderer, view, resource, draw.Position, draw.Frame, draw.Scale, 255, draw.Angle, 128f / 255);
    }
}
