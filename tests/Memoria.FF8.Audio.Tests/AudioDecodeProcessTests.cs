using System.Diagnostics;
using Memoria.FF8.Audio;

namespace Memoria.FF8.Tests;

public sealed class AudioDecodeProcessTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimeoutAndCancellationTerminateTheDecoderAndItsChild(bool cancel)
    {
        using var fixture = new DecoderFixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<byte[]> running = AudioDecodeProcess.RunAsync(fixture.Start(), null, cancellation.Token, TimeSpan.FromSeconds(cancel ? 30 : 5));
        int parent;
        int child;
        try
        {
            await WaitUntil(() => fixture.ParentId is not null && fixture.ChildId is not null, "decoder and child PID readiness", running);
            parent = fixture.ParentId!.Value;
            child = fixture.ChildId!.Value;
            Assert.NotEqual(parent, child);
            Assert.True(IsRunning(parent), $"Decoder {parent} exited before the test signal.");
            Assert.True(IsRunning(child), $"Decoder child {child} exited before the test signal.");
        }
        catch
        {
            await cancellation.CancelAsync();
            await Record.ExceptionAsync(() => running);
            throw;
        }
        if (cancel)
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        }
        else
        {
            await Assert.ThrowsAsync<TimeoutException>(() => running);
        }
        await WaitUntil(() => !IsRunning(parent) && !IsRunning(child), $"decoder and child termination (parent {parent}, child {child})");
    }

    private static async Task WaitUntil(Func<bool> condition, string description, Task? decoder = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            while (!condition())
            {
                if (decoder?.IsCompleted == true)
                {
                    await decoder;
                    Assert.Fail($"Decoder exited before {description}.");
                }
                await Task.Delay(10, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            Assert.Fail($"Timed out waiting for {description}.");
        }
    }

    private static bool IsRunning(int id)
    {
        try
        {
            using Process process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private sealed class DecoderFixture : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "Memoria-audio-decoder-" + Guid.NewGuid().ToString("N"));
        private string ParentPath => Path.Combine(directory, StartupHook.ParentReceipt);
        private string ChildPath => Path.Combine(directory, StartupHook.ChildReceipt);
        private string SpawnedChildPath => Path.Combine(directory, StartupHook.SpawnedChildReceipt);
        public int? ParentId => ReadId(ParentPath);
        public int? ChildId => ReadId(ChildPath);

        public ProcessStartInfo Start()
        {
            Directory.CreateDirectory(directory);
            ProcessStartInfo start = StartupHook.CreateStartInfo(directory, child: false);
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            return start;
        }

        private static int? ReadId(string path)
        {
            return File.Exists(path) && int.TryParse(File.ReadAllText(path), out int id) ? id : null;
        }

        public void Dispose()
        {
            foreach (int id in new[] { ParentId, ChildId ?? ReadId(SpawnedChildPath) }.OfType<int>())
            {
                try
                {
                    using Process process = Process.GetProcessById(id);
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(2000);
                    }
                }
                catch (ArgumentException)
                {
                }
                catch (InvalidOperationException)
                {
                }
            }
            foreach (string receipt in new[] { ParentPath, ChildPath, SpawnedChildPath })
            {
                File.Delete(receipt);
                File.Delete(receipt + ".pending");
            }
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory);
            }
        }
    }
}
