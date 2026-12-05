using System.Collections.Frozen;
using System.Text.Json;
using System.Text.RegularExpressions;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public sealed partial class DemasterTextureResolver
{
    private static readonly FrozenDictionary<string, string> reviewedWholeAtlasHashes = ReadReviewedWholeAtlasHashes();
    private static readonly TextureLayoutMetadata wholeMonsterAtlas = new(TextureLayoutMode.WholeNativeAtlas, 256, 256);

    private static FrozenDictionary<string, string> ReadReviewedWholeAtlasHashes()
    {
        using Stream stream = typeof(DemasterTextureResolver).Assembly.GetManifestResourceStream("Memoria.Compatibility.DemasterWholeAtlases") ?? throw new InvalidDataException("The bundled Demaster atlas catalog is missing.");
        Dictionary<string, string> hashes = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? throw new InvalidDataException("The bundled Demaster atlas catalog is empty.");
        return hashes.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static TextureLayoutMetadata? MonsterBankLayout(ModFile bank)
    {
        if (bank.TextureLayout is not null || !reviewedWholeAtlasHashes.TryGetValue(bank.RelativePath, out string? expected))
        {
            return bank.TextureLayout;
        }
        // An original distribution can omit its layout sidecar. Only the reviewed image version owns that declaration.
        try
        {
            return bank.ContentSha256 == expected ? wholeMonsterAtlas : null;
        }
        catch (Exception exception) when (exception is not (ModTextureLoadException or OutOfMemoryException or OperationCanceledException))
        {
            throw new ModTextureLoadException(bank.PackageId, bank.RelativePath, exception);
        }
    }

    private static bool SupportsExplicitTextureLayout(ModFile file)
    {
        if (file.TextureLayout is not { } layout)
        {
            return true;
        }
        string extension = Path.GetExtension(file.RelativePath);
        if (!extension.Equals(".dds", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        Match target = modelSheetTarget.Match(file.RelativePath[..^extension.Length]);
        return layout.Mode == TextureLayoutMode.WholeNativeAtlas && layout.CanvasWidth == 256 && layout.CanvasHeight == 256 && target.Success && target.Groups["name"].Value.StartsWith("c0m", StringComparison.OrdinalIgnoreCase) && TryNonnegative(target.Groups["row"].Value, out int row) && (row & 1) == 0;
    }

    private static void ValidateExplicitTextureLayout(ModFile file)
    {
        if (!SupportsExplicitTextureLayout(file))
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, new NotSupportedException("The declared texture layout has no compatible native atlas adapter or canvas."));
        }
    }

    private void ValidateSelectedTextureLayout(TextureBuildContext context)
    {
        if (!hasExplicitTextureLayouts)
        {
            return;
        }
        if (TryModelSheetAddress(context, out _, out TextureSourceAddress address) && address.Owner.Path.StartsWith("battle/c0m", StringComparison.Ordinal))
        {
            return;
        }
        foreach (string path in CandidatePaths(context))
        {
            ModFile? file = catalog.FindAll(ModFormat.Demaster, path).FirstOrDefault();
            if (file is not null)
            {
                ValidateExplicitTextureLayout(file);
                return;
            }
        }
    }
}
