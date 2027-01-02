using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using System.Collections.Immutable;

namespace Memoria.FF8;

/// <summary>Projects the player's saved combatants into the shared battle roster.</summary>
internal static class BattlePartyProjection
{
    public static BattleActionDefinition[] CreateActions(NativeCharacterVitals vitals, IReadOnlyList<BattleActionDefinition> installed, GuardianForceRules? rules = null, IReadOnlyList<BattleNativeAction>? nativeActions = null, NativePocketStationState? pocket = null)
    {
        vitals.Validate();
        List<BattleActionDefinition> actions = new(installed.Count);
        foreach (BattleActionDefinition action in installed)
        {
            if (action.Ability != BattleAbility.GuardianForce)
            {
                actions.Add(action with { Statuses = action.Statuses?.ToArray() });
                continue;
            }
            actions.Add(Project(action));
        }
        for (int id = 16; id < vitals.GuardianForces.Length; id++)
        {
            actions.Add(Project(new(BattleAbility.GuardianForce, id, $"GF {id}", BattleActionEffect.Native, 0, false)));
        }
        return actions.ToArray();

        BattleActionDefinition Project(BattleActionDefinition owner)
        {
            int id = owner.Id;
            if (vitals.GetGuardianDefinition(id) is { } configured)
            {
                owner = owner with { DisplayName = vitals.GuardianForces[id].CustomName ?? configured.Name ?? owner.DisplayName };
                if (!configured.Removed && !configured.Effects.IsDefaultOrEmpty)
                {
                    IReadOnlyList<BattleNativeAction> catalog = nativeActions ?? throw new InvalidDataException("Configured GF attacks require the installed battle action catalog.");
                    ImmutableArray<BattleNativeAction> attacks = configured.Effects.Select(effect => GuardianEffectRules.Resolve(id, configured, effect, catalog, pocket)).ToImmutableArray();
                    owner = GuardianEffectRules.Project(owner, attacks[0]) with { GuardianSummon = new(configured.Mode, attacks) { RequireLearnedLimit = configured.RequireLearnedLimit } };
                }
            }
            BattleActionDefinition projected = ProjectGuardianForceAction(vitals, owner, rules);
            return vitals.IsGuardianAvailable(id) ? projected : projected with { Available = false };
        }
    }

    internal static BattleActionDefinition ProjectGuardianForceAction(NativeCharacterVitals vitals, BattleActionDefinition action, GuardianForceRules? rules = null)
    {
        return ProjectGuardianForceAction(vitals, action, rules?.DefaultSummonDamageLimit, rules?.SummonDamageLimits);
    }

    internal static BattleActionDefinition ProjectGuardianForceAction(NativeCharacterVitals vitals, BattleActionDefinition action, int? defaultLimit, IReadOnlyDictionary<int, int>? learnedLimits)
    {
        NativeGuardianForceVital gf = vitals.GuardianForces[action.Id];
        int percent = 0;
        byte flags = 0;
        for (int bit = 19; bit < 28; bit++)
        {
            NativeStatModifier modifier = vitals.Definitions.GuardianForceModifiers[bit - 19];
            if (gf.HasLearnedAbility(bit + 64) && modifier.Selector == 0)
            {
                percent += modifier.Percentage;
            }
            if (gf.HasLearnedAbility(bit + 64))
            {
                flags |= modifier.Flags;
            }
        }
        if (!vitals.Definitions.AbilityExtensions.IsDefaultOrEmpty)
        {
            foreach (NativeGuardianForceAbilityExtension extension in vitals.Definitions.AbilityExtensions.Where(extension => extension.Kind == NativeGuardianForceAbilityKind.Guardian && gf.HasLearnedAbility(extension.Ability)))
            {
                if (extension.Value == 0)
                {
                    percent += extension.Data;
                }
                flags |= extension.Parameter;
            }
        }
        int? learnedLimit = null;
        if (learnedLimits is not null)
        {
            foreach ((int ability, int limit) in learnedLimits)
            {
                if (gf.HasLearnedAbility(ability) && (learnedLimit is null || limit > learnedLimit))
                {
                    learnedLimit = limit;
                }
            }
        }
        return action with { Level = NativeStatDefinitions.Level(gf.Experience, vitals.Definitions.GuardianForces[action.Id]), DamagePercent = unchecked((byte)percent), Available = gf.HitPoints > 0 && (gf.Flags & 1) != 0, Statuses = action.Statuses?.ToArray(), NativeGuardianBoostAvailable = (flags & 1) != 0, GuardianForceSummonDamageLimit = learnedLimit ?? defaultLimit ?? action.GuardianForceSummonDamageLimit };
    }

    public static BattleCombatantDefinition[] Create(GameState state, IReadOnlyDictionary<int, string>? names, LiveMenuCatalog catalog, BattleAssets resources, IReadOnlyList<byte>? battleRows = null)
    {
        NativeCharacterVitals vitals = state.CharacterVitals ?? throw new NotSupportedException("Interactive battle requires the actual current character records.");
        NativeCharacterAppearance appearance = state.CharacterAppearance ?? throw new NotSupportedException("Interactive battle requires the current saved costume owner.");
        vitals.Validate();
        appearance.Validate();
        List<BattleCombatantDefinition> party = [];
        foreach (byte row in battleRows ?? vitals.CombatParty.Where(row => row != 255).ToArray())
        {
            NativeCharacterVital saved = vitals.Records[row];
            if (saved.HitPoints.Minimum != saved.HitPoints.Maximum)
            {
                throw new NotSupportedException("Interactive combat requires exact current HP.");
            }
            int character = saved.CharacterId;
            BattleResolvedLoadout loadout = resources.ResolveBattleLoadout(state, character, vitals.GetBattleWeapon(row));
            int weapon = loadout.Weapon.Id;
            int level = vitals.CharacterLevel(saved);
            int costume = row < appearance.Records.Length ? appearance.Records[row].Dress : 0;
            _ = resources.LoadPlayer(character, costume);
            string name = LiveMenuData.CharacterName(state, saved.CharacterId, names, catalog);
            BattlePlayerStats stats = resources.ReadPlayerStats(vitals, row, weapon);
            NativeBattleStatusAllocation nativeStatuses = resources.ReadPlayerNativeStatusData(vitals, row);
            BattleWeaponDefinition equipped = resources.WeaponDefinitions[weapon];
            ImmutableArray<byte> nativeCommandSlots = resources.ReadPlayerNativeCommandSlots(vitals, row);
            ImmutableArray<BattleNativeCommandBinding> nativeCommands = ReadCommandBindings(nativeCommandSlots, resources);
            if (vitals.HasEquippedCommand(row, EngineGuardianAbilities.BloodMagic))
            {
                string commandName = vitals.MenuDefinitions.Extensions.Single(extension => extension.Id == EngineGuardianAbilities.BloodMagic).Name!;
                nativeCommands = nativeCommands.Select(binding => binding.Command == 2 ? binding with { Name = commandName } : binding).ToImmutableArray();
            }
            party.Add(new BattleCombatantDefinition { Id = $"party-{row}", MagicRecordId = row, Name = name, IsPlayer = true, ModelId = character, Costume = costume, MaximumHp = vitals.GetMagicMaximumHitPoints(row), CurrentHp = saved.HitPoints.Minimum, Speed = Math.Max(1, stats.Speed), Attack = stats.Strength, Defense = stats.Vitality, Luck = stats.Luck, NativeKillCount = saved.KillCount, NativeDeathCount = saved.DeathCount, Hit = stats.Hit, Evasion = stats.Evasion, PhysicalPower = equipped.AttackPower, Spirit = stats.Spirit, ElementAttack = stats.ElementAttack, ElementAttackPercent = stats.ElementAttackPercent, ElementDefenses = stats.ElementDefenses, WeaponId = weapon, WeaponName = equipped.Name, WeaponProfile = loadout.WeaponProfile, NativeLimitFamilies = state.BattleLoadouts?.Get(character)?.LimitFamilies is null ? null : loadout.Families, EquipmentIds = saved.Junction.GuardianForceAssignments.ToArray(), AutoRegen = vitals.HasEquippedPassive(row, EngineGuardianAbilities.AutoRegen), AutoRevive = vitals.HasEquippedPassive(row, EngineGuardianAbilities.AutoRevive), Hide = vitals.HasEquippedPassive(row, EngineGuardianAbilities.Hide), Level = level, Magic = stats.Magic, NativeMagicInventory = saved.MagicInventory.ToArray(), Abilities = ReadCommandAbilities(nativeCommands), NativeCommands = nativeCommands, NativeCommandSlots = nativeCommandSlots, NativeLimit = resources.ReadNativeLimitDefinition(character), NativeAttack = resources.ReadPlayerNativeAttackData(vitals, row, weapon), NativePlayerStatRules = resources.ReadPlayerNativeStatRules(vitals, row, weapon), NativeGrowth = saved.Growth, NativeStatus0 = nativeStatuses.Saved, NativeStatus1 = nativeStatuses.Battle, NativeStatusResistances = nativeStatuses.Resistances.ToArray(), NativeRetainedStatusBits = (ushort)(saved.Status & 0x80), GuardianForceCompatibility = saved.GuardianForceCompatibility?.ToArray(), NativeCharacterFlag100 = resources.ReadCharacterNativeConditionFlag100(character) });
        }
        if (party.Count == 0)
        {
            throw new NotSupportedException("Battle requires a nonempty saved combat party.");
        }
        return party.ToArray();
    }

    internal static BattleSnapshot RestoreLegacyCommandProjection(BattleSnapshot snapshot, BattleAssets resources)
    {
        if (snapshot.Definition.MagicVitals is not { } vitals)
        {
            return snapshot;
        }
        BattleCombatantDefinition[]? corrected = null;
        BattleCombatantDefinition[] saved = snapshot.Definition.Combatants;
        for (int index = 0; index < saved.Length; index++)
        {
            BattleCombatantDefinition actor = saved[index];
            if (!actor.IsPlayer || actor.MagicRecordId is not int row || (uint)row >= vitals.Records.Length || actor.NativeCommandSlots.Length != 4 || actor.NativeCommands.IsDefaultOrEmpty)
            {
                continue;
            }
            if (actor.NativeCommandSlots[0] == 12 && actor.NativeCommandSlots.SequenceEqual(resources.ReadPlayerNativeCommandSlots(vitals, row)))
            {
                ImmutableArray<BattleNativeCommandBinding> legacyBindings = actor.NativeCommandSlots.Skip(1).Where(value => value != 0).Prepend((byte)1).Distinct().Select(resources.ReadNativeCommand).ToImmutableArray();
                if (actor.NativeCommands.SequenceEqual(legacyBindings) && actor.Abilities.SequenceEqual(ReadCommandAbilities(legacyBindings)))
                {
                    ImmutableArray<BattleNativeCommandBinding> bindings = ReadCommandBindings(actor.NativeCommandSlots, resources);
                    actor = actor with { NativeCommands = bindings, Abilities = ReadCommandAbilities(bindings) };
                    corrected ??= saved.ToArray();
                    corrected[index] = actor;
                }
            }
            byte command = vitals.GetReservedBattleCommand(row);
            if (command is 0 or 1 || actor.NativeCommandSlots.Contains(command) || actor.NativeCommands[^1].Command != command)
            {
                continue;
            }
            ImmutableArray<byte> slots = resources.ReadPlayerNativeCommandSlots(vitals, row);
            if (!actor.NativeCommandSlots.SequenceEqual(slots))
            {
                continue;
            }
            ImmutableArray<BattleNativeCommandBinding> current = ReadCommandBindings(slots, resources);
            ImmutableArray<BattleNativeCommandBinding> previous = current.Add(resources.ReadNativeCommand(command));
            if (!actor.NativeCommands.SequenceEqual(previous) || !actor.Abilities.SequenceEqual(ReadCommandAbilities(previous)))
            {
                continue;
            }
            corrected ??= saved.ToArray();
            corrected[index] = actor with { NativeCommands = current, Abilities = ReadCommandAbilities(current) };
        }
        return corrected is null ? snapshot : snapshot with { Definition = snapshot.Definition with { Combatants = corrected } };
    }

    private static ImmutableArray<BattleNativeCommandBinding> ReadCommandBindings(ImmutableArray<byte> slots, BattleAssets resources)
    {
        return ReadCommandBindings(slots, resources.ReadNativeCommand);
    }

    internal static ImmutableArray<BattleNativeCommandBinding> ReadCommandBindings(ImmutableArray<byte> slots, Func<byte, BattleNativeCommandBinding> read)
    {
        return slots.Where(command => command != 0).Distinct().Select(read).ToImmutableArray();
    }

    internal static BattleAbility[] ReadCommandAbilities(ImmutableArray<BattleNativeCommandBinding> commands)
    {
        return commands.Select(binding => BattleCommandPresentation.AbilityFor(binding.Command)).Distinct().ToArray();
    }

    public static BattleCombatantDefinition[] CreateNewGame(GameAssets assets, LiveMenuCatalog catalog, BattleAssets resources)
    {
        return Create(new GameState { CharacterVitals = assets.ReadNewGameCharacterVitals(), CharacterAppearance = assets.ReadNewGameCharacterAppearance() }, null, catalog, resources);
    }
}
