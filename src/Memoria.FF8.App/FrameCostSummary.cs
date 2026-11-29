using System.Diagnostics;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class FrameCostSummary(string path)
{
    internal const int RankingCapacity = 12;
    internal const int ContextCapacity = 128;
    private static readonly long SlowThreshold = (Stopwatch.Frequency + 59) / 60;
    private static readonly long PublishInterval = Stopwatch.Frequency * 5;
    private readonly PriorityQueue<FrameCost, long> updates = new(RankingCapacity);
    private readonly PriorityQueue<FrameCost, long> draws = new(RankingCapacity);
    private readonly Dictionary<Context, ContextCost> contexts = new(ContextCapacity);
    private long frames;
    private long slowFrames;
    private long untrackedSlowFrames;
    private long nextPublish;
    internal Task LastPublication { get; private set; } = Task.CompletedTask;

    internal static FrameCostSummary? FromEnvironment()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_DIAGNOSTIC_FRAME_COST_SUMMARY");
        return string.IsNullOrWhiteSpace(path) ? null : new(path);
    }

    internal void Presented(long presentEnd, in DiagnosticHostFramePhases phases, SceneKind scene, int? field, BattleSession? battle)
    {
        frames++;
        long total = phases.Update + phases.Draw;
        if (total >= SlowThreshold)
        {
            slowFrames++;
            var graphics = battle?.Presentation?.Graphics;
            ushort? effect = graphics?.OriginalEffect?.RequestedEffect;
            var context = new Context(scene, field, battle?.EncounterId, effect);
            AddContext(context, total);
            bool rankUpdate = Qualifies(updates, phases.Update);
            bool rankDraw = Qualifies(draws, phases.Draw);
            if (rankUpdate || rankDraw)
            {
                var sample = new FrameCost(frames, context, battle?.Frame, graphics?.Callback, ReadEnemyModels(battle), phases);
                if (rankUpdate)
                {
                    AddRanked(updates, sample, phases.Update);
                }
                if (rankDraw)
                {
                    AddRanked(draws, sample, phases.Draw);
                }
            }
        }

        if (presentEnd >= nextPublish && LastPublication.IsCompleted)
        {
            nextPublish = presentEnd + PublishInterval;
            var report = new
            {
                Version = 1,
                PresentedFrames = frames,
                SlowThresholdMilliseconds = Ms(SlowThreshold),
                SlowFrames = slowFrames,
                TrackedContexts = contexts.Count,
                UntrackedSlowFrames = untrackedSlowFrames,
                Updates = ReadRanking(updates),
                Draws = ReadRanking(draws),
                Contexts = contexts.OrderByDescending(pair => pair.Value.Total).Take(RankingCapacity).Select(pair => new
                {
                    Scene = pair.Key.Scene.ToString(),
                    Field = pair.Key.Field,
                    Formation = pair.Key.Formation,
                    RequestedNativeEffect = pair.Key.Effect,
                    SlowFrames = pair.Value.Frames,
                    SlowUpdateDrawTotalMilliseconds = Ms(pair.Value.Total),
                    WorstUpdateDrawMilliseconds = Ms(pair.Value.Worst)
                }).ToArray()
            };
            LastPublication = Task.Run(() => Publish(report));
        }
    }

    private void AddContext(Context context, long total)
    {
        if (contexts.TryGetValue(context, out ContextCost previous))
        {
            contexts[context] = new ContextCost(previous.Frames + 1, previous.Total + total, Math.Max(previous.Worst, total));
        }
        else if (contexts.Count < ContextCapacity)
        {
            contexts.Add(context, new ContextCost(1, total, total));
        }
        else
        {
            untrackedSlowFrames++;
        }
    }

    private static int[] ReadEnemyModels(BattleSession? battle)
    {
        if (battle is null)
        {
            return [];
        }
        Span<int> models = stackalloc int[16];
        int count = 0;
        for (int index = 0; index < battle.Combatants.Count && count < models.Length; index++)
        {
            BattleCombatant combatant = battle.Combatants[index];
            if (!combatant.IsPlayer && !combatant.Hidden && !models[..count].Contains(combatant.ModelId))
            {
                models[count++] = combatant.ModelId;
            }
        }
        return models[..count].ToArray();
    }

    private static bool Qualifies(PriorityQueue<FrameCost, long> ranking, long ticks)
    {
        return ticks > 0 && (ranking.Count < RankingCapacity || ranking.TryPeek(out _, out long minimum) && ticks > minimum);
    }

    private static void AddRanked(PriorityQueue<FrameCost, long> ranking, FrameCost sample, long ticks)
    {
        if (ranking.Count == RankingCapacity)
        {
            ranking.DequeueEnqueue(sample, ticks);
        }
        else
        {
            ranking.Enqueue(sample, ticks);
        }
    }

    private static object[] ReadRanking(PriorityQueue<FrameCost, long> ranking)
    {
        return ranking.UnorderedItems.OrderByDescending(item => item.Priority).ThenBy(item => item.Element.Frame).Select(item =>
        {
            FrameCost frame = item.Element;
            DiagnosticHostFramePhases phases = frame.Phases;
            DiagnosticNativeFramePhases native = phases.Native;
            return new
            {
                frame.Frame,
                Scene = frame.Context.Scene.ToString(),
                frame.Context.Field,
                frame.Context.Formation,
                RequestedNativeEffect = frame.Context.Effect,
                frame.BattleFrame,
                frame.NativeCallback,
                frame.UnhiddenEnemyModels,
                UpdateMilliseconds = Ms(phases.Update),
                DrawMilliseconds = Ms(phases.Draw),
                SceneUpdateMilliseconds = Ms(phases.SceneUpdate),
                SceneRenderMilliseconds = Ms(phases.SceneRender),
                BattlePresentationUpdateMilliseconds = Ms(phases.BattlePresentationUpdate),
                BattleSceneRenderMilliseconds = Ms(phases.BattleSceneRender),
                NativeCallbacks = native.Callbacks,
                NativeMilliseconds = new
                {
                    Setup = Ms(native.Setup),
                    RequestsAndEffects = Ms(native.RequestsAndEffects),
                    PacketsContactsAndStatus = Ms(native.PacketsContactsAndStatus),
                    Models = Ms(native.Models),
                    StageAndProducerCommit = Ms(native.StageAndProducerCommit),
                    CameraAndSound = Ms(native.CameraAndSound),
                    OrderingExecution = Ms(native.OrderingExecution),
                    RenderTail = Ms(native.RenderTail),
                    SceneReplay = Ms(native.SceneReplay),
                    Completion = Ms(native.Completion)
                }
            };
        }).ToArray();
    }

    private void Publish(object report)
    {
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(report));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine($"Frame cost summary: {failure.Message}");
        }
    }

    private static double Ms(long ticks) => ticks * (1000d / Stopwatch.Frequency);

    private readonly record struct Context(SceneKind Scene, int? Field, int? Formation, ushort? Effect);
    private readonly record struct ContextCost(long Frames, long Total, long Worst);
    private readonly record struct FrameCost(long Frame, Context Context, long? BattleFrame, long? NativeCallback, int[] UnhiddenEnemyModels, DiagnosticHostFramePhases Phases);
}
