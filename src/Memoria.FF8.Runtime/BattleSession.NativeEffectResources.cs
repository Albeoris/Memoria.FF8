namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private Func<ushort, NativeBattleEffectBinding>? nativeEffectResourceResolver;
    private Action<ushort>? scheduleNativeEffectResources;

    /// <summary>Attaches immutable original file input for the next actual50AF20 request; never hydrates an active saved effect.</summary>
    public void AttachNativeEffectResourceResolver(Func<ushort, NativeBattleEffectBinding> resolver)
    {
        AttachNativeEffectResourceResolver(resolver, null);
    }

    public void AttachNativeEffectResourceResolver(Func<ushort, NativeBattleEffectBinding> resolver, Action<ushort>? schedule)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        nativeEffectResourceResolver = resolver;
        scheduleNativeEffectResources = schedule;
    }

    private void PrepareQueuedEffectResources(ushort effect)
    {
        if (effect != 0 && scheduleNativeEffectResources is { } schedule && !definition.NativeEffectCatalog.IsDefaultOrEmpty)
        {
            try
            {
                schedule(NativeBattleOriginalEffects.Select(effect, definition.NativeEffectCatalog).Binding.Effect);
            }
            catch (InvalidDataException)
            {
                // Native effect admission remains responsible for reporting invalid bindings.
            }
        }
    }
}

/// <summary>Host materialization after native selected-index/null-entry fallback and before571870 initialization.</summary>
public static class NativeBattleEffectResourceResolver
{
    public static NativeBattleOriginalEffectState MaterializeSelected(NativeBattleOriginalEffectState selected, Func<ushort, NativeBattleEffectBinding>? resolve)
    {
        ArgumentNullException.ThrowIfNull(selected);
        if (resolve is null)
        {
            return selected;
        }
        NativeBattleEffectBinding original = selected.Binding;
        NativeBattleEffectBinding materialized = resolve(original.Effect) ?? throw new InvalidDataException("Native50AF20 resource resolver returned no original selected binding.");
        if (materialized.Effect != original.Effect || materialized.Entry != original.Entry || materialized.Initializer != original.Initializer || materialized.CinematicSourceEffect != original.CinematicSourceEffect || materialized.InitializerIsRet != original.InitializerIsRet || materialized.InitializerResource != original.InitializerResource || materialized.InitializerResources.HasValue != original.InitializerResources.HasValue || !NativeBattleEffectInitializerPolicy.Resources(materialized).SequenceEqual(NativeBattleEffectInitializerPolicy.Resources(original)))
        {
            throw new InvalidDataException("Native50AF20 resource resolver changed the original selected effect metadata.");
        }
        return selected with { Binding = materialized };
    }
}
