using System.Numerics;
using Albeoris.Games.FF8.Jsm.Core;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7SeiferCoatTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR")]
    public void BarretFieldAppearanceMovesOnlySeifersLowerCoatAndResetsAfterPlacement(string editionVariable)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable(editionVariable);
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), $"Configure MEMORIA_FF7_GAME_DIR and {editionVariable} to test the installed field models.");

        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "md1stin").Models.Models[1];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        Ff7ModelAppearance appearance = Ff7ModelAppearance.CreateFieldCharacter(assets, (int)CharacterId.Seifer, descriptor, original);
        ModelCatalogEntry entry = assets.GetFieldModelSource("test3", 2);
        Ff8FieldAnatomy anatomy = Ff8FieldAnatomy.Profiles.Single(profile => profile.Character == CharacterId.Seifer);
        FieldModel target = CrossWorldSpringPackages.Apply(anatomy, entry, assets.LoadFieldModelSource(entry));
        Assert.Equal(new[] { 11, 23, 25 }, target.SpringBones.Select(joint => joint.Bone).Order());
        Assert.All(target.SpringBones, joint =>
        {
            Assert.Equal(new[] { 21, 22, 29, 30 }, joint.Colliders.Select(collider => collider.Bone).Order());
            Assert.All(joint.Colliders, collider => Assert.NotNull(collider.Tail));
        });
        int run = descriptor.Animations.ToList().FindIndex(name => Path.GetFileNameWithoutExtension(name).Equals("adcd", StringComparison.OrdinalIgnoreCase));
        Assert.True(run > 0);
        int runFrames = original.Animations["adcd.a"].Frames.Count;
        HashSet<int> lowerCoat = [11, 23, 25, 31, 32, 33, 34];
        bool sawSecondaryMotion = false;
        for (int tick = 0; tick < 40; tick++)
        {
            Ff7ActorSpringSample sample = new(tick, 0, 0, 1);
            Ff7ActorVisual actor = new(2, 1, tick * 3 * 4096, 0, 0, (byte)(tick * 3), run, tick % runFrames * 16)
            {
                PartyCharacter = 1,
                PhysicalSlot = 1,
                AnimationLoop = tick < 20,
                FieldLoopClock = new(16, ResetBeforeAdvance: true),
                SpringSample = sample
            };
            appearance.AdvanceFieldSprings(actor, descriptor, original, 1f / Ff7FieldTiming.CallbacksPerSecond);
            IReadOnlyList<Vector3> advanced = Read(actor);
            IReadOnlyList<Vector3> withoutHistory = Read(actor with { SpringSample = null });
            Assert.Equal(target.Vertices.Count, advanced.Count);
            for (int index = 0; index < advanced.Count; index++)
            {
                float distance = Vector3.Distance(advanced[index], withoutHistory[index]);
                if (lowerCoat.Contains(target.Vertices[index].Bone))
                {
                    sawSecondaryMotion |= distance > 0.05f;
                }
                else
                {
                    Assert.InRange(distance, 0f, 0.001f);
                }
            }

            Assert.Equal(advanced, Read(actor));
            Assert.Equal(withoutHistory, Read(actor with { PhysicalSlot = 2 }));
            Assert.Equal(withoutHistory, Read(actor with { SpringSample = sample with { PlacementEpoch = 1 } }));
        }
        Assert.True(sawSecondaryMotion);

        IReadOnlyList<Vector3> Read(Ff7ActorVisual actor)
        {
            Assert.True(appearance.TrySampleVertices(actor, descriptor, original, out var vertices));
            return vertices;
        }
    }
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR")]
    public void StationGestureKeepsTheRenderedCoatOutsideBarretsRetargetedLegs(string editionVariable)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable(editionVariable);
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), $"Configure MEMORIA_FF7_GAME_DIR and {editionVariable} to test the installed field models.");

        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "md1stin").Models.Models[1];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        Ff7ModelAppearance appearance = Ff7ModelAppearance.CreateFieldCharacter(assets, (int)CharacterId.Seifer, descriptor, original);
        Ff7ModelAppearance withoutSprings = Ff7ModelAppearance.CreateFieldCharacter(assets, (int)CharacterId.Seifer, descriptor, original, worldModel: true);
        FieldModel target = assets.LoadFieldModelSource(assets.GetFieldModelSource("test3", 2));
        int gesture = descriptor.Animations.ToList().FindIndex(name => Path.GetFileNameWithoutExtension(name).Equals("bwaa", StringComparison.OrdinalIgnoreCase));
        Assert.True(gesture > 0);
        HashSet<int> coatBones = [11, 23, 25, 31, 32, 33, 34];
        HashSet<int> legBones = [21, 22, 29, 30, 37, 38];
        (int A, int B, int C)[] triangles = target.Faces.SelectMany(face => face.Quad
            ? new[] { (face.Vertices[0], face.Vertices[1], face.Vertices[2]), (face.Vertices[1], face.Vertices[3], face.Vertices[2]) }
            : [(face.Vertices[0], face.Vertices[1], face.Vertices[2])]).ToArray();
        var coat = triangles.Where(triangle => HasBone(triangle.A, coatBones) || HasBone(triangle.B, coatBones) || HasBone(triangle.C, coatBones)).ToArray();
        var legs = triangles.Where(triangle => HasBone(triangle.A, legBones) && HasBone(triangle.B, legBones) && HasBone(triangle.C, legBones)).ToArray();

        const int rangeBoundary = 39;
        int terminal = original.Animations["bwaa.a"].Frames.Count - 1;
        bool sawOriginalIntersection = false;
        List<float> intersections = [];
        long tick = 0;
        foreach ((int first, int last) in new[] { (0, rangeBoundary), (rangeBoundary, terminal) })
        {
            for (int frame = first; frame <= last; frame++, tick++)
            {
                Ff7ActorSpringSample spring = new(tick, 0, 0, 1);
                Ff7ActorVisual actor = new(2, 1, 0, 0, 0, 185, gesture, frame * 16)
                {
                    PartyCharacter = 1,
                    PhysicalSlot = 1,
                    FirstAnimationFrame = first,
                    LastAnimationFrame = last,
                    SpringSample = spring
                };
                appearance.AdvanceFieldSprings(actor, descriptor, original, 1f / Ff7FieldTiming.CallbacksPerSecond);
                sawOriginalIntersection |= Intersects(Read(withoutSprings, actor));
                if (Intersects(Read(appearance, actor)))
                {
                    intersections.Add(frame);
                }
                if (frame > first)
                {
                    Ff7ActorVisual blended = actor with
                    {
                        AnimationBlend = new(frame - 1, frame, 0.5f),
                        SpringSample = spring with { Fraction = 0.5f }
                    };
                    if (Intersects(Read(appearance, blended)))
                    {
                        intersections.Add(frame - 0.5f);
                    }
                }
            }
        }
        Assert.True(sawOriginalIntersection);
        Assert.Empty(intersections);

        bool HasBone(int vertex, HashSet<int> bones) => bones.Contains(target.Vertices[vertex].Bone);

        IReadOnlyList<Vector3> Read(Ff7ModelAppearance selected, Ff7ActorVisual actor)
        {
            Assert.True(selected.TrySampleVertices(actor, descriptor, original, out var vertices));
            return vertices;
        }

        bool Intersects(IReadOnlyList<Vector3> vertices)
        {
            var body = legs.Select(triangle => Sample(triangle, vertices)).ToArray();
            return coat.Select(triangle => Sample(triangle, vertices)).Any(cloth => body.Any(leg => IntersectsTriangle(cloth, leg)));
        }
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR")]
    public void TrainSeatingKeepsCoatDisplacementBoundedBetweenAnimationFrames(string editionVariable)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable(editionVariable);
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), $"Configure MEMORIA_FF7_GAME_DIR and {editionVariable} to test the installed field models.");

        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "tin_1").Models.Models.Single(model => Path.GetFileNameWithoutExtension(model.Hrc).Equals("acgd", StringComparison.OrdinalIgnoreCase));
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        Ff7ModelAppearance appearance = Ff7ModelAppearance.CreateFieldCharacter(assets, (int)CharacterId.Seifer, descriptor, original);
        Ff7ModelAppearance originalAppearance = Ff7ModelAppearance.CreateFieldCharacter(assets, (int)CharacterId.Seifer, descriptor, original, worldModel: true);
        Vector3[]? priorDisplacements = null;
        bool sawCoatMotion = false;
        long tick = 0;
        foreach (string clip in new[] { "cded.a", "cdee.a" })
        {
            int animation = descriptor.Animations.ToList().FindIndex(name => Path.ChangeExtension(name, ".a").Equals(clip, StringComparison.OrdinalIgnoreCase));
            Assert.True(animation >= 0);
            int frames = original.Animations[clip].Frames.Count;
            for (int frame = 0; frame < frames; frame++)
            {
                Ff7ActorSpringSample spring = new(tick++, 0, 0, 1);
                Ff7ActorVisual actor = new(0, 0, 0, 0, 0, 0, animation, frame * 16)
                {
                    PartyCharacter = 1,
                    LastAnimationFrame = frames - 1,
                    SpringSample = spring
                };
                appearance.AdvanceFieldSprings(actor, descriptor, original, 1f / Ff7FieldTiming.CallbacksPerSecond);
                for (int part = 1; part <= 4; part++)
                {
                    float fraction = part / 4f;
                    Ff7ActorVisual sample = actor with
                    {
                        AnimationFrame16 = frame == 0 ? 0 : (frame - 1) * 16 + part * 4,
                        SpringSample = spring with { Fraction = fraction }
                    };
                    Assert.True(appearance.TrySampleVertices(sample, descriptor, original, out var posed));
                    Assert.True(originalAppearance.TrySampleVertices(sample, descriptor, original, out var unmodified));
                    float height = unmodified.Max(vertex => vertex.Z) - unmodified.Min(vertex => vertex.Z);
                    Vector3[] displacements = posed.Select((vertex, index) => vertex - unmodified[index]).ToArray();
                    float maximum = displacements.Max(displacement => displacement.Length());
                    Assert.True(maximum <= height * 0.75f, $"{clip} {frame}:{part} displaced the coat by {maximum} at height {height}.");
                    if (priorDisplacements is not null && frame > 0)
                    {
                        float change = displacements.Select((displacement, index) => Vector3.Distance(displacement, priorDisplacements[index])).Max();
                        Assert.True(change <= height * 0.25f, $"{clip} {frame}:{part} changed the coat displacement by {change} at height {height}.");
                    }
                    sawCoatMotion |= maximum > 1;
                    priorDisplacements = displacements;
                }
            }
        }
        Assert.True(sawCoatMotion);
    }

    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR")]
    public void EnabledCoatModValidatesTheSharedLibraryBeforeLoadingItsFieldClips(string editionVariable)
    {
        string? game = Environment.GetEnvironmentVariable(editionVariable);
        Assert.SkipUnless(Directory.Exists(game), $"Configure {editionVariable} to test the installed field models.");

        const string component = "Seifer Coat Physics";
        const string profile = "models/field/main_chr/d032.springs.glb";
        string root = Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        string package = Path.Combine(mods, "Memoria", component);
        string destination = Path.Combine(package, profile);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        try
        {
            using (Stream source = typeof(Ff7ModelAppearance).Assembly.GetManifestResourceStream($"Memoria.CrossWorld.{component}.{profile}")!)
            using (FileStream output = File.Create(destination))
            {
                source.CopyTo(output);
            }
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1");
            using GameResourceHost resources = new(game!, applicationBaseDirectory: root, watch: false, modLocations: new ModDirectories(mods, [mods], root, mods));
            using GameAssets assets = new(game!, resources: resources.Resources);
            ModelCatalogEntry entry = assets.GetFieldModelSource("test3", 2);
            FieldModel field = assets.LoadFieldModelSource(entry);
            Assert.Empty(field.SpringBones);
            FieldModel applied = resources.Apply(entry.Id, field);
            Assert.Equal(3, applied.SpringBones.Count);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static Triangle Sample((int A, int B, int C) triangle, IReadOnlyList<Vector3> vertices)
    {
        Vector3 a = vertices[triangle.A];
        Vector3 b = vertices[triangle.B];
        Vector3 c = vertices[triangle.C];
        return new(a, b, c, Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)));
    }

    private static bool IntersectsTriangle(Triangle first, Triangle second)
    {
        if (first.Min.X > second.Max.X || first.Max.X < second.Min.X || first.Min.Y > second.Max.Y || first.Max.Y < second.Min.Y || first.Min.Z > second.Max.Z || first.Max.Z < second.Min.Z)
        {
            return false;
        }
        return Crosses(first.A, first.B, second) || Crosses(first.B, first.C, second) || Crosses(first.C, first.A, second)
            || Crosses(second.A, second.B, first) || Crosses(second.B, second.C, first) || Crosses(second.C, second.A, first);

        static bool Crosses(Vector3 start, Vector3 end, Triangle triangle)
        {
            Vector3 line = end - start;
            Vector3 ab = triangle.B - triangle.A;
            Vector3 ac = triangle.C - triangle.A;
            Vector3 cross = Vector3.Cross(line, ac);
            float determinant = Vector3.Dot(ab, cross);
            if (MathF.Abs(determinant) < 1e-5f)
            {
                return false;
            }
            Vector3 offset = start - triangle.A;
            float u = Vector3.Dot(offset, cross) / determinant;
            Vector3 perpendicular = Vector3.Cross(offset, ab);
            float v = Vector3.Dot(line, perpendicular) / determinant;
            float t = Vector3.Dot(ac, perpendicular) / determinant;
            return u >= 0 && v >= 0 && u + v <= 1 && t > 1e-4f && t < 1 - 1e-4f;
        }
    }

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C, Vector3 Min, Vector3 Max);
}
