using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed partial class CrossoverAppearance
{
    private FieldSelection? fieldSelection;
    private PcFieldModels? savedFieldModels;

    private Func<CrossoverPose, CrossoverActorMesh> Ff7FieldCharacter(int character)
    {
        Ff7Installation installed = ff7Save!.FieldResourceContext is { } context ? Ff7!.ForContext(context) : Ff7!;
        PcFieldModelDescriptor descriptor = SavedFieldActor(installed, character) ?? Ff7FieldAnatomy.Locomotion.Select(pair =>
            new PcFieldModelDescriptor(pair.Key, 0, pair.Key, "1", [], 0, [pair.Value.Walk[0], pair.Value.Run[0]]))
            .Single(candidate => CrossoverCharacterCatalog.IdentifyStoryCharacter(candidate) == character);
        using LgpArchive archive = installed.OpenArchive(Ff7ResourceRole.CharacterArchive);
        Ff7FieldModelResources model = Ff7FieldModelResources.Load(archive, descriptor);
        Ff7ModelTextureCache textures = new();
        PcFieldAnimation idle = model.ReadAppearanceReference(descriptor);
        PcFieldAnimation walk = model.Animations[descriptor.Animations[^2]];
        PcFieldAnimation run = model.Animations[descriptor.Animations[^1]];
        Ff7FieldPose reference = Ff7FieldPoseSampler.Sample(model, idle, default);
        CrossoverActorMesh neutral = Capture(reference, null);
        Ff9FieldRetargeter? retargeter = null;
        return pose =>
        {
            if (pose.Field is { } field)
            {
                retargeter ??= Ff9FieldRetargeter.Seventh(model, reference, neutral.Height);
                return Capture(reference with { Bones = retargeter.Pose(field) }, neutral.Height);
            }
            return pose.Motion switch
            {
                CrossoverMotion.Walking => Sample(walk, pose.Frame),
                CrossoverMotion.Running => Sample(run, pose.Frame),
                _ => idle.Frames.Count == 1 || descriptor.Animations.Count == 2 ? neutral : Sample(idle, pose.Frame)
            };
        };

        CrossoverActorMesh Sample(PcFieldAnimation animation, long frame)
        {
            int index = (int)(frame % animation.Frames.Count);
            Ff7FieldPose pose = Ff7FieldPoseSampler.Sample(model, animation, new(index * 16));
            return Capture(pose, neutral.Height);
        }

        CrossoverActorMesh Capture(Ff7FieldPose pose, float? height)
        {
            Ff7BattleActorGeometry geometry = Ff7BattleRenderer.CaptureFieldGeometry(model, pose, textures);
            return CrossoverActorMesh.FromGeometry(geometry, Matrix4x4.Identity, height);
        }
    }

    private PcFieldModelDescriptor? SavedFieldActor(Ff7Installation installed, int character)
    {
        Ff7Actor? actor = ff7Save!.World is null ? ff7Save.Process.Actors.FirstOrDefault(actor => actor.EntityBound && actor.Visible && actor.PartyCharacter == character) : null;
        if (actor is null)
        {
            return null;
        }
        if (savedFieldModels is null)
        {
            using LgpArchive archive = installed.OpenArchive(Ff7ResourceRole.FieldArchive);
            PcFieldFile field = PcFieldFile.Read(archive, archive.Find(ff7Save.FieldName).Single());
            savedFieldModels = PcFieldModels.Read(field.GetSection(PcFieldSectionKind.Models).Span);
        }
        PcFieldModelDescriptor descriptor = savedFieldModels.Models[actor.Model];
        string hrc = Path.ChangeExtension(Path.GetFileName(descriptor.Hrc), ".hrc");
        if (!Ff7FieldAnatomy.Locomotion.TryGetValue(hrc, out var clips) || (uint)actor.DefaultAnimation >= descriptor.Animations.Count)
        {
            return null;
        }
        return descriptor with { Animations = [descriptor.Animations[actor.DefaultAnimation], clips.Walk[0], clips.Run[0]] };
    }

    internal IFf7ActorAppearance ForFf7Field(IFf7ActorAppearance? other)
    {
        if (fieldSelection is null || !ReferenceEquals(fieldSelection.Other, other))
        {
            fieldSelection = new FieldSelection(this, other);
        }
        return fieldSelection;
    }

    internal sealed class FieldSelection(ICrossoverAppearance provider, IFf7ActorAppearance? other) : IFf7ActorAppearance, IFf7SnowboardAppearance
    {
        private sealed record Metrics(float Minimum, float Height, Matrix4x4 InverseRoot);
        private readonly ConditionalWeakTable<Ff7FieldModelResources, Metrics> dimensions = new();
        internal IFf7ActorAppearance? Other { get; } = other;
        public bool SupportsPartVisibility => true;
        public bool SupportsVertexColorBindings => true;

        public Ff7SnowboardRig? BindSnowboardRider(int story)
        {
            if (provider is CrossoverAppearance source && source.mappings.TryGetValue(story, out var mapping))
            {
                return Ff7SnowboardRig.Ninth(source.CreateNinthActor(mapping.AppearanceCharacter, battle: false, trance: false));
            }
            return (Other as IFf7SnowboardAppearance)?.BindSnowboardRider(story);
        }

        public bool TryCreate(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, out IReadOnlyList<Ff7AppearanceTriangle> triangles)
        {
            triangles = [];
            if (!TryPose(actor, descriptor, original, Vector3.One, out CrossoverActorPart[] parts, out Vector3[] posed))
            {
                return Other is not null && Other.TryCreate(actor, descriptor, original, out triangles);
            }
            if (actor.ModelEffects is { } effects && !Enumerable.Range(0, original.Geometry.Count).Any(effects.PartVisible))
            {
                return true;
            }
            List<Ff7AppearanceTriangle> result = [];
            int offset = 0;
            foreach (CrossoverActorPart part in parts)
            {
                Ff7WorldVertex Vertex(int i)
                {
                    int index = part.Indices[i];
                    return new(posed[offset + index], part.Uvs[index], part.Color(index)) { AppearanceVertexIndex = offset + index };
                }
                for (int i = 0; i < part.Indices.Length; i += 3)
                {
                    result.Add(new(Vertex(i), Vertex(i + 1), Vertex(i + 2), part.Material));
                }
                offset += part.Positions.Length;
            }
            triangles = result;
            return true;
        }

        public bool TrySampleVertices(Ff7ActorVisual pose, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, out IReadOnlyList<Vector3> worldVertices)
        {
            return TrySampleVertices(pose, descriptor, original, Vector3.One, out worldVertices);
        }

        public bool TrySampleVertices(Ff7ActorVisual pose, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, Vector3 modelLocalScale, out IReadOnlyList<Vector3> worldVertices)
        {
            bool mapped = TryPose(pose, descriptor, original, modelLocalScale, out _, out Vector3[] positions);
            worldVertices = positions;
            return mapped || Other is not null && Other.TrySampleVertices(pose, descriptor, original, modelLocalScale, out worldVertices);
        }

        private bool TryPose(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, Vector3 localScale, out CrossoverActorPart[] parts, out Vector3[] vertices)
        {
            int character = actor.PartyCharacter is >= 0 and <= 8 ? actor.PartyCharacter : CrossoverCharacterCatalog.IdentifyStoryCharacter(descriptor);
            if (!provider.HasCharacter(character))
            {
                parts = [];
                vertices = [];
                return false;
            }
            CrossoverMotion motion = actor.FieldGait switch
            {
                Ff7FieldGait.Run => CrossoverMotion.Running,
                Ff7FieldGait.Walk => CrossoverMotion.Walking,
                _ when actor.PoseDomain == Ff7ActorPoseDomain.World && actor.AnimationIndex == 1 => CrossoverMotion.Running,
                _ => CrossoverMotion.Standing
            };
            CrossoverActorMesh mesh = provider.Sample(character, motion, actor.AnimationFrame16 / 16);
            float scale = Ff7FieldRenderer.ModelBasis(descriptor).M11;
            Metrics size = dimensions.GetValue(original, source =>
            {
                PcFieldAnimation reference = source.ReadAppearanceReference(descriptor);
                var pose = Ff7FieldRenderer.Pose(source, reference, 0, scale);
                Vector3[] positions = source.Geometry.SelectMany(part => part.Polygon.Vertices.Select(point => Vector3.Transform(point, pose[part.BoneIndex]))).ToArray();
                if (!Matrix4x4.Invert(Ff7FieldPoseFrames.Resolve(reference, default).Root(reference), out Matrix4x4 inverseRoot))
                {
                    throw new InvalidDataException("A mounted actor needs an invertible reference pose.");
                }
                return new(-positions.Max(point => point.Y), CrossoverActorMesh.Measure(positions), inverseRoot);
            });
            Matrix4x4 local = mesh.Fit(size.Height) * Matrix4x4.CreateTranslation(0, -size.Minimum, 0);
            if (actor.PoseDomain is Ff7ActorPoseDomain.Scene or Ff7ActorPoseDomain.World && motion == CrossoverMotion.Standing)
            {
                // Riders follow the root of their own clip, relative to the calibrated neutral model.
                string clipName = Path.ChangeExtension(Path.GetFileName(descriptor.Animations[actor.AnimationIndex]), ".a");
                PcFieldAnimation clip = original.Animations[clipName];
                local *= size.InverseRoot * Ff7FieldPoseFrames.Resolve(clip, actor.PosePhase).Root(clip);
            }
            Matrix4x4 toField = local * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateRotationZ(actor.Direction * MathF.Tau / 256);
            toField.Translation += new Vector3(actor.X4096 / 4096f, actor.Y4096 / 4096f, actor.Z4096 / 4096f);
            parts = mesh.Parts;
            vertices = parts.SelectMany(part => part.Positions.Select(point => Vector3.Transform(point * localScale, toField))).ToArray();
            return true;
        }
    }
}
