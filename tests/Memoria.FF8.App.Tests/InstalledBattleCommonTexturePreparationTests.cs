using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledBattleCommonTexturePreparationTests
{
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
            return published?.Resolver.CanPrepareContentUploads(host.Resources.Source) == true;
        }, TimeSpan.FromSeconds(15)));

        BattleEffectTexturePreparationSource source = Assert.IsType<BattleEffectTexturePreparationSource>(published);
        NativeBattleEffectBinding binding = game.ReadBattleEffectBinding(NativeBattlePcTextureUploadSource.BahamutEffect);
        IReadOnlyList<TextureSourceUpload> uploads = NativeBattlePcTextureUploadSource.BahamutOpeningPages(binding);
        Assert.Equal(2, uploads.Count);
        int contextCount = host.Resources.CaptureTextureContextsForPreparation().Count;
        Assert.Null(source.Prepare(new HashSet<int>(), game: game));
        int identity = NativeBattleEffectIdentity.IndexFromBindingEffect(binding.Effect);
        PreparedBattleEffectImages? result = await Task.Run(() => source.Prepare(new HashSet<int> { identity }, game: game));
        Assert.Equal(contextCount, host.Resources.CaptureTextureContextsForPreparation().Count);

        for (int index = 0; index < uploads.Count; index++)
        {
            TextureSourceUpload upload = uploads[index];
            TextureKey key = new(new("battle/native-pc-texture"), $"prepared-guardian-opening/{index}");
            TextureBuildContext context = new(key, host.Resources.Source, host.Resources.CatalogGeneration, "native-pc-texture-upload", upload.Width, upload.Height, static () => throw new InvalidOperationException("The selected fixture supplies replacement pixels.")) { NativeUpload = upload };
            AssetHandle<TextureValue>? live = host.Resources.GetTextureReplacement(context);
            Assert.SkipUnless(live is not null, "The selected package fixture does not replace both original opening pages.");
            PreparedBattleEffectImages prepared = Assert.IsType<PreparedBattleEffectImages>(result);
            Assert.Contains(prepared.Images, candidate => ReferenceEquals(candidate.Image, live!.Value.Image));
            host.Resources.Release([key]);
        }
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
            return published?.Resolver.CanPrepareContentUploads(host.Resources.Source) == true;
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
