using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Names are public identities. Packed junction bytes are local to the selected ability catalog.</summary>
public static class EngineGuardianAbilities
{
    public const string AutoRegen = "memoria/auto-regen";
    public const string AutoRevive = "memoria/auto-revive";
    public const string ChronoGuard = "memoria/chrono-guard";
    public const string DeathGuard = "memoria/death-guard";
    public const string BloodMagic = "memoria/blood-magic";
    public const string Hide = "memoria/hide";
    public const string Taunt = "memoria/taunt";
    public const string SightUnseeing = "memoria/sight-unseeing";

    // Internal command dispatch codes outside the kernel command table. Never serialized as mod ability IDs.
    public const byte TauntCommand = 225;
    public const byte SightUnseeingCommand = 226;

    public sealed record Skill(string Key, NativeGuardianForceAbilityKind Kind, byte Points, string Name, string Description, byte Command = 0);
    public static ImmutableArray<Skill> Skills { get; } =
    [
        new(AutoRegen, NativeGuardianForceAbilityKind.Character, 200, "Auto-Regen", "Automatically restores HP over time."),
        new(AutoRevive, NativeGuardianForceAbilityKind.Character, 250, "Auto-Revive", "Revives the wearer once per battle."),
        new(ChronoGuard, NativeGuardianForceAbilityKind.Party, 150, "Chrono Guard", "Prevents Haste, Slow and Stop on both sides."),
        new(DeathGuard, NativeGuardianForceAbilityKind.Party, 150, "Death Guard", "Prevents Zombie, Doom and instant death on both sides, except for undead."),
        new(BloodMagic, NativeGuardianForceAbilityKind.Command, 250, "Blood Magic", "Spend 30% of max HP after each spell instead of magic. Can cause KO. Replaces Magic.", 2),
        new(Hide, NativeGuardianForceAbilityKind.Character, 150, "Hide", "At low HP, hide behind the ally with the most HP."),
        new(Taunt, NativeGuardianForceAbilityKind.Command, 150, "Taunt", "Intercept one enemy's next single-target attack on the party.", TauntCommand),
        new(SightUnseeing, NativeGuardianForceAbilityKind.Command, 150, "Sight Unseeing", "While Blind, deliver a double-strength strike and remove Blind.", SightUnseeingCommand)
    ];

    public static bool IsKnown(string? key) => Skills.Any(skill => skill.Key == key);

    public static Skill? FindStandaloneCommand(int command)
    {
        return command is TauntCommand or SightUnseeingCommand ? Skills.Single(skill => skill.Command == command) : null;
    }

    internal static ImmutableArray<NativeGuardianForceAbilityExtension> Bind(ImmutableArray<NativeGuardianForceAbilityExtension> current, IEnumerable<string> requested)
    {
        HashSet<string> keys = requested.ToHashSet(StringComparer.Ordinal);
        if (keys.Count == 0 && (current.IsDefaultOrEmpty || !current.Any(entry => IsKnown(entry.Id))))
        {
            return current;
        }
        List<NativeGuardianForceAbilityExtension> result = current.IsDefault ? [] : current.Where(entry => !IsKnown(entry.Id)).ToList();
        HashSet<int> occupied = result.Select(entry => entry.Ability).ToHashSet();
        int slot = NativeGuardianForceAbilityExtension.EndAbility;
        foreach (Skill skill in Skills.Where(skill => keys.Contains(skill.Key)))
        {
            do
            {
                slot--;
            }
            while (occupied.Contains(slot));
            if (slot < NativeGuardianForceAbilityExtension.FirstAbility)
            {
                throw new InvalidDataException($"No junction storage slot is available for '{skill.Key}'.");
            }
            result.Add(new(skill.Key, slot, skill.Kind, skill.Points, skill.Command, 0, 0, skill.Name, skill.Description));
        }
        return result.ToImmutableArray();
    }
}

public sealed partial record NativeCharacterVitals
{
    public bool HasEquippedCommand(int row, string key) => HasEquippedAbility(Records[row].Junction.Commands, NativeCharacterJunction.EquippedCommandCount, key);
    public bool HasEquippedPassive(int row, string key) => HasEquippedAbility(Records[row].Junction.Abilities, 4, key);

    private bool HasEquippedAbility(uint packed, int count, string key)
    {
        for (int slot = 0; slot < count; slot++)
        {
            int id = (byte)(packed >> (slot * 8));
            if (id >= NativeGuardianForceAbilityExtension.FirstAbility && Definitions.FindAbilityExtension(id)?.Id == key)
            {
                return true;
            }
        }
        return false;
    }

    public bool HasActiveGuardianGuard(string key)
    {
        return !MenuDefinitions.Extensions.IsDefaultOrEmpty && MenuDefinitions.Extensions.Any(extension => extension.Id == key && HasActivePassiveAbility(extension.Ability));
    }
}
