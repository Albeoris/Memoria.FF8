using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private bool _detectItems;
    private int _inspectionPage;

    private void Inspect(BattleUnit target, bool detectItems)
    {
        ScannedSlot = target.Slot;
        _detectItems = detectItems;
        _inspectionPage = 0;
        NextInspectionPage();
    }

    private void NextInspectionPage()
    {
        BattleMessage = null;
        if (ScannedSlot is not int slot)
        {
            return;
        }

        BattleUnit target = Unit(slot);
        BattleMessage = _detectItems ? NextHeldItem(target) : NextScanDetail(target);
        if (BattleMessage == null)
        {
            ScannedSlot = null;
        }
        else
        {
            _messageDuration = 2 * Ff9Session.FieldTicksPerSecond;
        }
    }

    private string? NextHeldItem(BattleUnit target)
    {
        bool first = _inspectionPage == 0;
        while (_inspectionPage < target.StealItems.Count)
        {
            _inspectionPage++;
            int item = target.StealItems[target.StealItems.Count - _inspectionPage];
            if (item != byte.MaxValue)
            {
                return Resources.Assets.BattleDetect(item);
            }
        }
        return first ? Resources.Assets.BattleLibra[9] : null;
    }

    private string? NextScanDetail(BattleUnit target)
    {
        Ff9Resources assets = Resources.Assets;
        IReadOnlyList<string> text = assets.BattleLibra;
        while (_inspectionPage < 18)
        {
            int page = _inspectionPage++;
            if (page == 0)
            {
                string name = target.Member is PartyMember member ? CharacterName(member) : Resources.Messages[Resources.Scene.Patterns[PatternIndex].Spawns[target.Slot - 4].MonsterIndex];
                return $"{name}{text[10]}{target.Level}";
            }
            if (page == 1)
            {
                return $"{text[11]}{target.Hp}{text[13]}{target.MaxHp}{text[12]}{target.Mp}{text[13]}{target.MaxMp}";
            }
            if (page < 10)
            {
                int bit = page - 2;
                if (target.Monster != null && (target.Monster.Category & 1 << bit) != 0)
                {
                    return text[bit];
                }
            }
            else
            {
                int element = page - 10;
                if ((target.Elements.Weak & ~target.Elements.Immune & 1 << element) != 0)
                {
                    return assets.BattleWeakness(element);
                }
            }
        }
        return null;
    }
}
