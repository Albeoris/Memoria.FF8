using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Registers a reviewed stock effect program at an empty effect ID with a compatible initializer TIM.</summary>
public static class NativeEffectProgramAliases
{
    public const string Contract = "native-effect-program-alias-v1";
    public const string FileSuffix = "-native-program-alias.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Rule([property: JsonRequired] int SchemaVersion, [property: JsonRequired] ushort Effect, [property: JsonRequired] string Operation, [property: JsonRequired] ushort SourceEffect, [property: JsonRequired] string Texture);
    private readonly record struct Rectangle(ushort X, ushort Y, ushort Width, ushort Height);
    private readonly record struct TimLayout(uint Flags, Rectangle Palette, Rectangle Image);

    public static ResourceKey Validate(byte[] bytes) => Key(Read(bytes).Effect);

    public static ResourceKey ValidateSelected(byte[] bytes, ResourceService resources)
    {
        Rule rule = Read(bytes);
        IGameNativeImageSource image = GameDataResources.ReadNativeMemory(resources) as IGameNativeImageSource ?? throw new NotSupportedException("Native effect aliases require the authenticated original executable image.");
        _ = Bind(rule, NativeBattleEffectCatalogReader.Read(image), resources);
        return Key(rule.Effect);
    }

    public static bool IsContractFile(string relativePath) => relativePath.StartsWith(NativeEffectPresentationPolicies.Directory, StringComparison.OrdinalIgnoreCase) && relativePath.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase);

    public static void ValidateTim(byte[] bytes)
    {
        _ = ReadTimLayout(bytes);
    }

    internal static ImmutableArray<NativeBattleEffectBinding> Apply(ImmutableArray<NativeBattleEffectBinding> stock, ResourceService resources)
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
            selected[effect - 1] = Bind(rule, stock, resources);
        }
        return selected is null ? stock : selected.MoveToImmutable();
    }

    private static NativeBattleEffectBinding Bind(Rule rule, ImmutableArray<NativeBattleEffectBinding> stock, ResourceService resources)
    {
        if (stock[rule.Effect - 1] is not { Entry: 0, Initializer: 0 })
        {
            throw new InvalidDataException($"Native effect alias {rule.Effect} requires an empty original catalog entry.");
        }
        NativeBattleEffectBinding source = stock[rule.SourceEffect - 1];
        if (!IsReviewedProgram(source) || source.InitializerIsRet != false || source.InitializerResource is not { } original || source.InitializerResources is not null)
        {
            throw new InvalidDataException($"Native effect alias {rule.Effect} requires a reviewed original single-TIM program.");
        }
        byte[] alternate = resources.Read(new ResourceKey($"magic/{rule.Texture}"));
        byte[] originalTexture = resources.Read(new ResourceKey($"magic/{original.Name}"));
        if (ReadTimLayout(alternate) != ReadTimLayout(originalTexture))
        {
            throw new InvalidDataException($"Native effect alias {rule.Effect} must preserve the initializer TIM pixel mode and upload rectangles of effect {rule.SourceEffect}.");
        }
        return source with
        {
            Effect = rule.Effect,
            InitializerResource = original with { Name = rule.Texture },
            InitializerAsset = new(rule.Texture, ImmutableArray.CreateRange(alternate))
        };
    }

    private static ResourceKey Key(ushort effect) => new($"tables/native-effect-presentation/{effect}/native-program-alias");

    private static Rule Read(byte[] bytes)
    {
        Rule? rule = JsonSerializer.Deserialize<Rule>(bytes, Json);
        if (rule is not { SchemaVersion: 1, Operation: "native-program-alias", Effect: >= 1 and <= 400, SourceEffect: >= 1 and <= 400, Texture: { Length: 10 } texture } || rule.Effect == rule.SourceEffect || !texture.StartsWith("mag", StringComparison.Ordinal) || !texture.EndsWith(".tim", StringComparison.Ordinal) || texture.AsSpan(3, 3).ContainsAnyExceptInRange('0', '9'))
        {
            throw new InvalidDataException("Native effect aliases require an effect ID, a reviewed single-TIM source program and a canonical magic TIM name.");
        }
        return rule;
    }

    private static bool IsReviewedProgram(NativeBattleEffectBinding binding)
    {
        return binding.Entry is 0x6DA300 or 0x6D6310 or 0x61ABA0;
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
