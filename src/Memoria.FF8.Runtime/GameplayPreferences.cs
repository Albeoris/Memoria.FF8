using System.Reflection;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

[AttributeUsage(AttributeTargets.Property)]
public sealed class NewGameOptionAttribute(string label) : Attribute
{
    public string Label { get; } = label;
    public bool RequiredOnHardcore { get; init; } = true;
}

/// <summary>A save-owned optional rule shown during new-game setup.</summary>
public sealed class NewGameOption
{
    internal NewGameOption(PropertyInfo property)
    {
        Property = property;
        NewGameOptionAttribute attribute = property.GetCustomAttribute<NewGameOptionAttribute>()!;
        Label = attribute.Label;
        RequiredOnHardcore = attribute.RequiredOnHardcore;
    }

    private PropertyInfo Property { get; }
    public string Label { get; }
    public bool RequiredOnHardcore { get; }
    public string PropertyName => Property.Name;
    public bool IsEnabled(GameplayPreferences preferences) => (bool)Property.GetValue(preferences)!;
    internal void Enable(GameplayPreferences preferences) => Property.SetValue(preferences, true);
}

/// <summary>Recreation gameplay choices owned by one standalone save, separate from native FF8 configuration.</summary>
public sealed record GameplayPreferences : IJsonOnDeserializing, IJsonOnDeserialized
{
    private bool? invincibilityOncePerBattle = false;
    public const int MaximumAdditionalEnemies = 10;

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int BattleAllyCount { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int AdditionalEnemies { get; init; }

    public static bool IsBattleAllyCountSupported(int value) => value is 0 or >= 3 and <= NativeCharacterVitals.ExtendedRecordCount;

    public int GetMinimumAdditionalEnemies() => Difficulty == BattleDifficulty.Hardcore ? 1 : 0;

    public int GetEffectiveAdditionalEnemies(int playerCount) => Math.Max(AdditionalEnemies, GetMinimumAdditionalEnemies()) + Math.Max(0, playerCount - 3);

    public BattleDifficulty Difficulty { get; init; } = BattleDifficulty.Normal;
    public BattleAtbMode AtbMode { get; init; } = BattleAtbMode.TurnBased;
    public BattleGunbladeMode GunbladeMode { get; init; } = BattleGunbladeMode.Automatic;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public BattleAssistMode BattleAssist { get; init; }
    public ChocoboWorldMode? ChocoboWorldMode { get; init; }
    public GameplayTuning Tuning { get; init; } = new();
    public TripleTriadSettings TripleTriad { get; init; } = new();

    [NewGameOption("Limit once per turn")]
    public bool LimitOncePerTurn { get; init; }
    [JsonIgnore]
    public bool EffectiveLimitOncePerTurn => LimitOncePerTurn || Tuning.ForceLimitOncePerTurn;
    [NewGameOption("Invincibility once per battle")]
    public bool InvincibilityOncePerBattle
    {
        get => invincibilityOncePerBattle == true;
        init => invincibilityOncePerBattle = value;
    }
    [NewGameOption("Selphie card Slots")]
    public bool SelphieCardSlots { get; init; }
    [NewGameOption("Draw once per spell")]
    public bool DrawOncePerSpell { get; init; }
    [NewGameOption("Shared magic stock")]
    public bool SharedMagicStock { get; init; }
    [NewGameOption("Infinite magic")]
    public bool InfiniteMagic { get; init; }
    // Retained to read historical saves; availability is intrinsic and controlled per character.
    public bool SmartAttack { get; init; }
    [NewGameOption("GF Transformations", RequiredOnHardcore = false)]
    public bool GuardianFormsEnabled { get; init; }
    [NewGameOption("Card Mod once")]
    public bool CardModOnce { get; init; }
    [NewGameOption("Weapon magazine required")]
    public bool WeaponMagazineRequired { get; init; }
    [NewGameOption("Weapon upgrade order")]
    public bool WeaponUpgradeOrder { get; init; }

    // Only explicitly declared optional rules participate in new-game setup.
    public static IReadOnlyList<NewGameOption> NewGameOptions { get; } = Array.AsReadOnly(typeof(GameplayPreferences).GetProperties().Where(property => property.PropertyType == typeof(bool) && property.IsDefined(typeof(NewGameOptionAttribute))).Select(property => new NewGameOption(property)).ToArray());

    public GameplayPreferences NormalizeForDifficulty()
    {
        GameplayPreferences normalized = this with { TripleTriad = (TripleTriad ?? new()).NormalizeForDifficulty(Difficulty) };
        if (Difficulty != BattleDifficulty.Hardcore)
        {
            return normalized;
        }
        foreach (NewGameOption option in NewGameOptions.Where(option => option.RequiredOnHardcore))
        {
            option.Enable(normalized);
        }
        return normalized;
    }

    // Legacy saves can omit the rule, including inside completed-game and New Game Plus data.
    void IJsonOnDeserializing.OnDeserializing() => invincibilityOncePerBattle = null;

    void IJsonOnDeserialized.OnDeserialized() => invincibilityOncePerBattle ??= Difficulty == BattleDifficulty.Hardcore;

    public void Validate()
    {
        if (Tuning is null)
        {
            throw new InvalidDataException("Gameplay rules are missing.");
        }
        Tuning.Validate();
        if (TripleTriad is null)
        {
            throw new InvalidDataException("Triple Triad settings are missing.");
        }
        TripleTriad.Validate(Difficulty);
        if (!IsBattleAllyCountSupported(BattleAllyCount) || AdditionalEnemies is < 0 or > MaximumAdditionalEnemies || !Enum.IsDefined(Difficulty) || !Enum.IsDefined(AtbMode) || !Enum.IsDefined(GunbladeMode) || !Enum.IsDefined(BattleAssist) || ChocoboWorldMode is { } mode && !Enum.IsDefined(mode))
        {
            throw new InvalidDataException("Invalid saved gameplay preferences.");
        }
        if (Difficulty == BattleDifficulty.Hardcore && NewGameOptions.Any(option => option.RequiredOnHardcore && !option.IsEnabled(this)))
        {
            throw new InvalidDataException("Hardcore requires its mandatory gameplay rules to remain enabled.");
        }
    }
}
