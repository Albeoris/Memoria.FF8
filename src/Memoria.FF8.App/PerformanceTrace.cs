using System.Diagnostics;
using System.Globalization;
using System.Text;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal readonly record struct BattleTraceContext(long? Callback, BattleAbility? Ability, int? ActionId, byte? Command, byte? GraphicMagicId, ushort? RequestedEffect)
{
    internal static BattleTraceContext Capture(BattleSession? battle)
    {
        BattleActionPresentation? action = battle?.ActiveAction;
        return new(battle?.PreparedPresentation?.Callback, action?.Ability, action?.ActionId, action?.NativeQueuedCommand, action?.NativeGraphic?.MagicId, battle?.Presentation?.NativeGraphics?.OriginalEffect?.RequestedEffect);
    }
}

/// <summary>Game-thread capture of consecutive presented frames. Subphase timings are inclusive wall times.</summary>
internal sealed class PerformanceTrace
{
    private const string CollectionHeader = ",process_allocated_bytes,gc_index,gc_generation,gc_concurrent,gc_compacted,gc_promoted_bytes,gc_committed_bytes,gc_heap_bytes,gc_fragmented_bytes,gc_live_bytes,gc_memory_load_bytes,gc_high_memory_threshold_bytes,gc_pinned_objects,gc_first_pause_ms,gc_second_pause_ms,gc_loh_bytes,gc_poh_bytes";
    private static readonly int CollectionDetailColumns = CollectionHeader.AsSpan().Count(',') - 1;
    private const string Header =
        "frame,elapsed_ms,scene,field_id,encounter_id,interval_ms,update_ms,scene_update_ms,battle_presentation_update_ms,draw_ms,scene_render_ms,post_present_ms,present_ms,pacing_wait_ms,software_limit_fps,game_thread_allocated_bytes,gc0_total,gc1_total,gc2_total,gc_pause_ms," +
        "battle_callbacks,battle_setup_ms,battle_requests_effects_ms,battle_packets_contacts_status_ms,battle_models_ms,battle_stage_commit_ms,battle_camera_sound_ms,battle_ordering_ms,battle_render_tail_ms,battle_scene_replay_ms,battle_completion_ms," +
        "battle_render_path,battle_stage_id,battle_target_width,battle_target_height,battle_target_msaa,battle_render_prepare_ms,battle_render_resources_ms,battle_render_replay_ms,battle_raster_begin_ms,battle_raster_submit_ms,battle_raster_texture_upload_ms,battle_raster_readback_ms,battle_raster_end_ms," +
        "battle_gpu_draws,battle_gpu_vertices,battle_vertex_uploads,battle_vertex_upload_bytes,battle_texture_uploads,battle_texture_upload_bytes,battle_readbacks,battle_readback_bytes,battle_draws_texture_capacity,battle_draws_material_change,battle_draws_primitive_change,battle_draws_vertex_capacity,battle_draws_capture,battle_draws_end,battle_draws_other," +
        "battle_gpu_source_frame,battle_gpu_ms,battle_gpu_timing_status,battle_gpu_samples_skipped,battle_render_thread_cycles,battle_texture_decode_ms,battle_texture_decodes,battle_texture_decoded_pixels,battle_model_replace_ms,battle_model_replace_calls,battle_model_replace_images,battle_model_replace_pixels,battle_effect_replace_ms,battle_texture_cache_bytes,battle_texture_cache_budget_bytes,battle_target_msaa_requested,battle_native_worker_ms,battle_native_worker_allocated_bytes" +
        CollectionHeader +
        ",field_departure_ms,field_allocation_ms,field_prepared_count,field_unprepared_count,battle_return_ms,battle_field_registration_ms" +
        ",field_departure_bytes,field_allocation_bytes,battle_return_bytes,battle_field_registration_bytes,scene_update_bytes,scene_render_bytes" +
        ",battle_setup_bytes,battle_requests_effects_bytes,battle_packets_contacts_status_bytes,battle_models_bytes,battle_stage_commit_bytes,battle_camera_sound_bytes,battle_ordering_bytes,battle_render_tail_bytes,battle_scene_replay_bytes,battle_completion_bytes" +
        ",battle_callback,battle_ability,battle_action_id,battle_command,battle_graphic_magic_id,battle_requested_effect,game_thread_cycles,process_working_set_bytes";
    private readonly StringBuilder row = new(512);
    private StreamWriter? writer;
    private long previousPresent;
    private long firstPresent;
    private long previousAllocation;
    private uint? previousThread;
    private ulong previousCycles;
    private long nextMemorySample;
    private long previousProcessAllocation;
    private int previousGc0;
    private int previousGc2;
    private long lastEphemeral;
    private long lastBackground;
    private long lastFullBlocking;
    private TimeSpan previousGcPause;
    private long previousPacingWaitTicks;
    private long nextFlush;
    private long frames;
    private long finalizedBytes;

    internal bool IsRecording => writer is not null;
    internal string? FilePath { get; private set; }
    internal long BytesWritten => writer?.BaseStream.Position ?? finalizedBytes;
    internal string? Error { get; private set; }
    internal long NextFrameNumber => firstPresent == 0 ? 0 : frames + 1;
    internal BattleRenderTraceTiming BattleRender { get; } = new();

    internal bool Start(string directory)
    {
        if (IsRecording)
        {
            return false;
        }

        Error = null;
        FilePath = null;
        finalizedBytes = 0;
        firstPresent = 0;
        frames = 0;
        BattleRender.CompleteFrame();
        BattleRender.Textures.Reset();
        try
        {
            Directory.CreateDirectory(directory);
            string name = $"performance-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.csv";
            string path = Path.GetFullPath(Path.Combine(directory, name));
            FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, bufferSize: 1);
            writer = new StreamWriter(stream, new UTF8Encoding(false), 8192);
            FilePath = path;
            writer.WriteLine(Header);
            Flush(Stopwatch.GetTimestamp());
            return true;
        }
        catch (Exception failure) when (IsFileFailure(failure))
        {
            Error = failure.Message;
            Stop();
            return false;
        }
    }

    internal void Presented(string scene, int? fieldId, int? encounterId, long presentBegin, long presentEnd, PresentationPacerObservation pacer, in DiagnosticHostFramePhases phases, BattleTraceContext battle = default)
    {
        if (writer is null)
        {
            return;
        }

        bool hasCycles = DiagnosticThreadCycleCounter.TryRead(out uint thread, out ulong cycles);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long processAllocation = GC.GetTotalAllocatedBytes(precise: false);
        int gc0 = GC.CollectionCount(0);
        int gc1 = GC.CollectionCount(1);
        int gc2 = GC.CollectionCount(2);
        TimeSpan gcPause = GC.GetTotalPauseDuration();
        BattleRenderTraceFrame render = BattleRender.CompleteFrame();
        if (firstPresent == 0)
        {
            firstPresent = presentEnd;
            nextMemorySample = presentEnd;
            lastEphemeral = GC.GetGCMemoryInfo(GCKind.Ephemeral).Index;
            lastBackground = GC.GetGCMemoryInfo(GCKind.Background).Index;
            lastFullBlocking = GC.GetGCMemoryInfo(GCKind.FullBlocking).Index;
        }
        else
        {
            DiagnosticNativeFramePhases native = phases.Native;
            long sceneRender = phases.SceneRender + phases.BattleSceneRender;
            frames++;
            try
            {
                row.Clear();
                row.Append(CultureInfo.InvariantCulture, $"{frames},{Ms(presentEnd - firstPresent):F3},{scene},{fieldId},{encounterId}");
                row.Append(CultureInfo.InvariantCulture, $",{Ms(presentEnd - previousPresent):F3},{Ms(phases.Update):F3},{Ms(phases.SceneUpdate):F3},{Ms(phases.BattlePresentationUpdate):F3},{Ms(phases.Draw):F3},{Ms(sceneRender):F3}");
                row.Append(CultureInfo.InvariantCulture, $",{Ms(phases.PostPresent):F3},{Ms(presentEnd - presentBegin):F3},{Ms(pacer.PacingWaitTicks - previousPacingWaitTicks):F3},{pacer.FrameLimit},{allocated - previousAllocation}");
                row.Append(CultureInfo.InvariantCulture, $",{gc0},{gc1},{gc2},{(gcPause - previousGcPause).TotalMilliseconds:F3},{native.Callbacks}");
                row.Append(CultureInfo.InvariantCulture, $",{Ms(native.Setup):F3},{Ms(native.RequestsAndEffects):F3},{Ms(native.PacketsContactsAndStatus):F3},{Ms(native.Models):F3},{Ms(native.StageAndProducerCommit):F3}");
                row.Append(CultureInfo.InvariantCulture, $",{Ms(native.CameraAndSound):F3},{Ms(native.OrderingExecution):F3},{Ms(native.RenderTail):F3},{Ms(native.SceneReplay):F3},{Ms(native.Completion):F3}");
                row.Append(CultureInfo.InvariantCulture, $",{render.Path},{render.StageId},{render.Width},{render.Height},{render.Samples},{Ms(render.Preparation):F3},{Ms(render.Resources):F3},{Ms(render.Replay):F3}");
                row.Append(CultureInfo.InvariantCulture, $",{Ms(render.RasterBegin):F3},{Ms(render.RasterSubmit):F3},{Ms(render.TextureUpload):F3},{Ms(render.Readback):F3},{Ms(render.RasterEnd):F3}");
                GpuTriangleBatchMetrics batches = render.Batches;
                row.Append(CultureInfo.InvariantCulture, $",{batches.Draws},{batches.Vertices},{batches.VertexUploads},{render.VertexUploadBytes},{render.TextureUploadCount},{render.TextureUploadBytes},{render.ReadbackCount},{render.ReadbackBytes}");
                row.Append(CultureInfo.InvariantCulture, $",{batches.TextureCapacity},{batches.MaterialChanges},{batches.PrimitiveKindChanges},{batches.Capacity},{batches.Capture},{batches.End},{batches.Other}");
                // Preserve the published column layout for existing trace readers.
                row.Append(",,,unsupported,0");
                BattleTextureTrace textures = BattleRender.Textures;
                row.Append(CultureInfo.InvariantCulture, $",{render.RenderThreadCycles},{Ms(textures.DecodeTicks):F3},{textures.Decodes},{textures.DecodedPixels},{Ms(textures.ModelReplacementTicks):F3},{textures.ModelReplacementCalls},{textures.ModelReplacementImages},{textures.ModelReplacementPixels},{Ms(textures.EffectReplacementTicks):F3}");
                row.Append(CultureInfo.InvariantCulture, $",{render.TextureCacheBytes},{render.TextureCacheBudget},{render.SampleRequest},{Ms(phases.BattleNativeWorker):F3},{phases.BattleNativeWorkerAllocatedBytes}");
                AppendCollectionDiagnostics(processAllocation, gc0, gc2, gcPause != previousGcPause || presentEnd >= nextFlush);
                row.Append(CultureInfo.InvariantCulture, $",{Ms(phases.FieldDeparture):F3},{Ms(phases.FieldAllocation):F3},{phases.PreparedFields},{phases.ColdFields},{Ms(phases.BattleReturn):F3},{Ms(phases.BattleFieldRegistration):F3}");
                row.Append(CultureInfo.InvariantCulture, $",{phases.FieldDepartureBytes},{phases.FieldAllocationBytes},{phases.BattleReturnBytes},{phases.BattleFieldRegistrationBytes},{phases.SceneUpdateBytes},{phases.SceneRenderBytes}");
                DiagnosticNativeFramePhases bytes = phases.NativeAllocations;
                row.Append(CultureInfo.InvariantCulture, $",{bytes.Setup},{bytes.RequestsAndEffects},{bytes.PacketsContactsAndStatus},{bytes.Models},{bytes.StageAndProducerCommit},{bytes.CameraAndSound},{bytes.OrderingExecution},{bytes.RenderTail},{bytes.SceneReplay},{bytes.Completion}");
                row.Append(CultureInfo.InvariantCulture, $",{battle.Callback},{(int?)battle.Ability},{battle.ActionId},{battle.Command},{battle.GraphicMagicId},{battle.RequestedEffect}");
                row.Append(',');
                if (hasCycles && thread == previousThread && cycles >= previousCycles)
                {
                    row.Append(CultureInfo.InvariantCulture, $"{cycles - previousCycles}");
                }
                row.Append(',');
                if (presentEnd >= nextMemorySample || gc0 != previousGc0 || gcPause != previousGcPause)
                {
                    long workingSet = Environment.WorkingSet;
                    if (workingSet > 0)
                    {
                        row.Append(CultureInfo.InvariantCulture, $"{workingSet}");
                    }
                    nextMemorySample = presentEnd + Stopwatch.Frequency;
                }
                writer.WriteLine(row);
                if (presentEnd >= nextFlush)
                {
                    Flush(presentEnd);
                }
            }
            catch (Exception failure) when (IsFileFailure(failure))
            {
                Error = failure.Message;
                Stop();
            }
        }
        BattleRender.Textures.Reset();
        previousThread = hasCycles ? thread : null;
        previousCycles = cycles;
        previousAllocation = allocated;
        previousProcessAllocation = processAllocation;
        previousGc0 = gc0;
        previousGc2 = gc2;
        previousGcPause = gcPause;
        previousPresent = presentEnd;
        previousPacingWaitTicks = pacer.PacingWaitTicks;
    }

    private void AppendCollectionDiagnostics(long processAllocation, int gc0, int gc2, bool checkBackground)
    {
        row.Append(CultureInfo.InvariantCulture, $",{processAllocation - previousProcessAllocation}");
        GCMemoryInfo? completed = null;
        if (gc0 != previousGc0)
        {
            Observe(GCKind.Ephemeral, ref lastEphemeral);
        }
        // A background collection can finish after its count changes, even after a newer ephemeral GC.
        // Check for completion on pause changes and at the existing timed flush, without polling every frame.
        if (gc2 != previousGc2 || checkBackground)
        {
            Observe(GCKind.Background, ref lastBackground);
        }
        if (gc2 != previousGc2)
        {
            Observe(GCKind.FullBlocking, ref lastFullBlocking);
        }
        if (completed is not { } info)
        {
            row.Append(',', CollectionDetailColumns);
            return;
        }

        row.Append(CultureInfo.InvariantCulture, $",{info.Index},{info.Generation},{info.Concurrent},{info.Compacted},{info.PromotedBytes},{info.TotalCommittedBytes}");
        row.Append(CultureInfo.InvariantCulture, $",{info.HeapSizeBytes},{info.FragmentedBytes},{info.HeapSizeBytes - info.FragmentedBytes},{info.MemoryLoadBytes},{info.HighMemoryLoadThresholdBytes},{info.PinnedObjectsCount}");
        ReadOnlySpan<TimeSpan> pauses = info.PauseDurations;
        for (int index = 0; index < 2; index++)
        {
            row.Append(',');
            if (index < pauses.Length)
            {
                row.Append(CultureInfo.InvariantCulture, $"{pauses[index].TotalMilliseconds:F3}");
            }
        }
        ReadOnlySpan<GCGenerationInfo> generations = info.GenerationInfo;
        for (int index = 3; index <= 4; index++)
        {
            row.Append(',');
            if (index < generations.Length)
            {
                row.Append(CultureInfo.InvariantCulture, $"{generations[index].SizeAfterBytes}");
            }
        }

        void Observe(GCKind kind, ref long lastIndex)
        {
            GCMemoryInfo current = GC.GetGCMemoryInfo(kind);
            if (current.Index > lastIndex)
            {
                lastIndex = current.Index;
                completed = current;
            }
        }
    }

    internal void Stop()
    {
        StreamWriter? active = writer;
        if (active is null)
        {
            return;
        }
        finalizedBytes = active.BaseStream.Position;
        writer = null;
        try
        {
            using (active)
            {
                active.Flush();
                finalizedBytes = active.BaseStream.Position;
            }
        }
        catch (Exception failure) when (IsFileFailure(failure))
        {
            Error ??= failure.Message;
        }
    }

    private void Flush(long now)
    {
        writer!.Flush();
        nextFlush = now + Stopwatch.Frequency / 4;
    }

    private static bool IsFileFailure(Exception failure) => failure is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
    private static double Ms(long ticks) => ticks * (1000d / Stopwatch.Frequency);
}
