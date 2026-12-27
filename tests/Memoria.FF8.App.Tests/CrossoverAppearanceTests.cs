using System.Numerics;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverAppearanceTests
{
    [Fact]
    public void AttackPoseBelongsToContactAndExcludesMovementAndOperandBytes()
    {
        NativeBattleGraphicsResource attack = new([1, 0, 4, 0, 7, 0xA0, 11, 0xB9, 0xAA, 0xA0, 12, 0xAA, 13, 0xA2]);
        Assert.Equal(12, NativeBattleSequenceDependencies.ReadPlayerAttackPose(attack, 1));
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
            CrossoverActorMesh idle = appearance.Sample(slot, CrossoverMotion.Battle, 0);
            foreach (CrossoverMotion motion in new[] { CrossoverMotion.Attack, CrossoverMotion.Hit, CrossoverMotion.Knockout })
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
        byte attack = NativeBattleActionGraphics.ResolvePlayerSequence(1, 0, 0, game.ReadNativeBattleCommandSequences());
        foreach (FieldHumanoidRigProfile profile in FieldHumanoidRigProfile.Profiles)
        {
            int character = (int)profile.Character;
            int weapon = assets.WeaponDefinitions.First(item => item.CharacterId == character).Id;
            foreach (CrossoverMotion motion in new[] { CrossoverMotion.Attack, CrossoverMotion.Hit, CrossoverMotion.Knockout })
            {
                var poses = BattleLoadoutModelPreview.PrepareMotion(assets, character, 0, weapon, motion, attack);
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
        foreach (int slot in new[] { 0, 2 })
        {
            foreach (CrossoverMotion motion in new[] { CrossoverMotion.Standing, CrossoverMotion.Walking, CrossoverMotion.Running, CrossoverMotion.Battle, CrossoverMotion.Hit, CrossoverMotion.Knockout, CrossoverMotion.Attack })
            {
                CrossoverActorMesh mesh = appearance.Sample(slot, motion, 1);
                Assert.True(mesh.Height > 0);
                Assert.NotEmpty(mesh.Parts);
                Assert.All(mesh.Parts, part => Assert.Equal(part.Positions.Length, part.Uvs.Length));
                if (motion is CrossoverMotion.Hit or CrossoverMotion.Knockout or CrossoverMotion.Attack)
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
                    foreach (CrossoverMotion motion in new[] { CrossoverMotion.Hit, CrossoverMotion.Knockout, CrossoverMotion.Attack })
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

    private sealed class Capture : ITriangleRenderer
    {
        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
        }

        public void End()
        {
        }
    }
}
