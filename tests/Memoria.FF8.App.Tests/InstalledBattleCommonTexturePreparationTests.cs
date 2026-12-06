using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledBattleCommonTexturePreparationTests
{
    [Fact]
    public async Task PreparedGilgameshOpeningUsesTheLivePagesOnlyWhenUnlocked()
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY");
        Assert.SkipUnless(mods is not null && Directory.Exists(mods), "Select an installed content-replacement package for Gilgamesh's opening pages.");
        using GameResourceHost host = new(TestResources.GameDirectory, watch: false, modsDirectory: mods);
        using GameAssets game = new(TestResources.GameDirectory, resources: host.Resources);
        BattleEffectTexturePreparationSource? published = null;
        Assert.True(SpinWait.SpinUntil(() =>
        {
            host.Pump(force: true);
            published = host.CaptureBattleEffectTexturePreparation();
            return published?.Resolver?.CanPrepareContentUploads(host.Resources.Source) == true;
        }, TimeSpan.FromSeconds(15)));

        BattleEffectTexturePreparationSource source = Assert.IsType<BattleEffectTexturePreparationSource>(published);
        IReadOnlyList<TextureSourceUpload> uploads = NativeBattlePcTextureUploadSource.GilgameshOpeningPages(game);
        Assert.Equal(2, uploads.Count);
        HashSet<int> noSelectedEffects = [];
        int contextCount = host.Resources.CaptureTextureContextsForPreparation().Count;
        Assert.Null(source.Prepare(noSelectedEffects, game: game));
        PreparedBattleEffectImages? result = await Task.Run(() => source.Prepare(noSelectedEffects, game: game, hasNativeGilgameshSupport: true));
        Assert.Equal(contextCount, host.Resources.CaptureTextureContextsForPreparation().Count);

        for (int index = 0; index < uploads.Count; index++)
        {
            TextureSourceUpload upload = uploads[index];
            TextureKey key = new(new("battle/native-pc-texture"), $"prepared-gilgamesh-opening/{index}");
            TextureBuildContext context = new(key, host.Resources.Source, host.Resources.CatalogGeneration, "native-pc-texture-upload", upload.Width, upload.Height, static () => throw new InvalidOperationException("The selected fixture supplies replacement pixels.")) { NativeUpload = upload };
            AssetHandle<TextureValue>? live = host.Resources.GetTextureReplacement(context);
            Assert.SkipUnless(live is not null, "The selected package fixture does not replace both original opening pages.");
            Assert.Contains(Assert.IsType<PreparedBattleEffectImages>(result).Images, candidate => ReferenceEquals(candidate.Image, live!.Value.Image));
            host.Resources.Release([key]);
        }

        PreparedBattleEffectImages prepared = Assert.IsType<PreparedBattleEffectImages>(result);
        Assert.Equal(2, prepared.Images.Length);
        Assert.InRange(prepared.GilgameshOpeningBytes, 1, 32L * 1024 * 1024);
        host.Resources.Prepare(null).Commit();
        Assert.False(source.IsCurrent);
        Assert.Null(source.Prepare(noSelectedEffects, game: game, hasNativeGilgameshSupport: true));
    }

    [Fact]
    public async Task PreparedBahamutOpeningUsesTheTwoCompleteLivePages()
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY");
        Assert.SkipUnless(mods is not null && Directory.Exists(mods), "Select an installed content-replacement package for Bahamut's opening pages.");
        using GameResourceHost host = new(TestResources.GameDirectory, watch: false, modsDirectory: mods);
        using GameAssets game = new(TestResources.GameDirectory, resources: host.Resources);
        BattleEffectTexturePreparationSource? published = null;
        Assert.True(SpinWait.SpinUntil(() =>
        {
            host.Pump(force: true);
            published = host.CaptureBattleEffectTexturePreparation();
            return published?.Resolver?.CanPrepareContentUploads(host.Resources.Source) == true;
        }, TimeSpan.FromSeconds(15)));

        BattleEffectTexturePreparationSource source = Assert.IsType<BattleEffectTexturePreparationSource>(published);
        NativeBattleEffectBinding binding = game.ReadBattleEffectBinding(NativeBattlePcTextureUploadSource.BahamutEffect);
        IReadOnlyList<TextureSourceUpload> uploads = NativeBattlePcTextureUploadSource.BahamutOpeningPages(binding);
        Assert.Equal(2, uploads.Count);
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(TestResources.GameDirectory, game.ReadColdProcessNativeBattleMemory());
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(TestResources.GameDirectory, field, ExpandedBattleInstalledEntry.Formation, requireMaximumParty: false, nativeSeed: ExpandedBattleInstalledEntry.Seed, prepareVitals: ConfigureGuardians, allies: 3, additionalEnemies: 0, selectedResources: host.Resources);
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        IReadOnlySet<int> selected = InstalledBattlePresentation.PrepareActionResources(battle, battle.ReadDefinition(), world.ValidationAssets);
        int bahamut = NativeBattleEffectIdentity.IndexFromBindingEffect(binding.Effect);
        Assert.All(new[] { 89, 115, bahamut }, effect => Assert.Contains(effect, selected));
        int contextCount = host.Resources.CaptureTextureContextsForPreparation().Count;
        Assert.Null(source.Prepare(new HashSet<int>(), game: game));
        NativeBattleEffectInitializerAsset common = GameAssets.ReadNativeCommonEffectTexture(host.Resources);
        HashSet<int> named = [.. selected.Where(effect => effect != bahamut)];
        PreparedBattleEffectImages prior = Assert.IsType<PreparedBattleEffectImages>(await Task.Run(() => source.Prepare(named, common, game)));
        PreparedBattleEffectImages prepared = Assert.IsType<PreparedBattleEffectImages>(await Task.Run(() => source.Prepare(selected, common, game)));
        Assert.Equal(contextCount, host.Resources.CaptureTextureContextsForPreparation().Count);
        Assert.Equal(3, prior.Images.Count(candidate => candidate.Image is { Width: 1536, Height: 1536 }));
        Assert.All(prior.Images, priorImage => Assert.Contains(prepared.Images, candidate => ReferenceEquals(candidate.Image, priorImage.Image)));

        for (int index = 0; index < uploads.Count; index++)
        {
            TextureSourceUpload upload = uploads[index];
            TextureKey key = new(new("battle/native-pc-texture"), $"prepared-guardian-opening/{index}");
            TextureBuildContext context = new(key, host.Resources.Source, host.Resources.CatalogGeneration, "native-pc-texture-upload", upload.Width, upload.Height, static () => throw new InvalidOperationException("The selected fixture supplies replacement pixels.")) { NativeUpload = upload };
            AssetHandle<TextureValue>? live = host.Resources.GetTextureReplacement(context);
            Assert.SkipUnless(live is not null, "The selected package fixture does not replace both original opening pages.");
            Assert.DoesNotContain(prior.Images, candidate => ReferenceEquals(candidate.Image, live!.Value.Image));
            Assert.Contains(prepared.Images, candidate => ReferenceEquals(candidate.Image, live!.Value.Image) && Bc7TextureLevel.Find(candidate.Image) is not null);
            host.Resources.Release([key]);
        }
        host.Resources.Prepare(null).Commit();
        Assert.Null(source.Prepare(selected, common, game));
    }

    private static NativeCharacterVitals ConfigureGuardians(NativeCharacterVitals vitals)
    {
        foreach (int guardian in new[] { 0, 12, 14 })
        {
            vitals = vitals.AcquireGuardianForce(guardian);
            if (!vitals.Records[0].Junction.GuardianForceAssignments.Contains(guardian))
            {
                vitals = vitals.ToggleGuardianForceJunction(0, guardian);
            }
        }
        int ability = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)3);
        Assert.True(ability >= 0);
        return vitals.SetJunctionAbility(0, 0, 20 + ability, true);
    }

    [Fact]
    public async Task PreparedCommonBattleContentUsesTheLiveSelectedImage()
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY");
        Assert.SkipUnless(mods is not null && Directory.Exists(mods), "Select an installed content-replacement package for the common battle texture.");
        using GameResourceHost host = new(TestResources.GameDirectory, watch: false, modsDirectory: mods);
        BattleEffectTexturePreparationSource? published = null;
        Assert.True(SpinWait.SpinUntil(() =>
        {
            host.Pump(force: true);
            published = host.CaptureBattleEffectTexturePreparation();
            return published?.Resolver?.CanPrepareContentUploads(host.Resources.Source) == true;
        }, TimeSpan.FromSeconds(15)));

        BattleEffectTexturePreparationSource source = Assert.IsType<BattleEffectTexturePreparationSource>(published);
        NativeBattleEffectInitializerAsset common = GameAssets.ReadNativeCommonEffectTexture(host.Resources);
        int contextCount = host.Resources.CaptureTextureContextsForPreparation().Count;
        PreparedBattleEffectImages prepared = Assert.IsType<PreparedBattleEffectImages>(await Task.Run(() => source.Prepare(new HashSet<int>(), common)));
        Assert.Equal(contextCount, host.Resources.CaptureTextureContextsForPreparation().Count);

        int index = 0;
        int matched = 0;
        foreach (TextureSourceUpload upload in NativeBattlePcTextureUploadSource.CommonBattlePages(common))
        {
            TextureKey key = new(new("battle/native-pc-texture"), $"prepared-common-fixture/{index++}");
            TextureBuildContext context = new(key, host.Resources.Source, host.Resources.CatalogGeneration, "native-pc-texture-upload", upload.Width, upload.Height, static () => throw new InvalidOperationException("The selected fixture supplies replacement pixels.")) { NativeUpload = upload };
            if (host.Resources.GetTextureReplacement(context) is { } live)
            {
                matched++;
                Assert.Contains(prepared.Images, candidate => ReferenceEquals(candidate.Image, live.Value.Image));
                host.Resources.Release([key]);
            }
        }
        Assert.True(matched > 0);

        host.Resources.Prepare(null).Commit();
        Assert.False(source.IsCurrent);
        Assert.Null(source.Prepare(new HashSet<int>(), common));
    }
}
