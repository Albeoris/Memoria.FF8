using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff7ModelTextureReplacementTests
{
    [Theory]
    [InlineData("STAGE00_T00", "ogac")]
    [InlineData("stage01_t00", "ohac")]
    [InlineData("STAGE89_T07", "rraj")]
    [InlineData("enemy166_t00", "gkac")]
    [InlineData("ENEMY369_T01", "ofad")]
    [InlineData("STAGE90_T00", null)]
    [InlineData("STAGE1_T00", null)]
    [InlineData("ENEMY370_T00", null)]
    [InlineData("ENEMY166_T10", null)]
    [InlineData("ENEMY166_T00_00", null)]
    public void BattleNamesResolveOnlyWithinTheirModelAndTextureRanges(string stem, string? member)
    {
        Assert.Equal(member, Ff7BattleTextureName.ArchiveMember(stem));
        Assert.Equal(member is not null, Ff7Installation.SupportsReplacement($"battle/{stem}_00.dds"));
    }

    [Fact]
    public void ApproachBubbleSamplesTheOriginalAtlasRegionInTheSelectedExternalPalette()
    {
        PcTexture texture = new(256, 256, 1, [[0], [0]], new byte[256 * 256], default)
        {
            ExternalImage = index => index == 1 ? Replacement() : null
        };
        Ff7WorldApproachBubbleAdapter adapter = new(texture);
        Capture capture = new();
        adapter.Draw(capture, View, Vector3.Zero, new(Vector3.Zero, 1));
        Assert.Equal(6, capture.Vertices.Count);
        Assert.Contains(capture.Vertices, vertex => vertex.Uv == new Vector2(48 / 256f, 0));
        Assert.Contains(capture.Vertices, vertex => vertex.Uv == new Vector2(56 / 256f, 16 / 256f));
        Assert.All(capture.Materials, material => Assert.True(IsReplacement(material)));
    }

    [Fact]
    public void InstalledStageAndEnemyResolveTheirOwnTexturesOnRenderedFaces()
    {
        Ff7Installation installation = Install("battle/STAGE01_T00_00.DDS", "battle/enemy166_t00_00.png");
        using LgpArchive archive = installation.OpenArchive(Ff7ResourceRole.BattleArchive);
        Ff7BattleRenderer renderer = new(archive, 1);
        Ff7BattleArenaGeometry stage = renderer.CaptureArenaGeometry();
        Assert.Contains(stage.Faces, face => face.Surface.Material is NativeBattleForeignRenderMaterial material && IsReplacement(material.Material));
        Ff7BattleActorGeometry actor = renderer.CaptureActorGeometry(new(Ff7BattleRenderer.EnemyModelPrefix(166), Vector3.Zero, 0, 0, 0));
        Assert.Contains(actor.Faces, face => face.Surface?.Material is NativeBattleForeignRenderMaterial material && IsReplacement(material.Material));
    }

    [Fact]
    public void InstalledWorldModelAndSpriteUseTheirOwnTextureBindingsThroughAForkedReader()
    {
        Ff7Installation installation = Install("world/aid_00.dds", "world/dfx_01.dds");
        using Ff7WorldResources world = Ff7WorldResources.Load(installation);
        using Ff7WorldResources reader = world.ForkReader();
        Ff7WorldCharacterDescriptor cannon = Ff7PcExecutableData.LoadWorldCharacterDescriptor(installation, 7);
        Ff7WorldModelAdapter adapter = new(cannon, cannon.Load(reader));
        Assert.Contains(adapter.Create(Vector3.Zero, 0, 0, 0), triangle => IsReplacement(triangle.Material));

        PcTexture sprites = reader.ReadTexture("dfx.tex");
        Assert.Null(sprites.GetExternalImage(0));
        Ff7WorldEffectTable table = Ff7PcExecutableData.LoadWorldEffects(installation);
        int index = Enumerable.Range(0, table.Sprites.Count).First(i => table.Sprites[i].Palette == 1);
        Ff7WorldEffectSprite sprite = table.Sprites[index];
        Ff7WorldEffectsAdapter effects = new(sprites, table, Ff7PcExecutableData.LoadWorldPresentation(installation, reader));
        Capture capture = new();
        effects.Draw(capture, View, Vector3.Zero, 0, 5000, [new(1, Vector3.Zero, index, 0, false, sprite.Width, sprite.Height, Vector4.One)]);
        Assert.Contains(capture.Vertices, vertex => vertex.Uv == new Vector2(sprite.Right / (float)sprites.Width, sprite.Bottom / (float)sprites.Height));
        Assert.All(capture.Materials, material => Assert.True(IsReplacement(material)));
    }

    [Fact]
    public void ReplacingRadarMarkersAndBothLargeMapsPreservesScreenGeometryAndAtlasRegions()
    {
        Ff7Installation original = Game();
        Ff7Installation replacement = Install("world/radar_00.dds", "world/map_00.dds", "world/midlmap_00.dds", "world/midlmap2_00.dds");
        Capture baseline = Draw(original);
        Capture scaled = Draw(replacement);
        Assert.Equal(12, scaled.Materials.Count);
        Assert.All(scaled.Materials, material => Assert.True(IsReplacement(material)));
        Assert.Equal(baseline.Vertices, scaled.Vertices);

        static Capture Draw(Ff7Installation installation)
        {
            using Ff7WorldResources world = Ff7WorldResources.Load(installation);
            Ff7WorldEnvironmentAdapter adapter = new(Ff7WorldEnvironmentResources.Load(installation, world), Ff7PcExecutableData.LoadWorldPresentation(installation, world), world.ReadTexture("midlmap2.tex"));
            Capture capture = new();
            Ff7WorldRadarMarker[] markers = [new(0, 185636, 123325, true)];
            adapter.DrawRadar(capture, 640, 480, 0, 0, 0, 0, markers);
            adapter.DrawRadar(capture, 640, 480, 1, 0, 0, 0, markers);
            adapter.DrawRadar(capture, 640, 480, 1, 0, 0, 0, markers, alternateMap: true);
            return capture;
        }
    }

    [Fact]
    public void RetainedTerrainAddressesNativeTexelsWithAnUpscaledTexture()
    {
        Ff7Installation game = Game();
        Ff7WorldTextureDescriptor descriptor = Ff7PcExecutableData.LoadWorldTextureDescriptors(game, 0)[0];
        Ff7Installation installation = Install($"world/{Path.GetFileNameWithoutExtension(descriptor.ResourceName)}_00.dds");
        using Ff7WorldResources world = Ff7WorldResources.Load(installation);
        Ff7WorldTextureResources textures = new(installation, world);
        PcTexture original = textures.Read(0);
        PcWorldMesh mesh = new(0, 0, [Vector3.Zero, Vector3.UnitX, Vector3.UnitZ], [Vector3.UnitY, Vector3.UnitY, Vector3.UnitY], [new(0, 1, 2, 0, Vector2.Zero, Vector2.UnitX, Vector2.UnitY, 0)]);
        Capture capture = new();
        new Ff7WorldTerrainAdapter(textures).DrawRetained(capture, mesh, Vector3.Zero, View, _ => 0, 5000);
        Assert.True(IsReplacement(Assert.Single(capture.Materials)));
        Assert.Equal(new Vector2(original.Width, original.Height), capture.NativeTextureSize);
    }

    private static Ff7WorldView View => new(Matrix4x4.CreateTranslation(0, 0, 10000), Matrix4x4.Identity, 400, 320, 240, 160);

    private static Ff7Installation Game()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for model texture replacements.");
        return Ff7Installation.Discover(root!);
    }

    private static Ff7Installation Install(params string[] names)
    {
        Ff7Installation game = Game();
        return game.WithReplacements(names.ToDictionary(name => name, _ => game.GetRequired(Ff7ResourceRole.BattleArchive).Path), decodeTexture: _ => Replacement());
    }

    private static PcTextureImage Replacement()
    {
        uint[] pixels = new uint[512 * 512];
        Array.Fill(pixels, 0xff123456u);
        return new(512, 512, pixels);
    }

    private static bool IsReplacement(TriangleMaterial material) => material.Texture is { Width: 512, Height: 512 } image && image.Pixels[0] == new Albeoris.Games.FF8.Imaging.Rgba32(0x12, 0x34, 0x56, 0xff);

    private sealed class Capture : ITriangleRenderer, IWorldTerrainRenderer
    {
        public List<TriangleVertex> Vertices { get; } = [];
        public List<TriangleMaterial> Materials { get; } = [];
        public Vector2? NativeTextureSize { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Vertices.AddRange([a, b, c]);
            Materials.Add(material);
        }

        public void DrawTerrain(WorldTerrainMesh mesh, in WorldTerrainView view, in TriangleMaterial material, int startVertex = 0, int vertexCount = -1)
        {
            Materials.Add(material);
            NativeTextureSize = view.Ff7?.NativeTextureSize;
        }

        public void End()
        {
        }
    }
}
