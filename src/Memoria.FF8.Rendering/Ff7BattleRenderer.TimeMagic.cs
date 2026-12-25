using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private readonly Ff7BattleEffectModel?[] timeModels = new Ff7BattleEffectModel?[7];
    private TimeMagicMesh? hasteClock;
    private TimeMagicMesh? slowClock;
    private Lazy<Ff7BattleTimeMagicResources>? timeResources;

    public void SetTimeMagicResources(Func<Ff7BattleTimeMagicResources> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        timeResources = new(load);
        hasteClock = null;
        slowClock = null;
    }

    private void DrawTimeMagic(ITriangleRenderer renderer, Ff7BattlePrimaryTimeMagicDraw draw, CameraView view)
    {
        Ff7BattleEffectModel resource = timeModels[(int)draw.Model] ??= LoadTimeMagicModel(draw.Model);
        PcPolygonModel mesh = resource.Mesh;
        if (draw.Model is Ff7BattleTimeMagicModel.HasteClock or Ff7BattleTimeMagicModel.SlowClock)
        {
            Ff7BattleTimeMagicResources shapes = timeResources?.Value ?? throw new InvalidOperationException("FFVII time magic requires the installed clock deformation tables.");
            if (draw.Model == Ff7BattleTimeMagicModel.HasteClock)
            {
                hasteClock ??= new(mesh, shapes.HasteFirst.Count);
                mesh = hasteClock.Haste(shapes, draw.Frame);
            }
            else
            {
                slowClock ??= new(mesh, shapes.SlowFirst.Count);
                mesh = slowClock.Slow(shapes, draw.Frame);
            }
        }
        Matrix4x4 transform = draw.Basis.Matrix * Matrix4x4.CreateTranslation(draw.Position.Position + draw.DepthOffset * view.Forward);
        Ff7ModelMaterialState material = new() { Cull = true };
        if (draw.Additive)
        {
            material.Blend = TriangleBlend.Add;
            material.BlendMode = 1;
            material.DepthWrite = false;
        }
        DrawModel(renderer, mesh, resource.Textures, transform, view, material, colorBlend: new(0, 0, 0, draw.Weight));
    }

    private Ff7BattleEffectModel LoadTimeMagicModel(Ff7BattleTimeMagicModel model)
    {
        (string directory, string descriptor, int scale) = model switch
        {
            Ff7BattleTimeMagicModel.HasteClock => ("heist", "heist_1.rsd", 25),
            Ff7BattleTimeMagicModel.HasteHand => ("heist", "hari.rsd", 25),
            Ff7BattleTimeMagicModel.SlowClock => ("slou", "slou1.rsd", 50),
            Ff7BattleTimeMagicModel.SlowHand => ("slou", "hari.rsd", 50),
            Ff7BattleTimeMagicModel.StopFace => ("stop", "stop_1.rsd", 100),
            Ff7BattleTimeMagicModel.StopRing => ("stop", "stop_2.rsd", 100),
            Ff7BattleTimeMagicModel.StopHand => ("stop", "hari_1.rsd", 100),
            _ => throw new InvalidDataException("Invalid FFVII time magic model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), $"ff7/data/battle/magic/{directory}/", descriptor, vertexScale: scale);
    }

    private sealed class TimeMagicMesh
    {
        private readonly PcPolygonModel source;
        private readonly PcPolygonModel deformed;
        private readonly Vector3[] vertices;
        private readonly int[] indices;
        private int current = -1;

        public TimeMagicMesh(PcPolygonModel source, int count)
        {
            this.source = source;
            vertices = new Vector3[source.Vertices.Count];
            deformed = source with { Vertices = vertices };
            indices = new int[vertices.Length];
            // P groups can duplicate vertices at texture seams. Each copy indexes the original shape.
            ReadOnlySpan<byte> table = source.Raw.Span[^(indices.Length * sizeof(int))..];
            for (int vertex = 0; vertex < indices.Length; vertex++)
            {
                int index = BinaryPrimitives.ReadInt32LittleEndian(table[(vertex * sizeof(int))..]);
                if ((uint)index >= count)
                {
                    throw new InvalidDataException("FFVII time magic references a missing deformation vertex.");
                }
                indices[vertex] = index;
            }
        }

        public PcPolygonModel Haste(Ff7BattleTimeMagicResources shapes, int age)
        {
            // The original divides the fixed-point weight as an integer before converting it to float.
            int pose = age < 7 ? 0 : age < 13 ? 1 : 2;
            if (pose != current)
            {
                IReadOnlyList<Vector3> shape = pose == 0 ? shapes.HasteFirst : pose == 1 ? shapes.HasteSecond : shapes.HasteThird;
                for (int vertex = 0; vertex < vertices.Length; vertex++)
                {
                    vertices[vertex] = shape[indices[vertex]];
                }
                current = pose;
            }
            return deformed;
        }

        public PcPolygonModel Slow(Ff7BattleTimeMagicResources shapes, int age)
        {
            if (age == current)
            {
                return deformed;
            }
            float first = Math.Min(age + 1, 30) / 30f;
            for (int vertex = 0; vertex < vertices.Length; vertex++)
            {
                Vector3 original = source.Vertices[vertex];
                Vector3 target = shapes.SlowFirst[indices[vertex]];
                if (age < 45)
                {
                    vertices[vertex] = original + (target - original) * first;
                    continue;
                }
                // The additive model starts with fresh vertices. Rebuild only its missing updates after a seek.
                Vector3 final = shapes.SlowSecond[indices[vertex]];
                Vector3 previous = current >= 45 && current < age ? vertices[vertex] : original;
                for (int frame = current >= 45 && current < age ? current + 1 : 45; frame <= age; frame++)
                {
                    previous = target + (final - previous) * ((frame - 44) / 15f);
                }
                vertices[vertex] = previous;
            }
            current = age;
            return deformed;
        }
    }
}
