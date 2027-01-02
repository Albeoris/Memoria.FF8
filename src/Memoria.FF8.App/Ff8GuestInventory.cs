using System.Collections.Immutable;
using System.Globalization;
using Albeoris.Games.FF8.Jsm.Core;
using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class Ff8GuestInventory(CombinedSessionSave source, CharacterAppearanceMapping actor, CharacterAppearanceMapping[] mappings, Func<string, string, string> localize) : GuestInventory(source, actor, mappings, localize)
{
    private GameResourceHost host = null!;
    private GameAssets game = null!;
    private LiveMenuCatalog catalog = null!;
    private GameplaySaveComponentDocument document = null!;
    private GameState state = null!;
    private MenuData data = null!;
    private MenuCharacter member = null!;
    private ImmutableArray<NativeCharacterStatPolicy> statPolicies = [];
    private NativeCharacterVitals Vitals => state.CharacterVitals!;
    private NativeInputConfiguration Input => state.InputConfiguration!;
    internal override string Name => CrossoverGuestFieldVitals.ReadGuestName(document, Character);
    internal override string Summary => $"HP {member.HpDisplay}/{member.MaximumHp}";

    protected override void Load(LaunchOptions options)
    {
        document = CrossoverSaveAdapter.ReadFf8(Source);
        GameplaySaveProgression progress = document.Progression ?? throw new InvalidDataException("This FFVIII save has no menu owners.");
        if (OwnerMappings.First().StoryGame == SessionGame.Ff7 && (Source.Ff7 is not null || !string.IsNullOrWhiteSpace(options.Ff7GameDirectory)))
        {
            Ff7EnemyLevelRules levels = Ff7Scene.EnemyIntegrationLevelRules(document, progress.Rules.Preferences.Difficulty);
            statPolicies = CrossoverGuestBalance.InventoryPolicies(options, Source, OwnerMappings, levels.MaximumCharacterLevel);
        }
        host = GameResourceHost.OpenForPlayerLoad(options, progress.Rules.Preferences.Difficulty);
        game = new(options.GameDirectory, resources: host.Resources);
        catalog = LiveMenuCatalog.ReadInstalled(game);
        ReadOwner(progress);
    }

    protected override void ReloadOwner()
    {
        document = CrossoverSaveAdapter.ReadFf8(Source);
        ReadOwner(document.Progression!);
    }

    private void ReadOwner(GameplaySaveProgression progress)
    {
        NativeCharacterVitals saved = document.RestoreCharacterVitals(game.ReadNewGameCharacterVitals());
        if (CrossoverGuestRecord.FindOriginalRow(saved, Character) < 0)
        {
            throw new InvalidOperationException(Unavailable);
        }
        NativeCharacterVital[] records = saved.Records.Select((record, row) => record with { CharacterId = checked((byte)row) }).ToArray();
        byte[] party = Party.Prepend(Character).Distinct().Where(id => CrossoverGuestRecord.FindOriginalRow(saved, id) >= 0).Take(3).Select(id => checked((byte)id)).Concat(Enumerable.Repeat(byte.MaxValue, 3)).Take(3).ToArray();
        NativeCharacterVitals projected = CrossoverGuestRecord.WithLoadoutMaximumHp(saved with { CombatParty = party, DreamEnabled = false, Records = records }, document.BattleLoadouts);
        if (!statPolicies.IsEmpty)
        {
            projected = projected with { Definitions = projected.Definitions with { StatPolicies = statPolicies } };
            CrossoverGuestBalance.ClampHitPoints(projected, Party);
        }
        NativeInputConfiguration input = game.ReadNewGameInputConfiguration();
        if (progress.Rules.Input is { } configuration)
        {
            input = input with { Options = configuration.Options, ButtonMap = configuration.ButtonMap };
        }
        state = new GameState
        {
            Scene = document.Resume.Kind == GameplaySaveResumeKind.World ? SceneKind.WorldMap : SceneKind.Field,
            FieldId = document.Resume.FieldId,
            GameplaySceneFacts = progress.SceneFacts,
            WorldControls = progress.Story.Controls is { } controls ? NativeWorldControlState.CreateNewGame() with { EventFlags103 = controls.Flags, EventFlags104 = controls.EventFlags, Menu209 = controls.Menu, MusicKeep207 = controls.MusicKeep } : null,
            CharacterVitals = projected,
            BattleLoadouts = document.BattleLoadouts,
            Economy = document.Economy.Restore(game.ReadNewGameEconomy()),
            GameplayPreferences = progress.Rules.Preferences,
            InputConfiguration = input,
            LimitProgress = document.Limits.Restore(game.ReadNewGameLimitProgress())
        };
        data = LiveMenuData.Build(state, progress.SceneFacts?.Names, catalog, Party.ToHashSet(), menuRules: host.GameplayPolicy.MenuRules);
        member = data.Characters.Single(character => character.Id == $"character-{Character}");
    }

    protected override void Release()
    {
        game?.Dispose();
        host?.Dispose();
    }

    protected override Entry[] OwnerSections()
    {
        string? Sealed(PlayerActionKind action) => NativeFieldMenuSeals.Blocks(action, Input) ? NativeFieldMenuSeals.BlockedMessage : null;
        return
        [
            Category(GuestInventorySection.Items, "Items", Items, unavailable: Sealed(PlayerActionKind.UseFieldItem)),
            Category(GuestInventorySection.Magic, "Magic", Magic, unavailable: Sealed(PlayerActionKind.UseFieldMagic)),
            Category(GuestInventorySection.GuardianForces, "Guardian Forces", Guardians),
            Category(GuestInventorySection.Junctions, "Junctions", Junctions),
            Category(GuestInventorySection.Commands, "Commands", () => Abilities(true)),
            Category(GuestInventorySection.Abilities, "Abilities", () => Abilities(false))
        ];
    }

    private Entry[] Items()
    {
        List<Entry> items = [];
        foreach (MenuItem row in data.Items.Where(row => row.Quantity > 0 && row.NativeFieldUseSupported))
        {
            int id = int.Parse(row.Id.AsSpan("item-".Length), CultureInfo.InvariantCulture);
            if (catalog.ItemDefinition(id)?.NativeUse is not { } item || item.SupportsBattleUse || item.SupportsNameUse)
            {
                continue;
            }
            string stock = $"×{row.Quantity}";
            if (item.SupportsGuardianForceUse)
            {
                items.Add(Group(row.Name, stock, () => GuardianTargets(id, item, row.NativeFieldForgetsAbility)));
            }
            else if (item.SupportsBlueMagicUse)
            {
                items.Add(Action(row.Name, stock, () =>
                {
                    byte? cost = game.ReadNativeDevourRules()?.BlueMagicLearningCosts.GetValueOrDefault(id, (byte)1);
                    var learned = item.LearnBlueMagic(Vitals, state.Economy!, state.LimitProgress!, id, Character, cost, row.NativeItemSlot);
                    return learned.Changed ? Save(Vitals, learned.Economy, learned.Progress) : throw new InvalidOperationException(Unavailable);
                }, member.NativeFieldItemTargetAllowed && member.NativeId == (int)CharacterId.Quistis ? null : Unavailable));
            }
            else if (item.SupportsCharacterUse || item.SupportsInventoryUse || item.SupportsRestUse)
            {
                bool allowed = !item.SupportsCharacterUse || member.NativeFieldItemTargetAllowed;
                items.Add(Action(row.Name, stock, () => UseItem(id, item, Character), allowed ? null : Unavailable));
            }
        }
        return items.ToArray();
    }

    private Entry[] GuardianTargets(int id, NativeFieldItem item, bool forget)
    {
        return data.GuardianForces.Where(force => force.NativeId.HasValue).Select(force =>
        {
            int target = force.NativeId!.Value + 16;
            string hp = $"HP {force.CurrentHp}/{force.MaximumHp}";
            if (!forget)
            {
                return Action(force.Name, hp, () => UseItem(id, item, target));
            }
            return Group(force.Name, hp, () => force.LearningChoices.Where(choice => int.TryParse(choice.Id, out int ability) && ability is >= 0 and < 128).Select(choice =>
                Action(choice.Name, Remove, () => UseItem(id, item, target, int.Parse(choice.Id, CultureInfo.InvariantCulture)))).ToArray());
        }).ToArray();
    }

    private CombinedSessionSave UseItem(int id, NativeFieldItem item, int target, int? forgotten = null)
    {
        NativeFieldItemContext context = new(NativeFieldItemContext.AllowsRest(state.Scene, state.WorldControls?.Menu209), Input.CommandRestrictions);
        var used = item.Use(Vitals, state.Economy!, id, target, item.Type == 20 ? game.ReadFieldItemStatRules(Vitals, target) : null, forgotten, context);
        return used.Changed ? Save(used.Vitals, used.Economy) : throw new InvalidOperationException(Unavailable);
    }

    private BattleNativePlayerStatRules Rules(int row) => catalog.ReadStatRules(Vitals, row, document.BattleLoadouts?.ResolveWeaponId(Vitals.Records[row].CharacterId));

    protected override RecoveryTarget ReadTarget(int character)
    {
        NativeCharacterVital record = Vitals.Records[character];
        CombatCondition conditions = Ff8BattleProfile.Conditions.Read(record.Status & (ulong)byte.MaxValue);
        bool exact = record.HitPoints.Minimum == record.HitPoints.Maximum;
        int spirit = Rules(character).Project(Vitals.GetMagicInventory(character), record.Growth).Spirit;
        int maximum = CrossoverGuestRecord.MaximumHitPoints(Vitals, character, character, CrossoverGuestRecord.ResolveMaximumHpWeapon(document.BattleLoadouts, character));
        int hp = record.HitPoints.Minimum;
        bool available = exact && hp <= maximum && (hp == 0 || !conditions.HasFlag(CombatCondition.Death));
        return new(hp, maximum, 0, 0, spirit, available, conditions & ~CombatCondition.Death);
    }

    protected override CombinedSessionSave Receive(CombinedSessionSave paid, Delivery[] changes)
    {
        NativeCharacterVitals next = Vitals;
        foreach ((int character, FieldRecovery transfer) in changes)
        {
            next = next.ReceiveRecovery(character, transfer);
        }
        GameplaySaveComponentDocument owner = ReferenceEquals(paid.Ff8Payload, Source.Ff8Payload) ? document : CrossoverSaveAdapter.ReadFf8(paid);
        return CrossoverSaveAdapter.WithFf8(paid, owner with { Characters = SaveCharacters(next) });
    }

    private IEnumerable<(MenuItem Row, int Id, NativeFieldItem Item)> RecoveryItems(bool group)
    {
        foreach (MenuItem row in data.Items.Where(row => row.Quantity > 0 && row.NativeFieldUseSupported))
        {
            int id = int.Parse(row.Id.AsSpan("item-".Length), CultureInfo.InvariantCulture);
            if (catalog.ItemDefinition(id)?.NativeUse is { SupportsRecovery: true } item && ((item.TargetFlags & 8) != 0) == group)
            {
                yield return (row, id, item);
            }
        }
    }

    protected override bool SupportsGroups(int count) => RecoveryItems(true).Any();

    protected override Entry[] GroupActions(GroupMember[] members)
    {
        GroupMember[] eligible = members.Where(member => !member.Local || Vitals.IsRosterMember(member.Character)).ToArray();
        if (eligible.Length < 2)
        {
            return [];
        }
        return RecoveryItems(true).Select(choice => TreatGroup(choice.Row.Name, $"×{choice.Row.Quantity}", eligible, transfers =>
        {
            NativeEconomy next = choice.Item.Recover(choice.Id, Vitals, state.Economy!, Input, transfers);
            return transfers.Any(transfer => transfer.Result.HasValue) ? Save(Vitals, next) : throw new InvalidOperationException(Unavailable);
        }, eligible.Any(member => choice.Item.CanRecover(choice.Id, Vitals, Input, member.Target, all: true)))).ToArray();
    }

    protected override Entry[] RecoveryActions(RecoveryTarget target)
    {
        List<Entry> actions = [];
        foreach ((MenuItem row, int id, NativeFieldItem item) in RecoveryItems(false))
        {
            actions.Add(Treat(row.Name, $"×{row.Quantity}", target, transfer =>
            {
                NativeEconomy next = item.Recover(id, Vitals, state.Economy!, Input, transfer);
                return transfer.Result.HasValue ? Save(Vitals, next) : throw new InvalidOperationException(Unavailable);
            }, item.CanRecover(id, Vitals, Input, target)));
        }
        BattleNativePlayerStatRules rules = Rules(Character);
        foreach (MenuMagic magic in data.Magic.Where(magic => magic.CharacterId == member.Id && magic.SpellId is int spell && catalog.IsFieldMagic(spell, Input.CommandSeals)))
        {
            int spell = magic.SpellId!.Value;
            bool eligible = NativeCharacterVitals.CanRecoverWithMagic(spell, rules, target);
            actions.Add(Treat(magic.Name, magic.StockPresentation, target,
                transfer => Save(NativeMagicMenuInput.ApplyRecovery(Vitals, Character, spell, transfer, state.WorldControls, Rules, Input, catalog.IsFieldMagic)),
                eligible && data.SupportedActions.Contains($"magic-use:{magic.Id}")));
        }
        return actions.ToArray();
    }

    private Entry[] Magic()
    {
        return data.Magic.Where(magic => magic.CharacterId == member.Id && magic.SpellId is int spell && catalog.IsFieldMagic(spell, Input.CommandSeals)).Select(magic =>
            Group(magic.Name, magic.StockPresentation, () => Party.Select(target =>
            {
                MenuCharacter recipient = data.Characters.Single(character => character.Id == $"character-{target}");
                return Action(recipient.Name, $"HP {recipient.HpDisplay}/{recipient.MaximumHp}", () =>
                {
                    PlayerAction command = NativeMagicMenuProjection.PlayerAction(new("magic-use", magic.Id, recipient.Id));
                    NativeCharacterVitals next = NativeMagicMenuInput.Apply(Vitals, command, Rules(Character), state.WorldControls, Rules, Input, catalog.IsFieldMagic);
                    return Save(next);
                }, Vitals.IsMenuCharacterAvailable(target, state.WorldControls) ? null : Unavailable);
            }).ToArray(), data.SupportedActions.Contains($"magic-use:{magic.Id}") ? null : Unavailable)).ToArray();
    }

    private Entry[] Guardians()
    {
        return data.GuardianForces.Select(force => Group(force.Name, force.Owner?.Name ?? "—", () =>
        {
            bool linked = force.Owner?.Id == member.Id;
            List<Entry> options =
            [
                Action(linked ? Remove : Text("link", "Junction"), member.Name, () =>
                    Change(force.Owner is null || linked ? new("junction-gf", force.Id, member.Id) : new("junction-gf-reassign", force.Id, member.Id, force.Owner.Id)), linked || force.CanJunction(member.Id) ? null : Unavailable)
            ];
            foreach (MenuAbilityChoice choice in force.LearningChoices)
            {
                if (choice.Learned && choice.IsPassive)
                {
                    options.Add(Action(choice.Name, choice.PassiveEnabled ? "✓" : "—", () => Change(new("gf-passive-toggle", choice.Id, force.Id)), choice.PassiveAvailable ? null : Unavailable));
                }
                else if (!choice.Learned && choice.Id != force.LearningAbilityId)
                {
                    options.Add(Action(choice.Name, Text("learn", "Learn"), () => Change(new("gf-learn", choice.Id, force.Id))));
                }
            }
            return options.ToArray();
        })).ToArray();
    }

    private Entry[] Junctions()
    {
        List<Entry> result = [];
        foreach (string slot in Enumerable.Range(0, 19).Select(LiveMenuData.JunctionSlotName).Where(member.AvailableJunctionSlots.Contains))
        {
            result.Add(Group(slot, member.Junctions.GetValueOrDefault(slot, "—"), () =>
            {
                List<Entry> choices = [];
                if (member.JunctionIds.GetValueOrDefault(slot) is not (null or "0"))
                {
                    choices.Add(Action(Remove, slot, () => Change(new("junction-magic", "0", member.Id, slot))));
                }
                foreach (MenuMagic magic in data.Magic.Where(magic => magic.CharacterId == member.Id && magic.Quantity > 0 && magic.Id != member.JunctionIds.GetValueOrDefault(slot)))
                {
                    string action = magic.JunctionAvailable ? "junction-magic" : "junction-magic-reassign";
                    bool restricted = data.JunctionPlanner?.UsesSignedElementalDefense == true && slot.StartsWith("Elem-Def", StringComparison.Ordinal);
                    bool eligible = !restricted || magic.SpellId is int spell && data.JunctionPlanner!.IsMagicCandidate(magic.CharacterId, spell, slot);
                    string detail = magic.JunctionAvailable ? magic.StockPresentation : magic.AccessPresentation;
                    choices.Add(Action(magic.Name, detail, () => Change(new(action, magic.Id, member.Id, slot)), eligible ? null : Unavailable));
                }
                return choices.ToArray();
            }));
        }
        foreach (string priority in new[] { "Attack", "Magic", "Defense" })
        {
            result.Add(Action(Text("auto", "Auto") + " · " + Text(priority, priority), member.Name, () => Change(new("junction-auto", TargetId: member.Id, Value: priority))));
        }
        return result.ToArray();
    }

    private Entry[] Abilities(bool commands)
    {
        string action = commands ? "junction-command" : "junction-ability";
        List<string> ids = commands ? member.CommandIds : member.AbilityIds;
        List<MenuAbilityChoice> choices = commands ? member.AvailableCommands : member.AvailableAbilities;
        return Enumerable.Range(0, commands ? 3 : member.AbilitySlots).Select(slot =>
        {
            string position = slot.ToString(CultureInfo.InvariantCulture);
            string label = commands ? member.Commands[slot + 1] : member.Abilities[slot];
            return Group($"{slot + 1}   {label}", "", () =>
            {
                List<Entry> options = [];
                if (ids[slot] != "0")
                {
                    options.Add(Action(Remove, label, () => Change(new(action, "0", member.Id, position))));
                }
                foreach (MenuAbilityChoice choice in choices.Where(choice => !ids.Contains(choice.Id)))
                {
                    options.Add(Action(choice.Name, "", () => Change(new(action, choice.Id, member.Id, position))));
                }
                return options.ToArray();
            });
        }).ToArray();
    }

    private CombinedSessionSave Change(MenuAction edit)
    {
        PlayerAction command = NativeJunctionMenuProjection.PlayerAction(edit);
        NativeCharacterVitals next = NativeJunctionMenuInput.Apply(Vitals, command, command.Kind == PlayerActionKind.AutoJunction ? game.ReadNativeTutorialCatalog().AutoJunction : null);
        return Save(next);
    }

    private CombinedSessionSave Save(NativeCharacterVitals next, NativeEconomy? economy = null, NativeLimitProgress? limits = null)
    {
        if (ReferenceEquals(next, Vitals) && economy is null)
        {
            throw new InvalidOperationException(Unavailable);
        }
        return CrossoverSaveAdapter.WithFf8(Source, document with
        {
            Characters = SaveCharacters(next),
            Economy = economy is null ? document.Economy : GameplaySaveEconomy.Capture(economy),
            Limits = limits is null ? document.Limits : GameplaySaveLimitProgress.Capture(limits)
        });
    }

    private GameplaySaveCharacters SaveCharacters(NativeCharacterVitals next)
    {
        GameplaySaveCharacters original = document.Characters;
        // Opening a capped guest menu or paying for another guest must not lower untouched home HP.
        NativeCharacterVital[] records = next.Records.Select((record, row) => record with
        {
            CharacterId = original.Records[row].CharacterId,
            HitPoints = record.HitPoints == Vitals.Records[row].HitPoints ? original.Records[row].HitPoints : record.HitPoints
        }).ToArray();
        return GameplaySaveCharacters.Capture(next with { Records = records, CombatParty = original.CombatParty, DreamEnabled = original.DreamEnabled });
    }
}
