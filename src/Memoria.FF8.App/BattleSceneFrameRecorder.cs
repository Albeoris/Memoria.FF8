using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed class BattleSceneFrameRecorder : IDisposable
{
    private readonly BattleFrameMailbox<BattleSceneRecordedFrame> mailbox;
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    private ActiveTimeline? timeline;
    private BattleFrameMailbox<BattleSceneRecordedFrame>.Slot? reader;
    private string? unavailable;
    private BattleSceneRecordingBlock? blocked;
    private BattleSceneRecordedPhase? replayed;
    private int preparedFrame;
    private int sourceAlignmentEpoch = -1;
    private Task? retirement;
    private bool suspended;
    private long acquiredFrames;
    private long replayedFrames;
    private long unavailableDisplaySlots;
    private long unavailableSourceSlots;
    private long unavailableStorageSlots;
    private long expiredRecordings;
    private long openedResourceBytes;

    internal BattleSceneFrameRecorder(Func<BattleSceneFrameWindow?> latest, Func<BattleSceneRecordingResources> openResources, int width, int height, UiRect viewport, int displayRate, bool supportsNativePointAlternatePalette, long interpolationBuffer = 0)
    {
        mailbox = new(supportsNativePointAlternatePalette);
        worker = Task.Factory.StartNew(() => Prepare(latest, openResources, width, height, viewport, displayRate, interpolationBuffer), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    internal Task Closed => worker;
    internal string? Unavailable => Volatile.Read(ref unavailable);
    internal BattleSceneRecordingBlock? Blocked => Volatile.Read(ref blocked) is { } current && current.Generation == mailbox.Generation ? current : null;
    internal BattleSceneRecordingCounts Counts => new(Interlocked.Read(ref acquiredFrames), Interlocked.Read(ref replayedFrames), Interlocked.Read(ref unavailableDisplaySlots), Interlocked.Read(ref unavailableSourceSlots), Interlocked.Read(ref unavailableStorageSlots), Interlocked.Read(ref expiredRecordings), Interlocked.Read(ref openedResourceBytes));
    internal bool RejectedByDisplayFloor { get; private set; }
    internal bool HasPreparedFrame => Volatile.Read(ref preparedFrame) != 0;
    internal bool NeedsSourceAlignment => Volatile.Read(ref sourceAlignmentEpoch) == mailbox.Generation;

    internal bool TryAcquire(long now, BattleSceneRecordedPhase? minimum = null)
    {
        RejectedByDisplayFloor = false;
        ReleaseReserved();
        if (Volatile.Read(ref suspended) || Volatile.Read(ref timeline) is not { } current || Unavailable is not null || Blocked is not null)
        {
            return false;
        }
        long slot = current.Clock.SlotAt(now);
        if (slot < 0 || mailbox.TryTake(slot, current.Generation) is not { } candidate)
        {
            if (slot >= 0)
            {
                Interlocked.Increment(ref unavailableDisplaySlots);
            }
            return false;
        }
        BattleSceneRecordedPhase phase = candidate.Receipt!.Phase;
        RejectedByDisplayFloor = phase != replayed && minimum is { } displayed && phase.Position.CompareTo(displayed.Position) <= 0;
        if (phase == replayed || RejectedByDisplayFloor)
        {
            mailbox.Return(candidate);
            return false;
        }
        reader = candidate;
        Interlocked.Increment(ref acquiredFrames);
        return true;
    }

    internal bool TrySample(long deadline, BattleSceneFrameWindow window, [NotNullWhen(true)] out BattleSceneEndpoint? previous, [NotNullWhen(true)] out BattleSceneEndpoint? current, out float phase)
    {
        previous = current = null;
        phase = 0;
        if (Volatile.Read(ref suspended) || Volatile.Read(ref timeline) is not { } active || active.Generation != mailbox.Generation)
        {
            return false;
        }
        return active.Clock.TrySampleWindow(deadline, window, out previous, out current, out phase);
    }

    internal BattleSceneRecordedFrame? Replay(GpuTriangleRenderer gpu)
    {
        if (reader is not { Receipt: { } visual } acquired)
        {
            return null;
        }
        try
        {
            acquired.Frame.Replay(gpu, gpu);
            replayed = visual.Phase;
            Interlocked.Increment(ref replayedFrames);
            return visual;
        }
        finally
        {
            ReleaseReserved();
        }
    }

    internal void Suspend()
    {
        if (!Volatile.Read(ref suspended))
        {
            Volatile.Write(ref suspended, true);
            mailbox.Invalidate();
            ReleaseReserved();
            Volatile.Write(ref timeline, null);
            replayed = null;
        }
    }

    internal void Resume()
    {
        Volatile.Write(ref suspended, false);
    }

    internal Task CloseAsync()
    {
        if (retirement is null)
        {
            stop.Cancel();
            mailbox.Close();
            ReleaseReserved();
            retirement = FinishCloseAsync();
        }
        return retirement;
    }

    public void Dispose()
    {
        CloseAsync().GetAwaiter().GetResult();
    }

    private async Task FinishCloseAsync()
    {
        try
        {
            await worker.ConfigureAwait(false);
        }
        finally
        {
            stop.Dispose();
        }
    }

    private void ReleaseReserved()
    {
        if (reader is { } held)
        {
            reader = null;
            mailbox.Return(held);
        }
    }

    private void Prepare(Func<BattleSceneFrameWindow?> latest, Func<BattleSceneRecordingResources> openResources, int width, int height, UiRect viewport, int displayRate, long interpolationBuffer)
    {
        CancellationToken token = stop.Token;
        PixelBounds projection = ViewportLayout.Fit(320, 240, width, height);
        var area = BattleSceneVisibleArea.FromViewport(width, height, projection.X, projection.Y, projection.Width, projection.Height);
        using IDisposable visibleArea = BattleSceneVisibleArea.Begin(area);
        using PresentationPacer timer = new();
        try
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            using BattleSceneRecordingResources resources = openResources();
            Interlocked.Exchange(ref openedResourceBytes, GC.GetAllocatedBytesForCurrentThread() - before);
            BattleScenePresentation scene = resources.Scene;
            while (!token.IsCancellationRequested)
            {
                int epoch = mailbox.Generation;
                if (Volatile.Read(ref suspended))
                {
                    token.WaitHandle.WaitOne(PresentationTiming.SimulationStep);
                    continue;
                }
                if (Blocked is not null)
                {
                    token.WaitHandle.WaitOne(PresentationTiming.SimulationStep);
                    continue;
                }
                if (latest() is not { Previous: not null } opening)
                {
                    WaitForSource();
                    continue;
                }
                BattleFrameTimeline clock = new(opening.Current.Source.Callback, opening.Current.NativeDue, displayRate, opening.Current.StartingPhase, interpolationBuffer);
                Volatile.Write(ref timeline, new(clock, epoch));
                RecordTimeline(scene, clock, opening.Current.Source.Generation, opening.Current.Source.Callback, epoch);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception failure) when (failure is BattleFrameRecordingUnavailableException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Volatile.Write(ref unavailable, failure.Message);
        }
        finally
        {
            mailbox.Close();
        }

        void WaitForSource()
        {
            timer.WaitUntilDeadline(Stopwatch.GetTimestamp() + Math.Max(1, Stopwatch.Frequency / 2000), token);
        }

        bool IsCurrent(int epoch) => !Volatile.Read(ref suspended) && mailbox.Generation == epoch;

        void RecordTimeline(BattleScenePresentation scene, BattleFrameTimeline clock, object generation, long openingCallback, int epoch)
        {
            long lastPrepared = -1;
            long missingSince = 0;
            UiRect nativeViewport = new(viewport.X + projection.X * viewport.Width / width, viewport.Y + projection.Y * viewport.Height / height, projection.Width * viewport.Width / width, projection.Height * viewport.Height / height);
            for (long slot = Math.Max(0, clock.SlotAt(Stopwatch.GetTimestamp())); IsCurrent(epoch); slot++)
            {
                slot = Math.Max(slot, clock.SlotAt(Stopwatch.GetTimestamp()) - 1);
                BattleFrameSample frame = clock.At(slot);
                timer.WaitUntilDeadline(frame.PrepareAt, token);
                long expires = clock.At(slot + 1).Deadline;
                bool foundSource = false;
                bool startedRecording = false;
                while (IsCurrent(epoch) && Stopwatch.GetTimestamp() < expires)
                {
                    token.ThrowIfCancellationRequested();
                    BattleSceneFrameWindow? window = latest();
                    if (window is null)
                    {
                        WaitForSource();
                        continue;
                    }
                    if (!ReferenceEquals(window.Current.Source.Generation, generation))
                    {
                        if (!IsCurrent(epoch))
                        {
                            return;
                        }
                        throw new BattleFrameRecordingUnavailableException("The battle presentation generation changed.");
                    }
                    if (!window.TryGetInterval(frame.Callback, out BattleSceneEndpoint? previous, out BattleSceneEndpoint? current))
                    {
                        WaitForSource();
                        continue;
                    }
                    foundSource = true;
                    if (!mailbox.TryBegin(slot, epoch, out var writer))
                    {
                        WaitForSource();
                        continue;
                    }
                    startedRecording = true;
                    bool submitted = false;
                    try
                    {
                        if (current.Source.Prepared?.GuardianAnimationSkipPending != false || previous.Source.Prepared?.GuardianAnimationSkipPending != false)
                        {
                            throw new BattleFrameRecordingUnavailableException("The battle presentation requires the existing GPU target.", requiresLiveDevice: true);
                        }
                        if (lastPrepared != frame.Callback)
                        {
                            scene.PrimeFrame(previous.Source);
                            lastPrepared = frame.Callback;
                        }
                        scene.RecordFrame(current.Source, previous.Source, width, height, writer.Frame, frame.Phase);
                        if (scene.PresentedNativeFrame is not { } drawn || !writer.Frame.IsComplete)
                        {
                            throw new BattleFrameRecordingUnavailableException("The scene did not submit a complete ordered draw stream.");
                        }
                        if (IsCurrent(epoch) && Stopwatch.GetTimestamp() < expires)
                        {
                            var bounds = ImmutableArray.CreateBuilder<BattleSceneActorBounds>(drawn.Actors.Length);
                            foreach (NativeBattlePreparedActor actor in drawn.Actors)
                            {
                                if (scene.GetActorBounds(actor.Id, viewport) is UiRect location)
                                {
                                    bounds.Add(new(actor.Id, location));
                                }
                            }
                            long? next = scene.PresentedNextNativeCallback;
                            var phase = new BattleSceneRecordedPhase(drawn.Callback, drawn.Version, next, next is null ? null : current.Source.Prepared?.Version, scene.PresentedInterpolationAlpha);
                            bool accepted = mailbox.Publish(writer, new(current, phase, frame.Deadline, viewport, nativeViewport, drawn.DamageText, bounds.ToImmutable()));
                            submitted = true;
                            if (accepted)
                            {
                                Volatile.Write(ref preparedFrame, 1);
                            }
                            else if (IsCurrent(epoch) && !token.IsCancellationRequested)
                            {
                                Interlocked.Increment(ref expiredRecordings);
                            }
                        }
                        else if (IsCurrent(epoch))
                        {
                            Interlocked.Increment(ref expiredRecordings);
                        }
                    }
                    catch (BattleFrameRecordingUnavailableException) when (!IsCurrent(epoch))
                    {
                        return;
                    }
                    catch (BattleFrameRecordingUnavailableException failure) when (failure.RequiresLiveDevice)
                    {
                        Volatile.Write(ref blocked, new(epoch, frame.Callback, failure.Message));
                        return;
                    }
                    finally
                    {
                        if (!submitted)
                        {
                            mailbox.Discard(writer);
                        }
                    }
                    break;
                }
                if (foundSource)
                {
                    missingSince = 0;
                    Interlocked.CompareExchange(ref sourceAlignmentEpoch, -1, epoch);
                }
                if (!startedRecording && IsCurrent(epoch))
                {
                    if (foundSource)
                    {
                        Interlocked.Increment(ref unavailableStorageSlots);
                    }
                    else
                    {
                        Interlocked.Increment(ref unavailableSourceSlots);
                        missingSince = missingSince == 0 ? frame.Deadline : missingSince;
                        if (latest() is { } currentWindow && BattleFrameTimeline.NeedsSourceAlignment(currentWindow, openingCallback, frame.Callback, expires - missingSince))
                        {
                            Volatile.Write(ref sourceAlignmentEpoch, epoch);
                        }
                    }
                }
            }
        }
    }

    private sealed record ActiveTimeline(BattleFrameTimeline Clock, int Generation);
}

internal sealed record BattleSceneEndpoint(BattleScenePresentation.FrameSource Source, long NativeDue, long AuthorityUpdate)
{
    internal float? StartingPhase { get; init; }
}

internal readonly record struct BattleSceneRecordingCounts(long Acquired, long Replayed, long DisplayMisses, long SourceMisses, long StorageMisses, long LateRecordings, long ResourceOpenAllocatedBytes);

internal sealed record BattleSceneRecordingBlock(int Generation, long Callback, string Reason);

internal sealed record BattleSceneFrameWindow(BattleSceneEndpoint? Oldest, BattleSceneEndpoint? Previous, BattleSceneEndpoint Current)
{
    internal bool TryGetInterval(long callback, [NotNullWhen(true)] out BattleSceneEndpoint? previous, [NotNullWhen(true)] out BattleSceneEndpoint? current)
    {
        (previous, current) = callback == Current.Source.Callback ? (Previous, Current)
            : callback == Previous?.Source.Callback ? (Oldest, Previous)
            : (null, null);
        return previous is not null && current is not null && current.Source.Callback == previous.Source.Callback + 1 && ReferenceEquals(current.Source.Generation, previous.Source.Generation);
    }
}

internal readonly record struct BattleSceneRecordedPhase(long Earlier, long EarlierVersion, long? Following, long? FollowingVersion, float Alpha)
{
    internal (long Callback, float Phase) Position => Alpha >= 1 && Following is long next ? (next, 0) : (Earlier, Alpha);
}
internal readonly record struct BattleSceneActorBounds(string Actor, UiRect Bounds);

internal sealed record BattleSceneRecordedFrame(BattleSceneEndpoint Endpoint, BattleSceneRecordedPhase Phase, long ScheduledAt, UiRect Viewport, UiRect NativeViewport, ImmutableArray<NativeBattleDamageTextDraw> DamageText, ImmutableArray<BattleSceneActorBounds> Actors)
{
    internal UiRect? GetActorBounds(string actor)
    {
        foreach (BattleSceneActorBounds found in Actors)
        {
            if (found.Actor == actor)
            {
                return found.Bounds;
            }
        }
        return null;
    }

    internal void DrawDamage(IUiCanvas canvas)
    {
        if (DamageText.IsDefaultOrEmpty)
        {
            return;
        }
        canvas.PushClip(Viewport);
        try
        {
            BattleDamageTextPresentation.Draw(DamageText, canvas, NativeViewport);
        }
        finally
        {
            canvas.PopClip();
        }
    }
}
