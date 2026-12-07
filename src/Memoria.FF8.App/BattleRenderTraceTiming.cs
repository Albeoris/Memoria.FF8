using System.Diagnostics;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal enum BattleRenderTracePhase
{
    Preparation,
    Resources,
    Replay,
    RasterBegin,
    RasterSubmit,
    TextureUpload,
    Readback,
    RasterEnd
}

internal enum BattleRenderTracePath
{
    None,
    Blank,
    Reused,
    Replay,
    Interpolated,
    Recorded
}

internal struct BattleRenderTraceFrame
{
    internal int? StageId;
    internal int Width;
    internal int Height;
    internal int Samples;
    internal int SampleRequest;
    internal BattleRenderTracePath Path;
    internal long Preparation;
    internal long Resources;
    internal long Replay;
    internal long RasterBegin;
    internal long RasterSubmit;
    internal long TextureUpload;
    internal long Readback;
    internal long RasterEnd;
    internal GpuTriangleBatchMetrics Batches;
    internal long VertexUploadBytes;
    internal long TextureUploadCount;
    internal long TextureUploadBytes;
    internal long TextureCacheBytes;
    internal long TextureCacheBudget;
    internal long ReadbackCount;
    internal long ReadbackBytes;
    internal ulong? RenderThreadCycles;
}

internal sealed class BattleRenderTraceTiming
{
    internal BattleRenderTraceFrame Frame;
    internal BattleTextureTrace Textures { get; } = new();

    internal Scope Measure(BattleRenderTracePhase phase) => new(this, phase, Stopwatch.GetTimestamp());

    internal BattleRenderTraceFrame CompleteFrame()
    {
        BattleRenderTraceFrame complete = Frame;
        Frame = default;
        return complete;
    }

    private void Record(BattleRenderTracePhase phase, long elapsed)
    {
        switch (phase)
        {
            case BattleRenderTracePhase.Preparation:
                Frame.Preparation += elapsed;
                break;
            case BattleRenderTracePhase.Resources:
                Frame.Resources += elapsed;
                break;
            case BattleRenderTracePhase.Replay:
                Frame.Replay += elapsed;
                break;
            case BattleRenderTracePhase.RasterBegin:
                Frame.RasterBegin += elapsed;
                break;
            case BattleRenderTracePhase.RasterSubmit:
                Frame.RasterSubmit += elapsed;
                break;
            case BattleRenderTracePhase.TextureUpload:
                Frame.TextureUpload += elapsed;
                break;
            case BattleRenderTracePhase.Readback:
                Frame.Readback += elapsed;
                break;
            case BattleRenderTracePhase.RasterEnd:
                Frame.RasterEnd += elapsed;
                break;
        }
    }

    internal readonly struct Scope(BattleRenderTraceTiming owner, BattleRenderTracePhase phase, long started) : IDisposable
    {
        public void Dispose()
        {
            owner?.Record(phase, Stopwatch.GetTimestamp() - started);
        }
    }
}
