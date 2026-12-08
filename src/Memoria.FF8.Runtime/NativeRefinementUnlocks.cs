using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeRefinementUnlockRule([property: JsonRequired] LocalizedResultTemplate Template, [property: JsonRequired] int MaximumNoticesPerGuardian)
{
    public void Validate()
    {
        if (Template is null || MaximumNoticesPerGuardian is < 1 or > 8)
        {
            throw new InvalidDataException("Refinement results require a localized template and one to eight notices per Guardian Force.");
        }
        Template.Validate("guardian", "output");
    }
}

public sealed record BattleRefinementUnlock(int GuardianForceId, int AbilityId, int RecipeIndex, byte Kind, byte Output)
{
    public bool IsMagic => Kind is 0 or 2;
}

public sealed partial record NativeRefinementDefinitions
{
    public BattleRefinementUnlock[] BattleUnlocks(NativeCharacterVitals before, NativeCharacterVitals after, NativeRefinementUnlockRule rule)
    {
        Validate();
        rule.Validate();
        if (!string.Equals(KernelHash, before.KernelSha256, StringComparison.OrdinalIgnoreCase) || !string.Equals(KernelHash, after.KernelSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Refinement results require the recipe definitions for the selected character kernel.");
        }
        List<BattleRefinementUnlock> notices = [];
        int[] previousLevels = new int[after.GuardianForces.Length];
        int[] finalLevels = new int[after.GuardianForces.Length];
        int[] noticeCounts = new int[after.GuardianForces.Length];
        for (int id = 0; id < after.GuardianForces.Length; id++)
        {
            if ((after.GuardianForces[id].Flags & 1) != 0)
            {
                NativeStatCurve curve = after.Definitions.GuardianForces[id];
                previousLevels[id] = NativeStatDefinitions.Level(before.GuardianForces[id].Experience, curve);
                finalLevels[id] = NativeStatDefinitions.Level(after.GuardianForces[id].Experience, curve);
            }
        }
        for (int ability = 97; IsRefinementAbility(ability); ability++)
        {
            int previous = 0;
            int final = 0;
            int owner = -1;
            for (int id = 0; id < after.GuardianForces.Length; id++)
            {
                if (finalLevels[id] == 0 || !after.GuardianForces[id].HasLearnedAbility(ability))
                {
                    continue;
                }
                previous = Math.Max(previous, previousLevels[id]);
                if (finalLevels[id] > final)
                {
                    final = finalLevels[id];
                    owner = id;
                }
            }
            if (owner < 0 || final <= previous)
            {
                continue;
            }
            NativeRefinementAbility definition = Ability(ability);
            for (int index = definition.First; index <= definition.Last && noticeCounts[owner] < rule.MaximumNoticesPerGuardian; index++)
            {
                if (Tables[definition.Kind][index] is { } recipe && previous < recipe.Requirement && recipe.Requirement <= final)
                {
                    notices.Add(new(owner, ability, index, definition.Kind, recipe.Output));
                    noticeCounts[owner]++;
                }
            }
        }
        return notices.OrderBy(notice => notice.GuardianForceId).ToArray();
    }
}
