using System.Diagnostics;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private string? learnedAngeloAbilityId;
    private string? learnedAngeloOwnerId;

    internal bool PresentAngeloLearning(NativeLimitProgress? before, NativeLimitProgress? after)
    {
        if (before is null || after is null)
        {
            return false;
        }
        int learned = after.AngeloFlags & ~before.AngeloFlags;
        if (learned == 0)
        {
            return false;
        }
        MenuData data = _liveProvider?.Invoke() ?? Data;
        string? selectedOwner = Character?.Id;
        for (int ability = 0; ability < 8; ability++)
        {
            if ((learned & (1 << ability)) == 0)
            {
                continue;
            }
            string abilityId = $"limit-{ability}";
            MenuCharacter[] owners = data.Characters.Where(character => HasLearnedCombineMove(character, abilityId)).ToArray();
            MenuCharacter? owner = owners.FirstOrDefault(character => character.NativeId == 4)
                ?? owners.FirstOrDefault(character => character.Id == selectedOwner)
                ?? owners.FirstOrDefault(character => character.InParty)
                ?? owners.FirstOrDefault();
            if (owner is null)
            {
                continue;
            }
            Open("status-angelo");
            _characterId = owner.Id;
            learnedAngeloOwnerId = owner.Id;
            learnedAngeloAbilityId = abilityId;
            SelectEntry("status-angelo", abilityId);
            return true;
        }
        return false;
    }

    private static bool HasLearnedCombineMove(MenuCharacter character, string abilityId)
    {
        IEnumerable<MenuCharacter> sources = character.LimitSources.Count > 0 ? character.LimitSources : [character];
        return sources.Any(source => source.NativeLimitCommand == 19 && source.LimitFamily != BattleLimitFamily.AngelWing && source.LimitMoves.Any(move => move.Id == abilityId && move.Learned == true));
    }

    private void ClearAngeloLearningReview()
    {
        learnedAngeloAbilityId = null;
        learnedAngeloOwnerId = null;
    }

    private UiColor? AngeloLearnedAbilityColor(string abilityId)
    {
        return Character?.Id == learnedAngeloOwnerId && learnedAngeloAbilityId == abilityId
            ? LearnedAbilityHighlight.Color(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency)
            : null;
    }
}
