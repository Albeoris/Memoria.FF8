using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using System.Collections.Immutable;

namespace Memoria.FF8;

internal sealed record CrossoverGuestStatus(string Weapon, IReadOnlyDictionary<string, int> Statistics, IReadOnlyList<string> Commands, IReadOnlyList<string> Conditions, int? RemainingExperience, MenuJunctionEffects JunctionEffects)
{
    public int? BraceletRank { get; init; }
    public int EffectiveLevel { get; init; }
    public int MaximumHp => Statistics["HP"];
    public int ElementDefenseSlots { get; init; }
    public int StatusDefenseSlots { get; init; }
}

internal sealed class CrossoverGuestFieldVitals : IFf7GuestFieldRecovery, IFf7GuestArmorEquipment
{
    private readonly CrossoverGuestBalance? balance;
    private NativeCharacterVitals? projectedVitals;
    private NativeCharacterVitals? projectionSource;
    private readonly CrossoverSuspendedGuestState owner;
    private readonly ImmutableArray<Ff7MixedCombatBinding> bindings;
    private readonly Func<NativeCharacterVitals> readInstalled;
    private IReadOnlyList<Ff7GuestFieldVitalsView>? views;
    private readonly Func<GameAssets>? readAssets;
    private NativeCharacterVitals? viewsSource;
    private BattleLoadoutOverrides? viewsLoadouts;
    private (IReadOnlyDictionary<int, string>? Current, IReadOnlyDictionary<int, string>? Original) viewsNames;
    private NativeCharacterVitals? encounterSource;
    private Ff7GuestEncounterRate encounterRate;
    private StatusProjection? statusProjection;

    public CrossoverGuestFieldVitals(CrossoverSuspendedGuestState owner, IReadOnlyList<Ff7MixedCombatBinding> bindings, Func<NativeCharacterVitals> readInstalled, Func<GameAssets>? readAssets = null, CrossoverGuestBalance? balance = null)
    {
        this.balance = balance;
        this.owner = owner;
        this.bindings = bindings.ToImmutableArray();
        this.readInstalled = readInstalled;
        this.readAssets = readAssets;
        StoryCharacters = bindings.Select(binding => binding.StoryCharacter).ToImmutableArray();
    }

    public IReadOnlyList<int> StoryCharacters { get; }
    public bool SupportsBracelets => balance is not null;

    internal NativeCharacterVitals ReadProjectedVitals(Ff7Progress? preview = null)
    {
        NativeCharacterVitals source = owner.ReadFieldVitals(readInstalled, readAssets?.Invoke());
        if (balance is null)
        {
            return source;
        }
        ImmutableArray<NativeCharacterStatPolicy> policies = balance.Resolve(bindings, preview);
        if (ReferenceEquals(projectionSource, source) && projectedVitals?.Definitions.StatPolicies == policies)
        {
            return projectedVitals;
        }
        NativeCharacterVitals projected = source with { Definitions = source.Definitions with { StatPolicies = policies } };
        if (preview is null)
        {
            projectionSource = source;
            projectedVitals = projected;
        }
        return projected;
    }

    public void ApplyArmorChange(Ff7Progress candidate)
    {
        NativeCharacterVitals previous = ReadProjectedVitals();
        NativeCharacterVitals vitals = ReadProjectedVitals(candidate);
        GameplaySaveComponentDocument document = owner.Read();
        NativeCharacterVital[]? changed = null;
        foreach (Ff7MixedCombatBinding binding in bindings)
        {
            int character = binding.OriginCharacter;
            if (previous.Definitions.FindStatPolicy(character)?.JunctionRank == vitals.Definitions.FindStatPolicy(character)?.JunctionRank)
            {
                continue;
            }
            int row = ReadGuestRow(vitals, character);
            // A guest can arrive with more saved HP than the starting bracelet allows.
            ushort maximum = Math.Min(MaximumHitPoints(document, previous, row, character), MaximumHitPoints(document, vitals, row, character));
            NativeCharacterVital current = document.Characters.Records[row];
            if (current.HitPoints.Maximum > maximum)
            {
                changed ??= document.Characters.Records.ToArray();
                changed[row] = current with { HitPoints = new(Math.Min(current.HitPoints.Minimum, maximum), maximum) };
            }
        }
        if (changed is not null)
        {
            owner.Commit(owner.Revision, document with { Characters = document.Characters with { Records = changed } });
        }
    }

    public Ff7GuestEncounterRate EncounterRate
    {
        get
        {
            NativeCharacterVitals vitals = owner.ReadFieldVitals(readInstalled, readAssets?.Invoke());
            if (!ReferenceEquals(encounterSource, vitals))
            {
                byte flags = vitals.GetEncounterAbilityFlags();
                encounterRate = (flags & 8) != 0 ? Ff7GuestEncounterRate.None : (flags & 4) != 0 ? Ff7GuestEncounterRate.Half : Ff7GuestEncounterRate.Normal;
                encounterSource = vitals;
            }
            return encounterRate;
        }
    }

    public Ff7GuestFieldVitalsView Read() => ReadAll().Single();

    public IReadOnlyList<Ff7GuestFieldVitalsView> ReadAll()
    {
        NativeCharacterVitals vitals = ReadProjectedVitals();
        GameplaySaveComponentDocument document = owner.Read();
        var names = (document.Progression?.SceneFacts?.Names, document.Progression?.OriginalResidue?.Names);
        if (views is null || !ReferenceEquals(viewsSource, vitals) || !ReferenceEquals(viewsLoadouts, document.BattleLoadouts) || viewsNames != names)
        {
            views = bindings.Select(binding => ReadGuest(document, vitals, binding)).ToImmutableArray();
            viewsSource = vitals;
            viewsLoadouts = document.BattleLoadouts;
            viewsNames = names;
        }
        return views;
    }

    internal CrossoverGuestStatus? ReadStatus(int storyCharacter, GameAssets originAssets, LiveMenuCatalog catalog, Func<string, string, string> localize, string? language = null, Ff7Progress? previewProgress = null)
    {
        if (!bindings.Any(binding => binding.StoryCharacter == storyCharacter))
        {
            return null;
        }
        long resourceGeneration = originAssets.Resources.Generation;
        StatusProjection? current = statusProjection;
        bool sameResources = current is not null && ReferenceEquals(current.Assets, originAssets) && ReferenceEquals(current.Catalog, catalog) && current.ResourceGeneration == resourceGeneration && current.Language == language;
        GameplaySaveComponentDocument document = owner.Read();
        NativeCharacterVitals vitals = ReadProjectedVitals(previewProgress);
        bool guardianForms = document.Progression?.Rules.Preferences.GuardianFormsEnabled == true;
        if (!sameResources || !ReferenceEquals(current!.Vitals, vitals) || !ReferenceEquals(current.Loadouts, document.BattleLoadouts) || current.GuardianForms != guardianForms)
        {
            CrossoverGuestStatus Status(Ff7MixedCombatBinding binding)
            {
                return ProjectStatus(vitals, binding, document.BattleLoadouts, guardianForms, catalog, localize);
            }
            if (previewProgress is not null)
            {
                return Status(bindings.Single(binding => binding.StoryCharacter == storyCharacter));
            }
            current = new(originAssets, catalog, resourceGeneration, language, vitals, document.BattleLoadouts, guardianForms, bindings.ToImmutableDictionary(binding => binding.StoryCharacter, Status));
            statusProjection = current;
        }
        return current!.Guests[storyCharacter];
    }

    private static CrossoverGuestStatus ProjectStatus(NativeCharacterVitals vitals, Ff7MixedCombatBinding binding, BattleLoadoutOverrides? loadouts, bool guardianForms, LiveMenuCatalog catalog, Func<string, string, string> localize)
    {
        int row = ReadGuestRow(vitals, binding.OriginCharacter);
        vitals = CrossoverGuestRecord.ProjectIdentity(vitals, row, binding.OriginCharacter);
        NativeCharacterVital character = vitals.Records[row];
        int weapon = loadouts?.ResolveWeaponId(character.CharacterId) ?? vitals.GetBattleWeapon(row);
        BattleNativePlayerStatRules rules = catalog.ReadStatRules(vitals, row, weapon);
        IReadOnlyList<NativeMagicStock> inventory = vitals.GetMagicInventory(row);
        BattleNativePlayerStatistics computed = rules.Project(inventory, character.Growth);
        IReadOnlyDictionary<string, int> statistics = LiveMenuData.Statistics(computed).ToImmutableDictionary(StringComparer.Ordinal);
        string weaponName = catalog.WeaponName(weapon) ?? catalog.FormatSystemText("fallback.weapon.name", "Weapon {0}", weapon);
        int basicCommand = (rules.NativeStatusPassiveFlags.GetValueOrDefault() & 1) != 0 ? 12 : 1;
        ImmutableArray<string>.Builder commands = ImmutableArray.CreateBuilder<string>();
        commands.Add(catalog.CommandName(basicCommand) ?? (basicCommand == 12 ? "Mug" : localize("fallback.command.attack", "Attack")));
        bool supportsSummon = character.Junction.GuardianForceAssignments.Any(id => vitals.IsGuardianAvailable(id) && NativeAbilityMenuMetadata.SupportsSummon(id, guardianForms, catalog.FindGuardianForm)) && vitals.JunctionLearnedAbilities(row).Contains(21);
        for (int slot = 0; slot < NativeCharacterJunction.EquippedCommandCount; slot++)
        {
            int command = unchecked((byte)(character.Junction.Commands >> (8 * slot)));
            if (vitals.MenuDefinitions.IsEquippableCommand(command))
            {
                string name = catalog.AbilityName(command) ?? catalog.FormatSystemText("fallback.command-ability.name", "Command ability {0}", command);
                commands.Add(NativeAbilityMenuMetadata.CommandName(command, name, supportsSummon, localize));
            }
        }
        ImmutableArray<string>.Builder conditions = ImmutableArray.CreateBuilder<string>();
        for (int statusId = (int)NativeStatusId.Ko; statusId <= (int)NativeStatusId.Zombie; statusId++)
        {
            if ((character.Status & (1 << statusId)) != 0)
            {
                NativeStatusId status = (NativeStatusId)statusId;
                string name = status == NativeStatusId.Ko ? "KO" : status.ToString();
                conditions.Add(localize("battle.status." + name.ToLowerInvariant(), name));
            }
        }
        int? remainingExperience = rules.Level < vitals.MaximumCharacterLevel ? LiveMenuData.ExperienceToNextLevel(character.Experience, vitals.Definitions.Characters[character.CharacterId], vitals.MaximumCharacterLevel) : null;
        NativeCharacterStatPolicy? policy = vitals.Definitions.FindStatPolicy(character.CharacterId);
        return new(weaponName, statistics, commands.ToImmutable(), conditions.ToImmutable(), remainingExperience, LiveMenuData.JunctionEffects(rules, character, inventory, computed))
        {
            EffectiveLevel = rules.EffectiveLevel,
            BraceletRank = policy?.JunctionRank,
            ElementDefenseSlots = policy?.ElementDefenseSlots ?? 4,
            StatusDefenseSlots = policy?.StatusDefenseSlots ?? 4
        };
    }

    public void Recover(bool clearStatuses) => RecoverCharacters(StoryCharacters, clearStatuses);
    public void RecoverCharacters(IReadOnlyCollection<int> storyCharacters, bool clearStatuses) => Update(storyCharacters, null, clearStatuses);
    public void AddHitPoints(short amount) => AddHitPoints(StoryCharacters.Single(), amount);
    public void AddHitPoints(int storyCharacter, short amount) => Update([storyCharacter], amount, false);

    public void SubtractHitPoints(short amount) => SubtractHitPoints(StoryCharacters.Single(), amount);
    public void SubtractHitPoints(int storyCharacter, short amount) => Update([storyCharacter], amount, false, subtract: true);

    public void SetFieldHitPoints(int storyCharacter, ushort hitPoints) => Update([storyCharacter], null, false, selectedHp: hitPoints);

    private void Update(IReadOnlyCollection<int> storyCharacters, short? amount, bool clearStatuses, bool subtract = false, ushort? selectedHp = null)
    {
        GameplaySaveComponentDocument? document = null;
        NativeCharacterVitals? vitals = null;
        NativeCharacterVital[]? savedRows = null;
        NativeCharacterVital[]? projectedRows = null;
        foreach (Ff7MixedCombatBinding binding in bindings)
        {
            if (!storyCharacters.Contains(binding.StoryCharacter))
            {
                continue;
            }
            document ??= owner.Read();
            vitals ??= ReadProjectedVitals();
            int row = ReadGuestRow(vitals, binding.OriginCharacter);
            NativeCharacterVital saved = document.Characters.Records[row];
            ushort maximum = MaximumHitPoints(document, vitals, row, binding.OriginCharacter);
            if (selectedHp > maximum)
            {
                throw new InvalidDataException("Field recovery exceeds the current guest maximum HP.");
            }
            ushort hp = selectedHp ?? maximum;
            if (amount is short delta)
            {
                ushort current = CurrentHitPoints(vitals, saved, maximum);
                hp = subtract ? Ff7NativePartyRecovery.SubtractHitPointWord(current, delta) : checked((ushort)Math.Clamp((int)current + delta, 0, maximum));
            }
            ushort statuses = (ushort)(saved.Status & ~(clearStatuses ? Ff7GuestBattleStatuses.SupportedOrigin : 1));
            if (hp == 0)
            {
                statuses |= 1;
            }
            if (saved.HitPoints.Minimum != hp || saved.HitPoints.Maximum != hp || saved.Status != statuses)
            {
                savedRows ??= document.Characters.Records.ToArray();
                projectedRows ??= vitals.Records.ToArray();
                savedRows[row] = saved with { HitPoints = new(hp, hp), Status = statuses };
                projectedRows[row] = vitals.Records[row] with { HitPoints = new(hp, hp), Status = statuses };
            }
        }
        if (savedRows is not null)
        {
            owner.CommitFieldVitals(savedRows, projectedRows!);
        }
    }

    private static Ff7GuestFieldVitalsView ReadGuest(GameplaySaveComponentDocument document, NativeCharacterVitals vitals, Ff7MixedCombatBinding binding)
    {
        int row = ReadGuestRow(vitals, binding.OriginCharacter);
        NativeCharacterVital saved = vitals.Records[row];
        int level = NativeStatDefinitions.Level(saved.Experience, vitals.Definitions.Characters[binding.OriginCharacter], vitals.MaximumCharacterLevel);
        ushort maximum = MaximumHitPoints(document, vitals, row, binding.OriginCharacter);
        return new(binding.StoryCharacter, ReadGuestName(document, binding.OriginCharacter), vitals.Definitions.EffectiveStatLevel(binding.OriginCharacter, level), CurrentHitPoints(vitals, saved, maximum), maximum) { Experience = saved.Experience };
    }

    private static ushort CurrentHitPoints(NativeCharacterVitals vitals, NativeCharacterVital saved, ushort maximum)
    {
        // Native signed field subtraction can leave an HP word above the current maximum.
        return vitals.Definitions.FindStatPolicy(saved.CharacterId) is null ? saved.HitPoints.Minimum : Math.Min(saved.HitPoints.Minimum, maximum);
    }

    private static ushort MaximumHitPoints(GameplaySaveComponentDocument document, NativeCharacterVitals vitals, int row, int character)
    {
        byte? weapon = vitals.Definitions.EquipmentStatBonuses is null ? null : CrossoverGuestRecord.ResolveMaximumHpWeapon(document.BattleLoadouts, character);
        return CrossoverGuestRecord.MaximumHitPoints(vitals, row, character, weapon);
    }

    internal static string ReadGuestName(GameplaySaveComponentDocument document, int character)
    {
        int subject = GameNames.CharacterSubject(character);
        return document.Progression?.SceneFacts?.Names.GetValueOrDefault(subject) ?? document.Progression?.OriginalResidue?.Names.GetValueOrDefault(subject) ?? GameNames.DefaultName(subject);
    }

    private static int ReadGuestRow(NativeCharacterVitals vitals, int character)
    {
        int row = CrossoverGuestRecord.FindOriginalRow(vitals, character);
        if (row < 0)
        {
            throw new NotSupportedException($"The suspended FFVIII save has no {CrossoverCharacterCatalog.AppearanceNames[character]} record.");
        }
        return row;
    }

    private sealed record StatusProjection(GameAssets Assets, LiveMenuCatalog Catalog, long ResourceGeneration, string? Language, NativeCharacterVitals Vitals, BattleLoadoutOverrides? Loadouts, bool GuardianForms, IReadOnlyDictionary<int, CrossoverGuestStatus> Guests);
}
