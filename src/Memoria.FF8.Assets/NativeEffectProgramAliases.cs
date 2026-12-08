using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Registers a reviewed stock effect program at an empty effect ID with a compatible initializer TIM.</summary>
public static partial class NativeEffectProgramAliases
{
    public const string Contract = "native-effect-program-alias-v1";
    public const string HealingContract = "native-healing-program-alias-v1";
    public const string CannonSmokeContract = "native-cannon-smoke-alias-v1";
    public const string IceWindContract = "native-ice-wind-alias-v1";
    public const string FileSuffix = "-native-program-alias.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Rule([property: JsonRequired] int SchemaVersion, [property: JsonRequired] ushort Effect, [property: JsonRequired] string Operation, [property: JsonRequired] ushort SourceEffect, [property: JsonRequired] string Texture, int? CameraDurationMultiplier, string? AuraProgramSha256, NativeBattleCureRingTuning? RingTuning, NativeBattleCannonSmoke? Smoke, NativeBattleIceWind? IceWind, string? CameraProgramSha256);
    private readonly record struct Rectangle(ushort X, ushort Y, ushort Width, ushort Height);
    private readonly record struct TimLayout(uint Flags, Rectangle Palette, Rectangle Image);

    public static ResourceKey Validate(byte[] bytes) => Validate(bytes, out _);

    public static ResourceKey Validate(byte[] bytes, out string? requiredCapability)
    {
        Rule rule = Read(bytes);
        requiredCapability = rule.Operation switch
        {
            "healing-program-alias" => HealingContract,
            "cannon-smoke-alias" => CannonSmokeContract,
            "ice-wind-alias" => IceWindContract,
            _ => null
        };
        return Key(rule.Effect);
    }

    public static ResourceKey ValidateSelected(byte[] bytes, ResourceService resources)
    {
        Rule rule = Read(bytes);
        IGameNativeImageSource image = GameDataResources.ReadNativeMemory(resources) as IGameNativeImageSource ?? throw new NotSupportedException("Native effect aliases require the authenticated original executable image.");
        _ = Bind(rule, NativeBattleEffectCatalogReader.Read(image), image, resources);
        return Key(rule.Effect);
    }

    public static bool IsContractFile(string relativePath) => relativePath.StartsWith(NativeEffectPresentationPolicies.Directory, StringComparison.OrdinalIgnoreCase) && relativePath.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase);

    public static void ValidateTim(byte[] bytes)
    {
        _ = ReadTimLayout(bytes);
    }

    internal static ImmutableArray<NativeBattleEffectBinding> Apply(ImmutableArray<NativeBattleEffectBinding> stock, IGameNativeImageSource image, ResourceService resources)
    {
        ImmutableArray<NativeBattleEffectBinding>.Builder? selected = null;
        for (ushort effect = 1; effect <= stock.Length; effect++)
        {
            if (resources.ReadOptionalEncoded(Key(effect)) is not { } bytes)
            {
                continue;
            }
            Rule rule = Read(bytes);
            if (rule.Effect != effect)
            {
                throw new InvalidDataException($"Native effect alias {effect} does not match its published identity.");
            }
            selected ??= stock.ToBuilder();
            selected[effect - 1] = Bind(rule, stock, image, resources);
        }
        return selected is null ? stock : selected.MoveToImmutable();
    }

    private static NativeBattleEffectBinding Bind(Rule rule, ImmutableArray<NativeBattleEffectBinding> stock, IGameNativeImageSource image, ResourceService resources)
    {
        if (stock[rule.Effect - 1] is not { Entry: 0, Initializer: 0 })
        {
            throw new InvalidDataException($"Native effect alias {rule.Effect} requires an empty original catalog entry.");
        }
        NativeBattleEffectBinding source = stock[rule.SourceEffect - 1];
        bool sourceMatches = rule.Operation switch
        {
            "healing-program-alias" => IsReviewedHealingProgram(source),
            "cannon-smoke-alias" => IsReviewedCannonProgram(source),
            "ice-wind-alias" => source is { Effect: 173, Entry: NativeBattleEffect173Profile.Entry, Initializer: NativeBattleEffect173Profile.Initializer } &&
                source.InitializerResource == new NativeBattleEffectInitializerResource("mag172.tim", NativeBattleEffect173Profile.InitializerGlobal) &&
                rule.Texture == source.InitializerResource.Name,
            _ => IsReviewedProgram(source)
        };
        if (!sourceMatches || source.InitializerIsRet != false || source.InitializerResource is not { } original || source.InitializerResources is not null)
        {
            throw new InvalidDataException($"Native effect alias {rule.Effect} requires a reviewed original single-TIM program.");
        }
        byte[] alternate = resources.Read(new ResourceKey($"magic/{rule.Texture}"));
        byte[] originalTexture = resources.Read(new ResourceKey($"magic/{original.Name}"));
        TimLayout layout = ReadTimLayout(alternate);
        if (layout != ReadTimLayout(originalTexture))
        {
            throw new InvalidDataException($"Native effect alias {rule.Effect} must preserve the initializer TIM pixel mode and upload rectangles of effect {rule.SourceEffect}.");
        }
        NativeBattleEffectBinding alias = source with
        {
            Effect = rule.Effect,
            InitializerResource = original with { Name = rule.Texture },
            InitializerAsset = new(rule.Texture, ImmutableArray.CreateRange(alternate))
        };
        if (rule.Smoke is { } smoke && rule.CameraDurationMultiplier is int smokeRate)
        {
            if (smoke.PaletteRow < layout.Palette.Y || smoke.PaletteRow >= layout.Palette.Y + layout.Palette.Height)
            {
                throw new InvalidDataException("A cannon smoke palette must be inside the selected initializer TIM.");
            }
            NativeBattleCannonBlow151Resources cannon = NativeBattleCannonBlow151ResourcesReader.Read(image);
            NativeBattleCannonSmokeSprites sprites = new(smoke, SmokeSprite(cannon.SpriteA, smoke.PaletteRow, 1), SmokeSprite(cannon.SpriteA, smoke.PaletteRow, 2));
            return alias with { CannonBlow151Resources = cannon with { Camera = NativeBattleCameraDurationScale.Apply(cannon.Camera, smokeRate), Smoke = sprites } };
        }
        if (rule.IceWind is { } wind && rule.CameraProgramSha256 is { } cameraDigest)
        {
            ResourceKey program = new($"fujineffects/effect_{rule.Effect:000}.fxprog");
            byte[] camera = ReadProgramData(resources.Read(program), cameraDigest, "res.camera", 32, 4096);
            NativeBattleEffect173Resources ice = NativeBattleEffect173ResourcesReader.Read(image, alias.InitializerAsset!);
            int sample = NativeGlobalSoundProcess.MapSample(wind.Sound);
            byte[]? sound = resources.ReadOptionalEncoded(new ResourceKey($"sfx/battle_{sample}.ogg"));
            ice = ice with { Camera = new(ice.Camera.Identity, [.. camera]), IceWind = wind, SelectedOgg = sound is null ? default : [.. sound] };
            ice.Validate();
            return alias with { Effect173Resources = ice };
        }
        if (rule.Operation == "healing-program-alias" && rule.CameraDurationMultiplier is int multiplier)
        {
            if (source.Effect is 1 or 50)
            {
                NativeBattleCureResources cure = NativeBattleCureResourcesReader.Read(image, source.Effect);
                return alias with { CureResources = cure with { Animation = NativeBattleCameraDurationScale.Apply(cure.Animation, multiplier), RingTuning = rule.RingTuning } };
            }
            if (source.Effect == 25)
            {
                NativeBattleCuraResources cura = NativeBattleCuraResourcesReader.Read(image, source.Effect);
                ImmutableArray<NativeBattleCuraSceneResource> scenes = cura.Scenes;
                if (rule.AuraProgramSha256 is { } digest)
                {
                    ResourceKey program = new($"fujineffects/effect_{rule.Effect:000}.fxprog");
                    scenes = scenes.SetItem(1, SelectAura(scenes[1], resources.Read(program), digest));
                }
                return alias with { CuraResources = cura with { Animation = NativeBattleCameraDurationScale.Apply(cura.Animation, multiplier), Scenes = scenes } };
            }
            NativeBattleCuragaResources curaga = NativeBattleCuragaResourcesReader.Read(image, source.Effect);
            return alias with { CuragaResources = curaga with { Animation = NativeBattleCameraDurationScale.Apply(curaga.Animation, multiplier) } };
        }
        return alias;
    }

    private static ResourceKey Key(ushort effect) => new($"tables/native-effect-presentation/{effect}/native-program-alias");

    private static Rule Read(byte[] bytes)
    {
        Rule? rule = JsonSerializer.Deserialize<Rule>(bytes, Json);
        if (rule is not { SchemaVersion: 1, Effect: >= 1 and <= 400, SourceEffect: >= 1 and <= 400 } || rule.Effect == rule.SourceEffect || !NativeDataResourceFiles.IsBattleEffectTimName(rule.Texture))
        {
            throw new InvalidDataException("Native effect aliases require distinct effect IDs and a canonical magic TIM name.");
        }
        if (rule.Operation == "ice-wind-alias" && rule is { CameraDurationMultiplier: null, AuraProgramSha256: null, RingTuning: null, Smoke: null, IceWind: { } wind, CameraProgramSha256: { Length: 64 } cameraDigest } && cameraDigest.All(Uri.IsHexDigit))
        {
            wind.Validate();
            return rule;
        }
        if (rule.IceWind is not null || rule.CameraProgramSha256 is not null)
        {
            throw new InvalidDataException("Only a reviewed ice wind may select this camera and timing data.");
        }
        switch (rule)
        {
            case { Operation: "native-program-alias", CameraDurationMultiplier: null, AuraProgramSha256: null, RingTuning: null, Smoke: null, Texture: { Length: 10 } texture } when texture.StartsWith("mag", StringComparison.Ordinal) && !texture.AsSpan(3, 3).ContainsAnyExceptInRange('0', '9'):
                return rule;
            case { Operation: "healing-program-alias", CameraDurationMultiplier: >= 1 and <= 4, Smoke: null } when
                (rule.AuraProgramSha256 is null || rule.SourceEffect == 25 && rule.AuraProgramSha256 is { Length: 64 } digest && digest.All(Uri.IsHexDigit)) &&
                (rule.RingTuning is null || rule.SourceEffect is 1 or 50):
                rule.RingTuning?.Validate();
                return rule;
            case { Operation: "cannon-smoke-alias", CameraDurationMultiplier: >= 1 and <= 4, AuraProgramSha256: null, RingTuning: null, Smoke: { } smoke }:
                smoke.Validate();
                return rule;
            default:
                throw new InvalidDataException("Native effect aliases require a supported single-TIM operation and its authored parameters.");
        }
    }

    private static bool IsReviewedProgram(NativeBattleEffectBinding binding)
    {
        return binding.Entry is 0x6DA300 or 0x6D6310 or 0x61ABA0;
    }

    private static bool IsReviewedHealingProgram(NativeBattleEffectBinding binding)
    {
        if (binding.Effect is 1 or 50)
        {
            NativeBattleCureFamilyProfile profile = NativeBattleCureFamilyProfile.ForEffect(binding.Effect);
            return binding.Entry == profile.Entry && binding.Initializer == profile.Initializer && binding.InitializerResource == new NativeBattleEffectInitializerResource(profile.TextureName, profile.InitializerGlobal);
        }
        if (binding.Effect == 25)
        {
            NativeBattleCuraFamilyProfile profile = NativeBattleCuraFamilyProfile.ForEffect(binding.Effect);
            return binding.Entry == profile.Entry && binding.Initializer == profile.Initializer && binding.InitializerResource == new NativeBattleEffectInitializerResource(profile.TextureName, profile.InitializerGlobal);
        }
        if (binding.Effect == 28)
        {
            NativeBattleCuragaFamilyProfile profile = NativeBattleCuragaFamilyProfile.ForEffect(binding.Effect);
            return binding.Entry == profile.Entry && binding.Initializer == profile.Initializer && binding.InitializerResource == new NativeBattleEffectInitializerResource("mag027-051.tim", profile.InitializerGlobal);
        }
        return false;
    }

    private static TimLayout ReadTimLayout(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 32 or > 1024 * 1024 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0x10)
        {
            throw new InvalidDataException("A native effect initializer requires a bounded TIM file.");
        }
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        if (flags is not (8 or 9))
        {
            throw new InvalidDataException("The native initializer requires an indexed TIM and a color table.");
        }
        Rectangle palette = ReadBlock(bytes[8..], out int paletteLength);
        Rectangle image = ReadBlock(bytes[(8 + paletteLength)..], out int imageLength);
        int colors = flags == 8 ? 16 : 256;
        if (palette.Width % colors != 0 || bytes.Length != 8 + paletteLength + imageLength)
        {
            throw new InvalidDataException("A single-TIM initializer requires complete native palettes and an exact image extent.");
        }
        return new(flags, palette, image);
    }

    private static Rectangle ReadBlock(ReadOnlySpan<byte> bytes, out int length)
    {
        if (bytes.Length < 12)
        {
            throw new InvalidDataException("A TIM transfer block is missing its header.");
        }
        length = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        Rectangle rectangle = new(BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[8..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[10..]));
        if (rectangle.Width == 0 || rectangle.Height == 0 || rectangle.X + rectangle.Width > 1024 || rectangle.Y + rectangle.Height > 512 || length != 12 + 2 * rectangle.Width * rectangle.Height || length > bytes.Length)
        {
            throw new InvalidDataException("A TIM transfer block lies outside the native VRAM or file extent.");
        }
        return rectangle;
    }
}
