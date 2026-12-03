using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;
using System.Buffers.Binary;

namespace Memoria.FF8.Assets;

public sealed partial class WorldAssets
{
    private readonly Dictionary<(int Track, int Camera), NativeWorldScriptedPathDefinition> scriptedPaths = [];
    private readonly Dictionary<byte, WorldStaticModel> scriptedStaticModels = [];

    /// <summary>Reads passive original mode1/2 resources; this does not accept or activate a world packet.</summary>
    public NativeWorldScriptedPathDefinition ReadScriptedPath(int trackIndex, int? selectedCameraList = null)
    {
        int cameraList = selectedCameraList ?? trackIndex;
        if (!scriptedPaths.TryGetValue((trackIndex, cameraList), out NativeWorldScriptedPathDefinition? definition))
        {
            definition = ReadScriptedPath(resources, wmset, sections, trackIndex, cameraList);
            scriptedPaths.Add((trackIndex, cameraList), definition);
        }
        return definition;
    }

    /// <summary>Reads the original rail and camera tables without allocating world terrain or a presentation owner.</summary>
    public static NativeWorldScriptedPathDefinition ReadDormantScriptedPath(ResourceService resources, WorldTransition packet)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(packet);
        if (!NativeWorldScriptedPathState.SupportsPacket(packet))
        {
            throw new InvalidDataException("Dormant scripted endpoint references an unsupported original world packet.");
        }
        int cameraList = unchecked((byte)packet.EntryIndex);
        byte[] settings = resources.Read(NativeResourceNames.WorldSettings(resources.ResourceLanguage));
        return ReadScriptedPath(resources, settings, WorldAssetReader.ReadSections(settings), cameraList % 14, cameraList);
    }

    private static NativeWorldScriptedPathDefinition ReadScriptedPath(ResourceService resources, byte[] settings, int[] sectionOffsets, int trackIndex, int cameraList)
    {
        byte[] rail = resources.Read(new ResourceKey("world/rail.obj"));
        return NativeWorldScriptedPathReader.Read(rail, settings.AsSpan(sectionOffsets[17], sectionOffsets[18] - sectionOffsets[17]), ReadNativeWorldMemory(resources), trackIndex, cameraList);
    }

    public WorldStaticModel ReadScriptedStaticModel(byte shape)
    {
        if (shape < 64)
        {
            throw new NotSupportedException("Scripted world static shapes use the original shape-minus64 table.");
        }
        if (!scriptedStaticModels.TryGetValue(shape, out WorldStaticModel? model))
        {
            int index = shape - 64;
            int modelRelative = SectionPointer(15, index, wmset.Length);
            int textureRelative = SectionPointer(41, index, sections[42]);
            int modelStart = sections[15] + modelRelative;
            int textureStart = sections[41] + textureRelative;
            var texture = WorldAssetReader.ReadTim(wmset, textureStart);
            if (texture.End > sections[42])
            {
                throw new InvalidDataException("Scripted static texture leaves its original WMSET section.");
            }
            // The model table supplies a relative base; geometry may be appended elsewhere in WMSET.
            ushort page = BinaryPrimitives.ReadUInt16LittleEndian(wmset.AsSpan(modelStart + 4));
            NativeWorldStaticTextureSheet? sheet = resources.GetSource<INativeWorldStaticTextureSource>()?.ReadWorldStaticTextureSheet(nativeSourceFieldName, texture.Image, page);
            model = WorldStaticModelReader.Read(shape, wmset.AsSpan(modelStart), texture.Image, sheet);
            model = model with { Textures = textureScope.RegisterList(worldSettingsKey, model.Textures, "classic-model", $"static/{shape}/palette", logicalWidth: sheet?.Width, logicalHeight: sheet?.Height, nativeAlias: sheet?.SourceAlias) };
            scriptedStaticModels.Add(shape, model);
        }
        return modelOverrides?.Apply($"world/static/{shape}", model) ?? model;
    }

    private int SectionPointer(int section, int index, int payloadEnd)
    {
        int count = WorldAssetReader.InnerPointers(wmset, sections[section]).Length;
        if (index >= count)
        {
            throw new InvalidDataException("Scripted static shape has no original resource table entry.");
        }
        int relative = BinaryPrimitives.ReadInt32LittleEndian(wmset.AsSpan(sections[section] + index * 4));
        if (relative <= 0 || relative > payloadEnd - sections[section] - 8)
        {
            throw new InvalidDataException("Scripted static resource pointer leaves its WMSET resource bounds.");
        }
        return relative;
    }
}
