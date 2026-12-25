using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime.Tests;

internal static class NativeBattleHostedTestFixture
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static BattlePresentationProcess SeedProcess(BattleSession logical, NativeBattleGraphicsState graphics, NativeBattleGraphicsDefinition? graphicsResources = null, BattleDefinition? definition = null)
    {
        // These fixtures enter at a typed packet or descriptor boundary after model binding.
        BattlePresentationProcess process = (BattlePresentationProcess)RuntimeHelpers.GetUninitializedObject(typeof(BattlePresentationProcess));
        BattleDefinition selected = definition ?? logical.ReadDefinition();
        BattleModelRoster roster = graphics.ActorModels.Roster;
        NativeBattleModelAliases aliases = graphics.NativeBindings.CaptureAliases(graphics.ActorModels);
        SetField(process, "resources", new BattlePresentationResources(selected, PrimitiveExecutionGraphics(graphicsResources)));
        SetField(process, "services", typeof(BattleSession).GetMethod("CreateBattlePresentationServices", PrivateInstance)!.Invoke(logical, []));
        SetField(process, "hostedEntryRoster", roster);
        SetField(process, "hostedEntryAliases", aliases);
        SetField(process, "hostedControlPackets", ImmutableArray<BattlePresentationProcess.HostedControlPacket>.Empty);
        SetField(process, "encounterArrivals", ImmutableArray<EncounterArrivalState>.Empty);
        SetField(process, "entityShatters", ImmutableArray<BattlePresentationProcess.EntityShatterRun>.Empty);
        var entryDescriptors = typeof(BattlePresentationProcess).GetField("hostedEntryDescriptors", PrivateInstance)!;
        entryDescriptors.SetValue(process, Activator.CreateInstance(entryDescriptors.FieldType));
        SetField(process, "nativeActionPackets", NativeBattleActionPacketsState.Create(roster, NativeBattleRetainedActionPackets.Fresh(), aliases));
        SetField(process, "nativeCrtRandom", selected.NativeCrtRandom);
        SetField(process, "nativeGlobalRandom", selected.NativeGlobalRandom);
        SetField(process, "nativeBattleUiRandom", selected.NativeBattleUiRandom);
        SetProperty(process, nameof(BattlePresentationProcess.NativeGlobalSoundProcess), selected.NativeGlobalSoundProcess);
        SetField(process, "pendingTriggerVibrationPatterns", new List<byte>(4));
        SetField(process, "presentationContacts", new List<NativeBattleContactPacket>());
        SetField(process, "presentationSounds", new List<NativeBattleModuleSound>());
        SetField(process, "presentationSequences", new List<NativeBattleForeignSequenceRequest>());
        SetField(process, "presentationActivations", new List<NativeBattleEffectActivation>());
        SetField(process, "enemyResourceSections", new Dictionary<int, NativeBattleEnemyResourceSections>());
        SetField(process, "enemyResourceViews", new Dictionary<NativeBattleGraphicsResource, Dictionary<int, NativeBattleGraphicsResource>>(ReferenceEqualityComparer.Instance));
        var limits = typeof(BattlePresentationProcess).GetField("limitPresentationScopes", PrivateInstance)!;
        limits.SetValue(process, Activator.CreateInstance(limits.FieldType));
        var effects = typeof(BattlePresentationProcess).GetField("concurrentEffects", PrivateInstance)!;
        effects.SetValue(process, effects.FieldType.GetField("Empty")!.GetValue(null));
        SetProperty(process, nameof(BattlePresentationProcess.NativeGraphics), graphics.PrimitiveFrame is null ? graphics with { PrimitiveFrame = NativeBattlePrimitiveFrame.Clear() } : graphics);
        return process;
    }

    internal static void BindProcess(BattleSession logical, NativeBattleGraphicsState? graphics = null, NativeBattleGraphicsDefinition? graphicsResources = null)
    {
        if (graphics is null)
        {
            var (roster, aliases) = logical.ReadBattlePresentationPacketBindings();
            graphics = Graphics(roster, aliases, _ => new(0));
        }
        BattlePresentationProcess process = SeedProcess(logical, graphics, graphicsResources);
        if (logical.ReadDefinition().NativeRetainedMemory?.EffectMemory is { } effectMemory)
        {
            SetProperty(process, nameof(BattlePresentationProcess.NativeEffectMemory), NativeBattleStorageSnapshots.Fork(effectMemory));
        }
        typeof(BattleSession).GetField("expandedPresentationProcess", PrivateInstance)!.SetValue(logical, process);
    }

    internal static void SetField(BattlePresentationProcess process, string name, object? value)
    {
        typeof(BattlePresentationProcess).GetField(name, PrivateInstance)!.SetValue(process, value);
    }

    internal static void SetProperty(BattlePresentationProcess process, string name, object? value)
    {
        typeof(BattlePresentationProcess).GetProperty(name)!.SetValue(process, value);
    }

    internal static NativeBattleModelLifecycleServices ReadModelServices(BattlePresentationProcess process, BattleModelRoster roster)
    {
        BattlePresentationServices services = (BattlePresentationServices)typeof(BattlePresentationProcess).GetField("services", PrivateInstance)!.GetValue(process)!;
        return services.CaptureModels(roster, null);
    }

    internal static NativeBattleGraphicsDefinition PrimitiveExecutionGraphics(NativeBattleGraphicsDefinition? graphics = null)
    {
        graphics ??= CreateGraphicsDefinition();
        ImmutableArray<byte> bytes = ImmutableArray.CreateRange(new byte[256]);
        ImmutableArray<uint> handlers = ImmutableArray.CreateRange(new uint[256]);
        return graphics with
        {
            PrimitiveTables = graphics.PrimitiveTables ?? new(bytes, bytes, handlers, handlers, handlers),
            SoftwarePrimitiveTable = graphics.SoftwarePrimitiveTable ?? new(handlers),
            PrimitiveCapabilities = graphics.PrimitiveCapabilities ?? NativeBattlePrimitiveCapabilities.PrimaryRgba8()
        };
    }

    internal static NativeBattleGraphicsDefinition CreateGraphicsDefinition(params NativeBattleGraphicsBinding[] bindings)
    {
        NativeBattleGraphicsRules rules = new(NativeFieldRuntimeProfile.FF8EnExecutableHash, [.. Enumerable.Repeat((sbyte)-1, 16)], [.. Enumerable.Repeat((sbyte)-1, 32)]);
        return new(rules, bindings.ToImmutableArray(), []);
    }

    internal static NativeBattleGraphicsState Graphics(BattleModelRoster roster, NativeBattleModelAliases aliases, Func<BattleModelOwner, NativeBattleGraphicsModel> modelFactory, BattleContactTaskStorageContract storage = BattleContactTaskStorageContract.ExpandableArena)
    {
        BattleActorModels models = new([]);
        NativeBattleModelBoundary boundary = NativeBattleModelBoundary.FromRetainedMemory(null);
        foreach (BattleModelOwner owner in roster.Owners)
        {
            NativeBattleGraphicsModel model = modelFactory(owner);
            if (aliases.TryEncodeExact(owner, out byte operand))
            {
                (boundary, models) = boundary.BindOriginalSlot(NativeBattleModelSlot.Decode(operand), owner, models);
                models = models.Set(owner, model);
            }
            else
            {
                models = models.Add(owner, model);
            }
        }
        return new(models, boundary, 0, 0, NativeBattleEffectsState.Clear(storage));
    }
}
