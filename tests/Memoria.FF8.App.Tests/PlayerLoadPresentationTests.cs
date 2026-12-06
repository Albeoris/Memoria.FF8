using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class PlayerLoadPresentationTests
{
    [Fact]
    public void LoadingWaitsForPresentedBlackFrameAndCompletionBeforeRevealing()
    {
        PlayerLoadTransition transition = new();
        Task begin = transition.Begin();
        Assert.False(transition.ShowProgress);
        Assert.False(begin.IsCompleted);
        Tick(transition, 2);
        Assert.InRange(transition.BlackOpacity, 0.01f, 0.99f);
        transition.Presented();
        Assert.False(begin.IsCompleted);
        Tick(transition, 3);
        Assert.True(transition.ShowProgress);
        Assert.Equal(1f, transition.BlackOpacity);
        Assert.False(begin.IsCompleted);
        transition.Presented();
        Assert.True(begin.IsCompletedSuccessfully);

        Task validated = transition.PresentProgressAsync(0.8f);
        Tick(transition, 1);
        Assert.InRange(transition.Progress, 0.06f, 0.8f);
        transition.Presented();
        Assert.False(validated.IsCompleted);
        Tick(transition, 5);
        transition.Presented();
        Assert.True(validated.IsCompletedSuccessfully);

        transition.Finish(succeeded: true);
        Tick(transition, 12);
        Assert.True(transition.ShowProgress);
        Assert.Equal(1f, transition.Progress);
        transition.Presented();
        Tick(transition, 3);
        Assert.False(transition.ShowProgress);
        Assert.Equal(1f, transition.BlackOpacity);
        Tick(transition, 5);
        Assert.False(transition.Active);
        Assert.Equal(0f, transition.BlackOpacity);
    }

    [Fact]
    public void FailedLoadDropsTheBarAndFadesBackWithoutShowingCompletion()
    {
        PlayerLoadTransition transition = new();
        Task begin = transition.Begin();
        Tick(transition, 5);
        transition.Presented();
        Assert.True(begin.IsCompletedSuccessfully);
        transition.Finish(succeeded: false);
        Assert.True(transition.Active);
        Assert.False(transition.ShowProgress);
        Assert.Equal(1f, transition.BlackOpacity);
        Tick(transition, 2);
        Assert.InRange(transition.BlackOpacity, 0.01f, 0.99f);
        Tick(transition, 3);
        Assert.False(transition.Active);
        Assert.Equal(0f, transition.BlackOpacity);
        _ = transition.Begin();
        Assert.Equal(0f, transition.Progress);
    }

    [Theory]
    [InlineData(GameDataEdition.Classic)]
    [InlineData(GameDataEdition.Remastered)]
    public void InstalledRewardAndSaveLoadCuesDecodeToDistinctOriginalPcm(GameDataEdition edition)
    {
        string directory = InstalledDirectory(edition);
        using GameAssets assets = new(directory);
        Assert.Equal(edition, assets.Resources.Source.Edition);
        NativeMusicCatalog catalog = new(assets.Resources);
        Assert.Equal(18u, catalog.MenuSound((int)MenuSound.ItemUsed));
        Assert.Equal(36u, catalog.MenuSound((int)MenuSound.SaveBlocksReady));
        Assert.Equal(37u, catalog.MenuSound((int)MenuSound.SaveLoadComplete));
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using FieldAudioPresentation audio = new(directory, "") { OutputFactory = () => output, OwnsSoundOutput = false };
        short[] Render(MenuSound cue)
        {
            audio.PlayUiSound(cue);
            Assert.Null(audio.Error);
            short[] samples = new short[44100 * 2];
            mixer.Render(samples);
            Assert.Contains(samples, sample => sample != 0);
            return samples;
        }
        short[] reward = Render(MenuSound.ItemUsed);
        short[] blocks = Render(MenuSound.SaveBlocksReady);
        short[] saveLoad = Render(MenuSound.SaveLoadComplete);
        Assert.False(reward.AsSpan().SequenceEqual(saveLoad));
        Assert.False(blocks.AsSpan().SequenceEqual(saveLoad));
    }

    internal static string InstalledDirectory(GameDataEdition edition)
    {
        string? directory = edition == GameDataEdition.Classic ? TestResources.GameDirectory : Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_DIR");
        Assert.SkipUnless(Directory.Exists(directory), "Set the installed Classic and Remastered resource directories.");
        return directory!;
    }

    private static void Tick(PlayerLoadTransition transition, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            transition.Advance(TimeSpan.FromMilliseconds(50));
        }
    }
}
