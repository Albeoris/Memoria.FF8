using System.Globalization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Remastered;

public sealed partial class RemasteredGameDataSource
{
    private const int NativeBattleModelPlaneWidth = 384;
    private Dictionary<int, string>? battleImageNames;
    private readonly Dictionary<string, TextureModelSheetReference?> battleSheetReferences = new(StringComparer.Ordinal);

    public BattleModel ReadWeapon(ResourceKey owner, byte[] content, BattleModel character)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string name = Path.GetFileNameWithoutExtension(owner.Path);
        BattleModel model = BattleResourceReader.ReadWeapon(Path.GetFileName(owner.Path), content, character);
        ClearBattleImageBindings(owner);
        string preferred = $"textures/battle.fs/hd_new/{name}_0.png";
        string fallback = $"textures/battle.fs/hd/{name}_0.png";
        string? path = Contains(preferred) ? preferred : Contains(fallback) ? fallback : null;
        if (path is not null)
        {
            if (model.Textures.Count != 1 || model.TextureRegions.Count != 1 || model.TextureRegions[0].CanvasWidth != 128 || model.TextureRegions[0].CanvasHeight != NativeBattleCharacterAtlas.WeaponHeight)
            {
                throw new NotSupportedException("The selected battle weapon image has no supported native 128x32 material.");
            }
            imageBindings[new TextureKey(owner, "texture/0")] = new ImageBinding(path, false, TextureNativeBattleAllocation.CharacterAtlas, NativeBattleCharacterAtlas.WeaponY * (NativeBattleModelPlaneWidth / 128));
        }
        return model;
    }

    private BattleModel BindBattleMonsterImages(ResourceKey owner, string name, BattleModel model)
    {
        if (name.Length != 6 || !name.StartsWith("c0m", StringComparison.OrdinalIgnoreCase) || !int.TryParse(name.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
        {
            return model;
        }
        battleImageNames ??= ReadBattleImageNames();
        if (!battleImageNames.TryGetValue(1000 + index, out string? stem))
        {
            return model;
        }
        string suffix = stem == "c0m034" && language == "jp" ? "_jp" : "";
        TextureModelSheetReference? anchor = ReadStockBattleSheetReference($"textures/battle.fs/hd_new/{stem}_0{suffix}.png");
        TextureModelSheetReference?[] references = new TextureModelSheetReference?[model.TextureSourceAddresses.Count];
        int allocationIndex = 0;
        for (int texture = 0; texture < model.Textures.Count; texture++)
        {
            if (texture >= model.TextureRegions.Count || model.TextureRegions[texture] is not { CanvasWidth: 128, CanvasHeight: 128 } region || region.X is not (640 or 704 or 768) || region.Y is not (0 or 128))
            {
                throw new NotSupportedException("The selected battle monster image has no supported native 128x128 material.");
            }
            // 507400 allocates eligible TIMs in load order. Selector zero indexes those allocations, independent of the source sheet row.
            bool allocated = NativeBattleModelTextures.AllocatesSlot507400(region.PaletteX, region.PaletteY);
            bool eyeMotion = allocated && BattleAssets.HasBattleModelEyeMotion(model.NativeTextureAnimations.GetValueOrDefault().AsSpan(), region, allocationIndex);
            if (allocated)
            {
                allocationIndex++;
            }
            int material = (region.X - 640) / 64 * 2 + region.Y / 128;
            string path = $"textures/battle.fs/hd_new/{stem}_{material}{suffix}.png";
            if (anchor is not null && ReadStockBattleSheetReference(path) is { } materialReference && texture < references.Length)
            {
                references[texture] = materialReference with
                {
                    ImageName = stem,
                    AnchorImageWidth = anchor.ImageWidth,
                    AnchorImageHeight = anchor.ImageHeight,
                    HasEyePlanes = eyeMotion && materialReference.ImageWidth == 2 * NativeBattleModelPlaneWidth
                };
            }
            if (!Contains(path))
            {
                continue;
            }
            int row = material & 1;
            string companion = $"textures/battle.fs/hd_new/{stem}_{material ^ 1}{suffix}.png";
            imageBindings[new TextureKey(owner, $"texture/{texture}")] = new ImageBinding(path, eyeMotion, TextureNativeBattleAllocation.MonsterAtlas, row * NativeBattleModelPlaneWidth, region.X / 64, companion);
        }
        return anchor is null ? model : model with { TextureSourceAddresses = model.TextureSourceAddresses.Select((address, texture) => address with { ModelSheetReference = references[texture] }).ToArray() };
    }

    private TextureModelSheetReference? ReadStockBattleSheetReference(string path)
    {
        if (battleSheetReferences.TryGetValue(path, out TextureModelSheetReference? cached))
        {
            return cached;
        }
        TextureModelSheetReference? reference = null;
        if (FindStockFile(path) is { } stock)
        {
            using Stream stream = stock.OpenRead();
            Span<byte> header = stackalloc byte[24];
            stream.ReadExactly(header);
            (int width, int height) = TextureImageDecoder.ReadPngDimensions(header, path);
            if (width != NativeBattleModelPlaneWidth && width != NativeBattleModelPlaneWidth * 2 || height > NativeBattleModelPlaneWidth)
            {
                throw new InvalidDataException("The original battle sheet leaves its native 384-pixel material plane.");
            }
            reference = new(width, height, NativeBattleModelPlaneWidth);
        }
        battleSheetReferences.Add(path, reference);
        return reference;
    }

    private void ClearBattleImageBindings(ResourceKey owner)
    {
        foreach (TextureKey key in imageBindings.Keys.Where(key => key.Owner == owner).ToArray())
        {
            imageBindings.Remove(key);
        }
    }

    private Dictionary<int, string> ReadBattleImageNames()
    {
        Dictionary<int, string> result = [];
        foreach (RemasteredBattleImageRecord record in ReadBattleImageTable())
        {
            if (record.Identity < 1000 || record.Member != -1)
            {
                continue;
            }
            if (!result.TryAdd(record.Identity, record.Name))
            {
                throw new InvalidDataException("Native battle image table has a repeated model identity.");
            }
        }
        return result;
    }
}
