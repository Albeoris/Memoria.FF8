using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverFf9FieldPoseTests
{
    [Fact]
    public void BindCalibrationPreservesLengthsAndCanReverseDirection()
    {
        Vector3 segment = new(0, 7, 0);
        foreach (Vector3 direction in new[] { new Vector3(3, 5, 1), Vector3.UnitY, -Vector3.UnitY })
        {
            Matrix4x4 calibration = Ff9FieldRetargeter.Align(segment, direction);
            Vector3 projected = Vector3.TransformNormal(segment, calibration);
            Assert.InRange(Vector3.Distance(projected, Vector3.Normalize(direction) * 7), 0, 0.00001f);
            Assert.InRange(calibration.GetDeterminant(), 0.99999f, 1.00001f);
        }
    }

    [Theory]
    [InlineData(SessionGame.Ff7)]
    [InlineData(SessionGame.Ff8)]
    public void TheatreGuestAndSwordFollowTheScriptFrameEvenWhenTheFieldClockDoesNotAdvance(SessionGame origin)
    {
        string? seventh = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? eighth = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string? ninth = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(origin == SessionGame.Ff7 ? seventh : eighth) && Directory.Exists(ninth), "Select the installed guest game and FFIX resources.");
        using Ff9Resources resources = new(ninth!);
        CombinedSessionSave saved = new()
        {
            ActiveGame = SessionGame.Ff9,
            Mappings = [new(SessionGame.Ff9, 0, origin, 0, "guest")]
        };
        if (origin == SessionGame.Ff8)
        {
            using GameAssets assets = new(eighth!);
            saved = CrossoverSaveAdapter.WithFf8(saved, GameplaySaveSessionLoaderTests.Document(assets, world: false));
        }
        else
        {
            using Ff7Session original = Ff7Session.NewGame(Ff7Installation.Discover(seventh!));
            saved = saved with { Ff7 = original.Capture() };
        }
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(saved, new LaunchOptions { GameDirectory = eighth!, Ff7GameDirectory = seventh });
        Assert.NotNull(appearance);
        Ff9Session game = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        game.ChangeField(64);
        for (int tick = 0; tick < 80; tick++)
        {
            game.Tick();
        }
        FieldActor actor = game.State.Actors[13];
        Assert.Equal(13, game.State.Actors[5].ParentId);
        Assert.Equal(13, game.State.Actors[5].ParentBone);
        Ff9FieldRenderer renderer = new(resources) { AppearanceProvider = appearance };
        CrossoverActorMesh mesh = appearance.Sample(0, CrossoverMotion.Standing, 0);
        Capture target = new(mesh.Parts.Select(part => part.Texture).ToHashSet());
        int attack = resources.Catalog.Animations.First(pair => pair.Value == "ANH_MAIN_F0_ZDN_GAME_2").Key;
        actor.Animation.Start(attack, resources.ReadAnimation(attack).FrameCount);
        renderer.Draw(target, game);
        Assert.NotEmpty(target.Vertices);
        Vector3 firstGrip = CheckGrip();
        Vector2[] start = target.Vertices.ToArray();
        actor.Animation.Frame = actor.Animation.FrameCount / 2;
        renderer.Draw(target, game);
        Assert.NotEmpty(target.Vertices);
        Assert.False(start.SequenceEqual(target.Vertices));
        Assert.NotEqual(firstGrip, CheckGrip());
        actor.Animation.Frame = 0;
        renderer.Draw(target, game);
        Assert.Equal(start, target.Vertices);
        Assert.Equal(firstGrip, CheckGrip());

        Vector3 CheckGrip()
        {
            FieldActorPose guest = renderer.ResolvePose(game.State, 13);
            FieldActorPose sword = renderer.ResolvePose(game.State, 5);
            FieldActorPose original = new FieldActorPoses().Resolve(resources, game.Field, game.State, 13, game.State.Frame);
            Matrix4x4 source = original.Attachment(13, Vector3.Zero);
            Matrix4x4 grip = guest.Attachment(13, Vector3.Zero);
            Assert.Equal(grip, sword.World);
            Assert.NotEqual(source.Translation, grip.Translation);
            source.Translation = grip.Translation;
            Assert.Equal(source, grip);
            Vector3 direction = grip.Translation - guest.Attachment(12, Vector3.Zero).Translation;
            Vector3 nativeDirection = original.Attachment(13, Vector3.Zero).Translation - original.Attachment(12, Vector3.Zero).Translation;
            Assert.InRange(Vector3.Distance(Vector3.Normalize(direction), Vector3.Normalize(nativeDirection)), 0, 0.0001f);
            if (origin == SessionGame.Ff8)
            {
                var (anatomy, _, model) = Ff7ModelAppearance.LoadFieldCharacter(appearance.Ff8!, 0);
                Vector3[] hand = model.Vertices.Where(vertex => vertex.Bone == anatomy.LeftArm[^1]).Select(vertex => vertex.Position).ToArray();
                Vector3 center = (hand.Aggregate(Vector3.Min) + hand.Aggregate(Vector3.Max)) / 2;
                float radius = center.Length() * CrossoverUnityActor.HostHeight(guest.Model) / mesh.Height;
                Assert.InRange(Math.Abs(radius - direction.Length()), 0, 0.002f);
            }
            return grip.Translation;
        }
    }

    [Theory]
    [InlineData(SessionGame.Ff7)]
    [InlineData(SessionGame.Ff8)]
    public void EveryVisitingFieldRigFollowsTheInstalledPartyAnimations(SessionGame origin)
    {
        LaunchOptions options = CrossoverWorldSwitchMenuTests.InstalledOptions();
        Assert.SkipUnless(Directory.Exists(options.Ff9GameDirectory) && Directory.Exists(origin == SessionGame.Ff7 ? options.Ff7GameDirectory : options.GameDirectory), "Select installed FFIX and visiting resources.");
        using Ff9Resources resources = new(options.Ff9GameDirectory!);
        CombinedSessionSave saved = new() { ActiveGame = SessionGame.Ff9 };
        if (origin == SessionGame.Ff8)
        {
            using GameAssets assets = new(options.GameDirectory);
            saved = CrossoverSaveAdapter.WithFf8(saved, GameplaySaveSessionLoaderTests.Document(assets, world: false));
        }
        else
        {
            using Ff7Session original = Ff7Session.NewGame(Ff7Installation.Discover(options.Ff7GameDirectory!));
            saved = saved with { Ff7 = original.Capture() };
        }

        GeometryCatalog geometry = resources.Catalog.Geometry;
        var files = geometry.Names.Where(pair => geometry.FieldPartySlot(pair.Key, resources.Party) >= 0 && !pair.Value.Contains("_W0_", StringComparison.Ordinal)).GroupBy(pair => geometry.Resolve(pair.Key)).ToArray();
        Assert.NotEmpty(files);
        // Costume names and animation banks can differ. Include clips assigned by the field scripts.
        var bound = resources.Catalog.Backgrounds.Keys.Where(resources.Catalog.Locations.ContainsKey).Where(resources.Catalog.Events.ContainsKey)
            .SelectMany(id => resources.ReadFieldAnimations(id).Bindings)
            .ToLookup(pair => pair.Key, pair => pair.Value);
        int capacity = WorldRoster.Count(SessionGame.Ff9);
        for (int first = 0; first < WorldRoster.Count(origin); first += capacity)
        {
            CharacterAppearanceMapping[] mappings = [];
            for (int guest = first; guest < Math.Min(first + capacity, WorldRoster.Count(origin)); guest++)
            {
                mappings = CharacterMappingAssociations.Assign(mappings, SessionGame.Ff9, guest - first, origin, guest);
            }
            using CrossoverAppearance? appearance = CrossoverAppearance.Create(saved with { Mappings = mappings }, options);
            Assert.NotNull(appearance);
            foreach (var group in files)
            {
                string name = geometry.Names[group.Key];
                UnityModel model = resources.ReadModel(group.Key);
                string[] prefixes = group.Select(entry => "ANH_" + entry.Value[4..] + "_").Distinct().ToArray();
                var scripts = group.SelectMany(entry => bound[entry.Value]).SelectMany(clips => clips).ToHashSet();
                var animations = resources.Catalog.Animations.Where(pair => (scripts.Contains(pair.Value) || prefixes.Any(prefix => pair.Value.StartsWith(prefix, StringComparison.Ordinal))) && resources.HasAnimation(pair.Key)).DistinctBy(pair => pair.Value);
                bool[] moved = new bool[mappings.Length];
                foreach ((int id, string clipName) in animations)
                {
                    UnityAnimationClip clip = resources.ReadAnimation(id);
                    Matrix4x4[] start = model.Transforms(clip);
                    Matrix4x4[] middle = model.Transforms(clip, clip.DurationSeconds / 2);
                    foreach (CharacterAppearanceMapping mapping in mappings)
                    {
                        int role = mapping.StoryCharacter;
                        CrossoverActorMesh a = Sample(start);
                        CrossoverActorMesh b = Sample(middle);
                        for (int part = 0; part < a.Parts.Length; part++)
                        {
                            moved[role] |= !a.Parts[part].Positions.AsSpan().SequenceEqual(b.Parts[part].Positions);
                        }

                        CrossoverActorMesh Sample(Matrix4x4[] frame)
                        {
                            FieldActorPose pose = new(model, (Matrix4x4[])frame.Clone(), Matrix4x4.Identity);
                            CrossoverActorMesh mesh = appearance.Sample(role, new CrossoverPose(CrossoverMotion.Standing, 0) { Field = new(name, pose) });
                            foreach (CrossoverActorPart part in mesh.Parts)
                            {
                                foreach (Vector3 point in part.Positions)
                                {
                                    if (!float.IsFinite(point.LengthSquared()))
                                    {
                                        Assert.Fail($"Invalid {origin} guest {mapping.AppearanceCharacter} pose for {name} and {clipName}.");
                                    }
                                }
                            }
                            return mesh;
                        }
                    }
                }
                foreach (CharacterAppearanceMapping mapping in mappings)
                {
                    Assert.True(moved[mapping.StoryCharacter], $"No scripted movement for {origin} guest {mapping.AppearanceCharacter} on {name}.");
                }
            }
        }
    }

    [Fact]
    public void InstalledPartyCostumesHaveArticulatedFieldSkeletons()
    {
        string? ninth = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ninth), "Select installed FFIX resources.");
        using Ff9Resources resources = new(ninth!);
        GeometryCatalog geometry = resources.Catalog.Geometry;
        var files = geometry.Names.Where(pair => geometry.FieldPartySlot(pair.Key, resources.Party) >= 0 && !pair.Value.Contains("_W0_", StringComparison.Ordinal)).Select(pair => geometry.Resolve(pair.Key)).Distinct().ToArray();
        Assert.NotEmpty(files);
        foreach (int file in files)
        {
            UnityModel model = resources.ReadModel(file);
            Ff9FieldAnatomy anatomy = Ff9FieldAnatomy.Resolve(geometry.Names[file], model);
            Matrix4x4[] rest = model.Transforms();
            Assert.True(rest[anatomy.LeftArm.End].Translation.X > rest[anatomy.RightArm.End].Translation.X);
            Assert.True(rest[anatomy.LeftLeg.Upper].Translation.X > rest[anatomy.RightLeg.Upper].Translation.X);
            Assert.True(rest[anatomy.Head].Translation.Y < rest[anatomy.Root].Translation.Y);
        }
    }

    private sealed class Capture(HashSet<PixelImage> textures) : ITriangleRenderer
    {
        public List<Vector2> Vertices { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Vertices.Clear();
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material.Texture is not null && textures.Contains(material.Texture))
            {
                Vertices.Add(a.Position);
                Vertices.Add(b.Position);
                Vertices.Add(c.Position);
            }
        }

        public void End()
        {
        }
    }
}
