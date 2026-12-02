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
        GuardianMagic
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<Stage>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) }
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] Stage Stage, byte? AttackType = null, bool? Bypass = null, ushort? CasterSavedStatus = null,
        ImmutableArray<NativeBattleResistanceShift>? Resistance = null, ImmutableArray<NativeBattlePreparedWeaponPower>? WeaponPower = null, ImmutableArray<NativeBattleGuardianMagicOperand>? GuardianMagic = null);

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
        return bypass || !maximum.IsEmpty || !resistance.IsEmpty || !magic.IsEmpty || !item.IsEmpty || !guardian.IsEmpty ? new()
        {
            BypassPercentageImmunity = bypass,
            MaximumHp = maximum,
            Resistance = resistance,
            MagicWeaponPower = magic,
            ItemWeaponPower = item,
            GuardianMagic = guardian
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
            _ => false
        };
        return valid ? document! : throw new InvalidDataException("A damage preparation contribution requires one valid native stage and selector set.");
    }

    private static int CountPayloads(Document document)
    {
        return new object?[] { document.Bypass, document.CasterSavedStatus, document.Resistance, document.WeaponPower, document.GuardianMagic }.Count(value => value is not null);
    }
}
