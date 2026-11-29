using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

internal static class BattleTurnClockTestFixture
{
    internal static BattleSession Create(params BattleCombatantDefinition[] actors)
    {
        return Create([], actors);
    }

    internal static BattleSession Create(BattleNativeAction[] nativeActions, BattleCombatantDefinition[] actors)
    {
        return Create(new() { Combatants = actors, NativeActions = nativeActions }, BattleAtbMode.TurnBased);
    }

    internal static BattleSession Create(BattleDefinition definition, BattleAtbMode mode)
    {
        int sceneSlot = 0;
        definition = definition with
        {
            Combatants = definition.Combatants.Select(actor => actor.IsPlayer ? actor : actor with { SceneSlot = sceneSlot++, Information246 = 0 }).ToArray(),
            NativeClockRules = definition.NativeClockRules ?? new(5),
            NativeBattleSpeed = definition.NativeBattleSpeed ?? 0,
            NativeSavedOptions = definition.NativeSavedOptions ?? 0x00020001,
            NativeInputButtonMap = definition.NativeInputButtonMap.IsDefaultOrEmpty ? [.. Enumerable.Range(1, 12).Select(value => (byte)value)] : definition.NativeInputButtonMap,
            NativeMessageSpeed = definition.NativeMessageSpeed ?? 1,
            NativeCommandSequences = definition.NativeCommandSequences.IsDefaultOrEmpty ? NativeBattleCommandSequenceFixture.Values : definition.NativeCommandSequences,
            StageId = 0,
            NativeStageSource = new(0, [], [], new("stage", [])) { PhysicalSource = new(1, 0, []) },
            NativeStageCameraBank = new([]),
            NativeEntryWaveFile = new(0, "entry", []),
            NativeMusicProcess = new(new(1, null, null, null, 0, null), 0, null),
            NativeGlobalSoundProcess = NativeGlobalSoundProcess.FromBufferlessColdProcess(),
            NativeGlobalRandom = definition.NativeGlobalRandom ?? new(123),
            NativeRetainedMemory = definition.NativeRetainedMemory ?? NativeBattleRetainedMemory.FromColdProcess()
        };
        NativeBattleGraphicsResource model = new([0, 0]) { AnimationFrames = [1], HasActionCamera = false, ModelLoadSources = [new(0, false, 0, 1, "body", [])] };
        ImmutableArray<NativeBattleGraphicsBinding> bindings = [.. definition.Combatants.Select(actor => new NativeBattleGraphicsBinding(actor.Id, checked((byte)(actor.IsPlayer ? actor.ModelId : actor.ModelId + 16)), model) { InitialPosition = new(0, 0, 0) })];
        NativeBattleGraphicsRules rules = new(NativeFieldRuntimeProfile.FF8EnExecutableHash, [.. Enumerable.Repeat((sbyte)-1, 16)], [.. Enumerable.Repeat((sbyte)-1, 32)]);
        ImmutableArray<byte> bytes = [.. new byte[256]];
        ImmutableArray<uint> handlers = [.. new uint[256]];
        NativeBattleGraphicsDefinition graphics = new(rules, bindings, [])
        {
            PrimitiveTables = new(bytes, bytes, handlers, handlers, handlers),
            SoftwarePrimitiveTable = new(handlers),
            PrimitiveCapabilities = NativeBattlePrimitiveCapabilities.PrimaryRgba8()
        };
        BattleSession session = new(definition, mode);
        session.AttachPresentation(new(definition, graphics));
        BattlePresentationProcess process = session.Presentation!;
        // The fixture starts at entry completion with inert, already bound model rows.
        var (roster, aliases) = session.ReadBattlePresentationPacketBindings();
        BattleActorModels models = new([]);
        NativeBattleModelBoundary boundary = process.Graphics.NativeBindings;
        foreach (BattleModelOwner owner in roster.Owners)
        {
            NativeBattleGraphicsBinding binding = bindings.Single(binding => session.ReadPresentationModelOwner(binding.ActorId) == owner);
            NativeBattleGraphicsModel row = new(0)
            {
                ModelId4 = binding.ModelId,
                Flags2 = 4,
                Flags8 = 0,
                Kind5 = 0,
                HasLinkedModelRing140 = false,
                ResourceFlags44 = 0x140,
                SequenceState = new(),
                Transform = new(new(0, 0, 0), new(0, 0, 0), 0, 0, 4096),
                Rotation12 = 0,
                Rotation14 = 0,
                Rotation16 = 0
            };
            if (aliases.TryEncodeExact(owner, out byte operand))
            {
                (boundary, models) = boundary.BindOriginalSlot(NativeBattleModelSlot.Decode(operand), owner, models);
                models = models.Set(owner, row);
            }
            else
            {
                models = models.Add(owner, row);
            }
        }
        SetNativeGraphics(process, process.Graphics with
        {
            ActorModels = models,
            NativeBindings = boundary,
            Descriptors = NativeBattleDescriptorState.Clear(),
            EntryReady = true,
            EntryLifecycle = 4,
            UiServices = NativeBattleUiServices.Initialize()
        });
        EntryDescriptors(process)?.Clear();
        session.ActivateExpandedHostedClock();
        return session;
    }

    internal static BattleNativeAction EnemyAttack { get; } = new(8, 1, 3, 1)
    {
        Name = "Attack", MagicId = 0, AttackType = 27, Power = 1, HitCount = 1, TargetFlags = 0x50, AttackFlags = 1,
        DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0,
        Hit = 0, Critical = 0, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[20]], SupplementalRecord = []
    };

    internal static NativeBattleAiDefinition EnemyAttackAi { get; } = new([[0], [4, 1, 12, 0, 0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(8, 0, 1), 48).ToArray(), 0, []);

    internal static BattleSession Restore(BattleSnapshot continuation)
    {
        BattleSession session = BattleSession.Restore(continuation);
        session.AttachRestoredPresentation(continuation.PresentationContinuation!.Resources, continuation);
        return session;
    }

    internal static void Step(BattleSession battle)
    {
        BattlePresentationProcess process = battle.Presentation!;
        DispatchTurnBasedFrameCore(battle);
        if (process.Graphics.Descriptors.Queue.IsEmpty)
        {
            return;
        }

        NativeBattleModelLifecycleServices services = battle.CaptureModelLifecycleServices(process.Graphics.ActorModels.Roster);
        HostedFrameServices(process) = services;
        try
        {
            SetNativeGraphics(process, AdvanceNativeDescriptors(process, process.Graphics));
        }
        finally
        {
            HostedFrameServices(process) = null;
        }
        ApplyExpandedHostedFrameReceipts(battle, services, null);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_NativeGraphics")]
    private static extern void SetNativeGraphics(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    internal static extern void DispatchTurnBasedFrameCore(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern NativeBattleGraphicsState AdvanceNativeDescriptors(BattlePresentationProcess process, NativeBattleGraphicsState graphics);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void ApplyExpandedHostedFrameReceipts(BattleSession battle, NativeBattleModelLifecycleServices services, long? actionToken);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedFrameServices")]
    private static extern ref NativeBattleModelLifecycleServices? HostedFrameServices(BattlePresentationProcess process);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "hostedEntryDescriptors")]
    private static extern ref Queue<BattlePresentationProcess.HostedEntryDescriptor>? EntryDescriptors(BattlePresentationProcess process);
}
