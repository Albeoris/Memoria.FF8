using System.Globalization;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private byte? BlueMagicLearningCost(int itemId) => assets.ReadNativeDevourRules()?.BlueMagicLearningCosts.GetValueOrDefault(itemId, (byte)1);

    private string? ReadBlueMagicLearningStockMessage(PlayerAction action)
    {
        NativeDevourRules? rules = assets.ReadNativeDevourRules();
        if (rules is null || !rules.BlueMagicLearningCosts.TryGetValue(action.Value, out byte required) || required == 1 ||
            session.State.Economy is not { } economy || FieldItemCatalog.FieldItem(action.Value)?.CanLearnBlueMagic(session.State.LimitProgress) != true ||
            session.State.CharacterVitals is not { DreamEnabled: false } vitals || action.Quantity is not int row || (uint)row >= (uint)vitals.Records.Length ||
            vitals.Records[row].CharacterId != 3 || (vitals.Records[row].MemberFlags & 1) == 0)
        {
            return null;
        }
        int slot = NativeFieldItem.BlueMagicStockSlot(economy, action.Value, action.NativeItemSlot);
        int available = slot < 0 ? 0 : economy.Items[slot].Count;
        if (required == 0)
        {
            string item = FieldItemCatalog.ItemName(action.Value) ?? $"Item {action.Value}";
            return rules.DisabledLearningText!.Replace("{item}", item, StringComparison.Ordinal);
        }
        if (available >= required)
        {
            return null;
        }
        string name = FieldItemCatalog.ItemName(action.Value) ?? $"Item {action.Value}";
        string language = (modelOverrides as GameResourceHost)?.EffectiveContentLanguage ?? assets.Resources.Source.Language;
        return rules.InsufficientLearningStock?.Format(language, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["n"] = required.ToString(CultureInfo.InvariantCulture),
            ["have"] = available.ToString(CultureInfo.InvariantCulture),
            ["item"] = name
        }) ?? $"Need {required} {name} (have {available})";
    }
}
