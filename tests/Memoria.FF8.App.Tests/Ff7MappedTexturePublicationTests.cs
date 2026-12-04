using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7MappedTexturePublicationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstMappedFieldSubmissionUsesTheSelectedTextureGeneration(bool legacyProfile)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Selected installed resources are required.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        Ff7FieldResources field = Ff7FieldResources.Load(installation, "md1stin");
        PcFieldModelDescriptor descriptor = field.Models.Models[0];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        CharacterAppearanceMapping[] mappings = CharacterMappingAssociations.Assign([], 0, 0);
        if (legacyProfile)
        {
            mappings[0] = mappings[0] with { RigProfile = Ff7ModelAppearance.StandardFieldSquallProfileVersion };
        }
        PcFieldCamera camera = new(Vector3.UnitX * 4096, -Vector3.UnitZ * 4096, Vector3.UnitY * 4096, 0, new(0, 70, 430), 0, 300);
        Ff7ActorVisual actor = new(0, 0, 0, 0, 0, 0, 0, 0) { PartyCharacter = 0, NativeEyeLeft = 2, NativeEyeRight = 2 };
        Ff7FieldRenderFrame frame = new(0, Vector2.Zero, [actor], new ushort[256], MovieActive: true, CameraOverride: camera);
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-mapped-textures-");
        try
        {
            SubmittedTexture first = Draw("first", false, out SubmittedTexture firstRepeat);
            SubmittedTexture alternate = Draw("alternate", true, out SubmittedTexture alternateRepeat);
            output.WriteLine($"First package: {first}\nAlternate package: {alternate}\nAlternate package repeat: {alternateRepeat}");
            Assert.Equal(first, firstRepeat);
            Assert.Equal(alternate, alternateRepeat);
            Assert.True(first.FirstPixels > 0);
            Assert.Equal(0, first.AlternatePixels);
            Assert.Equal(0, alternate.FirstPixels);
            Assert.True(alternate.AlternatePixels > 0);
            Assert.Equal(first.TriangleCount, alternate.TriangleCount);
            Assert.NotEqual(first.Sha256, alternate.Sha256);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }

        SubmittedTexture Draw(string directoryName, bool useAlternate, out SubmittedTexture repeat)
        {
            string modsDirectory = Path.Combine(temporary.FullName, directoryName);
            string package = Path.Combine(modsDirectory, "Memoria", "Squall Appearance Fixture");
            Directory.CreateDirectory(package);
            File.WriteAllText(Path.Combine(package, "mod.ini"), "[Mod]\nEnabled=1\n");
            foreach ((string relativePath, byte[] bytes) in CrossoverSquallAppearanceFixture.Files(ff8!, useAlternate))
            {
                string path = Path.Combine(package, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }
            using GameResourceHost host = new(ff8!, temporary.FullName, watch: false, modLocations: new(modsDirectory, [modsDirectory], modsDirectory, modsDirectory));
            using GameAssets assets = new(ff8!, resources: host.Resources, modelOverrides: host);
            IFf7ActorAppearance appearance = Assert.IsAssignableFrom<IFf7ActorAppearance>(Ff7AppearanceSelection.Create(mappings, installation, assets));
            Ff7FieldRenderer renderer = new(field, new Dictionary<int, Ff7FieldModelResources> { [0] = original }, new(50, 32000), appearance);
            TriangleCapture capture = new();
            renderer.Render(capture, 320, 240, frame);
            SubmittedTexture fingerprint = capture.Measure();
            renderer.Render(capture, 320, 240, frame);
            repeat = capture.Measure();
            return fingerprint;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MappedCloudIdleUsesTheSelectedSquallClipOnTheFirstFrame(bool legacyProfile)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Selected installed resources are required.");
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        Ff7FieldResources field = Ff7FieldResources.Load(installation, "md1stin");
        PcFieldModelDescriptor descriptor = field.Models.Models[0];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        CharacterAppearanceMapping[] mappings = CharacterMappingAssociations.Assign([], 0, 0);
        if (legacyProfile)
        {
            mappings[0] = mappings[0] with { RigProfile = Ff7ModelAppearance.StandardFieldSquallProfileVersion };
        }
        using GameAssets native = new(ff8!);
        ModelCatalogEntry entry = native.GetFieldModelSource("bghall_1", 0);
        EditableModel stock = ModelExchange.FromField(native.LoadFieldModelSource(entry));
        int root = Enumerable.Range(0, stock.Bones.Count).Single(index => stock.Bones[index].IsJoint && stock.Bones[index].Parent < 0);
        Vector4 authoredShift = new(0.1f, 0, 0, 0);
        EditableAnimation clip = stock.Animations[0] with
        {
            Channels = stock.Animations[0].Channels.Select(channel => channel.Bone == root && channel.Path == "translation"
                ? channel with { Values = channel.Values.Select(value => value + authoredShift).ToArray() }
                : channel).ToArray()
        };
        Assert.Contains(clip.Channels, channel => channel.Bone == root && channel.Path == "translation");
        ModelModInstallPlan plan = ModelModInstaller.Plan([new(entry.Id, stock, false, [new("embedded", 0, clip)])]);
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-mapped-clip-");
        try
        {
            string package = Path.Combine(temporary.FullName, "Memoria", "Squall Clip Fixture");
            Directory.CreateDirectory(package);
            File.WriteAllText(Path.Combine(package, "mod.ini"), "[Mod]\nEnabled=1\n");
            foreach (ModelModOutput file in plan.Files)
            {
                string path = Path.Combine(package, file.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Content);
            }
            string modsDirectory = temporary.FullName;
            using GameResourceHost host = new(ff8!, modsDirectory, watch: false, modLocations: new(modsDirectory, [modsDirectory], modsDirectory, modsDirectory));
            using GameAssets selected = new(ff8!, resources: host.Resources, modelOverrides: host);
            Assert.Equal("Memoria/Squall Clip Fixture", host.ModelMods.ClipProvider(entry.Id, "embedded", 0));
            Ff7ActorVisual actor = new(0, 0, 0, 0, 0, 0, 0, 0) { PartyCharacter = 0 };
            IFf7ActorAppearance originalProvider = Assert.IsAssignableFrom<IFf7ActorAppearance>(Ff7AppearanceSelection.Create(mappings, installation, native));
            IFf7ActorAppearance selectedProvider = Assert.IsAssignableFrom<IFf7ActorAppearance>(Ff7AppearanceSelection.Create(mappings, installation, selected));
            Assert.True(originalProvider.TrySampleVertices(actor, descriptor, original, out var before));
            Assert.True(selectedProvider.TrySampleVertices(actor, descriptor, original, out var after));
            Assert.True(selectedProvider.TrySampleVertices(actor, descriptor, original, out var repeated));
            Assert.Equal(before.Count, after.Count);
            Assert.Equal(after, repeated);
            Assert.NotEqual(before[0], after[0]);
            Vector3 displacement = after[0] - before[0];
            Assert.All(after.Select((vertex, index) => vertex - before[index]), value => Assert.True(Vector3.Distance(displacement, value) < 0.001f));
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    private sealed class TriangleCapture : ITriangleRenderer
    {
        private readonly List<PixelImage> textures = [];
        private int triangleCount;

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            textures.Clear();
            triangleCount = 0;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material.Texture is { } pixels && !textures.Contains(pixels, ReferenceEqualityComparer.Instance))
            {
                textures.Add(pixels);
            }
            triangleCount++;
        }

        public void End()
        {
        }

        internal SubmittedTexture Measure()
        {
            var pixels = textures.SelectMany(texture => texture.Pixels).ToArray();
            var fingerprint = CrossoverSquallAppearanceFixture.Measure(pixels.Length, 1, pixels);
            return new(triangleCount, fingerprint.FirstPixels, fingerprint.AlternatePixels, fingerprint.Sha256);
        }
    }

    private sealed record SubmittedTexture(int TriangleCount, int FirstPixels, int AlternatePixels, string Sha256);
}
