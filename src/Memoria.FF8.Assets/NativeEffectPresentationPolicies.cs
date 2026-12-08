using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeEffectPresentationPolicies
{
    public const string Contract = "native-effect-presentation-v1";
    public const string EntityShatterCapability = "native-entity-shatter-v1";
    public const string InnateStatusMissFeedbackCapability = "native-innate-status-miss-feedback-v1";
    public const string Directory = "tables/effect-presentation/";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<Operation>(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false) }
    };

    private enum Operation
    {
        RecoveryCounters,
        InitializerTexture,
        TargetPools,
        CameraResource,
        CasterFacing,
        SpriteRadius,
        StatusSound,
        EnemyPanning,
        CustomFanTiming,
        CustomAnimationKeys,
        TextureRoutes,
        CustomFanBasis,
        SingleTargetParticleDelay,
        SuppressMissOnInnateStatus,
        EntityShatter,
        SummonRecoveryTiming
    }

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] ushort Effect, [property: JsonRequired] Operation Operation,
        NativeBattleRecoveryCounters? RecoveryCounters, string? Texture, NativeBattleMadRushTaskLayout? TargetPools, string? Camera, byte? Element, bool? ResetCasterYaw, NativeBattleEffectSpriteRadius? SpriteRadius, uint? Sound, ImmutableArray<NativeBattleEnemyCameraGate>? EnemyPanning, bool? ResetCustomFanAge, bool? SuppressCustomAnimationKey, ImmutableArray<NativeBattleEffectTextureSelector>? TextureRoutes, bool? RetainCustomFanBasis, NativeBattleParticleDelay? SingleTargetParticleDelay, ushort? InnateSavedStatusMask, NativeBattleEntityShatter? Shatter, NativeBattleSummonRecoveryTiming? SummonRecoveryTiming);

    public static ResourceKey Validate(byte[] bytes) => Validate(bytes, out _);

    public static ResourceKey Validate(byte[] bytes, out string? requiredCapability)
    {
        Document document = Read(bytes);
        requiredCapability = document.Operation == Operation.EntityShatter ? EntityShatterCapability : null;
        return Key(document.Effect, document.Operation);
    }

    internal static NativeBattleEntityShatter? EntityShatter(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.EntityShatter)?.Shatter;
    }

    internal static NativeBattleSummonRecoveryTiming? SummonRecoveryTiming(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.SummonRecoveryTiming)?.SummonRecoveryTiming;
    }

    internal static NativeBattleRecoveryCounters? RecoveryCounters(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.RecoveryCounters)?.RecoveryCounters;
    }

    internal static (string Texture, byte? Element)? InitializerTexture(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.InitializerTexture) is { Texture: { } texture } rule ? (texture, rule.Element) : null;
    }

    internal static NativeBattleParticleDelay? SingleTargetParticleDelay(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.SingleTargetParticleDelay)?.SingleTargetParticleDelay;
    }

    internal static ushort? SuppressedMissInnateStatuses(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.SuppressMissOnInnateStatus)?.InnateSavedStatusMask;
    }

    internal static string? Camera(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.CameraResource)?.Camera;
    }

    internal static NativeBattleMadRushTaskLayout? TargetPools(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.TargetPools)?.TargetPools;
    }

    internal static bool ResetCasterYaw(ResourceService resources)
    {
        return ReadOptional(resources, 0, Operation.CasterFacing)?.ResetCasterYaw == true;
    }

    internal static NativeBattleEffectSpriteRadius? SpriteRadius(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.SpriteRadius)?.SpriteRadius;
    }

    internal static uint? StatusSound(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.StatusSound)?.Sound;
    }

    internal static ImmutableArray<NativeBattleEnemyCameraGate> EnemyPanning(ResourceService resources)
    {
        return ReadOptional(resources, 0, Operation.EnemyPanning)?.EnemyPanning ?? [];
    }

    internal static bool ResetCustomFanAge(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.CustomFanTiming)?.ResetCustomFanAge == true;
    }

    internal static bool SuppressCustomAnimationKey(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.CustomAnimationKeys)?.SuppressCustomAnimationKey == true;
    }

    internal static ImmutableArray<NativeBattleEffectTextureSelector> TextureRoutes(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.TextureRoutes)?.TextureRoutes ?? [];
    }

    internal static bool RetainCustomFanBasis(ResourceService resources, ushort effect)
    {
        return ReadOptional(resources, effect, Operation.CustomFanBasis)?.RetainCustomFanBasis == true;
    }

    private static ResourceKey Key(ushort effect, Operation operation)
    {
        return new($"tables/native-effect-presentation/{effect}/{JsonNamingPolicy.KebabCaseLower.ConvertName(operation.ToString())}");
    }

    private static Document? ReadOptional(ResourceService resources, ushort effect, Operation operation)
    {
        if (resources.ReadOptionalEncoded(Key(effect, operation)) is not { } bytes)
        {
            return null;
        }
        Document document = Read(bytes);
        if (document.Effect != effect || document.Operation != operation)
        {
            throw new InvalidDataException("The selected presentation rule does not match its resource owner.");
        }
        return document;
    }

    private static Document Read(byte[] bytes)
    {
        Document? document = JsonSerializer.Deserialize<Document>(bytes, Json);
        bool valid = document is { SchemaVersion: 1 } && CountPayloads(document) == 1 && document.Operation switch
        {
            Operation.RecoveryCounters => document is { Effect: 59, RecoveryCounters: { TargetRelease: >= 1 and <= 60, Contact: >= 1 and <= 60 }, Element: null },
            Operation.InitializerTexture => document is { Effect: 58, Texture: "mag032.tim", Element: null } or { Effect: 25, Texture: "mag054-071.tim", Element: 64 },
            Operation.CameraResource => document is { Effect: 54, Camera: "fire", Element: null } or { Effect: 25, Camera: "zombie", Element: 64 } or { Effect: 310, Camera: "white-wind", Element: null },
            Operation.TargetPools => document is { Effect: 273, TargetPools: { TargetCapacity: >= 3 and <= 8, ParticleStride: 24 or 32 }, Element: null },
            Operation.CasterFacing => document is { Effect: 0, ResetCasterYaw: true, Element: null },
            Operation.SpriteRadius => document is { Effect: 310, SpriteRadius: { Radius: >= 1 and <= 4096 }, Element: null },
            Operation.StatusSound => document is { Effect: 310, Sound: 300018, Element: null },
            Operation.EnemyPanning => document is { Effect: 0, Element: null, EnemyPanning: { Length: > 0 and <= 16 } gates } &&
                gates.All(gate => gate is { Model: >= 16 and < 255 } && (gate.Command.HasValue || gate.StatusAttack.HasValue || gate.HasStatusAttack.HasValue || gate.MagicPromptPointerLow.HasValue)) && gates.Distinct().Count() == gates.Length,
            Operation.SummonRecoveryTiming => document is { Effect: 96, Element: null, SummonRecoveryTiming: { HoldTicks: <= 3600, MusicRecoveryStep: > 0 and <= 127, CameraSegment: < 12, CameraSpeedLimit: > 0 and <= 4096, StageRecoveryStep: > 0 and <= 4096, EnemyRecoveryStep: > 0 and <= 4096 } },
            Operation.EntityShatter => document is { Effect: >= 1 and <= 400, Shatter: not null, Element: null },
            Operation.SuppressMissOnInnateStatus => document is { Effect: >= 1 and <= 400, InnateSavedStatusMask: > 0, Element: null },
            Operation.SingleTargetParticleDelay => document is { Effect: 2, Element: null, SingleTargetParticleDelay.RandomRange: > 0 },
            Operation.CustomFanTiming => document is { Effect: 310, ResetCustomFanAge: true, Element: null },
            Operation.CustomAnimationKeys => document is { Effect: 310, SuppressCustomAnimationKey: true, Element: null },
            Operation.TextureRoutes => document is { Effect: 310, Element: null, TextureRoutes: { Length: > 0 and <= 16 } routes } && routes.All(IsHeroTextureSelector) && routes.Distinct().Count() == routes.Length,
            Operation.CustomFanBasis => document is { Effect: 310, RetainCustomFanBasis: true, Element: null },
            _ => false
        };
        if (!valid)
        {
            throw new InvalidDataException("The presentation rule requires a supported effect owner and bounded operation parameters.");
        }
        document!.Shatter?.Validate();
        return document;
    }
    private static int CountPayloads(Document document)
    {
        return new object?[] { document.RecoveryCounters, document.Texture, document.TargetPools, document.Camera, document.ResetCasterYaw, document.SpriteRadius, document.Sound, document.EnemyPanning, document.ResetCustomFanAge, document.SuppressCustomAnimationKey, document.TextureRoutes, document.RetainCustomFanBasis, document.SingleTargetParticleDelay, document.InnateSavedStatusMask, document.Shatter, document.SummonRecoveryTiming }.Count(value => value is not null);
    }
    private static bool IsHeroTextureSelector(NativeBattleEffectTextureSelector selector)
    {
        return selector is { Texture: "mag293.tim" or "mag279.tim" or "mag308.tim" or "mag031.tim" } &&
            (selector.Element is not null || selector.StatusAttack is not null || selector.Command is not null || selector.BattleStatusLow is not null);
    }
}
