using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string MeteorainDirectory = "ff7/data/battle/limit2/meteo_r/";
    private Ff7BattleBillboardRenderer? meteorainDust;
    private Ff7BattleBillboardRenderer? meteorainBlast;
    private Ff7BattleEffectModel?[]? meteorainModels;
    private EffectGridSurface? meteorainAir;

    private void DrawMeteorain(ITriangleRenderer renderer, Ff7BattlePrimaryMeteorainDraw draw, CameraView view)
    {
        if (draw.Scale == 0 || draw.Weight == 0)
        {
            return;
        }
        Vector3 position = new(draw.Point.X, draw.Point.Y, draw.Point.Z);
        float scale = draw.Scale / 4096f;
        switch (draw.Resource)
        {
            case 0:
                meteorainBlast ??= LoadBillboard(MeteorainDirectory + "bomb_a.s", [MeteorainDirectory + "bomb_a.tex"], 8, _ => 0, TriangleBlend.Add);
                var flares = draw.Flares ?? throw new InvalidDataException("Meteorain explosion has no particle data.");
                for (int i = 0; i < flares.Length; i++)
                {
                    int frame = draw.Frame - i / 2;
                    if ((uint)frame < 8)
                    {
                        Ff7BattleMeteorainFlare flare = flares[i];
                        Vector3 anchor = view.Transform(new(flare.Point.X, flare.Point.Y, flare.Point.Z));
                        meteorainBlast.Draw(renderer, frame, OffsetTowardCamera(anchor, flare.Scale >> 3), view.Width, view.Height, view.Focal, flare.Scale / 4096f, brightness: 104f / 128);
                    }
                }
                return;
            case 7:
                DrawMeteorainAir(renderer, draw, position, view);
                return;
            case 8:
                meteorainDust ??= LoadDustBillboard(-16);
                meteorainDust.Draw(renderer, draw.Frame, OffsetTowardCamera(view.Transform(position), draw.Scale >> 3), view.Width, view.Height, view.Focal, scale);
                return;
        }

        meteorainModels ??= new Ff7BattleEffectModel?[7];
        Ff7BattleEffectModel model = meteorainModels[draw.Resource] ??= LoadMeteorainModel(draw.Resource);
        Matrix4x4 transform = BattleRigidPose.Rotation(draw.Rotation) * (draw.Basis?.Matrix ?? Matrix4x4.CreateScale(scale));
        if (draw.Resource == 4)
        {
            transform = Matrix4x4.CreateScale(scale) * CameraFacingBasis(view);
        }
        transform.Translation = position;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Resource == 5 ? 4 : 1);
        if (draw.Resource == 5 && shadow is not null)
        {
            float radius = new Vector3(transform.M11, transform.M12, transform.M13).Length() * 1.6f;
            DrawGroundShadow(renderer, shadow, Matrix4x4.CreateScale(radius) * Matrix4x4.CreateTranslation(position.X, 0, position.Z), 255, view);
        }
    }

    private Ff7BattleEffectModel LoadMeteorainModel(int resource)
    {
        string descriptor = resource switch
        {
            1 => "exp_1.rsd",
            2 => "exp_2.rsd",
            3 => "exp_3.rsd",
            4 => "flash_1.rsd",
            5 => "meteo_1.rsd",
            6 => "meteo_2.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Meteorain mesh.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), MeteorainDirectory, descriptor, vertexScale: 100);
    }

    private void DrawMeteorainAir(ITriangleRenderer renderer, Ff7BattlePrimaryMeteorainDraw draw, Vector3 position, CameraView view)
    {
        if (meteorainAir is null)
        {
            Ff7BattleEffectGrid mesh = Ff7PcExecutableData.LoadMeteorainGrid(EffectInstallation());
            PcTexture page = ReadMagicTexture(MagicArchive(), MeteorainDirectory + "air_1.tex");
            meteorainAir = new(mesh, Ff7TextureDecoder.Decode(page));
        }
        float radius = draw.Scale / 4096f;
        Matrix4x4 transform = Matrix4x4.CreateScale(radius, draw.Height / 4096f, radius) * BattleRigidPose.Rotation(draw.Rotation);
        Span<Vector3> points = stackalloc Vector3[meteorainAir.Mesh.Vertices.Length];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = view.Transform(position + Vector3.Transform(meteorainAir.Mesh.Vertices[i], transform));
        }
        DrawEffectGrid(renderer, view, meteorainAir, points, TriangleBlend.Add, new Vector4(draw.Weight / 255f), new(1f / 256, 1f / 128), new(0, 128));
    }
}
