using System.Globalization;
using System.Reflection.PortableExecutable;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed partial record FieldResources
{
    internal FieldVisualCatalog? Visuals { get; init; }

    public bool SubpixelParallax => Visuals?.Layers.SubpixelParallax.Contains(Id) == true;

    public FieldRainVolume? RainVolume => Visuals?.Rain is { } volume && string.Equals(BackgroundId, volume.Background, StringComparison.OrdinalIgnoreCase) ? volume : null;

    public float LoopOffsetX => Visuals?.Layers is { } display && string.Equals(BackgroundId, display.ScrollingMap, StringComparison.OrdinalIgnoreCase) ? display.ScrollOffsetX : 0;

    public int MoveDepth(int overlay, int origin, int delta)
    {
        if (Visuals != null && BackgroundId != null)
        {
            FieldDepthOverride absolute = Visuals.Absolute;
            if (Id == absolute.Field && overlay >= absolute.FirstOverlay && overlay <= absolute.LastOverlay)
            {
                return absolute.Depth;
            }
            delta = Visuals.Manifest.MoveDepth(BackgroundId, overlay, delta);
        }
        return (ushort)(origin + delta);
    }

    public float SpriteColorDivisor(int reference, int fade)
    {
        return fade >= 0 && Visuals != null && Visuals.FullRange.Contains((Id, reference)) ? Visuals.FullDivisor : 127f;
    }

    public int SpriteDepth(int slot)
    {
        if (Visuals == null || BackgroundId == null)
        {
            return 0;
        }
        if (Visuals.Slot == slot && Visuals.Fields.Contains(Id))
        {
            return Visuals.Depth;
        }
        return Visuals.Manifest.SpriteDepth(BackgroundId, slot);
    }
}

public sealed partial class Ff9Resources
{
    private FieldVisualCatalog? fieldVisuals;
    private FieldVisualCatalog FieldVisuals => fieldVisuals ??= ReadFieldVisuals();

    public FieldMirrorQueue MirrorQueue => FieldVisuals.Mirror;

    public FieldMapManifest FieldMaps => FieldVisuals.Manifest;

    private FieldVisualCatalog ReadFieldVisuals()
    {
        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        byte[] Table(string file) => ReadBytes(embedded, $"embeddedasset/manifest/fieldmap/{file}.txt");
        FieldMapManifest manifest = FieldMapManifest.Parse(Table("maplocalizeareatitle"), Table("mapextraoffsetlist"), Table("mapspsextraoffsetlist"));
        using FileStream assembly = File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
        using PEReader pe = new(assembly);
        return new PartyTableReader(pe).ReadFieldVisualCatalog(manifest);
    }

    public FieldBackground ReadFieldBackground(string background)
    {
        UnityArchive source = FieldArchive(background);
        string prefix = $"assets/resources/fieldmaps/{background}/{background}";
        FieldBackground scene = FieldBackground.Parse(ReadBytes(source, $"{prefix}.bgs.bytes"));
        if (Language != "US" && FieldMaps.Titles.TryGetValue(background, out FieldTitleLayout? title) && title.Ranges.TryGetValue(Language, out FieldTitleRange range))
        {
            if (source.Assets.TryGetValue($"{prefix}_{Language}.bgs.bytes", out UnityObject? asset))
            {
                FieldBackground localized = FieldBackground.Parse(source.ReadTextAsset(asset));
                scene = title.Replace(scene, localized, range);
            }
        }
        bool exclude = Language == FieldVisuals.Language && string.Equals(background, FieldVisuals.Background, StringComparison.OrdinalIgnoreCase);
        scene = FieldMaps.ApplyDepth(background, scene, exclude ? (FieldVisuals.Overlay, FieldVisuals.Sprite) : null);
        FieldTileDepth tiles = FieldVisuals.Layers.TileDepth;
        if (Catalog.Backgrounds.TryGetValue(tiles.Field, out string? selected) && string.Equals(background, selected, StringComparison.OrdinalIgnoreCase))
        {
            scene = tiles.Apply(scene);
        }
        return FieldVisuals.Layers.Apply(background, scene);
    }
}

public sealed record FieldMirrorQueue(IReadOnlySet<int> Fields, int Queue);

internal sealed record FieldDepthOverride(int Field, int FirstOverlay, int LastOverlay, int Depth);

internal sealed record FieldVisualCatalog(FieldMapManifest Manifest, string Language, string Background, int Overlay, int Sprite, IReadOnlySet<int> Fields, int Slot, int Depth, IReadOnlySet<(int Field, int Reference)> FullRange, float FullDivisor, FieldDepthOverride Absolute, FieldMirrorQueue Mirror, FieldActorDisplay Actors, FieldOverlayDisplay Layers, FieldSpriteDisplay Sprites, FieldRainVolume Rain);

internal sealed partial class PartyTableReader
{
    internal FieldVisualCatalog ReadFieldVisualCatalog(FieldMapManifest manifest)
    {
        // Match the language, scene, layer and tile tests leading to a skipped depth adjustment.
        Open("FieldMapExtraOffset", "SetOffset");
        index = 0xbc;
        Method(Call, "get_language", "Localization");
        string language = Text() == "Japanese" ? "JP" : throw Invalid();
        Method(Call, "op_Equality");
        int apply = BranchTarget(Brfalse);
        Expect(Ldarg_1);
        string background = Text() ?? throw Invalid();
        Method(Call, "op_Equality");
        if (BranchTarget(Brfalse) != apply)
        {
            throw Invalid();
        }
        Expect(Ldloc_2);
        ExpectField(Ldfld, "ExtraOffset", "overlayIndex");
        int overlay = Number();
        if (BranchTarget(Bne_un) != apply)
        {
            throw Invalid();
        }
        Expect(Ldloc_2);
        ExpectField(Ldfld, "ExtraOffset", "spriteIndex");
        int sprite = Number();
        if (BranchTarget(Bne_un) != apply || BranchTarget(Br) <= apply || index != apply)
        {
            throw Invalid();
        }

        // All field comparisons must lead to the same named SPS slot and the same zOffset store.
        Open("FieldSPS", "_GenerateSPSPrims");
        (HashSet<(int, int)> pairs, float divisor) = SpriteColorRanges();
        index = 0x597;
        (HashSet<int> fields, int skip) = VisualFields();
        Expect(Ldarg_0);
        Method(Call, "get_name");
        string slotName = Text() ?? throw Invalid();
        if (!slotName.StartsWith("SPS_", StringComparison.Ordinal) || !int.TryParse(slotName.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int slot))
        {
            throw Invalid();
        }
        Method(Callvirt, "Equals");
        if (BranchTarget(Brfalse) != skip)
        {
            throw Invalid();
        }
        Expect(Ldarg_0);
        int depth = Number();
        ExpectField(Stfld, "FieldSPS", "zOffset");
        if (index != skip)
        {
            throw Invalid();
        }
        return new FieldVisualCatalog(manifest, language, background, overlay, sprite, fields, slot, depth, pairs, divisor, ReadDepthOverride(), ReadMirrorQueue(), ReadActorDisplay(), ReadOverlayDisplay(), ReadSpriteDisplay(), ReadRainVolume());
    }

    private (HashSet<int> Fields, int Skip) VisualFields()
    {
        HashSet<int> fields = [];
        int matched = -1;
        int skip;
        while (true)
        {
            Method(Call, "get_Common", "FF9StateSystem");
            ExpectField(Ldfld, "CommonState", "FF9");
            ExpectField(Ldfld, "FF9StateGlobal", "fldMapNo");
            int field = Number();
            if ((uint)field > ushort.MaxValue || !fields.Add(field))
            {
                throw Invalid();
            }
            if (Next(Bne_un))
            {
                skip = BranchTarget(Bne_un);
                break;
            }
            int target = BranchTarget(Beq);
            if (matched >= 0 && matched != target)
            {
                throw Invalid();
            }
            matched = target;
        }
        if (index != matched)
        {
            throw Invalid();
        }
        return (fields, skip);
    }

    private FieldMirrorQueue ReadMirrorQueue()
    {
        Open("fldchar", "FF9FieldCharDispatch");
        index = 0x20f;
        (HashSet<int> fields, int skip) = VisualFields();
        Expect(Ldloc_s);
        ExpectLocal(6);
        Method(Callvirt, "get_material");
        int queue = Number();
        Method(Callvirt, "set_renderQueue");
        if (index != skip || queue is < 0 or > 5000)
        {
            throw Invalid();
        }
        return new FieldMirrorQueue(fields, queue);
    }

    private FieldDepthOverride ReadDepthOverride()
    {
        Open("FieldMap", "EBG_overlayMove");
        index = 0x41;
        Method(Call, "get_Common", "FF9StateSystem");
        ExpectField(Ldfld, "CommonState", "FF9");
        ExpectField(Ldfld, "FF9StateGlobal", "fldMapNo");
        int field = Number();
        int relative = BranchTarget(Bne_un);
        Expect(Ldarg_1);
        int first = Number();
        if (BranchTarget(Blt) != relative)
        {
            throw Invalid();
        }
        Expect(Ldarg_1);
        int last = Number();
        if (BranchTarget(Bgt) != relative || first < 0 || last < first)
        {
            throw Invalid();
        }
        int depth = Number();
        Expect(Stloc_2);
        int join = BranchTarget(Br);
        if (index != relative || (uint)depth > ushort.MaxValue)
        {
            throw Invalid();
        }
        Expect(Ldloc_3);
        Field(Ldfld, "orgZ");
        Expect(Ldarg_s);
        ExpectLocal(4);
        Expect(Add, Conv_i2, Stloc_2);
        if (index != join)
        {
            throw Invalid();
        }
        return new FieldDepthOverride(field, first, last, depth);
    }

    private (HashSet<(int, int)>, float) SpriteColorRanges()
    {
        // A nonnegative fade takes one of two RGB normalization paths depending on the field and effect reference.
        index = 0x404;
        HashSet<(int, int)> pairs = [];
        int fullRange = -1;
        int next;
        do
        {
            Method(Call, "get_Common", "FF9StateSystem");
            ExpectField(Ldfld, "CommonState", "FF9");
            ExpectField(Ldfld, "FF9StateGlobal", "fldMapNo");
            int field = Number();
            next = BranchTarget(Bne_un);
            for (int i = 0; i < 2; i++)
            {
                Expect(Ldarg_0);
                ExpectField(Ldfld, "FieldSPS", "refNo");
                int reference = Number();
                if (!pairs.Add((field, reference)))
                {
                    throw Invalid();
                }
                if (Next(Bne_un))
                {
                    if (i != 1 || BranchTarget(Bne_un) != next || index != fullRange)
                    {
                        throw Invalid();
                    }
                    break;
                }
                int match = BranchTarget(Beq);
                if (fullRange >= 0 && fullRange != match)
                {
                    throw Invalid();
                }
                fullRange = match;
            }
        } while (index == next);
        if (index != fullRange || next <= index)
        {
            throw Invalid();
        }
        Expect(Ldloca_s);
        ExpectLocal(0);
        float divisor = 0;
        for (byte channel = 9; channel <= 11; channel++)
        {
            Expect(Ldloc_s);
            ExpectLocal(channel);
            Expect(Conv_r_un, Conv_r4);
            float value = FloatValue();
            if (!float.IsFinite(value) || value <= 0 || channel != 9 && value != divisor)
            {
                throw Invalid();
            }
            divisor = value;
            Expect(Div);
        }
        return (pairs, divisor);
    }
}
