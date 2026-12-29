using System.Buffers.Binary;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public bool MasterAbilities { get; set; }

    internal void ApplyBooster(PartyBooster action, PartyCatalog catalog, int scenario)
    {
        switch (action)
        {
            case PartyBooster.MasterAbilities:
                MasterAbilities = true;
                LearnEquipmentAbilities(catalog, scenario);
                break;
            case PartyBooster.MaxLevel:
                foreach (PartyMember member in Party.Members)
                {
                    int levels = catalog.Levels.Length - 1;
                    member.StrengthGrowth = Math.Max(member.StrengthGrowth, (ushort)(3 * levels));
                    member.MagicGrowth = Math.Max(member.MagicGrowth, (ushort)(3 * levels));
                    member.SpiritGrowth = Math.Max(member.SpiritGrowth, (ushort)levels);
                    member.Level = catalog.Levels.Length;
                    member.Experience = catalog.Experience[levels];
                    member.MaxCapacity = 99;
                    member.BaseCharacterId = catalog.CharacterIds[member.MenuType];
                    member.Update(catalog, initialize: false, rebuild: false, scenario);
                }
                break;
            case PartyBooster.MaxGil:
                Gil = 9999999;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    internal void LearnEquipmentAbilities(PartyCatalog catalog, int scenario)
    {
        if (!MasterAbilities)
        {
            return;
        }
        HashSet<int> available = [];
        foreach ((int id, int count) in Inventory)
        {
            if (count > 0 && (catalog.Items[id].Type & 0xf8) != 0)
            {
                available.UnionWith(catalog.Items[id].Abilities);
            }
        }
        foreach (PartyMember member in Party.Members)
        {
            if (!member.UsesAbilityPoints)
            {
                continue;
            }
            HashSet<int> abilities = [..available];
            foreach (int id in member.Equipment)
            {
                if (id != byte.MaxValue)
                {
                    abilities.UnionWith(catalog.Items[id].Abilities);
                }
            }
            PartyAbility[] skills = catalog.Learnable[member.MenuType];
            bool changed = false;
            for (int i = 0; i < skills.Length; i++)
            {
                PartyAbility skill = skills[i];
                // The blue mage learns active abilities without an equipment source.
                if (skill.Id != 0 && (abilities.Contains(skill.Id) || member.SerialId == 9 && skill.Id < 192) && member.AbilityPoints[i] < skill.MaxAp)
                {
                    member.AbilityPoints[i] = skill.MaxAp;
                    changed = true;
                }
            }
            if (changed)
            {
                member.Update(catalog, initialize: false, rebuild: false, scenario);
            }
        }
    }
}

public sealed partial class Ff9Session
{
    private PartyMenu OpenPartyMenu()
    {
        Progress.LearnEquipmentAbilities(resources.Party, BinaryPrimitives.ReadUInt16LittleEndian(Machine.Globals));
        return Configuration.OpenMenu();
    }
}
