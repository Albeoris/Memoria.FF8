using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleWaterExecutionFields;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics) ExecuteNativeCinematicCapture96(NativeBattleWaterExecutionFrame frame, NativeBattleWaterScriptProgram program, NativeBattleGraphicsState graphics)
    {
        NativeBattleCinematicCapture96Services services = new(_ => Process().Buffer80 ?? throw new NotSupportedException("Native cinematic capture requires its retained draw buffer."), (_, buffer) =>
        {
            NativeSoftwareDrawingEnvironmentBuffers environments = Process().Software?.EnvironmentBuffers ?? throw new NotSupportedException("Native cinematic capture requires its actual current draw environment.");
            return buffer == 0 ? environments.Buffer0 : environments.Buffer1;
        }, Append) { ReadSceneCapture = (_, buffer, environment, x, y) => ReadNativeCinematicSceneCopy(ref graphics, buffer, environment, x, y) };
        frame = NativeBattleCinematicCapture96.Execute(frame, program, services);
        return (frame, graphics);

        NativeBattlePrimitiveProcess Process() => RequireWaterMemory().PrimitiveProcess ?? throw new NotSupportedException("Native cinematic capture requires its retained primitive process.");

        NativeBattleWaterExecutionFrame Append(NativeBattleWaterExecutionFrame current, uint output, uint ordering, NativeBattleGfGeometryBatch batch)
        {
            int bucket = OtBucket(ordering);
            batch = batch with { Attempts = batch.Attempts.Select(attempt => attempt.Primitive is { } primitive ? attempt with { Primitive = primitive with { Bucket = bucket } } : attempt).ToImmutableArray() };
            NativeBattleEffectMemory memory = RequireWaterMemory() with { Arena = current.Arena, ScriptedEffects = current.Core };
            NativeBattlePrimitiveFrame primitiveFrame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native cinematic capture requires its current ordering table.");
            NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native cinematic capture requires its COMMON packet owner.");
            if (process.ByteCursor != output)
            {
                throw new InvalidDataException("Native cinematic capture output disagrees with its current COMMON packet cursor.");
            }
            NativeBattleCommonPacketWrite written = NativeBattleCommonPacketArena.Append(process, primitiveFrame.Pending, batch);
            memory = memory with { PrimitiveProcess = written.Process };
            graphics = graphics with { PrimitiveFrame = primitiveFrame with { Pending = written.Ordering } };
            NativeEffectMemory = memory;
            return current with { Arena = memory.Arena!, Core = memory.ScriptedEffects! };
        }
    }

    private NativeBattleSceneCapture? ReadNativeCinematicSceneCopy(ref NativeBattleGraphicsState graphics, byte buffer, ImmutableArray<byte> environment, int destinationX, int destinationY)
    {
        if (!BattleSceneVisibleArea.IsScoped)
        {
            return null;
        }
        long? sourceId = graphics.PrimitiveFrame?.SceneSources is { } sources && !sources.IsDefault && sources.Length == 2 ? sources[buffer] : null;
        NativeBattleSceneReplaySource? source = null;
        if (sourceId is long id && graphics.PrimitiveFrame?.SceneReplaySources is { } pool)
        {
            pool.TryGetValue(id, out source);
        }
        if (source is null || !source.DrawingEnvironment.AsSpan().SequenceEqual(environment.AsSpan()) ||
            source.CapturedWords is not null && (source.Callback != graphics.Callback || source.Buffer != buffer))
        {
            if (graphics.PrimitiveFrame is { } frame && NativeBattleHostSceneDraw.Capture(this, graphics.Callback, buffer, environment) is { } pixels)
            {
                if (pixels.IsDefault || pixels.Length != NativeBattleSceneReplaySource.WordWidth * NativeBattleSceneReplaySource.WordHeight)
                {
                    throw new InvalidDataException("A completed host draw must include every word in the native scene.");
                }
                sourceId = frame.NextSceneReplaySourceId ?? checked((frame.SceneReplaySources?.Keys.DefaultIfEmpty(0).Max() ?? 0) + 1);
                source = new(new([], []), NativeBattleEffectTextureState.FromColdProcess(), BattleSceneVisibleArea.Current)
                {
                    Callback = graphics.Callback,
                    Buffer = buffer,
                    DrawingEnvironment = environment,
                    CapturedWords = pixels
                };
                graphics = graphics with
                {
                    PrimitiveFrame = frame with
                    {
                        SceneSources = (frame.SceneSources ?? [null, null]).SetItem(buffer, sourceId),
                        SceneReplaySources = (frame.SceneReplaySources ?? ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty).Add(sourceId.Value, source),
                        NextSceneReplaySourceId = checked(sourceId.Value + 1)
                    }
                };
            }
            else if (NativeBattleHostSceneDraw.IsBoundTo(this) || BattleSceneVisibleArea.Current != BattleSceneVisibleArea.Native)
            {
                throw new NotSupportedException("A widened display copy requires the completed source draw for its exact drawing environment.");
            }
            else
            {
                return null;
            }
        }
        return new(source.VisibleArea, NativeBattleSceneCaptureKind.Copy)
        {
            X = destinationX,
            Y = destinationY,
            Height = 224,
            PaddingBottom = 8,
            ReplaySourceId = sourceId,
            CopySourceX = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(environment.AsSpan()),
            CopySourceY = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(environment.AsSpan().Slice(2))
        };
    }
}
