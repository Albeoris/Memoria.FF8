using Memoria.FF8.Audio;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class MountedMusicDecodeOwnershipTests
{
    [Theory]
    [InlineData(42, 44)]
    [InlineData(44, 42)]
    public async Task Different_native_backends_preserve_pending_decodes_and_same_backend_replaces_its_owner(int first, int second)
    {
        TaskCompletionSource<CancellationToken> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using FieldAudioPresentation audio = new("", "")
        {
            DecodeOverride = async (_, _, token) =>
            {
                started.TrySetResult(token);
                await Task.Delay(Timeout.Infinite, token);
                return new PcmAudio([], 44100, 2);
            }
        };
        audio.QueueStreamMusic("fixture.wav", 0, first, 127, false);
        CancellationToken firstDecode = await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        audio.QueueStreamMusic("fixture.wav", 1, second, 60, false);
        Assert.False(firstDecode.IsCancellationRequested);
        audio.QueueStreamMusic("replacement.wav", 0, first, 127, false);
        Assert.True(firstDecode.IsCancellationRequested);
        Assert.Null(audio.Error);
    }
}
