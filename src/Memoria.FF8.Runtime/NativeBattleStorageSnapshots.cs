using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Memoria.FF8.Runtime;

internal interface INativeBattleStorageNode
{
    bool IsSnapshot { get; }
    object CaptureDetached(NativeBattleStorageCaptureContext context);
    object RestoreOwned(NativeBattleStorageRestoreContext context);
}

internal enum NativeBattleStorageRestorePurpose
{
    PrivateContinuation,
    NewBattle
}

internal static class NativeBattleStorageSnapshots
{
    // Private continuations already carry captured backing identities. Only persistence
    // boundaries need a serialized graph to reconstruct those identities after JSON load.
    internal static T CapturePrivate<T>(T value)
    {
        return new NativeBattleStorageCaptureContext().Map(value);
    }

    // The logical action owner stays suspended until its synchronous candidate and preflight are restored.
    internal static BattleSnapshot CaptureImmediateActionSeed(BattleSnapshot value)
    {
        return new NativeBattleStorageCaptureContext(reuseUnchangedArrays: true).Map(value);
    }

    internal static T Fork<T>(T value)
    {
        return Restore(CapturePrivate(value));
    }

    public static T Capture<T>(T value)
    {
        NativeBattleStorageCaptureContext context = new();
        T result = context.Map(value);
        if (result is BattleSnapshot snapshot)
        {
            return (T)(object)context.AttachStorageGraph(snapshot);
        }
        return result is NativeBattleRetainedMemory retained ? (T)(object)context.AttachStorageGraph(retained) : result;
    }

    public static T Restore<T>(T value) => Restore(value, NativeBattleStorageRestorePurpose.PrivateContinuation);

    internal static NativeBattleRetainedMemory RestoreForNewBattle(NativeBattleRetainedMemory value)
    {
        NativeBattleRetainedMemory restored = Restore(value, NativeBattleStorageRestorePurpose.NewBattle);
        // Older retained checkpoints can contain a detached 500870 callback owner. Restore the
        // physical graph first because its task bank can alias an arena that survives entry.
        NativeBattleEffectMemory? effects = restored.EffectMemory?.ReleaseReturnedTask();
        if (effects?.Textures is { PresentationTextures: not null } textures)
        {
            // Live allocations are rebuilt at entry. Completed replay sources keep their captured banks.
            effects = effects with { Textures = textures with { PresentationTextures = null } };
        }
        return restored with { EffectMemory = effects };
    }

    private static T Restore<T>(T value, NativeBattleStorageRestorePurpose purpose)
    {
        NativeBattleStorageRestoreContext context = new(purpose);
        if (value is BattleSnapshot snapshot)
        {
            if (snapshot.PresentationContinuation?.Native is { } native)
            {
                NativeBattleRetainedSourceAliases.Validate(native);
            }
            context.PrepareStorageGraph(snapshot);
        }
        else if (value is NativeBattleRetainedMemory retained)
        {
            NativeBattleRetainedSourceAliases.Validate(retained);
            context.PrepareStorageGraph(retained);
        }
        else if (value is BattlePresentationSnapshot capturedPresentation)
        {
            NativeBattleRetainedSourceAliases.Validate(capturedPresentation.Native);
        }
        else if (value is BattlePresentationNativeState capturedNative)
        {
            NativeBattleRetainedSourceAliases.Validate(capturedNative);
        }
        T result = context.Map(value);
        if (result is BattleSnapshot { PresentationContinuation: { } presentation } restored)
        {
            return (T)(object)(restored with { PresentationContinuation = presentation with { Native = NativeBattleRetainedSourceAliases.Rebind(presentation.Native) } });
        }
        if (result is BattlePresentationSnapshot restoredPresentation)
        {
            return (T)(object)(restoredPresentation with { Native = NativeBattleRetainedSourceAliases.Rebind(restoredPresentation.Native) });
        }
        if (result is BattlePresentationNativeState restoredNative)
        {
            return (T)(object)NativeBattleRetainedSourceAliases.Rebind(restoredNative);
        }
        return result is NativeBattleRetainedMemory restoredRetained ? (T)(object)NativeBattleRetainedSourceAliases.Rebind(restoredRetained) : result;
    }
}

internal sealed partial class NativeBattleStorageCaptureContext : NativeBattleStorageContext
{
    internal NativeBattleStorageCaptureContext(bool reuseUnchangedArrays = false) => ReuseUnchangedArrays = reuseUnchangedArrays;

    internal bool ReuseUnchangedArrays { get; }

    protected override object MapStorage(INativeBattleStorageNode node)
    {
        if (node.IsSnapshot)
        {
            return node;
        }
        object captured = node.CaptureDetached(this);
        if (captured is not INativeBattleStorageNode { IsSnapshot: true })
        {
            throw new InvalidOperationException("Battle storage capture must return detached snapshot storage.");
        }
        return captured;
    }
}

internal sealed partial class NativeBattleStorageRestoreContext : NativeBattleStorageContext
{
    private readonly List<NativeBattleEffectMemory> retainedMemories = [];
    private readonly List<NativeBattleOriginalEffectState> retainedEffects = [];

    internal NativeBattleStorageRestoreContext(NativeBattleStorageRestorePurpose purpose) => Purpose = purpose;
    internal NativeBattleStorageRestorePurpose Purpose { get; }

    internal ImmutableDictionary<TKey, BattleExecutionReferenceEntry> RetainExecutionReferences<TKey>(ImmutableDictionary<TKey, BattleExecutionReferenceEntry> references) where TKey : notnull
        => Purpose == NativeBattleStorageRestorePurpose.NewBattle ? references.Clear() : references;

    internal NativeBattleWorkingMemory RestoreWorkingMemory(NativeBattleWorkingMemorySnapshot snapshot)
    {
        var references = RetainExecutionReferences(snapshot.ExecutionReferences);
        return NativeBattleWorkingMemory.Restore(ReferenceEquals(references, snapshot.ExecutionReferences) ? snapshot : snapshot with { ExecutionReferences = references });
    }

    internal void RegisterRetained(NativeBattleEffectMemory memory) => retainedMemories.Add(memory);
    internal void RegisterRetained(NativeBattleOriginalEffectState effect) => retainedEffects.Add(effect);

    protected override void CompleteMapping()
    {
        foreach (NativeBattleEffectMemory memory in retainedMemories)
        {
            NativeBattleRetainedStorageAuthority authority = GetOrAddOwner(memory.RetainedReceipt ?? (object)memory, static () => new NativeBattleRetainedStorageAuthority());
            NativeBattleRetainedEffectStorage.Admit(memory, authority);
            memory.RetainedReceipt = null;
        }
        foreach (NativeBattleOriginalEffectState effect in retainedEffects)
        {
            NativeBattleRetainedStorageAuthority authority = GetOrAddOwner(effect.RetainedReceipt ?? (object)effect, static () => new NativeBattleRetainedStorageAuthority());
            NativeBattleRetainedEffectStorage.AdmitEffect(effect, authority);
            effect.RetainedReceipt = null;
        }
        retainedMemories.Clear();
        retainedEffects.Clear();
    }

    protected override object MapStorage(INativeBattleStorageNode node)
    {
        if (!node.IsSnapshot)
        {
            throw new InvalidOperationException("Battle storage restore requires detached snapshot storage.");
        }
        object restored = node is NativeBattleEffectArena arena && TryRestoreGraphView(arena, out NativeBattleEffectArena? view) ? view! : node.RestoreOwned(this);
        if (restored is not INativeBattleStorageNode { IsSnapshot: false })
        {
            throw new InvalidOperationException("Battle storage restore must create owned working storage.");
        }
        return restored;
    }
}

/// <summary>Explicit persistence/isolation graph mapping; ordinary execution never calls this utility.</summary>
internal abstract class NativeBattleStorageContext
{
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> Fields = new();
    private static readonly ConcurrentDictionary<Type, bool> RecordTypes = new();
    private static readonly ConcurrentDictionary<Type, bool> ReferenceFreeTypes = new();
    private static readonly ConcurrentDictionary<Type, bool> ImmutableTypes = new();
    private static readonly MethodInfo ReferenceFreeType = typeof(NativeBattleStorageContext).GetMethod(nameof(IsReferenceFree), BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly MethodInfo Clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly MethodInfo ImmutableArrayMapper = typeof(NativeBattleStorageContext).GetMethod(nameof(MapImmutableArray), BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly MethodInfo ImmutableDictionaryMapper = typeof(NativeBattleStorageContext).GetMethod(nameof(MapImmutableDictionary), BindingFlags.Instance | BindingFlags.NonPublic)!;
    private readonly Dictionary<object, object> nodes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, object> owners = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> mapping = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> creatingOwners = new(ReferenceEqualityComparer.Instance);

    private int mapDepth;

    public T Map<T>(T value)
    {
        mapDepth++;
        try
        {
            T result = (T)RequireAssignable(MapObject(value), typeof(T))!;
            if (mapDepth == 1)
            {
                CompleteMapping();
            }
            return result;
        }
        finally
        {
            mapDepth--;
        }
    }

    protected virtual void CompleteMapping()
    {
    }

    public T GetOrAddOwner<T>(object backingOwner, Func<T> create) where T : class
    {
        ArgumentNullException.ThrowIfNull(backingOwner);
        ArgumentNullException.ThrowIfNull(create);
        if (owners.TryGetValue(backingOwner, out object? existing))
        {
            return (T)RequireAssignable(existing, typeof(T))!;
        }
        if (!creatingOwners.Add(backingOwner))
        {
            throw new InvalidOperationException("Battle storage ownership construction cannot recursively acquire the same authority.");
        }
        try
        {
            T owner = create() ?? throw new InvalidOperationException("Battle storage ownership construction returned no owner.");
            owners.Add(backingOwner, owner);
            return owner;
        }
        finally
        {
            creatingOwners.Remove(backingOwner);
        }
    }

    protected abstract object MapStorage(INativeBattleStorageNode node);

    private object? MapObject(object? value)
    {
        if (value is null)
        {
            return null;
        }
        Type type = value.GetType();
        // Installed inputs and immutable arena geometry are shared. Mutable execution storage is captured below.
        if (value is BattlePresentationResources or NativeBattleArenaGeometry || IsLeaf(type))
        {
            return value;
        }
        // Model pose references and packet slices are immutable. Authored geometry and scene captures
        // still pass through the graph mapper so any nested writable storage is detached.
        if (value is NativeBattleLogicalCommand { Pilot.AuthoredGeometry: null, SceneCapture: null })
        {
            return value;
        }
        if (CanShareImmutableValues && IsImmutableValue(type))
        {
            return value;
        }
        if (nodes.TryGetValue(value, out object? existing))
        {
            return existing;
        }
        if (!mapping.Add(value))
        {
            throw new InvalidOperationException("Cyclic battle storage graphs require an explicit ownership boundary.");
        }
        try
        {
            object result;
            if (value is NativeBattlePilotGeometryReference pilot)
            {
                // Model pages contain only immutable identities and corners. Rich host materials
                // retain their existing recursive storage capture/restore contract.
                NativeBattlePilotVisualGeometry? original = pilot.AuthoredGeometry;
                NativeBattlePilotVisualGeometry? mapped = original is null ? null : (NativeBattlePilotVisualGeometry?)MapObject(original);
                result = ReferenceEquals(original, mapped) ? value : new NativeBattlePilotGeometryReference(mapped);
            }
            else if (value is NativeBattleResolvedCommandList commands)
            {
                Func<object?, object?> mapBacking = MapObject;
                NativeBattleResolvedCommandList mapped = commands.MapPayloads(command => command.MapBacking(mapBacking), mode => (NativeBattlePrimitiveDrawMode)MapObject(mode)!);
                result = mapped == commands ? value : mapped;
            }
            else if (value is NativeBattleLogicalCommandReference command)
            {
                NativeBattleLogicalCommandReference mapped = command.MapBacking(MapObject);
                result = command.HasSameOwner(mapped) ? value : mapped;
            }
            else if (value is NativeBattlePlacedModelPrimitives)
            {
                // Placement admits only immutable raw model pages. Authored and foreign payloads map through their separate command backing.
                result = value;
            }
            else if (value is INativeBattleStorageNode node)
            {
                result = MapStorage(node);
            }
            else if (value is Array array)
            {
                result = MapArray(array);
            }
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            {
                result = InvokeMapper(ImmutableArrayMapper, type.GenericTypeArguments, value);
            }
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableDictionary<,>))
            {
                result = InvokeMapper(ImmutableDictionaryMapper, type.GenericTypeArguments, value);
            }
            else if (IsRecord(type))
            {
                result = MapRecord(value, type);
            }
            else if (ContainsStorage(value, new(ReferenceEqualityComparer.Instance)))
            {
                throw new NotSupportedException($"Battle storage capture/restore does not support container {type.FullName}.");
            }
            else
            {
                result = value;
            }
            nodes.Add(value, result);
            return result;
        }
        finally
        {
            mapping.Remove(value);
        }
    }

    private object MapArray(Array source)
    {
        Array? result = this is NativeBattleStorageCaptureContext { ReuseUnchangedArrays: true } ? null : (Array)source.Clone();
        Type elementType = source.GetType().GetElementType()!;
        if (source.Length == 0 || IsLeaf(elementType) || CanShareImmutableValues && IsImmutableValue(elementType))
        {
            return result ?? source;
        }
        int[] indices = new int[source.Rank];
        for (int flat = 0; flat < source.Length; flat++)
        {
            int remaining = flat;
            for (int dimension = source.Rank - 1; dimension >= 0; dimension--)
            {
                indices[dimension] = source.GetLowerBound(dimension) + remaining % source.GetLength(dimension);
                remaining /= source.GetLength(dimension);
            }
            object? original = source.GetValue(indices);
            object? mapped = RequireAssignable(MapObject(original), elementType);
            if (!ReferenceEquals(original, mapped))
            {
                result ??= (Array)source.Clone();
                result.SetValue(mapped, indices);
            }
        }
        return result ?? source;
    }

    private object MapRecord(object source, Type type)
    {
        object? result = null;
        foreach (FieldInfo field in GetFields(type))
        {
            if (IsLeaf(field.FieldType))
            {
                continue;
            }
            object? original = field.GetValue(source);
            object? mapped = field.FieldType == typeof(NativeBattleRetainedStorageAuthority) ? null : RequireAssignable(MapObject(original), field.FieldType);
            if (!ReferenceEquals(original, mapped))
            {
                result ??= Clone.Invoke(source, null)!;
                field.SetValue(result, mapped);
            }
        }
        if (source is NativeBattleEffectMemory)
        {
            result ??= Clone.Invoke(source, null)!;
            NativeBattleEffectMemory memory = (NativeBattleEffectMemory)result;
            memory.RetainedAuthority = null;
            NativeBattleEffectMemory originalMemory = (NativeBattleEffectMemory)source;
            memory.RetainedReceipt = this is NativeBattleStorageCaptureContext && originalMemory.RetainedAuthority is { } authority ? GetOrAddOwner(authority, static () => new NativeBattleRetainedAuthorityReceipt()) : originalMemory.RetainedReceipt;
            if (this is NativeBattleStorageRestoreContext restore)
            {
                restore.RegisterRetained(memory);
            }
        }
        if (source is NativeBattleOriginalEffectState)
        {
            result ??= Clone.Invoke(source, null)!;
            NativeBattleOriginalEffectState effect = (NativeBattleOriginalEffectState)result;
            effect.RetainedAuthority = null;
            NativeBattleOriginalEffectState originalEffect = (NativeBattleOriginalEffectState)source;
            effect.RetainedReceipt = this is NativeBattleStorageCaptureContext && originalEffect.RetainedAuthority is { } authority ? GetOrAddOwner(authority, static () => new NativeBattleRetainedAuthorityReceipt()) : originalEffect.RetainedReceipt;
            if (this is NativeBattleStorageRestoreContext restore)
            {
                restore.RegisterRetained(effect);
            }
        }
        if (this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.NewBattle })
        {
            if (source is NativeBattleModuleState)
            {
                return ((NativeBattleModuleState)(result ?? source)).ClearRinoaPhysicalHitStorage();
            }
            if (source is NativeBattleDescriptorPacket)
            {
                NativeBattleDescriptorPacket packet = (NativeBattleDescriptorPacket)(result ?? source);
                return packet with { ModelSubject = null, Header = null };
            }
            if (source is NativeBattleDescriptorTask)
            {
                NativeBattleDescriptorTask task = (NativeBattleDescriptorTask)(result ?? source);
                return task with { ModelSubject = null, Header = null };
            }
        }
        if (source is NativeBattleScanResultMemory && this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.NewBattle })
        {
            NativeBattleScanResultMemory results = (NativeBattleScanResultMemory)(result ?? source);
            return results.ExtraTextBindings.IsEmpty ? results : results with { ExtraTextBindings = [] };
        }
        if (source is NativeBattleScriptedEffectMemory && this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.NewBattle })
        {
            NativeBattleScriptedEffectMemory scripted = (NativeBattleScriptedEffectMemory)(result ?? source);
            return scripted.PresentationActors is null ? scripted : scripted with { PresentationActors = null };
        }
        if (source is NativeBattleAngelWing84SceneMemory && this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.NewBattle })
        {
            NativeBattleAngelWing84SceneMemory scene = (NativeBattleAngelWing84SceneMemory)(result ?? source);
            return scene.ExtraHiddenFlags.IsEmpty ? scene : scene with { ExtraHiddenFlags = scene.ExtraHiddenFlags.Clear() };
        }
        if (source is NativeBattleCameraState && this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.NewBattle })
        {
            NativeBattleCameraState camera = (NativeBattleCameraState)(result ?? source);
            return camera.ControlValues.IsEmpty ? camera : camera with { ControlValues = camera.ControlValues.Clear() };
        }
        if (source is NativeBattleSequenceState && this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.NewBattle })
        {
            NativeBattleSequenceState sequence = (NativeBattleSequenceState)(result ?? source);
            return sequence.ScriptWords.IsEmpty ? sequence : sequence with { ScriptWords = sequence.ScriptWords.Clear() };
        }
        if (source is NativeBattleCameraAliases && this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.NewBattle })
        {
            NativeBattleCameraAliases aliases = (NativeBattleCameraAliases)(result ?? source);
            return aliases.Source is null && aliases.Target is null ? aliases : aliases with { Source = null, Target = null };
        }
        if (source is NativeBattleAuxiliaryTask && this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.NewBattle })
        {
            NativeBattleAuxiliaryTask task = (NativeBattleAuxiliaryTask)(result ?? source);
            return task.ModelOwner is null && task.TargetOwner is null ? task : task with { ModelOwner = null, TargetOwner = null };
        }
        if (this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.NewBattle })
        {
            switch (result ?? source)
            {
                case NativeBattleModuleTask task:
                    return task.ModelOwner is null ? task : task with { ModelOwner = null };
                case NativeBattleModelLoader loader:
                    return loader.Task is null && loader.PartyPlan is null ? loader : loader with { Task = null, PartyPlan = null };
                case NativeBattleModelCpuBanks banks:
                    return banks with { PartyBankOwners = banks.PartyBankOwners.Clear(), PresentationRoster = null };
                case NativeBattleModelCpuResources cpu:
                    return cpu with { PresentationPalettes = null, OwnedAnimationSources = cpu.OwnedAnimationSources.Clear() };
                case NativeBattleModelTextureCache cache:
                    return cache with { PresentationActors = null, PresentationRoster = null };
            }
        }
        return result ?? source;
    }

    private object MapImmutableArray<T>(object boxed)
    {
        ImmutableArray<T> source = (ImmutableArray<T>)boxed;
        if (source.IsDefault || IsLeaf(typeof(T)) || CanShareImmutableValues && IsImmutableValue(typeof(T)))
        {
            return boxed;
        }
        ImmutableArray<T>.Builder? result = null;
        for (int index = 0; index < source.Length; index++)
        {
            object? original = source[index];
            object? mapped = RequireAssignable(MapObject(original), typeof(T));
            if (!ReferenceEquals(original, mapped))
            {
                result ??= source.ToBuilder();
                result[index] = (T)mapped!;
            }
        }
        return result is null ? boxed : result.ToImmutable();
    }

    private object MapImmutableDictionary<TKey, TValue>(ImmutableDictionary<TKey, TValue> source) where TKey : notnull
    {
        if (IsLeaf(typeof(TKey)) && IsLeaf(typeof(TValue)) || CanShareImmutableValues && IsImmutableValue(typeof(TKey)) && IsImmutableValue(typeof(TValue)))
        {
            return source;
        }
        ImmutableDictionary<TKey, TValue>.Builder? result = null;
        foreach ((TKey key, TValue value) in source)
        {
            object? originalKey = key;
            object? originalValue = value;
            object? mappedKey = RequireAssignable(MapObject(originalKey), typeof(TKey));
            object? mappedValue = RequireAssignable(MapObject(originalValue), typeof(TValue));
            if (!ReferenceEquals(originalKey, mappedKey) || !ReferenceEquals(originalValue, mappedValue))
            {
                result ??= source.ToBuilder();
                result.Remove(key);
                result.Add((TKey)mappedKey!, (TValue)mappedValue!);
            }
        }
        return result is null ? source : result.ToImmutable();
    }

    private object InvokeMapper(MethodInfo method, Type[] arguments, object source)
    {
        try
        {
            return method.MakeGenericMethod(arguments).Invoke(this, [source])!;
        }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private static object? RequireAssignable(object? value, Type declaredType)
    {
        if (value is null ? declaredType.IsValueType && Nullable.GetUnderlyingType(declaredType) is null : !declaredType.IsInstanceOfType(value))
        {
            throw new InvalidOperationException($"Battle storage mapping is incompatible with declared type {declaredType.FullName}.");
        }
        return value;
    }

    private static bool IsLeaf(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(Guid) || typeof(Type).IsAssignableFrom(type) ||
        type == typeof(NativeBattleBonePose) ||
        !typeof(INativeBattleStorageNode).IsAssignableFrom(type) && IsReferenceFreeValue(type) ||
        // Published packet slices contain only unmanaged values on permanently retained pages.
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(NativeBattleImmutableSlice<>);

    private static bool IsReferenceFree<T>() => !RuntimeHelpers.IsReferenceOrContainsReferences<T>();

    internal static bool IsReferenceFreeValue(Type type) => type.IsValueType && ReferenceFreeTypes.GetOrAdd(type, static current => (bool)ReferenceFreeType.MakeGenericMethod(current).Invoke(null, null)!);

    private bool CanShareImmutableValues => this is NativeBattleStorageCaptureContext || this is NativeBattleStorageRestoreContext { Purpose: NativeBattleStorageRestorePurpose.PrivateContinuation };

    internal static bool IsImmutableValue(Type type) => ImmutableTypes.GetOrAdd(type, static current => IsImmutableValue(current, []));

    private static bool IsImmutableValue(Type type, HashSet<Type> visiting)
    {
        bool immutableContainer = type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(ImmutableArray<>) || type.GetGenericTypeDefinition() == typeof(ImmutableDictionary<,>) || type.GetGenericTypeDefinition() == typeof(ImmutableList<>) || type.GetGenericTypeDefinition() == typeof(Nullable<>));
        if (typeof(INativeBattleArenaStorageNode).IsAssignableFrom(type) || typeof(IEnumerable).IsAssignableFrom(type) && type != typeof(string) && !immutableContainer)
        {
            return false;
        }
        if (ImmutableTypes.TryGetValue(type, out bool known))
        {
            return known;
        }
        if (IsLeaf(type))
        {
            bool immutable = !IsReferenceFreeValue(type) || type.IsPrimitive || type.IsEnum || GetFields(type).All(field => IsImmutableValue(field.FieldType, visiting));
            ImmutableTypes.TryAdd(type, immutable);
            return immutable;
        }
        // Storage owners must pass through their authority and alias mapping even when frozen.
        if (typeof(INativeBattleStorageNode).IsAssignableFrom(type) || type == typeof(NativeBattleEffectMemory) || type == typeof(NativeBattleOriginalEffectState) || !visiting.Add(type))
        {
            return false;
        }
        try
        {
            bool immutable;
            if (immutableContainer)
            {
                immutable = type.GenericTypeArguments.All(argument => IsImmutableValue(argument, visiting));
            }
            else
            {
                immutable = type.IsSealed && IsRecord(type) && GetFields(type).All(field => field.IsInitOnly && IsImmutableValue(field.FieldType, visiting));
            }
            ImmutableTypes.TryAdd(type, immutable);
            return immutable;
        }
        finally
        {
            visiting.Remove(type);
        }
    }

    private static bool IsRecord(Type type) => RecordTypes.GetOrAdd(type, static current => current.GetMethod("<Clone>$", BindingFlags.Instance | BindingFlags.Public) is not null || current.IsValueType && current.GetMethod("PrintMembers", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(System.Text.StringBuilder)]) is not null);

    private static FieldInfo[] GetFields(Type type) => Fields.GetOrAdd(type, static current =>
    {
        List<FieldInfo> fields = [];
        for (Type? ancestor = current; ancestor is not null && ancestor != typeof(object); ancestor = ancestor.BaseType)
        {
            fields.AddRange(ancestor.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
        }
        return fields.ToArray();
    });

    private static bool ContainsStorage(object? value, HashSet<object> visited)
    {
        if (value is null || IsLeaf(value.GetType()) && IsImmutableValue(value.GetType()) || !visited.Add(value))
        {
            return false;
        }
        if (value is INativeBattleStorageNode)
        {
            return true;
        }
        Type type = value.GetType();
        if (type == typeof(ImmutableArray<byte>))
        {
            return false;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>) && type.GetProperty(nameof(ImmutableArray<int>.IsDefault))!.GetValue(value) is true)
        {
            return false;
        }
        if (value is IEnumerable sequence)
        {
            foreach (object? item in sequence)
            {
                if (ContainsStorage(item, visited))
                {
                    return true;
                }
            }
            return false;
        }
        foreach (FieldInfo field in GetFields(type))
        {
            if (ContainsStorage(field.GetValue(value), visited))
            {
                return true;
            }
        }
        return false;
    }
}
