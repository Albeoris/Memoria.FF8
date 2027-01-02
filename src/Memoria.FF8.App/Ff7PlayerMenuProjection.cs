using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

/// <summary>Read-only FFVII party/inventory projection for the existing shared menu.</summary>
internal static class Ff7PlayerMenuProjection
{
    internal static string? FieldLocationName(Ff7FieldProcess process, IReadOnlyList<ReadOnlyMemory<byte>> texts, bool japaneseText = false, Func<int, IReadOnlyList<FieldTextToken>>? readText = null)
    {
        int index = process.MapName;
        if ((uint)index >= texts.Count || index == 0 && !process.MapNameAssigned)
        {
            return null;
        }
        try
        {
            IReadOnlyList<FieldTextToken> tokens = readText?.Invoke(index) ?? FieldText.Read(texts[index].Span, japaneseText);
            if (tokens.Any(token => token.Kind is not (FieldTextTokenKind.Glyph or FieldTextTokenKind.NewLine or FieldTextTokenKind.Color or FieldTextTokenKind.FixedSpacing)))
            {
                return null;
            }
            string name = string.Concat(tokens.Select(token => token.Kind == FieldTextTokenKind.NewLine ? " " : token.Text)).Trim();
            return name.Length == 0 ? null : name;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    internal static MenuData Create(Ff7Progress progress, IReadOnlyList<int> party, Ff7CharacterPresentationIdentity identities, IReadOnlyDictionary<int, string> itemNames, IReadOnlyDictionary<int, string> itemDescriptions, string location, TimeSpan elapsed, bool canSave, Func<Ff7CharacterDisplayIdentity, UiImageSource> portrait, IReadOnlyList<Ff7GuestFieldVitalsView>? guests = null, bool japaneseText = false, Ff7Installation? installation = null)
    {
        MenuData data = new() { Location = location, Currency = progress.Gil, PlayTime = elapsed, SaveAvailable = canSave, ShowSeeDRank = false };
        data.SupportedActions.UnionWith(["ff7-save", "ff7-load", "ff7-world", "ff7-close", "ff7-materia-character", "ff7-materia-slot", "ff7-materia-equip", "ff7-character-menu-select", "ff7-order-apply", "ff7-phs-apply"]);
        data.SupportedActions.UnionWith(["ff7-equip-slot", "ff7-equip-apply", "ff7-limit-select-level", "ff7-limit-apply", "ff7-field-item-select", "ff7-field-magic-select", "ff7-field-recovery-apply", "ff7-item-sort", "ff7-item-move", "ff7-item-swap"]);
        data.SupportedActions.UnionWith(["ff7-story-party-slot", "ff7-story-party-member", "ff7-story-party-confirm"]);
        data.SupportedActions.UnionWith(["ff7-native-save", "ff7-native-save-cancel", "ff7-enemy-integration"]);
        int[] slots = party.ToArray();
        int[] partyOrder = slots.Where(character => character != 255).Distinct().ToArray();
        IEnumerable<int> reserves = progress.Characters.Where(character => !Ff7NativeCharacterIdentity.IsPartyMember(partyOrder, character.Id) && (progress.AvailableCharacters & (1 << character.Id)) != 0).Select(character => character.Id);
        foreach (int story in partyOrder.Concat(reserves))
        {
            int recordId = Ff7NativeCharacterIdentity.RecordId(story);
            Ff7CharacterState character = progress.Characters.Single(character => character.Id == recordId);
            string nativeName = Ff7CharacterDisplayName.Resolve(progress.Characters, story, japaneseText, installation);
            Ff7CharacterDisplayIdentity identity = identities.Resolve(story, nativeName);
            int slot = Array.IndexOf(slots, story);
            Ff7GuestFieldVitalsView? guest = guests?.SingleOrDefault(view => view.StoryCharacter == story);
            MenuCharacter display = new()
            {
                Id = "ff7-character/" + story,
                Name = identity.Name,
                InParty = partyOrder.Contains(story),
                Portrait = portrait(identity),
                Ff7PartySlot = slot >= 0 ? slot : null,
                Ff7BackRow = guest?.BackRow ?? (character.NativeRecord[32] & 1) == 0
            };
            if (guest is not null)
            {
                display.Level = guest.Level;
                display.CurrentHp = guest.Hp;
                display.MaximumHp = guest.MaximumHp;
                display.Experience = guest.Experience;
                if (guest.MaximumMp != 0)
                {
                    display.Stats["MP"] = guest.Mp;
                    display.Stats["Max MP"] = guest.MaximumMp;
                }
            }
            else
            {
                display.Level = character.Level;
                display.CurrentHp = character.HitPoints;
                display.Experience = character.Experience;
                display.Ff7LevelProgress = character.NativeRecord[0x21];
                uint remaining = BinaryPrimitives.ReadUInt32LittleEndian(character.NativeRecord.AsSpan(0x80));
                if (remaining is > 0 and <= int.MaxValue)
                {
                    display.NextLevelExperience = (int)remaining;
                }
                if (!Ff7NativeCharacterIdentity.IsFlashbackAlias(story))
                {
                    display.Ff7LimitLevel = character.NativeRecord[14];
                    display.Ff7LimitGauge = character.NativeRecord[15];
                }
                ushort maximumHp = BinaryPrimitives.ReadUInt16LittleEndian(character.NativeRecord.AsSpan(56));
                display.MaximumHp = maximumHp is 0 or ushort.MaxValue ? null : maximumHp;
                display.Stats["MP"] = character.MagicPoints;
                ushort maximumMp = BinaryPrimitives.ReadUInt16LittleEndian(character.NativeRecord.AsSpan(58));
                if (maximumMp is > 0 and < ushort.MaxValue)
                {
                    display.Stats["Max MP"] = maximumMp;
                }
            }
            display.HpDisplay = display.CurrentHp?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
            data.Characters.Add(display);
        }
        foreach (Ff7InventorySlot item in Ff7NativeInventory.Normalize(progress.Inventory).Where(item => item.Quantity > 0))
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
