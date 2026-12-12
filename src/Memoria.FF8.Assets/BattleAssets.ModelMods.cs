using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class BattleAssets
{
    internal IReadOnlyList<BattleVisualTriangle>? ReadVisualStage(int id)
    {
        if (modelOverrides?.HasModelOverride($"battle/a0stg{id:000}.x") != true)
        {
            return null;
        }
        using BattleResourceLease<BattleStage> stage = AcquireStage(id);
        return stage.Value.NativeSource?.VisualStage;
    }

    private NativeBattleGraphicsResource BindNativeAnimationBankOverrides(NativeBattleGraphicsResource resource, BattleModel body, BattleModel? weapon, int character)
    {
        if (modelOverrides is null)
        {
            return resource;
        }
        List<NativeBattleAnimationBankOverride> replacements = [];
        Add(body, false);
        if (weapon is not null && weapon.NativeWeaponUsesBodySkeleton != true)
        {
            Add(weapon, true);
        }
        return resource with { AnimationBankOverrides = replacements.ToImmutableArray() };

        void Add(BattleModel owner, bool linked)
        {
            string modelId = "battle/" + owner.Name.ToLowerInvariant();
            foreach (string bank in modelOverrides.BattleBanks(modelId))
            {
                BattleModel original;
                ReadOnlySpan<byte> sourceTracks;
                uint? sourceDirectory = null;
                if (bank == "entry")
                {
                    sourceTracks = NativeBattleModelDatSource.ReadPartyEntryAnimations(Read(owner.Name), checked((byte)character), linked);
                    original = BattleResourceReader.ReadPartyEntryModel(owner with { EditableOverride = null }, sourceTracks);
                }
                else
                {
                    IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(resources);
                    (byte[] bytes, ModelBoundExternalBank? binding) = ModelExternalBankCatalog.ReadSource(memory, character, NativeActions, bank, linked, path => Read(Path.GetFileName(path)));
                    original = BattleResourceReader.ReadLinkedAnimationBank(owner with { EditableOverride = null }, bytes, linked, binding?.BodyAnimationCount, binding?.LinkedAnimationBoneCount);
                    int start = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(linked ? 12 : 4));
                    int end = linked ? bytes.Length : BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8));
                    sourceTracks = bytes.AsSpan(start, end - start);
                    sourceDirectory = binding?.Descriptor.Address;
                }
                BattleModel replacement = modelOverrides.ApplyBattleBank(modelId, bank, original);
                NativeBattlePoseSource changed = replacement.NativePoseSource ?? throw new NotSupportedException("An external override requires native animation tracks.");
                replacements.Add(new(bank, sourceDirectory, linked, Convert.ToHexString(SHA256.HashData(sourceTracks)), changed.Animations) { VisualPose = BattleVisualSurfaces.Actor(replacement) });
            }
        }
    }

    private NativeBattleModelDatSource ApplyNativeModelAnimationOverride(NativeBattleModelDatSource source)
    {
        if (modelOverrides is null || !modelOverrides.HasModelOverride("battle/" + source.Name.ToLowerInvariant()))
        {
            return source;
        }
        int count = BinaryPrimitives.ReadInt32LittleEndian(source.Bytes.AsSpan());
        using BattleResourceLease<BattleModel>? enemy = !source.Linked && source.ModelId >= 16 ? AcquireEnemy(source.ModelId - 16) : null;
        BattleModel model = enemy?.Value ?? (source.Linked ? LoadWeapon(source.Name, LoadPlayer(source.ModelId)) : LoadModel(source.Name));
        Dictionary<int, byte[]> sections = [];
        if (model.NativeGeometryBytes is { } geometry)
        {
            sections[count == 5 ? 0 : 1] = geometry.ToArray();
        }
        if (count != 5 && model.NativePoseSource is { } pose)
        {
            sections[2] = pose.Animations.ToArray();
        }
        if (sections.Count == 0)
        {
            return source;
        }
        using MemoryStream output = new();
        using BinaryWriter writer = new(output);
        writer.Write(count);
        for (int section = 0; section <= count; section++)
        {
            writer.Write(0);
        }
        for (int section = 0; section < count; section++)
        {
            int start = source.Section(section);
            int end = section + 1 < count ? source.Section(section + 1) : source.Bytes.Length;
            long position = output.Position;
            output.Position = 4 + section * 4;
            writer.Write(checked((int)position));
            output.Position = position;
            writer.Write(sections.TryGetValue(section, out byte[]? replacement) ? replacement : source.Bytes.AsSpan().Slice(start, end - start).ToArray());
        }
        long length = output.Length;
        output.Position = 4 + count * 4;
        writer.Write(checked((int)length));
        return source with { Bytes = output.ToArray().ToImmutableArray() };
    }

}
