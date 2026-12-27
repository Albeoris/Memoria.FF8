using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverAppearanceTests
{
    [Fact]
    public void ScriptedMotionAndMissingRunClipUseTheSameSelectionAsTheHost()
    {
        FieldActor actor = new() { Idle = 10, Walk = 11, Run = 12, Speed = 60 };
        Assert.Equal(CrossoverMotion.Running, Ff9FieldRenderer.Locomotion(actor, true));
        actor.Run = 0;
        Assert.Equal(CrossoverMotion.Walking, Ff9FieldRenderer.Locomotion(actor, true));
        actor.Animation.Clip = actor.Idle;
        Assert.Equal(CrossoverMotion.Standing, Ff9FieldRenderer.Locomotion(actor, true));
        actor.Animation.Clip = actor.Walk;
        Assert.Equal(CrossoverMotion.Walking, Ff9FieldRenderer.Locomotion(actor, false));
    }

    [Fact]
    public void InstalledSeventhWorldLeadersPresentNinthBodiesThroughTheirOriginalTransform()
    {
        string? seventh = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ninth = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(seventh) && Directory.Exists(ninth), "Select installed FFVII and FFIX resources.");
        Ff7Installation installation = Ff7Installation.Discover(seventh!);
        using Ff7WorldResources world = Ff7WorldResources.Load(installation);
        using Ff9Resources resources = new(ninth!);
        int[] leaders = [0, 2, 8];
        CombinedSessionSave saved = new()
        {
            ActiveGame = SessionGame.Ff7,
            Ff9Payload = Ff9Session.NewGame(resources).Capture(),
            Mappings = leaders.Select((leader, slot) => new CharacterAppearanceMapping(SessionGame.Ff7, leader, SessionGame.Ff9, slot, CharacterMappingAssociations.GuestProfile)).ToArray()
        };
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(saved, new LaunchOptions { Ff9GameDirectory = ninth });
        Assert.NotNull(appearance);
        for (int model = 0; model < leaders.Length; model++)
        {
            Ff7WorldCharacterDescriptor descriptor = Ff7PcExecutableData.LoadWorldCharacterDescriptor(installation, model);
            Ff7WorldModelAdapter adapter = new(descriptor, descriptor.Load(world));
            int role = leaders[model];
            var pose = adapter.Create(Vector3.Zero, 0, 0, 0, appearance.ForFf7Field(null), role);
            var moving = adapter.Create(Vector3.Zero, 0, 1, 1, appearance.ForFf7Field(null), role);
            Assert.NotEmpty(pose);
            Assert.Equal(appearance.Sample(role, CrossoverMotion.Running, 1).Parts.Sum(part => part.Indices.Length / 3), moving.Count);
            Assert.False(pose.Select(triangle => triangle.A.Position).SequenceEqual(moving.Select(triangle => triangle.A.Position)));
        }
    }

    [Fact]
    public void InstalledWorldAvatarUsesTheWorldDepthAndFogPass()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFVIII resources.");
        using WorldAssets assets = new(path!);
        PixelImage texture = new(1, 1, [new Rgba32(255, 255, 255, 255)]);
        CrossoverActorPart part = new([Vector3.Zero, new(-1, -1, 0), new(1, -1, 0)], [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [0, 1, 2], new(texture));
        Capture capture = new() { WatchedTexture = texture };
        WorldTerrainRenderer renderer = new(assets, 320, 240) { TriangleRenderer = capture };
        Rendering.WorldCamera camera = new(0, 100, 40, 10, MathF.PI / 3, 500);
        WorldRenderFrame frame = new(Vector3.Zero, 0, 0, 0, camera, assets.Skies[0], AvatarModel: assets.Squall)
        {
            AvatarAppearance = new([part], 1)
        };
        renderer.Render(frame);
        TriangleMaterial material = Assert.Single(capture.WatchedMaterials);
        Assert.True(material.DepthWrite);
        Assert.Equal(camera.FarDistance, material.FogEnd);
    }

    [Fact]
    public void WorldAvatarUsesTheControlledFootIdentityAndLeavesVehiclesAlone()
    {
        FootAppearance provider = new();
        foreach (var (entity, role) in new[] { (0, 0), (1, 8), (2, 1), (6, 5) })
        {
            Assert.NotNull(WorldMapScene.SampleFoot(entity, 1, 7, provider));
            Assert.Equal((role, CrossoverMotion.Running, 7L), provider.Last);
            Assert.NotNull(WorldMapScene.SampleFoot(entity, 0, 10, provider));
            Assert.Equal((role, CrossoverMotion.Standing, 10L), provider.Last);
        }
        Assert.Null(WorldMapScene.SampleFoot(48, 1, 20, provider));
        Assert.Null(WorldMapScene.SampleFoot(0, 1, 20, null));
    }

    [Fact]
    public void PlayerMotionUsesTheInstalledBankColumnAndRetainsTheLastHit()
    {
        Assert.Equal(CrossoverMotion.Hit, CrossoverUnityActor.BattleMotion(3, false));
        Assert.Equal(CrossoverMotion.Knockout, CrossoverUnityActor.BattleMotion(23, false));
        Assert.Equal(CrossoverMotion.Cast, CrossoverUnityActor.BattleMotion(27, true));
        Assert.Equal(CrossoverMotion.Cast, CrossoverUnityActor.BattleMotion(28, true));
        Assert.Equal(CrossoverMotion.Item, CrossoverUnityActor.BattleMotion(31, true));
        Assert.Equal(CrossoverMotion.Guard, CrossoverUnityActor.BattleMotion(13, true));
        Assert.Equal(CrossoverMotion.Victory, CrossoverUnityActor.BattleMotion(19, true));
    }

    [Fact]
    public void InstalledNinthPortraitAndNameFollowOriginSlotAcrossBothHosts()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Ff9Session original = Ff9Session.NewGame(resources);
        byte[] source = original.Capture();
        string expected = original.CharacterName(original.Progress.Party.Members[1]);
        foreach (SessionGame host in new[] { SessionGame.Ff7, SessionGame.Ff8 })
        {
            CombinedSessionSave saved = new()
            {
                ActiveGame = host,
                Ff9Payload = source,
                Mappings = [new(host, 0, SessionGame.Ff9, 1, CharacterMappingAssociations.GuestProfile)]
            };
            using CrossoverAppearance? appearance = CrossoverAppearance.Create(saved, new LaunchOptions { Ff9GameDirectory = path });
            Assert.NotNull(appearance);
            var portrait = appearance.Portrait(0);
            Assert.NotNull(portrait);
            Assert.Contains(portrait.Pixels, pixel => pixel.A > 0);
            Assert.Null(appearance.Portrait(1));
            Assert.Equal(expected, appearance.GuestName(0));
            if (host == SessionGame.Ff7)
            {
                var identity = Ff7CharacterPresentationIdentity.FromSave(saved, null, guests: appearance);
                var mapped = identity.Resolve(0, "Cloud");
                Assert.Equal(expected, mapped.Name);
                Assert.Equal(1, mapped.PortraitCharacter);
                Assert.Equal(SessionGame.Ff9, mapped.PortraitGame);
                Assert.Same(portrait, appearance.SourcePortrait(mapped.PortraitGame, mapped.PortraitCharacter));
                Assert.Equal("Chosen", identity.Resolve(0, "Chosen").Name);
            }
            else
            {
                MenuArtworkProvider artwork = new("") { GuestPortraits = appearance };
                Assert.Same(portrait, artwork.Read(new(UiImageKind.CharacterPortrait, 0)));
                var gray = artwork.Read(new(UiImageKind.CharacterPortraitGrayscale, 0));
                Assert.Equal(portrait.Width, gray.Width);
                Assert.All(gray.Pixels, pixel => Assert.True(pixel.R == pixel.G && pixel.R == pixel.B));
                int subject = GameNames.CharacterSubject(0);
                Dictionary<int, string> originals = [];
                Assert.Equal(expected, appearance.DialogueNames("{Char Squall}", originals)[subject]);
                Assert.Empty(originals);
                originals[subject] = "Chosen";
                Assert.Equal("Chosen", appearance.DialogueNames("{Char Squall}", originals)[subject]);
                Assert.Same(originals, appearance.DialogueNames("Literal dialogue", originals));
            }
        }
    }

    [Fact]
    public void AttackPoseBelongsToContactAndExcludesMovementAndOperandBytes()
    {
        NativeBattleGraphicsResource attack = new([1, 0, 4, 0, 7, 0xA0, 11, 0xB9, 0xAA, 0xA0, 12, 0xAA, 13, 0xA2]);
        Assert.Equal(12, NativeBattleSequenceDependencies.ReadPlayerAttackPose(attack, 1));
        Assert.Equal(11, NativeBattleSequenceDependencies.ReadPlayerHeldPose(attack, 1));
        Assert.Equal(9, NativeBattleSequenceDependencies.ReadPlayerVictoryPose(new([1, 0, 4, 0, 9, 9, 0xA2]), 1));
        Assert.Throws<NotSupportedException>(() => NativeBattleSequenceDependencies.ReadPlayerVictoryPose(attack, 1));
        NativeBattleGraphicsResource twoWaits = new([1, 0, 4, 0, 7, 0xB9, 2, 9, 0xB9, 4, 0xA2]);
        Assert.Throws<NotSupportedException>(() => NativeBattleSequenceDependencies.ReadPlayerHeldPose(twoWaits, 1));
        NativeBattleGraphicsResource unknown = new([1, 0, 4, 0, 0xAA, 0xA2]);
        Assert.Throws<NotSupportedException>(() => NativeBattleSequenceDependencies.ReadPlayerAttackPose(unknown, 1));
        NativeBattleGraphicsResource ambiguous = new([1, 0, 4, 0, 7, 0xAA, 9, 0xAA, 0xA2]);
        Assert.Throws<NotSupportedException>(() => NativeBattleSequenceDependencies.ReadPlayerAttackPose(ambiguous, 1));
    }

    [Fact]
    public void InstalledSeventhPartyUsesItsOwnActionTablesForAttackHitAndKnockout()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFVII resources.");
        Ff7Installation installation = Ff7Installation.Discover(path!);
        using Ff7Session session = Ff7Session.NewGame(installation);
        CombinedSessionSave saved = new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff7 = session.Capture(),
            Mappings = Enumerable.Range(0, CrossoverCharacterCatalog.StoryNames.Length).Select(character => new CharacterAppearanceMapping(SessionGame.Ff9, character, SessionGame.Ff7, character, "guest")).ToArray()
        };
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(saved, new LaunchOptions { Ff7GameDirectory = path });
        Assert.NotNull(appearance);
        foreach (CharacterAppearanceMapping mapping in saved.Mappings)
        {
            int slot = mapping.StoryCharacter;
            Assert.NotEmpty(appearance.Sample(slot, CrossoverMotion.Standing, 0).Parts);
            Assert.NotEmpty(appearance.Sample(slot, CrossoverMotion.Running, 3).Parts);
            CrossoverActorMesh idle = appearance.Sample(slot, CrossoverMotion.Battle, 0);
            Assert.NotNull(appearance.Portrait(slot));
            foreach (CrossoverMotion motion in new[] { CrossoverMotion.Attack, CrossoverMotion.Hit, CrossoverMotion.Knockout, CrossoverMotion.Cast, CrossoverMotion.Item, CrossoverMotion.Victory, CrossoverMotion.Escape })
            {
                AssertDistinctPose(idle, appearance.Sample(slot, motion, 2));
            }
        }
    }

    [Fact]
    public void InstalledEighthPartyUsesTheWeaponBankForEachStrikeAndTheNativeReactionAndDownSequences()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFVIII resources.");
        using GameAssets game = new(path!);
        using BattleAssets assets = new(path!);
        var commands = game.ReadNativeBattleCommandSequences();
        CrossoverFf8Motions motions = new(game);
        Assert.Equal(CrossoverMotion.Attack, motions.Motion(commands[1], false));
        Assert.Equal(CrossoverMotion.Cast, motions.Motion(commands[2], false));
        Assert.Equal(CrossoverMotion.Item, motions.Motion(commands[4], false));
        Assert.Equal(CrossoverMotion.Knockout, motions.Motion(commands[2], true));
        foreach (FieldHumanoidRigProfile profile in FieldHumanoidRigProfile.Profiles)
        {
            int character = (int)profile.Character;
            int weapon = assets.WeaponDefinitions.First(item => item.CharacterId == character).Id;
            foreach (CrossoverMotion motion in new[] { CrossoverMotion.Attack, CrossoverMotion.Hit, CrossoverMotion.Knockout, CrossoverMotion.Cast, CrossoverMotion.Item, CrossoverMotion.Victory })
            {
                var poses = BattleLoadoutModelPreview.PrepareMotion(assets, character, 0, weapon, motion, motions);
                Assert.NotEmpty(poses);
                Assert.NotEmpty(CrossoverFf8BattleActorRenderer.CaptureActorGeometry(poses[^1]).GuestFaces);
            }
        }
    }

    [Fact]
    public void DormantMappingsAndTheExistingFieldRetargeterDoNotOpenAppearanceResources()
    {
        CombinedSessionSave saved = new()
        {
            ActiveGame = SessionGame.Ff7,
            Mappings = [
                new(SessionGame.Ff7, 0, SessionGame.Ff8, 1, Ff7ModelAppearance.GeneralFieldProfileVersion),
                new(SessionGame.Ff8, 0, SessionGame.Ff9, 1, "guest")
            ]
        };
        Assert.Null(CrossoverAppearance.Create(saved, new LaunchOptions()));
        Assert.Null(Ff7AppearanceSelection.Create(saved.MappingsFor(SessionGame.Ff8), null!, null));
    }

    [Fact]
    public void CapturedActorGeometryPreservesBothSourceLayoutsAndPerVertexColors()
    {
        NativeBattleForeignSurface surface = new(new NativeBattleForeignRenderMaterial(new(null), false), [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [Vector4.One, Vector4.UnitX, Vector4.UnitY]);
        Ff7BattleActorGeometry seven = new([new(Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, 0, 0, 0, default!) { Surface = surface }], []);
        Ff7BattleActorGeometry eight = new([], []) { GuestFaces = [(Vector3.Zero, Vector3.UnitX, Vector3.UnitY)], GuestSurfaces = [surface] };
        CrossoverActorMesh first = CrossoverActorMesh.FromGeometry(seven, Matrix4x4.Identity, null);
        CrossoverActorMesh second = CrossoverActorMesh.FromGeometry(eight, Matrix4x4.CreateScale(1, -1, 1), null);
        CrossoverActorPart part = Assert.Single(first.Parts);
        Assert.Equal(part.Positions, Assert.Single(second.Parts).Positions);
        Assert.Equal(surface.Uv.ToArray(), part.Uvs);
        Assert.Equal(surface.Colors.ToArray(), part.Colors);
        Assert.Equal(1, second.Height);
        Assert.Equal(-Vector3.UnitY * 25, Vector3.Transform(part.Positions[2], second.Fit(25)));
        Assert.Throws<InvalidDataException>(() => first.Fit(float.NaN));
        Assert.Throws<InvalidDataException>(() => (first with { Height = 0 }).Fit(1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EighthBattleSubmitsOneFrozenMeshAtTheNativeActorTransform(bool triangleBackend)
    {
        NativeBattleActionMatrix identity = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);
        Vector3[] source = [Vector3.Zero, Vector3.UnitX, -Vector3.UnitY];
        CrossoverActorPart part = new(source, [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [0, 1, 2], new(null));
        CrossoverBattleBody body = CrossoverBattleBody.Capture(new([part], 1), identity with { X = 100, Z = 1000 }, new(new(0, -200, 0), default));
        Array.Clear(source);
        NativeBattleLogicalCommand command = new(new("body", 0, 0), 1, 0x20, [0x200000A0, 0, 80, 80u << 16], 0, [], null) { OrderingBucket = 100, PresentationActorId = "party" };
        NativeBattlePrimitiveFrame frame = new(NativeBattleLogicalOrdering.Clear(), [new(command, new(0), 1), new(command, new(0), 1)], [])
        {
            LastDescriptorPerspective = false,
            LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = NativeBattlePrimitiveColorState.FromColdProcess()
        };
        BattleRenderer renderer = new(320, 216)
        {
            TriangleRenderer = triangleBackend ? new Capture() : null,
            AppearanceBodies = new Dictionary<string, CrossoverBattleBody> { ["party"] = body },
            AppearanceProjection = new(identity, 100, 160, 108)
        };
        renderer.RenderNativePrimitiveFrame(frame, null);
        Assert.Equal(1, renderer.DrawnTriangles);
        Assert.True(renderer.TryGetActorBounds("party", out Vector4 bounds));
        Assert.Equal(new Vector4(170, 88, 190, 108), bounds);
        renderer.AppearanceBodies = null;
        renderer.RenderNativePrimitiveFrame(frame, null);
        Assert.True(renderer.TryGetActorBounds("party", out Vector4 restored));
        Assert.Equal(new Vector4(0, 0, 10, 10), restored);
    }

    [Fact]
    public void InstalledSeventhAndEighthPartiesShareOneNinthWorldAppearance()
    {
        string? seventh = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? eighth = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(seventh) && Directory.Exists(eighth), "Select installed FFVII and FFVIII resources.");
        using GameAssets assets = new(eighth!);
        using Ff7Session original = Ff7Session.NewGame(Ff7Installation.Discover(seventh!));
        CombinedSessionSave saved = new()
        {
            ActiveGame = SessionGame.Ff9,
            Ff7 = original.Capture(),
            Mappings = [
                new(SessionGame.Ff9, 0, SessionGame.Ff7, 0, "guest"),
                new(SessionGame.Ff9, 2, SessionGame.Ff8, 0, "guest")
            ]
        };
        saved = CrossoverSaveAdapter.WithFf8(saved, GameplaySaveSessionLoaderTests.Document(assets, world: false));
        using CrossoverAppearance? appearance = CrossoverAppearance.Create(saved, new LaunchOptions { Ff7GameDirectory = seventh, GameDirectory = eighth! });
        Assert.NotNull(appearance);
        Assert.False(appearance.HasCharacter(1));
        Assert.Null(appearance.Portrait(1));
        MenuArtworkProvider artwork = new(eighth!);
        var savedPortrait = artwork.Read(UiImageSource.SavedPortrait(0));
        artwork.GuestPortraits = appearance;
        Assert.Same(savedPortrait, artwork.Read(UiImageSource.SavedPortrait(0)));
        Assert.NotSame(savedPortrait, artwork.Read(new(UiImageKind.CharacterPortrait, 0)));
        foreach (int slot in new[] { 0, 2 })
        {
            var portrait = appearance.Portrait(slot);
            Assert.NotNull(portrait);
            Assert.Same(portrait, appearance.Portrait(slot));
            Assert.Contains(portrait.Pixels, pixel => pixel.A > 0);
            foreach (CrossoverMotion motion in new[] { CrossoverMotion.Standing, CrossoverMotion.Walking, CrossoverMotion.Running, CrossoverMotion.Battle, CrossoverMotion.Hit, CrossoverMotion.Knockout, CrossoverMotion.Attack, CrossoverMotion.Cast, CrossoverMotion.Item })
            {
                CrossoverActorMesh mesh = appearance.Sample(slot, motion, 1);
                Assert.True(mesh.Height > 0);
                Assert.NotEmpty(mesh.Parts);
                Assert.All(mesh.Parts, part => Assert.Equal(part.Positions.Length, part.Uvs.Length));
                if (motion.IsBattle() && motion != CrossoverMotion.Battle)
                {
                    AssertDistinctPose(appearance.Sample(slot, CrossoverMotion.Battle, 0), appearance.Sample(slot, motion, 2));
                }
            }
        }
    }

    [Fact]
    public void InstalledNinthPartySamplesFieldAndBattleGeometryFromTheSameSlot()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        int field = resources.Catalog.Geometry.LogicalId("GEO_MAIN_F0_GRN");
        GeometryCatalog geometry = resources.Catalog.Geometry;
        Assert.Equal(2, geometry.FieldPartySlot(field, resources.Party));
        Assert.Equal(2, geometry.FieldPartySlot(geometry.LogicalId("GEO_MAIN_F3_GRN"), resources.Party));
        Assert.Equal(0, geometry.FieldPartySlot(geometry.LogicalId("GEO_SUB_W0_001"), resources.Party));
        Assert.Equal(2, geometry.FieldPartySlot(geometry.LogicalId("GEO_SUB_W0_002"), resources.Party));
        Assert.Equal(-1, geometry.FieldPartySlot(geometry.LogicalId("GEO_SUB_W0_003"), resources.Party));
        Assert.True(geometry.TryPartyField(3, out int armor, out _, resources.Catalog.BattleModels.PlayerGeometry(7)));
        Assert.Equal(geometry.LogicalId("GEO_MAIN_F1_STN"), armor);
        int costume = geometry.LogicalId("GEO_MAIN_F3_GRN");
        Assert.True(geometry.TryPartyField(2, out int selected, out _, resources.Catalog.BattleModels.PlayerGeometry(3), [armor, geometry.LogicalId("GEO_SUB_W0_002"), costume]));
        Assert.Equal(costume, selected);
        Assert.Equal(-1, geometry.FieldPartySlot(resources.Catalog.BattleModels.PlayerGeometry(3), resources.Party));
        for (int slot = 0; slot < resources.Party.SlotCharacters.Length; slot++)
        {
            foreach (int character in resources.Party.SlotCharacters[slot].Distinct())
            {
                Assert.True(geometry.TryPartyField(character, out int id, out _));
                Assert.Equal(slot, geometry.FieldPartySlot(id, resources.Party));
            }
        }
        foreach (PartyMember member in progress.Party.Members)
        {
            foreach (bool battle in new[] { false, true })
            {
                CrossoverUnityActor source = new(resources, member, battle);
                CrossoverActorMesh mesh = source.Sample(battle ? CrossoverMotion.Battle : CrossoverMotion.Walking, 1);
                Assert.True(mesh.Height > 0);
                Assert.Contains(mesh.Parts, part => part.Material.Texture is not null && part.Indices.Length >= 3);
                Assert.All(mesh.Parts, part => Assert.Equal(part.Positions.Length, part.Uvs.Length));
                if (battle)
                {
                    Vector3[] idle = mesh.Parts.SelectMany(part => part.Positions).ToArray();
                    foreach (CrossoverMotion motion in new[] { CrossoverMotion.Hit, CrossoverMotion.Knockout, CrossoverMotion.Attack, CrossoverMotion.Cast, CrossoverMotion.Item, CrossoverMotion.Victory, CrossoverMotion.Guard, CrossoverMotion.Escape })
                    {
                        CrossoverActorMesh action = source.Sample(motion, 2);
                        Assert.False(idle.SequenceEqual(action.Parts.SelectMany(part => part.Positions)));
                    }
                }
            }
        }
    }

    private static void AssertDistinctPose(CrossoverActorMesh idle, CrossoverActorMesh action)
    {
        Assert.Equal(idle.Height, action.Height);
        Assert.False(idle.Parts.SelectMany(part => part.Positions).SequenceEqual(action.Parts.SelectMany(part => part.Positions)));
    }

    private sealed class FootAppearance : ICrossoverAppearance
    {
        internal (int Role, CrossoverMotion Motion, long Frame) Last { get; private set; }

        public bool HasCharacter(int storyCharacter) => true;
        public int FieldCharacter(string? modelName) => -1;

        public CrossoverActorMesh Sample(int storyCharacter, CrossoverMotion motion, long frame)
        {
            Last = (storyCharacter, motion, frame);
            return new([], 1);
        }
    }

    private sealed class Capture : ITriangleRenderer
    {
        internal PixelImage? WatchedTexture { get; init; }
        internal List<TriangleMaterial> WatchedMaterials { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (WatchedTexture is not null && ReferenceEquals(WatchedTexture, material.Texture))
            {
                WatchedMaterials.Add(material);
            }
        }

        public void End()
        {
        }
    }
}
