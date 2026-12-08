using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Registers a reviewed nonstreaming cinematic program with its selected two-file initializer.</summary>
public static class NativeCinematicProgramAliases
{
    public const string Contract = "native-cinematic-program-alias-v1";
    public const string FileSuffix = "-cinematic-program-alias.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Rule([property: JsonRequired] int SchemaVersion, [property: JsonRequired] ushort Effect, [property: JsonRequired] ushort SourceEffect, [property: JsonRequired] string InitializerStem);

    public static bool IsContractFile(string relativePath) => relativePath.StartsWith(NativeEffectPresentationPolicies.Directory, StringComparison.OrdinalIgnoreCase) && relativePath.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase);

    public static ResourceKey Validate(byte[] bytes) => Key(Read(bytes).Effect);

    public static ResourceKey ValidateSelected(byte[] bytes, ResourceService resources)
    {
        Rule rule = Read(bytes);
        IGameNativeImageSource image = GameDataResources.ReadNativeMemory(resources) as IGameNativeImageSource ?? throw new NotSupportedException("Cinematic aliases require the authenticated original executable image.");
        _ = Bind(rule, NativeBattleEffectCatalogReader.Read(image), image, resources);
        return Key(rule.Effect);
    }

    internal static ImmutableArray<NativeBattleEffectBinding> Apply(ImmutableArray<NativeBattleEffectBinding> original, IGameNativeImageSource image, ResourceService resources)
    {
        ImmutableArray<NativeBattleEffectBinding>.Builder? selected = null;
        for (ushort effect = 1; effect <= original.Length; effect++)
        {
            if (resources.ReadOptionalEncoded(Key(effect)) is not { } bytes)
            {
                continue;
            }
            Rule rule = Read(bytes);
            if (rule.Effect != effect)
            {
                throw new InvalidDataException($"Cinematic alias {effect} does not match its published identity.");
            }
            selected ??= original.ToBuilder();
            selected[effect - 1] = Bind(rule, original, image, resources);
        }
        return selected is null ? original : selected.MoveToImmutable();
    }

    public static void ValidateMember(ResourceKey key, ReadOnlySpan<byte> bytes)
    {
        if (NativeDataResourceFiles.Classify(key) != NativeDataResourceKind.BattleCinematicFile || bytes.Length is < 0x28 or > 1024 * 1024)
        {
            throw new InvalidDataException("A cinematic initializer requires a bounded native file member.");
        }
        for (int position = 4; position < 0x28; position += 4)
        {
            int offset = BinaryPrimitives.ReadInt32LittleEndian(bytes[position..]);
            if (offset != 0 && (offset < 0x28 || offset > bytes.Length || (offset & 1) != 0))
            {
                throw new InvalidDataException($"Cinematic header pointer {position:X} leaves its initializer file.");
            }
        }
        int root = BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]);
        if (key.Path.EndsWith(".00", StringComparison.Ordinal) && (root < 0x28 || root > bytes.Length - sizeof(ushort)))
        {
            throw new InvalidDataException("The first cinematic initializer has no complete root instruction.");
        }
    }

    private static NativeBattleEffectBinding Bind(Rule rule, ImmutableArray<NativeBattleEffectBinding> original, IGameNativeImageSource image, ResourceService resources)
    {
        if (original[rule.Effect - 1] is not { Entry: 0, Initializer: 0 } || !NativeBattleCinematicProfile.IsSupported(rule.SourceEffect))
        {
            throw new InvalidDataException($"Cinematic alias {rule.Effect} requires an empty destination and a supported original cinematic program.");
        }
        NativeBattleEffectBinding source = original[rule.SourceEffect - 1];
        NativeBattleCinematicProfile profile = NativeBattleCinematicProfile.ForEffect(rule.SourceEffect);
        ImmutableArray<NativeBattleEffectInitializerResource> files = NativeBattleEffectInitializerPolicy.Resources(source);
        if (!profile.SupportsPairedAlias || source.Entry != profile.Entry || source.Initializer != profile.Initializer || source.InitializerIsRet != false || files.Length != 2 || files[0] != new NativeBattleEffectInitializerResource(profile.InitialFile, profile.File0Publication) || files[1] != new NativeBattleEffectInitializerResource(Path.ChangeExtension(profile.InitialFile, "01"), profile.File1Publication))
        {
            throw new InvalidDataException($"Cinematic alias {rule.Effect} requires its original nonstreaming two-file initializer and normal contact owner.");
        }
        ImmutableArray<NativeBattleEffectInitializerResource> selectedFiles = [files[0] with { Name = rule.InitializerStem + ".00" }, files[1] with { Name = rule.InitializerStem + ".01" }];
        ImmutableArray<NativeBattleEffectInitializerAsset> assets = selectedFiles.Select(file =>
        {
            ResourceKey key = new("magic/" + file.Name);
            byte[] data = resources.Read(key);
            ValidateMember(key, data);
            return new NativeBattleEffectInitializerAsset(file.Name, [.. data]);
        }).ToImmutableArray();
        NativeBattleCinematicResources cinematic = NativeBattleCinematicResourcesReader.Read(image, assets[0].Data, profile) with
        {
            InitializerFileStem = rule.InitializerStem,
            UsesArchiveVibrationReplacement = true
        };
        return source with
        {
            Effect = rule.Effect,
            CinematicSourceEffect = rule.SourceEffect,
            InitializerResources = selectedFiles,
            InitializerAssets = assets,
            CinematicResources = cinematic
        };
    }

    private static ResourceKey Key(ushort effect) => new($"tables/native-effect-presentation/{effect}/cinematic-program-alias");

    private static Rule Read(byte[] bytes)
    {
        Rule? rule = JsonSerializer.Deserialize<Rule>(bytes, Json);
        if (rule is not { SchemaVersion: 1, Effect: >= 1 and <= 400, SourceEffect: >= 1 and <= 400 } || rule.Effect == rule.SourceEffect || !NativeDataResourceFiles.IsBattleCinematicStem(rule.InitializerStem))
        {
            throw new InvalidDataException("Cinematic aliases require a destination effect, the original cinematic source and a canonical magic initializer stem.");
        }
        return rule;
    }
}
