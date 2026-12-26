using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string FinishingTouchDirectory = "ff7/data/battle/limit2/garyoten/";
    private Ff7BattleEffectModel?[]? finishingTouchModels;
    private Ff7BattleBillboardRenderer? finishingTouchDust;
    private PixelImage? finishingTouchWind;

    private Ff7BattleEffectModel FinishingTouchModel(int resource)
    {
        finishingTouchModels ??= new Ff7BattleEffectModel?[5];
        return finishingTouchModels[resource - 2] ??= Ff7BattleEffectModel.Read(MagicArchive(), FinishingTouchDirectory, resource switch
        {
            2 => "flash_1.rsd",
            3 => "kira_1.rsd",
            4 => "rock_1.rsd",
            5 => "rock_2.rsd",
            6 => "rock_3.rsd",
            _ => throw new InvalidDataException("Unknown Finishing Touch model.")
        }, resource <= 3 ? 100 : 50);
    }

    private void DrawFinishingTouch(ITriangleRenderer renderer, Ff7BattlePrimaryFinishingTouchModelDraw draw, CameraView view)
    {
        Ff7BattleEffectModel model = FinishingTouchModel(draw.Resource);
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f) * BattleRigidPose.Rotation(new(0, 0, draw.Roll)) * CameraFacingBasis(view);
        transform.Translation = new(draw.Position.X, draw.Position.Y, draw.Position.Z);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: 1);
    }

    private void DrawFinishingTouch(ITriangleRenderer renderer, Ff7BattlePrimaryFinishingTouchRocksDraw draw, CameraView view)
    {
        foreach (Ff7BattleVortexRock rock in draw.Rocks)
        {
            Ff7BattleEffectModel model = FinishingTouchModel(4 + rock.Scale % 3);
            BattleRotationWords rotation = new((short)(rock.Age * rock.Pitch), 0, (short)(rock.Age * rock.Roll));
            Matrix4x4 transform = Matrix4x4.CreateScale(rock.Scale / 4096f) * BattleRigidPose.Rotation(rotation);
            transform.Translation = new(rock.Position.X, rock.Position.Y, rock.Position.Z);
            DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), effectBlendMode: rock.Age < 14 ? 4 : 0);
        }
    }

    private void DrawFinishingTouch(ITriangleRenderer renderer, Ff7BattlePrimaryFinishingTouchDustDraw draw, CameraView view)
    {
        finishingTouchDust ??= LoadBillboard(FinishingTouchDirectory + "smoke_1.s", [FinishingTouchDirectory + "smoke_2.tex"], 16, _ => 0, TriangleBlend.AlphaAdd);
        foreach (Ff7BattleVortexDust p in draw.Particles)
        {
            finishingTouchDust.Draw(renderer, p.Frame, SpriteAnchor(p.X, 0, p.Z, p.Scale >> 3, view), view.Width, view.Height, view.Focal, p.Scale / 4096f);
        }
    }

    private void DrawFinishingTouch(ITriangleRenderer renderer, Ff7BattlePrimaryFinishingTouchWindDraw draw, CameraView view)
    {
        if (draw.Light <= 0)
        {
            return;
        }
        finishingTouchWind ??= Ff7TextureDecoder.Decode(ReadMagicTexture(MagicArchive(), FinishingTouchDirectory + "typhoon2.tex"), paletteOverride: 0);
        TriangleMaterial material = new(finishingTouchWind, TriangleBlend.Add, TriangleDepthComparison.GreaterEqual, false, Sampler: TriangleSampler.PointClamp);
        Vector4 tint = new(new Vector3(draw.Light / 128f), 1);
        Span<CameraSpaceVertex> bands = stackalloc CameraSpaceVertex[32];
        for (int i = 0; i < draw.Rings.Length; i++)
        {
            Ff7BattleVortexRing ring = draw.Rings[i];
            int current = (i & 1) * 16;
            int last = current ^ 16;
            float v = (254.5f - i * 254 / 16) / 256;
            for (int j = 0; j < 16; j++)
            {
                double angle = (j * 256 + draw.Age * 128 - i * 64) * (Math.PI / 2048);
                var (sin, cos) = Math.SinCos(angle);
                int x = draw.Center.X + ring.Center.X + (ring.Radius * (int)(sin * 4096) >> 12);
                int z = draw.Center.Z + ring.Center.Z + (ring.Radius * (int)(cos * 4096) >> 12);
                Vector3 position = view.Transform(new(x, draw.Center.Y + ring.Center.Y, z));
                bands[current + j] = new(position, new(0, v), tint);
            }
            if (i == 0)
            {
                continue;
            }
            for (int j = 0; j < 16; j++)
            {
                int tile = j & 7;
                float u = (tile < 4 ? tile * 16 + 0.5f : (8 - tile) * 16 - 0.5f) / 64;
                float nextU = u + (tile < 4 ? 15 : -15) / 64f;
                int next = (j + 1) & 15;
                CameraSpaceVertex a = Corner(bands[last + j], u);
                CameraSpaceVertex b = Corner(bands[last + next], nextU);
                CameraSpaceVertex c = Corner(bands[current + j], u);
                CameraSpaceVertex d = Corner(bands[current + next], nextU);
                CameraSpaceTriangleSubmission.Draw(renderer, a, b, c, view.Width, view.Height, view.Focal, material);
                CameraSpaceTriangleSubmission.Draw(renderer, b, d, c, view.Width, view.Height, view.Focal, material);
            }
        }

        static CameraSpaceVertex Corner(CameraSpaceVertex vertex, float u) => vertex with { Uv = new(u, vertex.Uv.Y) };
    }
}
