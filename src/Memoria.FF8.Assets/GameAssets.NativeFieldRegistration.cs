using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed record NativeFieldTextureBinding(FieldAssets Field, NativeFieldTextureAnimations? Animations);

public sealed partial class GameAssets
{
    private ImmutableArray<uint> nativeFieldPlacementWords;
    private long nativeRegisteredTextureRevision;

    public FieldAssets BindNativeRegisteredTextures(FieldAssets field, NativeFieldRegistrationState registration, NativeBattleEffectTextureState textures, NativeFieldTextureAnimations? animations = null)
    {
        return BindNativeRegisteredTexturesCore(field, registration, textures, animations).Field;
    }

    public NativeFieldTextureBinding BindNativeRegisteredTextureState(FieldAssets field, NativeFieldRegistrationState registration, NativeBattleEffectTextureState textures, NativeFieldTextureAnimations? animations, int modelId)
    {
        registration.RequireModel(modelId);
        return BindNativeRegisteredTexturesCore(field, registration, textures, PrepareNativeFieldMaterialBinding(field, registration, animations, modelId));
    }

    public NativeFieldTextureAnimations? PrepareNativeFieldMaterialBinding(FieldAssets field, NativeFieldRegistrationState registration, NativeFieldTextureAnimations? animations, int modelId)
    {
        if (field.NativeRegistration is not { } source || source.ExecutableHash != NativeFieldRuntimeProfile.RemasteredEnImageHash)
        {
            return animations;
        }
        if (registration.FieldId != field.Id || registration.ProgramHash != source.ProgramHash || registration.OneHash != source.One.Sha256 || animations?.OneHash != registration.OneHash)
        {
            throw new InvalidDataException("Native material binding belongs to another field registration.");
        }
        NativeFieldTexturePlanes planes = animations.Planes ?? throw new NotSupportedException("Native material binding requires its retained plane cache.");
        NativeFieldRegisteredResource selected = registration.RequireModel(modelId);
        if (materialResources != registration.Resources)
        {
            Dictionary<int, NativeFieldTexturePageIdentity> identities = [];
            foreach (NativeFieldRegisteredResource resource in registration.Resources)
            {
                foreach (NativeFieldRegisteredTexture texture in resource.Textures)
                {
                    uint identity = texture.PlaneIdentity ?? throw new NotSupportedException("Native material binding requires its original upload source identity.");
                    int page = texture.TexturePage & 31;
                    NativeFieldTexturePageIdentity pair = identities.GetValueOrDefault(page) ?? new(0, 0);
                    identities[page] = (texture.Y & 255) == 0 ? pair with { First = identity } : pair with { Other = identity };
                }
            }
            materialIdentities = identities;
            materialResources = registration.Resources;
            materialLayouts.Clear();
        }
        FieldModel model = field.Models[modelId].NativeTextureSource ?? field.Models[modelId];
        RegisteredMaterialLayout layout = MaterialLayout(model, selected);
        if (ReferenceEquals(layout.BoundPlanes, planes))
        {
            return animations;
        }
        foreach (int page in layout.Pages)
        {
            planes = planes.Bind(page, materialIdentities[page]);
        }
        layout.BoundPlanes = planes;
        return ReferenceEquals(planes, animations.Planes) ? animations : animations with { Planes = planes };
    }

    private ImmutableArray<NativeFieldRegisteredResource> materialResources;
    private Dictionary<int, NativeFieldTexturePageIdentity> materialIdentities = [];

    private readonly ConditionalWeakTable<FieldModel, RegisteredMaterialLayout> materialLayouts = new();
    private sealed record RegisteredMaterialLayout(ImmutableArray<NativeFieldRegisteredTexture> Textures, long Generation, sbyte[] Halves, int[] Pages)
    {
        public NativeFieldTexturePlanes? BoundPlanes { get; set; }
    }

    private RegisteredMaterialLayout MaterialLayout(FieldModel model, NativeFieldRegisteredResource resource)
    {
        if (materialLayouts.TryGetValue(model, out var layout) && layout.Textures == resource.Textures && layout.Generation == resources.Generation)
        {
            return layout;
        }
        sbyte[] halves = new sbyte[resource.Textures.Length];
        List<int> pages = [];
        for (int index = 0; index < model.Faces.Count; index++)
        {
            ModelFace face = model.Faces[index];
            NativeFieldRegisteredTexture texture = resource.Textures[face.Texture];
            int page = texture.TexturePage & 31;
            if (AssignMaterialHalf(halves, face, texture) && !pages.Contains(page))
            {
                pages.Add(page);
            }
        }
        layout = new(resource.Textures, resources.Generation, halves, pages.ToArray());
        materialLayouts.AddOrUpdate(model, layout);
        return layout;
    }

    private static bool AssignMaterialHalf(Span<sbyte> halves, ModelFace face, NativeFieldRegisteredTexture texture)
    {
        int offset = (texture.Y & 255) << 8 | (texture.X & 63) << (2 - texture.Mode);
        var first = face.TextureCoordinates[0];
        ushort firstPacked = unchecked((ushort)(((int)first.X | (int)first.Y << 8) + offset));
        bool lower = (firstPacked >> 8) < 128;
        sbyte half = lower ? (sbyte)1 : (sbyte)-1;
        sbyte previous = halves[face.Texture];
        if (previous != 0 && previous != half)
        {
            throw new NotSupportedException("A native field material spanning both renderer plane halves requires per-face plane selection.");
        }
        foreach (var uv in face.TextureCoordinates.AsSpan(0, Math.Min(face.TextureCoordinates.Length, face.Quad ? 4 : 3)))
        {
            ushort packed = unchecked((ushort)(((int)uv.X | (int)uv.Y << 8) + offset));
            int v = packed >> 8;
            if (lower ? v > 128 : v < 128)
            {
                throw new NotSupportedException("A native field face spanning both renderer plane halves requires per-vertex plane selection.");
            }
        }
        halves[face.Texture] = half;
        return previous == 0;
    }

    private NativeFieldTextureBinding BindNativeRegisteredTexturesCore(FieldAssets field, NativeFieldRegistrationState registration, NativeBattleEffectTextureState textures, NativeFieldTextureAnimations? animations)
    {
        if (registration.FieldId != field.Id || field.NativeRegistration is not { } source || registration.ProgramHash != source.ProgramHash || registration.OneHash != source.One.Sha256)
        {
            throw new InvalidDataException("Native registered textures do not belong to this original field source.");
        }
        registration.RequireRuntimeProfile(source.ExecutableHash);
        if (animations is not null && animations.OneHash != registration.OneHash)
        {
            throw new InvalidDataException("Field texture copy history belongs to another registration source.");
        }
        bool nativePlanes = source.ExecutableHash == NativeFieldRuntimeProfile.RemasteredEnImageHash;
        NativeFieldTexturePlanes? planes = nativePlanes ? animations?.Planes ?? throw new NotSupportedException("Registered Remastered field textures require their retained native plane state.") : null;
        planes?.Validate();
        TexturePageMember[] members = registration.Resources.SelectMany(resource => resource.Textures.Select((texture, ordinal) =>
        {
            FieldModel model = field.Models[resource.ModelId];
            int frame = animations is null ? -2 : animations.Textures.SingleOrDefault(animation => animation.Texture.X == texture.X && animation.Texture.Y == texture.Y)?.CurrentFrame ?? throw new InvalidDataException("Registered field texture has no retained copy-history owner.");
            return new TexturePageMember(model.MainCharacterTextures ? "main" : "second", model.TextureResourceName ?? throw new NotSupportedException("Native field pages require their original source model names."), ordinal, texture.X, texture.Y, texture.WidthWords, texture.Height, 4 << texture.Mode, frame);
        })).DistinctBy(member => (member.X, member.Y)).OrderBy(member => member.X + member.Y * 1024).ToArray();
        long revision = -checked(++nativeRegisteredTextureRevision);
        AssetTextureScope? fieldTextures = GetFieldTextureScope(field);
        using AssetTextureScope? detachedTextures = fieldTextures is null ? new(resources) : null;
        AssetTextureScope textureOwner = fieldTextures ?? detachedTextures!;
        FieldModel[] models = field.Models.ToArray();
        foreach (NativeFieldRegisteredResource resource in registration.Resources)
        {
            FieldModel owner = models[resource.ModelId];
            FieldModel native = owner.NativeTextureSource ?? owner;
            if ((native.NativeRegistrationParts ?? native.NativeParts) is not { } parts || parts.SourceHash != resource.SourceHash || parts.SourceOffset != resource.SourceOffset || resource.Textures.Length != native.Textures.Count)
            {
                throw new InvalidDataException("Native registered texture bindings disagree with their original model source.");
            }
            FieldModel model = native with { Textures = resource.Textures.Select(Decode).ToArray() };
            TextureSourcePageAddress[] pages = resource.Textures.Select(texture =>
            {
                int page = texture.TexturePage & 31;
                int pageX = (page & 15) * 64;
                int pageY = (page >> 4) * 256;
                int shift = 2 - texture.Mode;
                int pageWidthWords = 256 >> shift;
                TexturePageMember[] visible = members.Where(member => member.BitsPerPixel == 4 << texture.Mode && member.X < pageX + pageWidthWords && member.X + member.WidthWords > pageX && member.Y < pageY + 256 && member.Y + member.Height > pageY).ToArray();
                return new TextureSourcePageAddress(page, (texture.X - pageX) << shift, texture.Y - pageY, texture.WidthWords << shift, texture.Height, texture.PaletteX, texture.PaletteY, visible);
            }).ToArray();
            string?[]? variants = null;
            if (planes is not null)
            {
                model = model with { TextureSourceVariant = NativeFieldModelTextureSheets.Variant(model.TextureResourceName, field.Id) };
                variants = new string?[resource.Textures.Length];
                sbyte[] halves = MaterialLayout(native, resource).Halves;
                for (int ordinal = 0; ordinal < resource.Textures.Length; ordinal++)
                {
                    NativeFieldRegisteredTexture texture = resource.Textures[ordinal];
                    int page = texture.TexturePage & 31;
                    variants[ordinal] = halves[ordinal] != 0 && planes.IsClosed(page, halves[ordinal] > 0) ? "eyes-closed" : null;
                }
            }
            else if (resource.Textures.Length > 0 && FieldEyeMaterial.HasNativeVariants(model))
            {
                variants = new string?[resource.Textures.Length];
                sbyte[] halves = new sbyte[resource.Textures.Length];
                foreach (ModelFace face in model.Faces)
                {
                    AssignMaterialHalf(halves, face, resource.Textures[face.Texture]);
                }
                TextureBuildContext probe = new(new(new ResourceKey($"field/{field.Name}/chara.one"), "model/" + resource.ModelId + "/texture/0"), model.TextureSourceDescriptor ?? resources.Source, revision, "classic-field-model", model.Textures[0].Width, model.Textures[0].Height, () => model.Textures[0]) { NativeSheet = NativeFieldModelTextureSheets.Address(model, 0) };
                bool installedPlane = resources.GetSource<ITextureVariantSource>()?.DescribeTextureVariants(probe).HasInstalledImage == true;
                variants[0] = ReadClassicFieldModelVariant(model, resource, textures, distinguishOpen: !installedPlane);
            }
            FieldModel bound = RegisterFieldModelTextures(textureOwner, field.Name, resource.ModelId, model, revision, pages, variants);
            models[resource.ModelId] = owner.NativeTextureSource is null ? bound : owner with { NativeTextureSource = bound };
        }
        NativeFieldTextureAnimations? updated = planes is null || ReferenceEquals(planes, animations!.Planes) ? animations : animations with { Planes = planes };
        if (fieldTextures is not null && fields[field.Id].Value.Pins == 0)
        {
            TrimFieldCache();
        }
        return new(field with { Models = models }, updated);

        PixelImage Decode(NativeFieldRegisteredTexture texture)
        {
            if (texture.Mode > 2 || texture.WidthWords <= 0 || texture.Height <= 0)
            {
                throw new InvalidDataException("Native registered texture has an invalid pixel depth or rectangle.");
            }
            int shift = 2 - texture.Mode;
            PixelImage image = new(texture.WidthWords << shift, texture.Height);
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    ushort packed = Word(texture.X + (x >> shift), texture.Y + y);
                    ushort color = texture.Mode switch
                    {
                        0 => Word(texture.PaletteX + ((packed >> ((x & 3) * 4)) & 15), texture.PaletteY),
                        1 => Word(texture.PaletteX + ((packed >> ((x & 1) * 8)) & 255), texture.PaletteY),
                        _ => packed
                    };
                    image[x, y] = Rgba32.FromPsxBgr555(color);
                }
            }
            return image;
        }

        ushort Word(int x, int y)
        {
            if (x is < 0 or >= 1024 || y is < 0 or >= 512)
            {
                throw new InvalidDataException("Native registered texture sampling leaves shared VRAM.");
            }
            return textures.ReadVramWord(x, y);
        }
    }

    /// <summary>Projects an unambiguous original Classic eye-copy result onto a selected visual material plane.</summary>
    public static string? ReadClassicFieldModelVariant(FieldModel model, NativeFieldRegisteredResource resource, NativeBattleEffectTextureState textures, bool distinguishOpen = false)
    {
        if (model.NativeEyes is not { Bank.Length: > 0 } eyes)
        {
            return null;
        }
        if ((model.NativeRegistrationParts ?? model.NativeParts) is not { } parts || parts.SourceHash != resource.SourceHash || parts.SourceOffset != resource.SourceOffset || eyes.ModelHash != resource.SourceHash || eyes.ModelOffset != resource.SourceOffset || resource.Textures.Length == 0)
        {
            throw new InvalidDataException("Classic eye material projection requires its original registered model owner.");
        }
        NativeEyeCopy open = eyes.Copy(false) ?? throw new InvalidDataException("Classic eye material has no original open copy.");
        NativeEyeCopy closed = eyes.Copy(true) ?? throw new InvalidDataException("Classic eye material has no original closed copy.");
        NativeEyeTexture original = eyes.Texture!;
        NativeFieldRegisteredTexture texture = resource.Textures[0];
        if (texture.Mode != original.Depth || texture.WidthWords != original.WidthWords || texture.Height != original.Height || open.Words.AsSpan().SequenceEqual(closed.Words))
        {
            throw new NotSupportedException("Classic eye material projection requires distinct original copies and the complete original texture0 allocation.");
        }
        bool matchesOpen = true;
        bool matchesClosed = true;
        int originalDifferences = 0;
        bool outsideCopyMatches = true;
        int openDifferences = 0;
        int closedDifferences = 0;
        for (int y = 0; y < original.Height; y++)
        {
            for (int x = 0; x < original.WidthWords; x++)
            {
                int offset = (y * original.WidthWords + x) * 2;
                ushort expectedOpen = BinaryPrimitives.ReadUInt16LittleEndian(original.Words.AsSpan(offset));
                ushort expectedOriginal = expectedOpen;
                ushort expectedClosed = expectedOpen;
                bool inCopy = x >= open.DestinationXWords && x < open.DestinationXWords + open.WidthWords && y >= open.DestinationY && y < open.DestinationY + open.Height;
                if (inCopy)
                {
                    int copiedOffset = ((y - open.DestinationY) * open.WidthWords + x - open.DestinationXWords) * 2;
                    expectedOpen = BinaryPrimitives.ReadUInt16LittleEndian(open.Words.AsSpan(copiedOffset));
                    expectedClosed = BinaryPrimitives.ReadUInt16LittleEndian(closed.Words.AsSpan(copiedOffset));
                }
                ushort actual = textures.ReadVramWord(texture.X + x, texture.Y + y);
                outsideCopyMatches &= inCopy || actual == expectedOriginal;
                originalDifferences += actual == expectedOriginal ? 0 : 1;
                openDifferences += actual == expectedOpen ? 0 : 1;
                closedDifferences += actual == expectedClosed ? 0 : 1;
                matchesOpen &= actual == expectedOpen;
                matchesClosed &= actual == expectedClosed;
            }
        }
        // The uploaded original texture can contain distinct neutral artwork before any eye copy.
        // It selects the visual resource's default plane without fabricating a copied-open command.
        if (originalDifferences == 0 && !matchesClosed)
        {
            return null;
        }
        if (!matchesOpen && !matchesClosed && outsideCopyMatches)
        {
            // The native blink callback walks every frame in the original eye table.
            for (int frame = 2; frame < eyes.Bank[5]; frame++)
            {
                NativeEyeCopy copy = eyes.CopyFrame(frame);
                bool matches = true;
                for (int y = 0; y < copy.Height && matches; y++)
                {
                    for (int x = 0; x < copy.WidthWords; x++)
                    {
                        ushort expected = BinaryPrimitives.ReadUInt16LittleEndian(copy.Words.AsSpan((y * copy.WidthWords + x) * 2));
                        matches &= textures.ReadVramWord(texture.X + copy.DestinationXWords + x, texture.Y + copy.DestinationY + y) == expected;
                    }
                }
                if (matches)
                {
                    return FieldEyeMaterial.FrameVariant(frame);
                }
            }
        }
        if (matchesOpen == matchesClosed)
        {
            throw new NotSupportedException($"Classic eye material {model.TextureResourceName} does not uniquely match an original complete base/open/closed texture (different WORDs: base {originalDifferences}, open {openDifferences}, closed {closedDifferences}).");
        }
        return matchesClosed ? "eyes-closed" : distinguishOpen ? "eyes-open" : null;
    }

    private FieldModel RegisterFieldModelTextures(AssetTextureScope scope, string fieldName, int index, FieldModel model, long? revision = null, IReadOnlyList<TextureSourcePageAddress>? pages = null, IReadOnlyList<string?>? requestedVariants = null)
    {
        model = model with { TextureSourceVariant = NativeFieldModelTextureSheets.Variant(model.TextureResourceName, Array.IndexOf(fieldNames, fieldName)) };
        string registration = revision.HasValue ? "/registered" : "";
        string prefix = model.TextureResourceName is { } name ? $"model/{index}/{(model.MainCharacterTextures ? "main" : "second")}/{name}{registration}/texture" : $"model/{index}{registration}/texture";
        string layout = model.TextureResourceName is null ? "classic-model" : "classic-field-model";
        ResourceKey owner = new($"field/{fieldName}/chara.one");
        bool nativeVariants = FieldEyeMaterial.HasNativeVariants(model);
        Func<IReadOnlyDictionary<string, PixelImage>>? variantFactory = nativeVariants ? FieldEyeMaterial.VariantFactory(model.NativeEyes!, model.Textures[0], requestedVariants?[0]) : null;
        Func<PixelImage, string, PixelImage>? projector = nativeVariants ? FieldEyeMaterial.VariantProjector(model.NativeEyes!) : null;
        AssetHandle<TextureValue>[] handles = model.Textures.Select((image, ordinal) => scope.Register(new TextureKey(owner, $"{prefix}/{ordinal}"), image, layout, revision: revision, nativeAlias: revision.HasValue ? new(owner, $"{prefix.Replace("/registered", "", StringComparison.Ordinal)}/{ordinal}", 0, 0, 0, image.Width, image.Height, image.Width, image.Height) : null, nativePage: pages?[ordinal], nativeSheet: NativeFieldModelTextureSheets.Address(model, ordinal), requestedVariant: requestedVariants?[ordinal], sourceDescriptor: model.TextureSourceDescriptor, nativeVariants: ordinal == 0 ? variantFactory : null, projectNativeVariant: ordinal == 0 ? projector : null, originalForAuthoring: revision.HasValue ? RegisteredOriginalFactory(resources, new(owner, $"{prefix.Replace("/registered", "", StringComparison.Ordinal)}/{ordinal}")) : null)!).ToArray();
        return model with { Textures = new ResourceTextureList(handles) };
    }

    private static Func<TextureValue> RegisteredOriginalFactory(ResourceService resources, TextureKey key)
    {
        return () => resources.CaptureTextureSources([key]).SingleOrDefault()?.InstalledOriginal ?? throw new NotSupportedException($"Registered field material {key} has no retained original source binding. Reload its source field before authoring it.");
    }

    private NativeFieldRegistrationLoaderInputs ReadNativeFieldRegistrationInputs(int fieldId, byte[] information, byte[] program, byte[]? colors, int allocationPrefixBytes)
    {
        if (NativeRuntimeProfile is not { IsVerified: true } || information.Length != 676)
        {
            throw UnsupportedRuntime("Native field registration requires the authenticated original information record.");
        }
        if (nativeFieldPlacementWords.IsDefault)
        {
            byte[] words = ReadNativeMemory().Read(0xB80880, 192);
            nativeFieldPlacementWords = Enumerable.Range(0, 48).Select(index => BinaryPrimitives.ReadUInt32LittleEndian(words.AsSpan(index * 4, 4))).ToImmutableArray();
        }
        string name = fieldNames[fieldId];
        NativeFieldModelSource Source(string member, byte[] data) => new($"field/{name}/{member}", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)), data.ToImmutableArray());
        return new(allocationPrefixBytes, information[13], Source(name + ".jsm", program), colors is null ? null : Source(name + ".pcb", colors), nativeFieldPlacementWords.Take(16).ToImmutableArray(), nativeFieldPlacementWords.Skip(information[13] == 0 ? 16 : 32).Take(16).ToImmutableArray());
    }
}
