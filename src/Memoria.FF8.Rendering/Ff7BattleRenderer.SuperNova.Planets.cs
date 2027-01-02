using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private sealed class SuperNovaFragments(Ff7BattleSuperNovaFace[] faces, PixelImage texture)
    {
        public readonly Ff7BattleSuperNovaFace[] Faces = faces;
        public readonly PixelImage Texture = texture;
        public readonly byte[] Delays = new byte[faces.Length];
        public Ff7BattleSuperNovaRanking? Ranking;

        public void Sort(int resource, Ff7BattleSuperNovaRanking ranking)
        {
            if (Ranking == ranking)
            {
                return;
            }
            Vector3 origin = resource == 28 ? new(-32000, 0, 0) : new(0, 0, 32000);
            ReadOnlySpan<Ff7BattleSuperNovaRankPoint> samples = [ranking.First, ranking.Second, ranking.Third, ranking.Fourth, ranking.Fifth];
            Delays.AsSpan().Fill(byte.MaxValue);
            int rank = 0;
            foreach (Ff7BattleSuperNovaRankPoint sample in samples)
            {
                int[] order = Ff7BattleSuperNovaStage.Order(Faces, origin, new(sample.X, sample.Y, sample.Z));
                int end = rank + 64;
                foreach (int index in order)
                {
                    if (Delays[index] == byte.MaxValue)
                    {
                        Delays[index] = (byte)(rank / 20);
                        rank++;
                        if (rank == end)
                        {
                            break;
                        }
                    }
                }
            }
            Ranking = ranking;
        }
    }

    private SuperNovaFragments?[]? superNovaPlanetFragments;
    private ImmutableArray<Ff7BattleJupiterVertex> superNovaJupiter;
    private Vector3[]? superNovaJupiterPositions;

    private void DrawSuperNovaPlanet(ITriangleRenderer renderer, Ff7BattlePrimarySuperNovaPlanetDraw draw, CameraView view)
    {
        int resource = draw.Resource;
        Vector3 position = draw.Position.Position;
        if (resource is 46 or >= 50 and <= 53)
        {
            Vector3 anchor = position with { Y = -position.Y };
            SuperNovaSprite(resource).Draw(renderer, draw.Frame, anchor, view.Width, view.Height, view.Focal, draw.Scale / 4096f, brightness: draw.Weight / 255f);
            return;
        }

        Ff7BattleEffectModel model = SuperNovaModel(resource);
        Matrix4x4 transform = draw.Basis?.Matrix ?? Matrix4x4.CreateScale(draw.Scale / 4096f);
        if (resource is 8 or 11)
        {
            Vector3 anchor = resource == 8 ? SpriteAnchor(draw.Position.X, draw.Position.Y, draw.Position.Z, -500, view) : view.Transform(position);
            DrawCameraEffectModel(renderer, view, model, transform, anchor, draw.Weight, 1, cull: false);
            return;
        }

        transform.Translation = position;
        if (resource == 9)
        {
            DrawSuperNovaJupiter(renderer, view, model, transform, draw.Frame);
            return;
        }
        if (resource is 1 or 28 or 29 && draw.Frame > 0)
        {
            DrawSuperNovaPlanetFragments(renderer, view, model, transform, draw);
            return;
        }

        int? mode = resource is 4 or 47 or 48 ? 1 : null;
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: mode);
    }

    private void DrawSuperNovaJupiter(ITriangleRenderer renderer, CameraView view, Ff7BattleEffectModel model, Matrix4x4 transform, int phase)
    {
        if (superNovaJupiter.IsDefault)
        {
            superNovaJupiter = Ff7PcExecutableData.LoadBattleSuperNovaJupiter(EffectInstallation(), model.Mesh);
        }
        superNovaJupiterPositions ??= new Vector3[superNovaJupiter.Length];
        Matrix4x4 world = transform * SuperNovaViewMatrix(view);
        for (int i = 0; i < superNovaJupiter.Length; i++)
        {
            Vector3 vertex = superNovaJupiter[i].Interpolate(phase);
            superNovaJupiterPositions[i] = Vector3.Transform(vertex, world);
        }
        DrawModel(renderer, model.Mesh, model.Textures, Matrix4x4.Identity, view, BeginEffectMaterial(), cameraPositions: superNovaJupiterPositions);
    }

    private void DrawSuperNovaPlanetFragments(ITriangleRenderer renderer, CameraView view, Ff7BattleEffectModel model, Matrix4x4 transform, Ff7BattlePrimarySuperNovaPlanetDraw draw)
    {
        int resource = draw.Resource;
        int index = resource == 1 ? 0 : resource - 27;
        superNovaPlanetFragments ??= new SuperNovaFragments?[3];
        SuperNovaFragments fragments = superNovaPlanetFragments[index] ??= new(Ff7PcExecutableData.LoadBattleSuperNovaPlanet(EffectInstallation(), resource), Ff7TextureDecoder.Decode(model.Textures[0]));
        if (resource != 1)
        {
            fragments.Sort(resource, draw.Ranking ?? throw new InvalidDataException("FFVII Super Nova planet has no face order."));
        }

        TriangleMaterial material = new(fragments.Texture, TriangleBlend.Replace, TriangleDepthComparison.GreaterEqual, true, Sampler: TriangleSampler.PointClamp);
        Matrix4x4 world = transform * SuperNovaViewMatrix(view);
        for (int i = 0; i < fragments.Faces.Length; i++)
        {
            ref readonly Ff7BattleSuperNovaFace face = ref fragments.Faces[i];
            int elapsed = Math.Max(0, draw.Frame - fragments.Delays[i]);
            int age = elapsed == 0 ? 0 : elapsed + 1;
            Vector3 displacement = new(Displacement((int)face.A.X, elapsed), Displacement((int)face.A.Y, elapsed), Displacement((int)face.A.Z, elapsed));
            DrawSuperNovaFragment(renderer, view, face, material, world, displacement, age, 128, pageSize: model.Textures[0].Width);
        }

        static int Displacement(int coordinate, int elapsed)
        {
            int speed = coordinate / 2;
            int distance = 0;
            for (int tick = 0; tick < elapsed; tick++)
            {
                distance += speed;
                speed -= speed / 10;
            }
            return distance;
        }
    }
}
