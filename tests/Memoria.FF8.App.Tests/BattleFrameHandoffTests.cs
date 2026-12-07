using System.Diagnostics;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class BattleFrameHandoffTests
{
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    public void TimelineSamplesOriginalCallbackClockWithoutPhaseReset(int displayRate)
    {
        const long start = 1_000_000_000;
        BattleFrameTimeline timeline = new(318, start, displayRate);
        Assert.Equal(-1, timeline.SlotAt(start - 1));
        for (int slot = 0; slot < displayRate * 6; slot++)
        {
            BattleFrameSample frame = timeline.At(slot);
            double native = slot * 15.5 / displayRate;
            Assert.Equal(318 + (long)native, frame.Callback);
            Assert.Equal((float)(native % 1), frame.Phase, 6);
            Assert.Equal(slot, timeline.SlotAt(frame.Deadline));
            Assert.Equal(slot - 1, timeline.SlotAt(frame.Deadline - 1));
            Assert.InRange(frame.Deadline - frame.PrepareAt, Stopwatch.Frequency / 40, Stopwatch.Frequency / 30);
        }
        Assert.Equal(411, timeline.At(displayRate * 6).Callback);
        Assert.Equal(0, timeline.At(displayRate * 6).Phase);
    }

    [Fact]
    public void DeviceAcquisitionCanUseThePresentDeadlineInsteadOfTheEarlierDrawTime()
    {
        const long started = 1_000_000_000;
        BattleFrameTimeline timeline = new(318, started, 120);
        using PresentationPacer pacer = new();
        pacer.BeginUpdate(120, started);

        long deadline = pacer.ScheduledPresentationDeadline(started);
        Assert.Equal(timeline.At(1).Deadline, deadline);
        Assert.Equal(0, timeline.SlotAt(started));
        Assert.Equal(1, timeline.SlotAt(deadline));
        Assert.Equal(deadline + 1, pacer.ScheduledPresentationDeadline(deadline + 1));

        pacer.CompletePresentedFrame();
        Assert.Equal(started, pacer.ScheduledPresentationDeadline(started));
    }

    [Fact]
    public void IntervalSelectionRequiresAdjacentEndpointsFromOneGeneration()
    {
        object generation = new();
        BattleSceneEndpoint oldest = new(new(generation, 3, null, null, default), 3, 10);
        BattleSceneEndpoint previous = new(new(generation, 4, null, null, default), 4, 14);
        BattleSceneEndpoint current = new(new(generation, 5, null, null, default), 5, 15);
        BattleSceneFrameWindow window = new(oldest, previous, current);
        Assert.True(window.TryGetInterval(4, out var from, out var to));
        Assert.Same(oldest, from);
        Assert.Same(previous, to);
        Assert.True(window.TryGetInterval(5, out from, out to));
        Assert.Same(previous, from);
        Assert.Same(current, to);
        Assert.False(window.TryGetInterval(6, out _, out _));
        Assert.False((window with { Previous = oldest }).TryGetInterval(5, out _, out _));
        Assert.False((window with { Previous = previous with { Source = previous.Source with { Generation = new object() } } }).TryGetInterval(5, out _, out _));
    }

    [Fact]
    public void DetachedRenderResourcesHoldOnePublishedCatalog()
    {
        using EmptyResourceSource original = new();
        using EmptyResourceSource installed = new();
        ResourceService publisher = new(original);
        ResourceKey key = new("battle/page.bin");
        publisher.Prepare(null, encodedResources: [new EncodedResource(key, "data", 1, "first", [1])]).Commit();
        var capture = publisher.CaptureDetachedOwner();
        publisher.Prepare(null, encodedResources: [new EncodedResource(key, "data", 2, "second", [2])]).Commit();
        ResourceService reader = capture(installed);
        Assert.Equal(1, reader.CatalogGeneration);
        Assert.Equal(2, publisher.CatalogGeneration);
        Assert.Equal(new byte[] { 1 }, reader.Read(key));
        Assert.Equal(new byte[] { 2 }, publisher.Read(key));
        Assert.Equal(0, reader.ResidentTextureCount);
    }

    [Fact]
    public async Task PresentationPauseAndResumeKeepTheSameWorkerResourceScope()
    {
        EmptyResourceSource source = new();
        using ManualResetEventSlim opened = new();
        int opens = 0;
        using BattleSceneFrameRecorder recorder = new(() => null, Open, 320, 240, new(0, 0, 320, 240), 120, true);
        Assert.True(opened.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        recorder.Suspend();
        recorder.Resume();
        recorder.Suspend();
        recorder.Resume();
        Assert.False(recorder.TryAcquire(Stopwatch.GetTimestamp()));
        Task stopped = recorder.CloseAsync();
        await stopped.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Same(stopped, recorder.CloseAsync());
        Assert.Equal(1, opens);
        Assert.Equal(1, source.Disposals);

        BattleSceneRecordingResources Open()
        {
            Interlocked.Increment(ref opens);
            NativeBattleEffectTextureSource effects = new(new ResourceService(source));
            BattleScenePresentation scene = new(effects, () => throw new InvalidOperationException("The unused icon reader should stay lazy."));
            opened.Set();
            return new(scene, effects, source);
        }
    }

    [Fact]
    public void RecorderPreservesOrderedGeometryTintSamplerAndDepth()
    {
        BattleFrameRecorder recorder = new(false);
        ITriangleRenderer triangles = recorder;
        TriangleVertex first = new(new(16, 20), 0.4f, 0.7f, new(0.1f, 0.9f), new(1, 0.5f, 0.25f, 1));
        TriangleVertex second = first with { Position = new(80, 46), TextureTexelRectangle = new(20, 10, 4, 4) };
        TriangleVertex third = first with { Position = new(55, 100), WorldPosition = new(3, 10, 20), WorldNormal = Vector3.UnitZ };
        TriangleMaterial material = new(null, TriangleBlend.Alpha, TriangleDepthComparison.GreaterEqual, Sampler: TriangleSampler.LinearWrap)
        {
            ColorGrade = new() { LinearTint = new(0.5f, 1, 0.7f) },
            ClipRectangle = new(1, 2, 300, 240)
        };
        TriangleMaterial shifted = material with { ColorGrade = material.ColorGrade with { LinearTint = new(1, 0, 0.5f) } };
        TriangleMaterial clamp = shifted with { Sampler = TriangleSampler.LinearLegacyClamp };
        Assert.False(triangles.SupportsNativePointAlternatePalette);

        triangles.Begin(320, 240, Vector4.One, 0.75f);
        triangles.Draw(first, first, first, default);
        triangles.Draw(first, second, third, material);
        recorder.DrawLine(second, first, shifted);
        triangles.Draw(third, first, second, clamp);
        triangles.End();
        Assert.Equal(3, recorder.MaterialCount);

        RenderLog replay = new();
        recorder.Replay(replay, replay);
        Assert.Equal((320, 240, Vector4.One, 0.75f), replay.Target);
        Assert.True(replay.Completed);
        Assert.Equal(new[] { new LoggedDraw(first, first, first, default), new(first, second, third, material), new(second, first, null, shifted), new(third, first, second, clamp) }, replay.Draws);
    }

    [Fact]
    public void ACompleteClearOnlyFrameCanReplayTheClearedTarget()
    {
        BattleFrameRecorder recorder = new(false);
        recorder.Begin(320, 240, Vector4.One, 0.9f);
        recorder.End();

        RenderLog replay = new();
        recorder.Replay(replay, replay);
        Assert.Equal((320, 240, Vector4.One, 0.9f), replay.Target);
        Assert.Empty(replay.Draws);
        Assert.True(replay.Completed);
    }

    [Fact]
    public void FullInterpolationHasTheSameDisplayPositionAsItsFollowingEndpoint()
    {
        BattleSceneRecordedPhase edge = new(7, 10, 8, 11, 1);
        BattleSceneRecordedPhase endpoint = new(8, 11, null, null, 0);
        BattleSceneRecordedPhase interior = new(8, 11, 9, 12, 0.1f);
        Assert.Equal(edge.Position, endpoint.Position);
        Assert.True(interior.Position.CompareTo(endpoint.Position) > 0);
    }

    [Fact]
    public void RecorderRefusesLiveDeviceReadsAndDynamicTransfers()
    {
        BattleFrameRecorder recorder = new(true);
        ITriangleRenderer triangles = recorder;
        triangles.Begin(320, 240, Vector4.Zero);
        Assert.True(triangles.SupportsNativePointAlternatePalette);
        Assert.True(Assert.Throws<BattleFrameRecordingUnavailableException>(() => recorder.TryCaptureArgb(out _)).RequiresLiveDevice);
        Assert.Throws<BattleFrameRecordingUnavailableException>(() => triangles.Draw(default, default, default, new() { DynamicTexture = true }));
        Assert.False(recorder.IsComplete);
        recorder.Reset();
        Assert.Throws<BattleFrameRecordingUnavailableException>(() => recorder.Replay(new RenderLog(), new RenderLog()));
        PixelImage mutable = new(1, 1);
        TextureRegionUpdates.Create(mutable);
        triangles.Begin(320, 240, Vector4.Zero);
        Assert.Throws<BattleFrameRecordingUnavailableException>(() => triangles.Draw(default, default, default, new(mutable)));
    }

    [Fact]
    public void FullFrameFailsBeforePublishingItsPartialDrawStream()
    {
        BattleFrameMailbox<string> mailbox = new(false);
        Assert.True(mailbox.TryBegin(0, mailbox.Generation, out var slot));
        ITriangleRenderer recorder = slot!.Frame;
        recorder.Begin(1, 1, Vector4.Zero);
        for (int draw = 0; draw < BattleFrameRecorder.MaximumDraws; draw++)
        {
            recorder.Draw(default, default, default, default);
        }
        Assert.Throws<BattleFrameRecordingUnavailableException>(() => recorder.Draw(default, default, default, default));
        recorder.End();
        Assert.Throws<InvalidOperationException>(() => mailbox.Publish(slot, "partial"));
        mailbox.Discard(slot);
        Assert.Null(mailbox.TryTake(0, mailbox.Generation));
    }

    [Fact]
    public void NewestEligibleFrameRetiresOldWorkAndFutureFrameSurvives()
    {
        BattleFrameMailbox<string> mailbox = new(false);
        Assert.True(mailbox.TryBegin(0, mailbox.Generation, out var unfinished));
        Write(unfinished!.Frame);
        Publish(mailbox, 1);
        Publish(mailbox, 2);
        Publish(mailbox, 5);

        var acquired = Assert.IsType<BattleFrameMailbox<string>.Slot>(mailbox.TryTake(3, mailbox.Generation));
        Assert.Equal("2", acquired.Receipt);
        Assert.Null(mailbox.TryTake(3, mailbox.Generation));
        Assert.Null(mailbox.TryTake(4, mailbox.Generation));
        Assert.False(mailbox.Publish(unfinished, "stale"));
        Assert.Equal("2", acquired.Receipt);
        mailbox.Return(acquired);
        var future = Assert.IsType<BattleFrameMailbox<string>.Slot>(mailbox.TryTake(5, mailbox.Generation));
        Assert.Equal("5", future.Receipt);
        mailbox.Return(future);
    }

    [Fact]
    public void ClosingRetiresReadyFramesAndLeavesBothActiveOwnersIntact()
    {
        BattleFrameMailbox<string> mailbox = new(false);
        Publish(mailbox, 0);
        var reader = Assert.IsType<BattleFrameMailbox<string>.Slot>(mailbox.TryTake(0, mailbox.Generation));
        Assert.True(mailbox.TryBegin(1, mailbox.Generation, out var writer));
        for (int slot = 2; slot < BattleFrameMailbox<string>.Capacity; slot++)
        {
            Publish(mailbox, slot);
        }
        Assert.False(mailbox.TryBegin(8, mailbox.Generation, out _));

        mailbox.Close();
        Assert.Equal("0", reader.Receipt);
        Assert.True(reader.Frame.IsComplete);
        Assert.Null(mailbox.TryTake(4, mailbox.Generation));
        Assert.False(mailbox.TryBegin(5, mailbox.Generation, out _));
        Write(writer!.Frame);
        Assert.False(mailbox.Publish(writer, "after close"));
        BattleFrameMailbox<string> nextGeneration = new(false);
        Assert.Throws<InvalidOperationException>(() => nextGeneration.Return(reader));
        mailbox.Return(reader);
        Assert.False(reader.Frame.IsComplete);
    }

    [Fact]
    public void ReopeningClockAcceptsSlotZeroAndRefusesLateWorkFromBeforePause()
    {
        BattleFrameMailbox<string> mailbox = new(false);
        int previousGeneration = mailbox.Generation;
        Publish(mailbox, 1);
        var oldRead = Assert.IsType<BattleFrameMailbox<string>.Slot>(mailbox.TryTake(1, previousGeneration));
        Publish(mailbox, 3);
        Assert.True(mailbox.TryBegin(2, previousGeneration, out var oldWrite));

        mailbox.Invalidate();
        Write(oldWrite!.Frame);
        Assert.False(mailbox.Publish(oldWrite, "old write"));
        Assert.False(mailbox.TryBegin(4, previousGeneration, out _));
        Assert.Null(mailbox.TryTake(3, previousGeneration));
        Assert.Equal("1", oldRead.Receipt);
        mailbox.Return(oldRead);

        Publish(mailbox, 0);
        var firstNew = Assert.IsType<BattleFrameMailbox<string>.Slot>(mailbox.TryTake(0, mailbox.Generation));
        Assert.Equal("0", firstNew.Receipt);
        mailbox.Return(firstNew);
    }

    private static void Publish(BattleFrameMailbox<string> mailbox, int number)
    {
        Assert.True(mailbox.TryBegin(number, mailbox.Generation, out var slot));
        Write(slot!.Frame);
        Assert.True(mailbox.Publish(slot, number.ToString()));
    }

    private static void Write(ITriangleRenderer renderer)
    {
        renderer.Begin(1, 1, Vector4.Zero);
        renderer.Draw(default, default, default, default);
        renderer.End();
    }

    private sealed record LoggedDraw(TriangleVertex A, TriangleVertex B, TriangleVertex? C, TriangleMaterial Material);

    private sealed class EmptyResourceSource : IResourceSource
    {
        public ResourceSourceDescriptor Descriptor { get; } = new("empty", GameDataEdition.Classic, []);
        internal int Disposals { get; private set; }
        public ResourceContent? Find(ResourceKey key) => null;

        public void Dispose()
        {
            Disposals++;
        }
    }

    private sealed class RenderLog : ITriangleRenderer, ILineRenderer
    {
        internal List<LoggedDraw> Draws { get; } = [];
        internal (int, int, Vector4, float) Target { get; private set; }
        internal bool Completed { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float depth = 1)
        {
            Target = (width, height, clearColor, depth);
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Draws.Add(new(a, b, c, material));
        }

        public void DrawLine(in TriangleVertex a, in TriangleVertex b, in TriangleMaterial material)
        {
            Draws.Add(new(a, b, null, material));
        }

        public void End()
        {
            Completed = true;
        }
    }
}
