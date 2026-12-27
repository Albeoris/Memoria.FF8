using System.Collections.Immutable;
using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public enum MenuInput
{
    Up, Down, Left, Right, Confirm, Cancel, PageLeft, PageRight, Alternate, Tab, PageUp, PageDown, FocusLeft, FocusRight, Actions, ReverseTab, SwitchColumn
}

public sealed record MenuAction(string Kind, string SubjectId = "", string TargetId = "", string Value = "")
{
    public int? NativeItemSlot { get; init; }
}

public sealed class MenuData
{
    public string SessionId { get; set; } = "";
    internal NativeMenuRules MenuRules { get; init; } = NativeMenuRules.Original;
    internal List<MenuItem> BattleItemRows { get; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public MenuJunctionPlanner? JunctionPlanner { get; set; }
    internal Func<int, bool, string?>? ReadClassicJunctionText { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<string, string, bool>? JunctionExchangeLowersHp { get; set; }
    public bool? CardCollectionComplete { get; set; }
    public string? ChocoboWorldUnavailableReason { get; set; }
    public bool SharedMagicStock { get; set; }
    public int PartyCapacity { get; set; } = 3;
    internal byte[]? MainPartySlots { get; set; }
    public BattlePartySelectionRestriction PartyRestriction { get; set; }
    public bool InvincibilityOncePerBattlePreferenceLocked { get; set; }
    public bool ExperienceGainsPreferenceLocked { get; set; }
    public bool BattleWaitForced { get; set; }
    public bool LimitOncePerTurnPreferenceLocked { get; set; }
    public bool LimitOncePerTurnForced { get; set; }
    public bool SelphieCardSlotsPreferenceLocked { get; set; }
    public bool DrawOncePerSpellPreferenceLocked { get; set; }
    public bool GuardianFormsPreferenceLocked { get; set; }
    public string? MagicPreferencesUnavailableReason { get; set; }
    public List<MenuCharacter> Characters { get; } = [];
    public List<MenuGuardianForce> GuardianForces { get; } = [];
    public List<MenuItem> Items { get; } = [];
    public List<MenuMagic> Magic { get; } = [];
    public IReadOnlyList<MenuEntry> MagicSortChoices { get; set; } = [];
    public List<MenuCard> Cards { get; } = [];
    public List<MenuRecipe> Recipes { get; } = [];
    public Dictionary<int, string> RefinementAbilities { get; } = [];
    public List<MenuEntry> ShopAbilities { get; } = [];
    public List<MenuEntry> CallableShops { get; } = [];
    public List<MenuSaveSlot> SaveSlots { get; } = [];
    public List<MenuBattleTarget> BattleTargets { get; } = [];
    public MenuBattleRewards? BattleRewards { get; set; }
    public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);
    public HashSet<string> SupportedActions { get; } = new(StringComparer.Ordinal);
    public string Location { get; set; } = "Unavailable";
    public string? ShopHeading { get; set; }
    public long? Currency { get; set; }
    public TimeSpan? PlayTime { get; set; }
    public int? SeeDRank { get; set; }
    public bool ShowSeeDRank { get; set; } = true;
    internal string? SeeDTestUnavailableReason { get; set; }
    public string SourceDescription { get; set; } = "No live menu provider";
    public string UnavailableReason { get; set; } = "";
    public NativeCommandSeal CommandSeals { get; set; }
    public bool SaveAvailable { get; set; }
}

public sealed class MenuCharacter
{
    internal bool IsVisitor { get; private set; }

    internal void DisplayVisitor(string name, int level, FieldRecoveryVitals vitals, long experience, int mp, int maximumMp, LiveMenuCatalog? catalog)
    {
        IsVisitor = true;
        Name = name;
        Level = level;
        CurrentHp = vitals.Hp;
        MaximumHp = vitals.Maximum;
        HpDisplay = vitals.Hp.ToString(CultureInfo.InvariantCulture);
        Experience = experience;
        NextLevelExperience = null;
        Stats["HP"] = vitals.Maximum;
        Stats["MP"] = mp;
        Stats["Max MP"] = maximumMp;
        SavedStatuses = vitals.Status;
        Conditions.Clear();
        foreach (NativeStatusId status in Enum.GetValues<NativeStatusId>())
        {
            if ((int)status <= (int)NativeStatusId.Zombie && (vitals.Status & (1 << (int)status)) != 0)
            {
                string label = status == NativeStatusId.Ko ? "KO" : status.ToString();
                Conditions.Add(catalog?.SystemText("battle.status." + label.ToLowerInvariant(), label) ?? label);
            }
        }
    }

    public int? JunctionRank { get; init; }
    public UiImageSource? Portrait { get; set; }
    public bool NativeFieldItemTargetAllowed { get; set; }
    public string AttackMode { get; set; } = "PhysicalOnly";
    public string Id { get; set; } = "";
    public int? NativeId { get; set; }
    public string Name { get; set; } = "";
    public bool InParty { get; set; }
    public int? Level { get; set; }
    public int? CurrentHp { get; set; }
    public string? HpDisplay { get; set; }
    public bool InclusiveLowHitPointThreshold { get; set; }
    public bool HasCriticalHitPoints => CurrentHp is > 0 && MaximumHp is > 0 && (InclusiveLowHitPointThreshold ? CurrentHp <= MaximumHp >> 2 : CurrentHp < MaximumHp >> 2);
    public int? MaximumHp { get; set; }
    internal string? MagicPointsReadout
    {
        get
        {
            if (!Stats.TryGetValue("MP", out int current))
            {
                return null;
            }
            return Stats.TryGetValue("Max MP", out int maximum) ? $"MP {current}/{maximum}" : $"MP {current.ToString(CultureInfo.CurrentCulture)}";
        }
    }
    public long? Experience { get; set; }
    public int? NextLevelExperience { get; set; }
    public string Weapon { get; set; } = "Unavailable";
    public string LimitBreak { get; set; } = "Unavailable";
    public int? NativeLimitCommand { get; set; }
    public BattleLimitFamily? LimitFamily { get; set; }
    public List<MenuCharacter> LimitSources { get; } = [];
    public float? AtbProgress { get; set; }
    public uint SavedStatuses { get; set; }
    public List<string> Conditions { get; } = [];
    public List<string> Commands { get; } = [];
    public List<string> Abilities { get; } = [];
    public List<string> CommandIds { get; } = [];
    public List<string> AbilityIds { get; } = [];
    public Dictionary<string, string> JunctionIds { get; } = new(StringComparer.Ordinal);
    public List<MenuAbilityChoice> AvailableCommands { get; } = [];
    public List<MenuAbilityChoice> AvailableAbilities { get; } = [];
    public List<MenuAbilityChoice> AvailableMagicJunctionAbilities { get; } = [];
    public int AbilitySlots { get; set; } = 2;
    public HashSet<string> AvailableJunctionSlots { get; } = new(StringComparer.Ordinal);
    public List<string> GuardianForceIds { get; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<string, string, IReadOnlyDictionary<string, int>>? JunctionPreview { get; set; }
    public bool HideCurseInJunctionDefense { get; set; }
    public MenuJunctionEffects? JunctionEffects { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<string, string, MenuJunctionEffects>? JunctionEffectsPreview { get; set; }
    public Dictionary<string, int> Stats { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Junctions { get; } = new(StringComparer.Ordinal);
    public List<MenuLimitMove> LimitMoves { get; } = [];
    public Dictionary<string, string> LimitSettings { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, bool> LimitToggles { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, bool> LimitAvailability { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> LimitDescriptions { get; } = new(StringComparer.Ordinal);
    public List<string> SlotPreview { get; } = [];
}

public sealed record MenuJunctionPercentage(string Name, int Attack, int Defense);

public sealed record MenuJunctionEffects(IReadOnlyList<MenuJunctionPercentage> Elements, IReadOnlyList<MenuJunctionPercentage> Statuses)
{
    public bool UsesSignedElementalDefense { get; init; }
}

public sealed class MenuLimitMove
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool? Learned { get; set; }
    public int? LearningProgress { get; set; }
    public int? TrainingProgress { get; set; }
    public bool? TrainingAvailable { get; set; }
    public bool IsLearning { get; set; }
    public string InputSequence { get; set; } = "Unavailable";
    public int? Stock { get; set; }
    public string Description { get; set; } = "";
}

public sealed record MenuGuardianForceOwner(string Id, int? NativeId, string Name);

public sealed class MenuGuardianForce
{
    public string Id { get; set; } = "";
    public int? NativeId { get; set; }
    public string Name { get; set; } = "";
    public int? Portrait { get; init; }
    public int? PortraitId => Portrait ?? NativeId;
    public ImmutableHashSet<string>? EligibleCharacters { get; init; }
    public bool CanJunction(string? character) => EligibleCharacters is null || character is not null && EligibleCharacters.Contains(character);
    public MenuGuardianForceOwner? Owner { get; set; }
    public int? Level { get; set; }
    public int? CurrentHp { get; set; }
    public int? MaximumHp { get; set; }
    public int? Experience { get; set; }
    public int? NextLevelExperience { get; set; }
    public int? AbilityPoints { get; set; }
    public string Learning { get; set; } = "Unavailable";
    public string? LearningAbilityId { get; set; }
    public string Element { get; set; } = "Unavailable";
    public ImmutableArray<short> ElementalDefense { get; init; }
    public List<string> Abilities { get; } = [];
    public List<MenuAbilityChoice> LearningChoices { get; } = [];
}

public sealed record MenuAbilityChoice(string Id, string Name, bool Learned = false, int Progress = 0, int RequiredPoints = 0)
{
    public bool IsPassive { get; init; }
    public bool PassiveEnabled { get; init; }
    public bool PassiveAvailable { get; init; }
    public UiImageSource? Icon { get; init; }
    public string Description { get; init; } = "";
}

public sealed class MenuItem
{
    internal bool SupportsVisitorRecovery { get; init; }
    public UiColor? TextColor { get; init; }
    public int MaximumQuantity { get; set; } = 100;
    public bool CanSell { get; set; } = true;
    public Dictionary<string, int> RecoveryTargetScores { get; set; } = new(StringComparer.Ordinal);
    public UiImageSource? UseImage { get; init; }
    public Memoria.FF8.Runtime.NativeMagazinePage[] NativeMagazinePages { get; set; } = [];
    public Dictionary<byte, string> NativeMagazinePageUnavailableReasons { get; set; } = [];
    public bool NativeFieldUseSupported { get; set; }
    public bool NativeFieldBattleUse { get; set; }
    public bool NativeFieldNameConfirmation { get; set; }
    public bool NativeFieldRenamesGuardian { get; init; }
    public int? NativeFieldNameSubject { get; set; }
    public bool NativeFieldTargetsGuardianForce { get; set; }
    public bool NativeFieldQuistisOnly { get; set; }
    public int? NativeItemSlot { get; init; }
    public bool NativeFieldForgetsAbility { get; set; }
    public bool NativeFieldInventoryTarget { get; set; }
    public string Id { get; set; } = "";
    public UiImageSource? Icon { get; set; }
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
    public string Description { get; set; } = "";
    public int DemoHealing { get; set; }
    public int? Price { get; set; }
    public int? SalePrice { get; set; }
    public List<MenuMaterial> Materials { get; } = [];
}

public sealed record MenuMaterial(string Name, UiImageSource? Icon, int Owned, int Required);

public sealed class MenuMagic
{
    internal string JunctionBaseDescription { get; set; } = "";
    internal MenuMagic CopyForJunction() => (MenuMagic)MemberwiseClone();
    public int? SpellId { get; set; }
    public string? OwnerCharacterId { get; set; }
    public string? BoundSlot { get; set; }
    public Dictionary<string, int> RecoveryTargetScores { get; set; } = new(StringComparer.Ordinal);
    public string Id { get; set; } = "";
    public UiImageSource? Icon { get; set; }
    public string Name { get; set; } = "";
    public string CharacterId { get; set; } = "";
    public int Quantity { get; set; }
    public string Description { get; set; } = "";
    public int DemoHealing { get; set; }
    public bool UnlimitedUses { get; set; }
    public int? RemainingUses { get; set; }
    public int? Capacity { get; set; }
    public string Owner { get; set; } = "";
    public UiImageSource? OwnerIcon { get; set; }
    public string Availability { get; set; } = "";
    public string Caster { get; set; } = "";
    public bool JunctionAvailable { get; set; } = true;
    public string StockPresentation => UnlimitedUses ? $"∞  {Quantity}" : Capacity is int capacity ? $"{RemainingUses}/{capacity}  {Quantity}" : Quantity.ToString();
    public string AccessPresentation => string.Join(" · ", new[] { Owner, Availability, Caster }.Where(value => value.Length > 0));
}

public sealed class MenuCard
{
    public string Id { get; set; } = "";
    public int? NativeId { get; set; }
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
    public int? Level { get; set; }
    public string Ranks { get; set; } = "Unavailable";
    public string Element { get; set; } = "Unavailable";
    public string Description { get; set; } = "";
    public string? RefinementItemId { get; set; }
    public int? RefinementQuantity { get; set; }
    public int? RefinementRequiredCards { get; set; }
    public string? RefinementItemName { get; set; }
}

public sealed class MenuBattleTarget
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int? CurrentHp { get; set; }
    public int? MaximumHp { get; set; }
    public List<MenuMagic> DrawSpells { get; } = [];
}

public sealed class MenuBattleRewards
{
    public Dictionary<string, int> CharacterExperience { get; } = new(StringComparer.Ordinal);
    public int? NextLevelExperience { get; set; }
    public int? AbilityPoints { get; set; }
    public int? Currency { get; set; }
    public List<MenuItem> Items { get; } = [];
}

public sealed record MenuRecipe(string Id, string Ability, string IngredientId, int IngredientQuantity, string ResultId, string ResultName, int ResultQuantity)
{
    public bool CardModOnce { get; init; }
    public bool CardAlreadyRefined { get; init; }
    public int? NativeAbility { get; init; }
    public int? NativeRecipeIndex { get; init; }
    public byte? NativeKind { get; init; }
    public string? IngredientName { get; init; }
    public int? IngredientStock { get; init; }
    public int? ResultStock { get; init; }
    public IReadOnlyDictionary<string, int> ResultStockByCharacter { get; init; } = new Dictionary<string, int>();
    public UiImageSource? IngredientIcon { get; init; }
    public UiImageSource? ResultIcon { get; init; }
    public IReadOnlyDictionary<int, int> OutputCapacity { get; init; } = new Dictionary<int, int>();
    public IReadOnlyDictionary<int, int> MaximumBatches { get; init; } = new Dictionary<int, int>();
}

public sealed class MenuSaveSlot
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "Empty";
}

public enum MenuLayout
{
    Main, List, Character, Junction, GuardianForceGrid, CardGrid, Gallery, BattleHud
}

public sealed record MenuEntry(string Id, string Label, string Help, string? Destination = null, MenuAction? Action = null, bool Enabled = true)
{
    public string? DisabledReason { get; init; }
}

public sealed class MenuScreenDefinition
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Help { get; init; }
    public Func<MenuController, string>? TitleText { get; init; }
    public Func<MenuController, string>? HelpText { get; init; }
    public MenuLayout Layout { get; init; } = MenuLayout.List;
    public int Columns { get; init; } = 1;
    public bool MainCommand { get; init; }
    public bool GalleryEligible { get; init; }
    public Func<MenuController, IReadOnlyList<MenuEntry>> Entries { get; init; } = _ => [];
    public Func<MenuController, IReadOnlyList<string>> Details { get; init; } = _ => [];
    public Action<MenuController, UiPanel>? BuildContent { get; init; }
}
