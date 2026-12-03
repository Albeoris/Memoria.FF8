using System.Buffers.Binary;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

/// <summary>Read-only FFVII party/inventory projection for the existing shared menu.</summary>
internal static class Ff7PlayerMenuProjection
{
    internal static MenuData Create(Ff7Progress progress, IReadOnlyList<int> party, Ff7CharacterPresentationIdentity identities, IReadOnlyDictionary<int, string> itemNames, IReadOnlyDictionary<int, string> itemDescriptions, string location, TimeSpan elapsed, bool canSave, Func<Ff7CharacterDisplayIdentity, UiImageSource> portrait, IReadOnlyList<Ff7GuestFieldVitalsView>? guests = null)
    {
        MenuData data = new() { Location = location, Currency = checked((int)progress.Gil), PlayTime = elapsed, SaveAvailable = canSave, ShowSeeDRank = false };
        data.SupportedActions.UnionWith(["ff7-save", "ff7-load", "ff7-world", "ff7-close", "ff7-materia-character", "ff7-materia-slot", "ff7-materia-equip", "ff7-character-menu-select", "ff7-order-apply", "ff7-phs-apply"]);
        data.SupportedActions.UnionWith(["ff7-equip-slot", "ff7-equip-apply", "ff7-limit-select-level", "ff7-limit-apply", "ff7-field-item-select", "ff7-field-magic-select", "ff7-field-recovery-apply"]);
        data.SupportedActions.UnionWith(["ff7-story-party-slot", "ff7-story-party-member", "ff7-story-party-confirm"]);
        int[] partyOrder = party.Where(character => character != 255).Distinct().ToArray();
        IEnumerable<int> reserves = progress.Characters.Where(character => !Ff7NativeCharacterIdentity.IsPartyMember(partyOrder, character.Id) && (progress.AvailableCharacters & (1 << character.Id)) != 0).Select(character => character.Id);
        foreach (int story in partyOrder.Concat(reserves))
        {
            int recordId = Ff7NativeCharacterIdentity.RecordId(story);
            Ff7CharacterState character = progress.Characters.Single(character => character.Id == recordId);
            string nativeName = Ff7CharacterDisplayName.Resolve(progress.Characters, story);
            Ff7CharacterDisplayIdentity identity = identities.Resolve(story, nativeName);
            MenuCharacter display = new() { Id = "ff7-character/" + story, Name = identity.Name, InParty = partyOrder.Contains(story), Level = character.Level, CurrentHp = character.HitPoints, HpDisplay = character.HitPoints.ToString(System.Globalization.CultureInfo.InvariantCulture), Portrait = portrait(identity) };
            ushort maximumHp = BinaryPrimitives.ReadUInt16LittleEndian(character.NativeRecord.AsSpan(56));
            display.MaximumHp = maximumHp is 0 or ushort.MaxValue ? null : maximumHp;
            if (guests?.SingleOrDefault(guest => guest.StoryCharacter == story) is { } guest)
            {
                display.Level = guest.Level;
                display.CurrentHp = guest.Hp;
                display.HpDisplay = guest.Hp.ToString(System.Globalization.CultureInfo.InvariantCulture);
                display.MaximumHp = guest.MaximumHp;
                display.Experience = guest.Experience;
            }
            else
            {
                display.Stats["MP"] = character.MagicPoints;
                display.Experience = checked((int)character.Experience);
            }
            data.Characters.Add(display);
        }
        foreach (Ff7InventorySlot item in progress.Inventory.Where(item => item.Quantity > 0))
        {
            if (!itemNames.TryGetValue(item.ItemId, out string? name) || string.IsNullOrWhiteSpace(name) || !itemDescriptions.TryGetValue(item.ItemId, out string? description))
            {
                throw new NotSupportedException("The saved FFVII item requires its original menu name and description entries.");
            }
            data.Items.Add(new() { Id = "ff7-item/" + item.ItemId, Name = name, Quantity = item.Quantity, Description = description });
        }
        return data;
    }
}
