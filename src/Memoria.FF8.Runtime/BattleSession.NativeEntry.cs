namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    public byte? NativeEntryAdvantage { get; private set; }
    public ushort ResolvedNativeFlags => definition.NativeEntry is { } entry ? NativeBattleEntryRules.MergeFlags(definition.NativeFlags, entry.FormationFlags) : definition.NativeFlags;

    public bool ReturnsAfterVictoryWithoutResults => Outcome == BattleOutcome.Victory && definition.NativeEntry is { } entry && !NativeBattleEntryRules.ShowsVictoryResults(entry.FormationFlags);

    private void InitializeNativeEntry()
    {
        if (definition.NativeEntry is not { } entry)
        {
            return;
        }
        // 47CE2C clears the native action gate, allocation scene byte and pause gate before encounter initialization.
        nativeScriptState = nativeScriptState with { AllocationControl = new(0, false, false) };
        uint battleFlags = (uint)ResolvedNativeFlags << 16 | (ushort)(definition.EncounterId ?? 0);
        NativeBattleEntryEnemy[] activeEnemies = enemies.Where(actor => actor.IsActive).Select(actor => new NativeBattleEntryEnemy(NativeSavedStatusBits(actor), actor.SourceDefinition.Information254 ?? actor.SourceDefinition.NativeTemplate?.Information254)).ToArray();
        NativeEntryAdvantage = NativeBattleEntryRules.ResolveExpanded(battleFlags, entry.EncounterAbilityFlags, activeEnemies, ref random, ref nativeCrtRandom, definition.Tuning.UseCrtBattleRandom);
        foreach (BattleCombatant actor in combatants.Where(actor => actor.IsActive))
        {
            ushort saved = NativeSavedStatusBits(actor);
            if (NativeEntryAdvantage is 1 or 2)
            {
                if (actor.IsPlayer)
                {
                    uint passive = actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? throw new NotSupportedException("Native enemy advantage requires the party's actual saved passive flags.");
                    if ((passive & 0x10000) == 0)
                    {
                        actor.Atb = InitialDisadvantagedPartyGauge(actor);
                    }
                }
                else
                {
                    actor.Atb = (saved & 5) == 0 ? AtbMaximum : 0;
                }
            }
            else if (NativeEntryAdvantage is 3 or 4)
            {
                actor.Atb = actor.IsPlayer && (saved & 5) == 0 ? AtbMaximum : 0;
            }
            if ((saved & 1) == 0 && (NativeEntryAdvantage == 2 && actor.IsPlayer || NativeEntryAdvantage == 4 && !actor.IsPlayer))
            {
                actor.NativeStatus1 |= 0x800000;
            }
        }
    }

    private int InitialDisadvantagedPartyGauge(BattleCombatant actor)
    {
        BattleInitialAtbRule? rule = definition.StatusTimingPolicy?.InitialAtb;
        return rule?.AppliesTo(actor.NativeActorIndex, actor.EquipmentIds) == true ? rule.DisadvantagedPercent * (AtbMaximum / 100) : 0;
    }

    private void RestoreNativeEntry(BattleSnapshot snapshot)
    {
        if ((snapshot.NativeEntryAdvantage is null) != (definition.NativeEntry is null) || snapshot.NativeEntryAdvantage > 4)
        {
            throw new InvalidDataException("Native encounter advantage is missing or outside its original BYTE0..4 contract.");
        }
        NativeEntryAdvantage = snapshot.NativeEntryAdvantage;
    }
}
