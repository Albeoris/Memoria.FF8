using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Mods;

public sealed partial class ModPreviewDocument
{
    private ModPreviewEntry DescribeFf7Replacement(JunctionReplacement replacement, IReadOnlyDictionary<string, ModFile> previewFiles)
    {
        IReadOnlyList<ModFile> variants = catalog.FindAll(ModFormat.SeventhHeaven, replacement.RelativePath);
        if (variants.Count == 1)
        {
            return DescribeFf7File(replacement.RelativePath);
        }

        // A source path can also be the game address of a different, unambiguous entry.
        // Reserve those addresses even if they occur later. Package paths cannot contain a colon.
        string target = variants[0].RelativePath;
        string source = replacement.SourcePath;
        bool collision = previewFiles.ContainsKey(source) || catalog.FindAll(ModFormat.SeventhHeaven, source).Count == 1;
        string id = collision ? $"variant:{previewFiles.Count}/{source}" : source;
        string name = collision ? $"{source} ({previewFiles.Count + 1})" : source;
        return DescribeFf7File(target) with { Id = id, Name = name, VariantTarget = target };
    }

    private static ModPreviewEntry DescribeFf7File(string path)
    {
        string name = Path.GetFileName(path);
        string folder = path[..^name.Length].TrimEnd('/');
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".ogg" or ".wav" when Ff7Installation.IsExternalSound(path) => new(path, "Audio", folder, name),
            ".ogg" or ".wav" or ".psf" or ".minipsf" => new(path, "Audio", "Music", name),
            ".mp4" or ".avi" or ".mkv" or ".webm" => new(path, "Video", "Movies", name),
            ".p" or ".hrc" or ".a" => new(path, "Models", folder, name),
            ".tex" or ".dds" or ".png" or ".bmp" => new(path, "Textures", folder, name),
            _ => new(path, "FFVII", folder, name)
        };
    }

    private ExternalMusicSelection? SelectFf7PreviewMusic(ModFile file)
    {
        if (Path.GetExtension(file.RelativePath).ToLowerInvariant() is not (".psf" or ".minipsf"))
        {
            return null;
        }
        ModFile Require(string path) => files.GetValueOrDefault(path) ?? throw new InvalidDataException($"Missing FFVII PSF preview resource '{path}'.");
        return new(file, 0, 100)
        {
            BiosFile = Require("music/hebios.bin"),
            DependencyResolver = (_, name) => Require(Ff7MusicResources.LibraryPath(name))
        };
    }

    private static Stream? OpenFf7Original(ModPreviewResourcesProfile profile, ModFile file)
    {
        if (string.IsNullOrWhiteSpace(profile.Ff7GameDirectory))
        {
            throw new InvalidOperationException("Select the FINAL FANTASY VII installation in the launcher to compare these resources.");
        }
        return Ff7Installation.Discover(profile.Ff7GameDirectory, profile.Ff7ResourceLanguage).OpenOriginal(file.RelativePath);
    }

    private static ModPreviewSide DescribePolygon(string name, PcPolygonModel model, CancellationToken token)
    {
        EditableVertex[] vertices = new EditableVertex[model.Vertices.Count];
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 position = model.Vertices[i];
            uint color = i < model.VertexColors.Count ? model.VertexColors[i] : uint.MaxValue;
            Vector4 rgba = new((color >> 16 & 255) / 255f, (color >> 8 & 255) / 255f, (color & 255) / 255f, 1);
            vertices[i] = new(new Vector3(position.X, -position.Y, -position.Z), Vector3.Zero, Vector2.Zero, Vector4.Zero, Vector4.Zero, rgba);
        }
        List<int> indices = new(model.Polygons.Count * 3);
        foreach (PcModelGroup group in model.Groups)
        {
            token.ThrowIfCancellationRequested();
            for (int i = group.PolygonStart; i < group.PolygonStart + group.PolygonCount; i++)
            {
                PcModelPolygon face = model.Polygons[i];
                indices.Add(group.VertexStart + face.A);
                indices.Add(group.VertexStart + face.B);
                indices.Add(group.VertexStart + face.C);
            }
        }
        if (indices.Count == 0)
        {
            return new("No triangles");
        }
        EditableMesh mesh = new(name, vertices, indices, -1, Matrix4x4.Identity);
        return new($"{vertices.Length} vertices · {indices.Count / 3} triangles") { Model = new EditableModel(name, "field", [], [mesh], [], [], default) };
    }

    private static ModPreviewComparison CompareFf7(ModFile file, ModPreviewResourcesProfile profile, CancellationToken token)
    {
        using Stream? original = OpenFf7Original(profile, file);
        string name = Path.GetFileName(file.RelativePath).ToLowerInvariant();
        if (original?.Length > MaximumSampleBytes || file.ResolveFileSegment()?.Length > MaximumSampleBytes)
        {
            return new(new(original is null ? "Absent" : $"{original.Length:N0} bytes"), new(file.ResolveFileSegment() is { } segment ? $"{segment.Length:N0} bytes" : file.RelativePath));
        }
        byte[]? before = original is null ? null : ReadSample(original, original.Length);
        byte[] after = file.ReadBytes();
        token.ThrowIfCancellationRequested();
        if (Path.GetExtension(name) is ".png" or ".dds" or ".bmp")
        {
            PixelImage decoded = ModImageDecoder.Decode(after, name).Image;
            if (!Ff7Installation.IsPortraitReplacement(file.RelativePath))
            {
                if (Ff7Installation.IsFieldTexture(file.RelativePath))
                {
                    PcTextureImage? page = before is null ? null : Ff7Installation.ReadOriginalFieldTexture(file.RelativePath, before);
                    return new(page is null ? new("Absent") : Portrait(new(page.Width, page.Height, page.Argb)), new($"{decoded.Width} × {decoded.Height}", decoded));
                }
                ModPreviewSide baseline = before is null ? new("Absent") : Describe(before, Ff7Installation.ReplacementPalette(file.RelativePath));
                return new(baseline, new($"{decoded.Width} × {decoded.Height}", decoded));
            }
            Ff7MenuPortrait replacement = SeventhHeavenMount.DecodePortrait(decoded);
            return new(before is null ? new("Absent") : Portrait(Ff7MenuPortrait.Decode(PcTexture.Read(before))), Portrait(replacement));
        }
        if (before is null)
        {
            return new(new("Absent"), Describe(after));
        }
        List<ModPreviewTextRow> changes = [];
        if (name.EndsWith(".chunk.1", StringComparison.Ordinal))
        {
            bool japanese = profile.Ff7ResourceLanguage == "ja";
            PcFieldScripts left = PcFieldScripts.Read(before, japanese);
            PcFieldScripts right = PcFieldScripts.Read(after, japanese);
            for (int i = 0; i < Math.Max(left.Texts.Count, right.Texts.Count); i++)
            {
                token.ThrowIfCancellationRequested();
                if (i >= left.Texts.Count || i >= right.Texts.Count || !left.Texts[i].Span.SequenceEqual(right.Texts[i].Span))
                {
                    changes.Add(new($"Dialogue {i}", Dialogue(left, i), Dialogue(right, i)));
                }
            }

            static string Dialogue(PcFieldScripts script, int index)
            {
                if (index >= script.Texts.Count)
                {
                    return "Absent";
                }
                return string.Concat(script.ReadText(index).Select(item => item.Kind switch
                {
                    FieldTextTokenKind.Glyph => item.Text,
                    FieldTextTokenKind.NewLine or FieldTextTokenKind.NewPage => "\n",
                    _ => $"[{item.Kind} {item.Argument}]"
                }));
            }
        }
        if (name == "scene.bin")
        {
            Dictionary<short, SceneEnemyReward> Rewards(byte[] bytes) => SceneArchive.Read(bytes).SelectMany(formation => formation.EnemyRewards).DistinctBy(enemy => enemy.EnemyId).ToDictionary(enemy => enemy.EnemyId);
            Dictionary<short, SceneEnemyReward> initial = Rewards(before);
            foreach ((short id, SceneEnemyReward enemy) in Rewards(after))
            {
                if (initial.TryGetValue(id, out SceneEnemyReward? old) && (old.Experience != enemy.Experience || old.Gil != enemy.Gil || old.AbilityPoints != enemy.AbilityPoints || !old.Items.SequenceEqual(enemy.Items)))
                {
                    changes.Add(new($"Enemy {id}", Reward(old), Reward(enemy)));
                }
            }

            static string Reward(SceneEnemyReward enemy)
            {
                string items = string.Join(", ", enemy.Items.Where(item => item.ItemId >= 0).Select(item => $"#{item.ItemId} ({item.Rate})"));
                return $"{enemy.Experience} EXP · {enemy.AbilityPoints} AP · {enemy.Gil} gil\nItems · {(items.Length == 0 ? "—" : items)}";
            }
        }
        if (name is "kernel.bin" or "kernel2.bin")
        {
            IReadOnlyList<ReadOnlyMemory<byte>> Sections(byte[] data) => name == "kernel.bin" ? KernelArchive.Read(data).Select(section => section.Data).ToArray() : KernelTextArchive.Read(data);
            IReadOnlyList<ReadOnlyMemory<byte>> left = Sections(before);
            IReadOnlyList<ReadOnlyMemory<byte>> right = Sections(after);
            for (int i = 0; i < Math.Max(left.Count, right.Count); i++)
            {
                if (i >= left.Count || i >= right.Count || !left[i].Span.SequenceEqual(right[i].Span))
                {
                    changes.Add(new($"Section {i + 1}", i < left.Count ? Summary(left[i].Span) : "Absent", i < right.Count ? Summary(right[i].Span) : "Absent"));
                }
            }
        }
        return new(Describe(before), Describe(after)) { TextRows = changes };

        static ModPreviewSide Portrait(Ff7MenuPortrait portrait)
        {
            Rgba32[] pixels = new Rgba32[portrait.Pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                uint color = portrait.Pixels.Span[i];
                pixels[i] = new((byte)(color >> 16), (byte)(color >> 8), (byte)color, (byte)(color >> 24));
            }
            return new($"{portrait.Width} × {portrait.Height}", new PixelImage(portrait.Width, portrait.Height, pixels));
        }

        ModPreviewSide Describe(byte[] data, int? selectedPalette = null)
        {
            if (name.EndsWith(".p", StringComparison.Ordinal))
            {
                return DescribePolygon(name, PcPolygonModel.Read(data), token);
            }
            if (name.EndsWith(".hrc", StringComparison.Ordinal))
            {
                HrcHierarchy model = HrcHierarchy.Read(data);
                return new($"{model.Name} · {model.Bones.Count} bones\n" + string.Join("\n", model.Bones.Select(bone => $"{bone.Name} · {bone.Length:G5} · {string.Join(", ", bone.ResourceDescriptors)}")));
            }
            if (name.EndsWith(".a", StringComparison.Ordinal))
            {
                PcFieldAnimation animation = PcFieldAnimation.Read(data, sourceName: name);
                return new($"{animation.BoneCount} bones · {animation.Frames.Count} frames\n{Summary(data)}");
            }
            if (selectedPalette is not null || name.EndsWith(".tex", StringComparison.Ordinal))
            {
                PcTexture texture = PcTexture.Read(data);
                int paletteIndex = selectedPalette ?? checked((int)texture.RenderInfo.PaletteIndex);
                if (texture.BytesPerPixel == 4)
                {
                    Rgba32[] pixels = new Rgba32[texture.Pixels.Length / 4];
                    ReadOnlySpan<byte> bgra = texture.Pixels.Span;
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        int offset = i * 4;
                        pixels[i] = new(bgra[offset + 2], bgra[offset + 1], bgra[offset], bgra[offset + 3]);
                    }
                    return new($"{texture.Width} × {texture.Height}", new PixelImage(texture.Width, texture.Height, pixels));
                }
                if (texture.BytesPerPixel == 1 && (uint)paletteIndex < texture.Palettes.Count)
                {
                    IReadOnlyList<uint> palette = texture.Palettes[paletteIndex];
                    Rgba32[] pixels = new Rgba32[texture.Pixels.Length];
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        byte index = texture.Pixels.Span[i];
                        if (index >= palette.Count)
                        {
                            throw new InvalidDataException("FFVII texture references a missing palette entry.");
                        }
                        uint color = palette[index];
                        pixels[i] = new((byte)(color >> 16), (byte)(color >> 8), (byte)color, (byte)(color >> 24));
                    }
                    return new($"{texture.Width} × {texture.Height}", new PixelImage(texture.Width, texture.Height, pixels));
                }
            }
            return new(Summary(data));
        }

        static string Summary(ReadOnlySpan<byte> data) => $"{data.Length:N0} bytes · {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))[..16]}";
    }
}
