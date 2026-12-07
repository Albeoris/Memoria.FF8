using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleWeaponAtlasPreloadTests
{
    [Theory]
    [InlineData(true, 3, false)]
    [InlineData(false, 4, false)]
    [InlineData(true, 4, true)]
    public void OnlyFilteredExpandedPartiesExtendTheExistingQueue(bool filtering, int allies, bool expected)
    {
        PixelImage stage = new(1, 1);
        PixelImage body = new(1, 1);
        PixelImage atlas = new(2, 2);
        List<PixelImage> images = [stage, body];
        Dictionary<string, BattleModel?> weapons = new() { ["0"] = Weapon(Value(atlas)) };

        Plan(filtering, Party(allies), weapons, images, maximumImages: 64, remainingBytes: 16);

        Assert.Equal(expected ? [stage, body, atlas] : new[] { stage, body }, images);
    }

    [Fact]
    public void WeaponPreloadReusesPublishedAtlasIdentitiesWithinTheRemainingBounds()
    {
        PixelImage prior = new(1, 1);
        PixelImage large = new(4, 4);
        PixelImage first = new(2, 2);
        PixelImage second = new(1, 1);
        PixelImage excluded = new(1, 1);
        Lazy<PixelImage> deferred = new(() => throw new InvalidOperationException("Extra weapon sources stay lazy."));
        BattleCombatantDefinition[] actors = [.. Party(4), new() { Id = "inactive", IsPlayer = true, InitialActive = false, WeaponId = 1 }, new() { Id = "unowned", IsPlayer = true }];
        Dictionary<string, BattleModel?> weapons = new()
        {
            ["0"] = Weapon(Value(prior), Value(large), Value(first), Unopened(deferred)),
            ["1"] = Weapon(Value(first), Value(second)),
            ["inactive"] = Weapon(Value(excluded)),
            ["unowned"] = Weapon(Value(excluded))
        };
        List<PixelImage> images = [prior];

        Plan(true, actors, weapons, images, maximumImages: 3, remainingBytes: 20);

        Assert.Equal([prior, first, second], images);
        Assert.False(deferred.IsValueCreated);

        List<PixelImage> countLimited = [prior];
        Plan(true, actors, weapons, countLimited, maximumImages: 2, remainingBytes: 20);
        Assert.Equal([prior, first], countLimited);

        List<PixelImage> byteLimited = [prior];
        Plan(true, actors, weapons, byteLimited, maximumImages: 3, remainingBytes: 16);
        Assert.Equal([prior, first], byteLimited);

        List<PixelImage> roomy = [prior];
        Plan(true, actors, weapons, roomy, maximumImages: 64, remainingBytes: 100);
        Assert.Equal([prior, large, first, second], roomy);
    }

    [Fact]
    public void ANewResourcePublicationSelectsTheNewEquippedAtlas()
    {
        ResourceSourceDescriptor descriptor = new("weapon-fixture", GameDataEdition.Classic, []);
        using InMemoryResourceSource original = new(descriptor);
        ResourceService resources = new(original);
        TextureBuildContext context = new(new(new("battle/weapon"), "texture/0"), descriptor, 1, "classic-battle", 1, 1, () => new(1, 1));
        AssetHandle<TextureValue> handle = resources.GetTexture(context);
        Dictionary<string, BattleModel?> weapons = new() { ["0"] = Weapon() with { Textures = new ResourceTextureList([handle]) } };
        BattleCombatantDefinition[] party = Party(4);
        PixelImage oldAtlas = new(2, 2);
        PixelImage newAtlas = new(2, 2);
        resources.Prepare(new WeaponReplacement(Value(oldAtlas))).Commit();
        List<PixelImage> before = [];
        Plan(true, party, weapons, before, maximumImages: 64, remainingBytes: 16);

        resources.Prepare(new WeaponReplacement(Value(newAtlas))).Commit();
        List<PixelImage> after = [];
        Plan(true, party, weapons, after, maximumImages: 64, remainingBytes: 16);

        Assert.Same(oldAtlas, Assert.Single(before));
        Assert.Same(newAtlas, Assert.Single(after));
    }

    private static void Plan(bool filtering, BattleCombatantDefinition[] actors, IReadOnlyDictionary<string, BattleModel?> weapons, List<PixelImage> images, int maximumImages, long remainingBytes)
    {
        BattleScenePresentation.AppendExpandedWeaponAtlases(filtering, actors, weapons, images, new(images, ReferenceEqualityComparer.Instance), maximumImages, remainingBytes);
    }

    private static BattleCombatantDefinition[] Party(int count) => Enumerable.Range(0, count).Select(i => new BattleCombatantDefinition { Id = i.ToString(System.Globalization.CultureInfo.InvariantCulture), IsPlayer = true, WeaponId = i }).ToArray();

    private static BattleModel Weapon(params TextureValue[] values) => new("equipped weapon", [], [], ResourceTextureList.FromResolvedTextures(values), [], 1) { NativeWeaponTexturePack = new("weapon", []) };

    private static TextureValue Value(PixelImage image)
    {
        Lazy<PixelImage> atlas = new(() => image);
        _ = atlas.Value;
        return Unopened(atlas);
    }

    private static TextureValue Unopened(Lazy<PixelImage> atlas) => new(new(1, 1), 1, 1, "weapon") { IsReplacement = true, NativeBattleSampling = new(TextureNativeBattleAllocation.CharacterAtlas, atlas, 0, 0, 1, 1) };

    private sealed class WeaponReplacement(TextureValue value) : ITextureReplacementResolver
    {
        public TextureReplacement Resolve(TextureBuildContext context) => new(value.Image, value.Provenance, 1, 1) { NativeBattleSampling = value.NativeBattleSampling };
    }
}
