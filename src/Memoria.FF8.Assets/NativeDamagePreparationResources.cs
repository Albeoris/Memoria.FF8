using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeDamagePreparationResources
{
    public const string Contract = "native-battle-damage-preparation-v1";
    public const string Directory = "tables/damage-preparation/";

    private enum Stage
    {
        PercentageImmunity,
        EnemyMaximumHp,
        EnemyResistance,
        MagicWeaponPower,
        ItemWeaponPower,
        GuardianMagic,
        MagicDispatch,
        MissingHpMagic,
        MagicBaseScale,
        ZombieMagic,
        DeathMagicWeapon,
        CurativeShell,
        PercentageHealingWeapons,
        ElapsedMagicWeapon,
        LevelMatchedMagic,
        FixedSummonMultiplier,
        LevelChangeImmunity,
        LevelChangeText
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<Stage>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) }
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] Stage Stage, byte? AttackType = null, bool? Bypass = null, ushort? CasterSavedStatus = null,
        ImmutableArray<NativeBattleResistanceShift>? Resistance = null, ImmutableArray<NativeBattlePreparedWeaponPower>? WeaponPower = null, ImmutableArray<NativeBattleGuardianMagicOperand>? GuardianMagic = null, NativeBattleMagicDispatchRule? MagicDispatch = null, NativeBattleMissingHpMagicRule? MissingHpMagic = null,
        NativeBattleMagicBaseScale? MagicBaseScale = null, NativeBattleZombieMagicRule? ZombieMagic = null, NativeBattleDeathMagicWeapon? DeathMagicWeapon = null,
        bool? IgnoreCurativeShell = null, ImmutableArray<NativeBattlePreparedWeaponPower>? PercentageHealingWeapons = null,
        NativeBattleElapsedMagicWeapon? ElapsedMagicWeapon = null, NativeBattleLevelMatchedMagic? LevelMatchedMagic = null, int? FixedSummonMultiplier = null,
        bool? IgnoreLevelChangeImmunity = null, bool? SuppressLevelChangeText = null);

    public static ResourceKey Validate(byte[] bytes)
    {
        Document document = ReadDocument(bytes);
        return Key(document.Stage, document.AttackType);
    }

    internal static NativeBattleDamagePreparation? Read(ResourceService resources)
    {
        Document? ReadOptional(Stage stage, byte? type = null)
        {
            if (resources.ReadOptionalEncoded(Key(stage, type)) is not { } bytes)
            {
                return null;
            }
            Document document = ReadDocument(bytes);
            if (document.Stage != stage || document.AttackType != type)
            {
                throw new InvalidDataException("The selected damage rule does not match its preparation stage.");
            }
            return document;
        }
        ImmutableArray<NativeBattlePercentageMaximumHp> maximum = new byte[] { 7, 8 }.Select(type => ReadOptional(Stage.EnemyMaximumHp, type)).OfType<Document>()
            .Select(rule => new NativeBattlePercentageMaximumHp(rule.AttackType!.Value, rule.CasterSavedStatus!.Value)).ToImmutableArray();
        ImmutableArray<NativeBattlePercentageResistance> resistance = new byte[] { 7, 8, 20 }.Select(type => ReadOptional(Stage.EnemyResistance, type)).OfType<Document>()
            .Select(rule => new NativeBattlePercentageResistance(rule.AttackType!.Value, rule.Resistance!.Value)).ToImmutableArray();
        ImmutableArray<NativeBattlePreparedWeaponPower> magic = ReadOptional(Stage.MagicWeaponPower)?.WeaponPower ?? [];
        ImmutableArray<NativeBattlePreparedWeaponPower> item = ReadOptional(Stage.ItemWeaponPower)?.WeaponPower ?? [];
        ImmutableArray<NativeBattleGuardianMagicOperand> guardian = ReadOptional(Stage.GuardianMagic)?.GuardianMagic ?? [];
        bool bypass = ReadOptional(Stage.PercentageImmunity)?.Bypass == true;
        NativeBattleMagicDispatchRule? dispatch = ReadOptional(Stage.MagicDispatch)?.MagicDispatch;
        NativeBattleMissingHpMagicRule? missing = ReadOptional(Stage.MissingHpMagic)?.MissingHpMagic;
        NativeBattleMagicBaseScale? scale = ReadOptional(Stage.MagicBaseScale)?.MagicBaseScale;
        NativeBattleZombieMagicRule? zombie = ReadOptional(Stage.ZombieMagic)?.ZombieMagic;
        NativeBattleDeathMagicWeapon? death = ReadOptional(Stage.DeathMagicWeapon)?.DeathMagicWeapon;
        bool ignoreShell = ReadOptional(Stage.CurativeShell)?.IgnoreCurativeShell == true;
        ImmutableArray<NativeBattlePreparedWeaponPower> healing = ReadOptional(Stage.PercentageHealingWeapons)?.PercentageHealingWeapons ?? [];
        NativeBattleElapsedMagicWeapon? elapsed = ReadOptional(Stage.ElapsedMagicWeapon)?.ElapsedMagicWeapon;
        NativeBattleLevelMatchedMagic? matched = ReadOptional(Stage.LevelMatchedMagic)?.LevelMatchedMagic;
        int? fixedSummon = ReadOptional(Stage.FixedSummonMultiplier)?.FixedSummonMultiplier;
        bool ignoreLvImmunity = ReadOptional(Stage.LevelChangeImmunity)?.IgnoreLevelChangeImmunity == true;
        bool suppressLvText = ReadOptional(Stage.LevelChangeText)?.SuppressLevelChangeText == true;
        return bypass || !maximum.IsEmpty || !resistance.IsEmpty || !magic.IsEmpty || !item.IsEmpty || !guardian.IsEmpty || dispatch is not null ||
            missing is not null || scale is not null || zombie is not null || death is not null || ignoreShell || !healing.IsEmpty || elapsed is not null || matched is not null || fixedSummon.HasValue || ignoreLvImmunity || suppressLvText ? new()
        {
            BypassPercentageImmunity = bypass,
            MaximumHp = maximum,
            Resistance = resistance,
            MagicWeaponPower = magic,
            ItemWeaponPower = item,
            GuardianMagic = guardian,
            MagicDispatch = dispatch,
            MissingHpMagic = missing,
            MagicBaseScale = scale,
            ZombieMagic = zombie,
            DeathMagicWeapon = death,
            IgnoreCurativeShell = ignoreShell,
            ElapsedMagicWeapon = elapsed,
            LevelMatchedMagic = matched,
            FixedSummonMultiplier = fixedSummon,
            IgnoreLevelChangeImmunity = ignoreLvImmunity,
            SuppressLevelChangeText = suppressLvText,
            PercentageHealingWeapons = healing
        } : null;
    }

    private static ResourceKey Key(Stage stage, byte? attackType)
    {
        return new($"tables/native-damage-preparation/{JsonNamingPolicy.KebabCaseLower.ConvertName(stage.ToString())}/{attackType.GetValueOrDefault()}");
    }

    private static Document ReadDocument(byte[] bytes)
    {
        Document? document = JsonSerializer.Deserialize<Document>(bytes, Json);
        bool valid = document is { SchemaVersion: 1 } && CountPayloads(document) == 1 && document.Stage switch
        {
            Stage.PercentageImmunity => document is { AttackType: null, Bypass: true },
            Stage.EnemyMaximumHp => document is { AttackType: 7 or 8, CasterSavedStatus: ushort mask } && BitOperations.IsPow2(mask),
            Stage.EnemyResistance => document is { AttackType: 7 or 8 or 20, Resistance: { Length: > 0 and <= 16 } resistance } &&
                resistance.All(row => row is { Shift: >= 1 and <= 15 } && BitOperations.IsPow2(row.SavedStatus)) && resistance.Select(row => row.SavedStatus).Distinct().Count() == resistance.Length,
            Stage.MagicWeaponPower or Stage.ItemWeaponPower => document is { AttackType: null, WeaponPower: { Length: > 0 and <= 16 } weapons } &&
                weapons.All(row => row is { Weapon: { Character: >= 0 and <= 7, Weapon: >= 0 and <= 31 }, AddPower: > 0 }) && weapons.Select(row => (row.Weapon, row.BasePower)).Distinct().Count() == weapons.Length,
            Stage.GuardianMagic => document is { AttackType: null, GuardianMagic: { Length: > 0 and <= 16 } guardian } &&
                guardian.All(row => row is { GuardianForce: >= 0 and < 16 } && (row.AddPower > 0 || row.BattleStatusLow.HasValue || row.StatusAttack.HasValue)) && guardian.Select(row => (row.GuardianForce, row.BasePower)).Distinct().Count() == guardian.Length,
            Stage.MagicDispatch => document is { AttackType: null, MagicDispatch: { DrainSpiritGuardianForce: >= 0 and < 16, PetrifyReplacementGuardianForce: >= 0 and < 16, ReplacementBattleStatusByte: > 0 } },
            Stage.MissingHpMagic => document is { AttackType: null, MissingHpMagic: { Power: > 0, PartyBonus: >= 0 and <= 60_000, EquippedBonus: >= 0 and <= 60_000 } missing } && ValidWeapon(missing.Equipped),
            Stage.MagicBaseScale => document is { AttackType: null, MagicBaseScale: { Multiplier: >= 1 and <= 16, RightShift: >= 0 and <= 8, GuardianForce: >= 0 and < 16, ElementMask: > 0, GuardianMultiplier: >= 1 and <= 8 } scale } && BitOperations.IsPow2(scale.RequiredBattleStatus) && BitOperations.IsPow2(scale.ExcludingBattleStatus) && scale.RequiredBattleStatus != scale.ExcludingBattleStatus,
            Stage.ZombieMagic => document is { AttackType: null, ZombieMagic: { ElementMask: > 0, Defense: >= 0 and <= 1000, AdditionalShift: >= 0 and <= 8 } zombie } && BitOperations.IsPow2(zombie.SkipElementBattleStatus),
            Stage.DeathMagicWeapon => document is { AttackType: null, DeathMagicWeapon: { Power: > 0, AddChance: > 0 } death } && ValidWeapon(death.Equipped),
            Stage.CurativeShell => document is { AttackType: null, IgnoreCurativeShell: true },
            Stage.PercentageHealingWeapons => document is { AttackType: null, PercentageHealingWeapons: { Length: > 0 and <= 16 } healing } && healing.All(row => row is { AddPower: > 0 } && ValidWeapon(row.Weapon)) && healing.Select(row => (row.Weapon, row.BasePower)).Distinct().Count() == healing.Length,
            Stage.ElapsedMagicWeapon => document is { AttackType: null, ElapsedMagicWeapon: { Power: > 0, Multiplier: >= 1 and <= 16, RightShift: >= 0 and <= 8, Maximum: >= 1 and <= 60_000 } elapsed } && ValidWeapon(elapsed.Equipped),
            Stage.LevelMatchedMagic => document is { AttackType: null, LevelMatchedMagic: { SavedCharacterRecord: >= 0 and < 8, FirstWeapon: <= 31, Multipliers: { Length: > 0 and <= 8 } } matched } &&
                matched.FirstWeapon + matched.Multipliers.Length <= 33 && matched.Multipliers.All(multiplier => multiplier is >= 1 and <= 16),
            Stage.FixedSummonMultiplier => document is { AttackType: null, FixedSummonMultiplier: >= 1 and <= 8 },
            Stage.LevelChangeImmunity => document is { AttackType: null, IgnoreLevelChangeImmunity: true },
            Stage.LevelChangeText => document is { AttackType: null, SuppressLevelChangeText: true },
            _ => false
        };
        return valid ? document! : throw new InvalidDataException("A damage preparation contribution requires one valid native stage and selector set.");
    }

    private static bool ValidWeapon(NativeBattleWeaponSelector? weapon)
    {
        return weapon is { Character: >= 0 and <= 7, Weapon: >= 0 and <= 31 };
    }

    private static int CountPayloads(Document document)
    {
        return new object?[] { document.Bypass, document.CasterSavedStatus, document.Resistance, document.WeaponPower, document.GuardianMagic, document.MagicDispatch, document.MissingHpMagic, document.MagicBaseScale, document.ZombieMagic, document.DeathMagicWeapon, document.IgnoreCurativeShell, document.PercentageHealingWeapons, document.ElapsedMagicWeapon, document.LevelMatchedMagic, document.FixedSummonMultiplier, document.IgnoreLevelChangeImmunity, document.SuppressLevelChangeText }.Count(value => value is not null);
    }
}
