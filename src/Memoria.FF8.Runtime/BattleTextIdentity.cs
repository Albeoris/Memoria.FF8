namespace Memoria.FF8.Runtime;

/// <summary>Presentation provenance only; it never participates in battle execution or duration.</summary>
public sealed record BattleTextIdentity(string File, int Ordinal)
{
    public static BattleTextIdentity Enemy(int modelId, int ordinal) => new($"c0m{modelId:000}_dialogue_battle", ordinal);
    public static BattleTextIdentity Global(int ordinal) => new("kernel_misctexts_text", ordinal);

    internal static BattleTextIdentity? ActionTitle(NativeBattleActionDataReference data)
    {
        int index = data.Argument;
        // The high 47E970 range reads the renameable GF name from the save.
        return data.ProducerAddress switch
        {
            0x47E4C0 => new("kernel_rinoaangeloattacks_name", index),
            0x47E530 => new("kernel_zelllimits_name", index),
            0x47E590 => new("kernel_irvinlimits_name", index),
            0x47E5F0 => new("kernel_squalllimits_name", index),
            0x47E650 => new("kernel_bluemagics_name", index),
            0x47E6B0 => new("kernel_npclimits_name", index),
            0x47E970 when index < 64 => new("kernel_magicspells_name", index),
            0x47EA30 => new("kernel_battleitems_name", index),
            0x47EBD0 => new("kernel_battlecommands_name", index),
            0x47EC70 => Global(index),
            0x495050 => new("kernel_independentguardianattacks_attackname", index),
            0x495070 when index >= 64 => new("kernel_guardians_attackname", index - 64),
            0x4950A0 => new("kernel_enemyattacks_name", index),
            _ => null
        };
    }
}

public sealed partial class BattleCombatant
{
    public bool HasNativeDisplayNameOverride => NativeDisplayNameIndex.HasValue;
}
