using Memoria.Battle;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private readonly HashSet<byte> discoveries = [];
    private readonly HashSet<CrossoverGuestDrawSource> exhausted = [];

    // IX exposes one learnable spell on a monster. AI attacks are not a source of spells.
    internal static BattleActionDefinition? DrawSpell(PartyCatalog catalog, BattleMonster monster, IEnumerable<BattleActionDefinition> definitions)
    {
        int id = monster.BlueMagicId;
        if (id == 0 || Ff9BattleProfile.DescribeContact(catalog, id) is not { } contact)
        {
            return null;
        }
        IEnumerable<SpellTemplate> tiers = catalog.Commands.Where(command => command.Abilities.Contains(id))
            .SelectMany(command => command.Abilities).Distinct()
            .Select(ability => Ff9BattleProfile.DescribeContact(catalog, ability)).OfType<CombatContact>()
            .Select(entry => new SpellTemplate(entry.Effect, entry.Power));
        CombatSpell source = CombatSpell.Learn(string.Empty, 0, new(contact.Effect, contact.Power), tiers);
        return CombatSpell.Bind([source], definitions, Ff8CombatActions.DescribeSpell).Select(pair => pair.Host).SingleOrDefault();
    }

    private void AddDrawCommands(List<BattleGuestCommand> commands, CrossoverFf8BattleKit kit, BattleAssets assets, BattleResources scene, BattlePattern formation)
    {
        bool draw = kit.Commands.Contains((byte)6);
        bool magic = kit.Commands.Contains((byte)2);
        if (!draw && !magic)
        {
            return;
        }
        GameplayPreferences preferences = document!.Progression?.Rules.Preferences ?? new();
        CrossoverGuestDrawPolicy policy = new(DrawPolicy, preferences.Tuning.DrawBonus);
        NativeKnownMagic? known = document.Progression?.Collections.KnownMagic is { } words ? new(NativeInputConfiguration.OriginalInitHash, words) : null;
        HashSet<int> stocked = working!.GetMagicInventory(kit.RecordRow).Select(stock => (int)stock.SpellId).ToHashSet();
        bool matched = false;
        for (int i = 0; i < formation.Spawns.Count; i++)
        {
            int monster = formation.Spawns[i].MonsterIndex;
            BattleActionDefinition? spell = DrawSpell(session.Catalog, scene.Scene.Monsters[monster], assets.ActionDefinitions);
            if (spell?.NativeAction is not { } action || !working.SupportsStockedSpell(spell.Id))
            {
                continue;
            }
            byte id = checked((byte)spell.Id);
            string name = spell.DisplayName ?? spell.Name;
            CrossoverGuestAbility ability = CrossoverGuestAbilityCatalog.Choice(action, "Magic", 1) with { Name = name };
            if (magic && stocked.Add(id))
            {
                // A different visitor can supply a shared stock without invalidating the menu index.
                commands.Add(EightAbility(kit, ability, assets) with
                {
                    Visible = () => working!.GetMagicInventory(kit.RecordRow).Any(stock => stock.SpellId == id)
                });
            }
            if (!draw)
            {
                continue;
            }
            matched = true;
            CrossoverGuestDrawSource source = new(i + 4, id);
            string label = $"{scene.Messages.GetValueOrDefault(monster, string.Empty)} {i + 1}";
            bool Live(BattleUnit unit) => unit.Slot == source.ActorSlot && unit.Active && unit.Targetable && unit.Alive && !unit.Hidden;
            bool Available(IReadOnlyList<BattleUnit> units) => !exhausted.Contains(source) && units.Any(Live);
            string Display() => discoveries.Contains(id) || known?.Contains(id) == true ? name : "????";
            BattleAttack stock = new(Ff9BattleProfile.Targets(new CombatTargeting(TargetScope.Self, true, false)), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            commands.Add(new BattleGuestCommand($"Draw Stock {name}", stock, 0)
            {
                MenuLabel = () => $"Draw Stock {Display()} · {label}",
                HasSource = Available,
                ChangesStats = true,
                Available = () => MagicInventoryResolver.Resolve(working!, kit.RecordRow).Capacity(id) > 0,
                Execute = selection => Execute(selection, false)
            });
            commands.Add(EightContact(kit, ability, action) with
            {
                Name = $"Draw Cast {name}",
                MenuLabel = () => $"Draw Cast {Display()} · {label}",
                HasSource = Available,
                Execute = selection => Execute(selection, true)
            });

            BattleGuestOperation Execute(BattleGuestSelection selection, bool cast)
            {
                BattleUnit target = selection.Units.Single(Live);
                // The IX monster table has no additional Draw-slot resistance.
                int quantity = policy.Quantity(CurrentKit(kit), working!, target.Level, spell.DrawResist, 0, selection.RandomByte());
                if (quantity == 0)
                {
                    return new(true, "Draw failed.");
                }
                working = NativeBattleDrawRules.Resolve(working!, kit.RecordRow, id, quantity, cast, out MagicStockMutation? receipt);
                if (!cast && receipt?.Accepted is not > 0)
                {
                    return new(true, "No room to stock this magic.");
                }
                discoveries.Add(id);
                if (preferences.DrawOncePerSpell)
                {
                    exhausted.Add(source);
                }
                if (cast)
                {
                    ApplyAffinity(kit.RecordRow, action);
                    BattleDrawCastRule? scale = policy.Rules?.Cast;
                    return new(false, Links: new(ScaleDamage: amount => NativeBattleDrawRules.ScaleCast(amount, scale?.ConsumeRandom == false ? (byte)0 : checked((byte)selection.RandomByte()), scale)));
                }
                ReprojectKits();
                return new(true, $"Drew {receipt!.Accepted} {name}.");
            }
        }
        if (draw && !matched)
        {
            commands.Add(Unavailable("Draw", 0, "No enemy in this formation offers compatible magic."));
        }
    }
}
