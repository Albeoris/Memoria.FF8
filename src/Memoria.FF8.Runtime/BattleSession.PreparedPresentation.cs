using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{

    /// <summary>Called at completed host/command boundaries. This composes presentation data, never a battle save.</summary>
    public NativeBattlePreparedPresentation? PreparedPresentation => Presentation?.PreparedPresentation;

    public void RefreshPreparedPresentation()
    {
        Presentation?.RefreshPreparedPresentationAtBoundary();
    }

    private NativeBattlePreparedActor ReadPreparedActor(BattleModelOwner owner, NativeBattleModelTextureBinding body, NativeBattleModelTextureBinding? linked, NativeBattlePreparedActor? previous)
    {
        BattleCombatant actor = GetActor(RequireCanonicalGraphicsActorId(owner));
        int? visual = GetGuardianFormVisual(actor.Id);
        if (previous is not null && previous.Id == actor.Id && previous.Name == actor.Name && previous.IsPlayer == actor.IsPlayer &&
            previous.ModelId == actor.ModelId && previous.Costume == actor.Costume && previous.WeaponId == actor.WeaponId &&
            previous.SceneSlot == actor.SceneSlot && previous.GuardianFormVisual == visual && previous.BodyTextures == body && previous.LinkedTextures == linked)
        {
            return previous;
        }
        return new(actor.Id, actor.Name, actor.IsPlayer, actor.ModelId, actor.Costume, actor.WeaponId, actor.SceneSlot, visual, body, linked);
    }

    private NativeBattlePreparedScanActor? ReadPreparedScanActor(BattleModelOwner owner)
    {
        return byId.TryGetValue(RequireCanonicalGraphicsActorId(owner), out BattleCombatant? actor) ? ReadScanActor(actor) : null;
    }

    public NativeBattlePreparedScanActor? ReadKnownEnemyScan(BattleCombatant target)
    {
        return IsPartyScanKnown(target) ? ReadScanActor(target) : null;
    }

    private NativeBattlePreparedScanActor ReadScanActor(BattleCombatant actor)
    {
        bool hidden = (actor.NativeCombatantFlags & 0x2000) != 0;
        int model = NativeModelId(actor);
        bool hiddenHp = definition.Tuning.ScanHiddenHpModel is byte hiddenModel ? model == hiddenModel : hidden;
        NativeBattleModulePoolTask? viewer = Presentation?.Graphics.OriginalEffect?.Pools.SelectMany(pool => pool.Slots).FirstOrDefault(task => (task.Flags & 1) != 0 && task.Callback == 0x84F860);
        return new(actor.ModelId, actor.Name, actor.IsPlayer, actor.HasNativeDisplayNameOverride)
        {
            ActorId = actor.Id,
            Drops = ReadScanDrops(actor),
            Model = Presentation is { } presentation ? presentation.Graphics.ActorModels.Get(RequirePresentationModelOwner(presentation.PlannedModelRoster, actor)) : null,
            UseDefaultPreviewFraming = viewer is null || NativeBattleScanViewer.UsesDefaultPreviewTransform(viewer),
            TargetData = new(model, actor.Level, ScanHp(actor.CurrentHp), ScanHp(actor.MaximumHp), EffectiveStat(actor, BattleStatId.Strength), EffectiveStat(actor, BattleStatId.Vitality), actor.Speed, actor.Magic, EffectiveStat(actor, BattleStatId.Spirit), actor.Evasion,
                hidden ? [] : [.. Enumerable.Range(0, 8).Select(element => EffectiveNativeElementDefense(actor, element))], !hidden && actor.NativeStatusResistances.Count == 40 ? [.. actor.NativeStatusResistances] : [])
        };

        int? ScanHp(int hp) => !hiddenHp && hp < 100000 ? hp : null;
    }

    private NativeBattlePreparedScanExtra ReadPreparedScanExtra(BattleModelOwner owner)
    {
        return byId.TryGetValue(RequireCanonicalGraphicsActorId(owner), out BattleCombatant? actor)
            ? CaptureScanExtra(actor)
            : new(null, NativeBattlePreparedScanExtraFailure.MissingOwner);
    }

    private static NativeBattlePreparedScanExtra CaptureScanExtra(BattleCombatant actor)
    {
        NativeBattleScanByteOwner row = new(new byte[71].ToImmutableArray(), new bool[71].ToImmutableArray());
        if (actor.NativeDisplayNameIndex is not int index)
        {
            return new(row.WriteByte(0, 0), NativeBattlePreparedScanExtraFailure.None);
        }
        if (actor.NativeAi is null)
        {
            return new(null, NativeBattlePreparedScanExtraFailure.MissingName);
        }
        if ((uint)index >= actor.NativeAi.NameBuffers.Length)
        {
            return new(null, NativeBattlePreparedScanExtraFailure.InvalidIndex);
        }
        if (actor.NativeAi.NameBuffers[index] is not { } name)
        {
            return new(null, NativeBattlePreparedScanExtraFailure.MissingName);
        }
        return name.Length > 71
            ? new(null, NativeBattlePreparedScanExtraFailure.InvalidLength)
            : new(row.Write(0, name), NativeBattlePreparedScanExtraFailure.None);
    }

    private ImmutableDictionary<string, float> ReadPendingAllocationOpacities()
    {
        if (encounterAllocation is not { Phase: BattleEncounterAllocationPhase.Loading or BattleEncounterAllocationPhase.Ready } batch)
        {
            return ImmutableDictionary<string, float>.Empty;
        }
        return batch.ActorIds.ToImmutableDictionary(id => id, _ => 0f, StringComparer.Ordinal);
    }
}
