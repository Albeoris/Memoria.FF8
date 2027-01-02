using System.Globalization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private sealed record CatalogBattleBankOwner(int Character, bool Weapon, IGameNativeMemorySource Memory, IReadOnlyList<BattleNativeAction> Actions);

    public BattleModel LoadCatalogBattleModel(ModelCatalogEntry entry, string bank = "embedded")
    {
        byte[] dat = resources.Read(new ResourceKey(entry.ResourcePath));
        BattleModel native = ReadCatalogBattleActor(entry, dat);
        return bank switch
        {
            "embedded" => native,
            "entry" when TryPartyAddress(entry.ResourcePath, out int character, out bool linked) && native.NativeWeaponUsesBodySkeleton != true => BattleResourceReader.ReadPartyEntryModel(native, NativeBattleModelDatSource.ReadPartyEntryAnimations(dat, checked((byte)character), linked)),
            _ => ReadCatalogBank(native, CatalogBankOwner(entry, native), bank)
        };
    }

    /// <summary>Compiles the winning visual against the selected edition and the action banks used by that actor.</summary>
    public void ValidateVisualTarget(ModelCatalogEntry entry, IModelOverrideSource overrides, ModelVisualMapping mapping)
    {
        if (entry.Category == "Field")
        {
            _ = overrides.Apply(entry.Id, LoadCatalogFieldModel(entry));
            return;
        }
        byte[] bytes = resources.Read(new ResourceKey(entry.ResourcePath));
        switch (entry.Category)
        {
            case "World character":
                _ = overrides.Apply(entry.Id, WorldAssetReader.ReadWorldCharacter(bytes, entry.ModelIndex));
                return;
            case "World static":
                _ = overrides.Apply(entry.Id, ReadCatalogStaticWorld(entry, bytes));
                return;
            case "Battle stage":
                string filename = Path.GetFileName(entry.ResourcePath);
                _ = overrides.Apply(entry.Id, BattleResourceReader.ReadStage(int.Parse(filename.AsSpan(5, 3), CultureInfo.InvariantCulture), bytes));
                return;
        }
        BattleModel native = ReadCatalogBattleActor(entry, bytes);
        _ = overrides.Apply(entry.Id, native);
        HashSet<string> banks = overrides.BattleBanks(entry.Id).ToHashSet(StringComparer.Ordinal);
        bool needsCoverage = !mapping.Static && mapping.Joints.Count == 0 && TryPartyAddress(entry.ResourcePath, out _, out _) && native.NativeWeaponUsesBodySkeleton != true;
        if (banks.Count == 0 && !needsCoverage)
        {
            return;
        }
        var owner = CatalogBankOwner(entry, native);
        if (needsCoverage || banks.Contains("entry"))
        {
            ReadOnlySpan<byte> entrySlab = NativeBattleModelDatSource.ReadPartyEntryAnimations(bytes, checked((byte)owner.Character), owner.Weapon);
            if (banks.Remove("entry") || !entrySlab.IsEmpty && native.NativePoseSource is { } source && !entrySlab.SequenceEqual(source.Animations.AsSpan()))
            {
                try
                {
                    _ = overrides.ApplyBattleBank(entry.Id, "entry", BattleResourceReader.ReadPartyEntryModel(native, entrySlab));
                }
                catch (Exception exception) when (CatalogError(exception))
                {
                    throw new InvalidDataException($"Bank 'entry': {exception.Message}", exception);
                }
            }
        }
        if (needsCoverage)
        {
            foreach (ModelBoundExternalBank bank in ModelExternalBankCatalog.ForCharacter(owner.Character, owner.Actions).Where(bank => bank.UnsupportedReason is null && (!owner.Weapon || bank.SectionCount == 3)))
            {
                banks.Add(bank.Descriptor.Bank);
            }
            foreach (int section in ModelExternalBankCatalog.VictorySections(owner.Memory, owner.Character))
            {
                banks.Add($"victory-{section}");
            }
        }
        foreach (string bank in banks)
        {
            try
            {
                _ = overrides.ApplyBattleBank(entry.Id, bank, ReadCatalogBank(native, owner, bank));
            }
            catch (Exception exception) when (CatalogError(exception))
            {
                throw new InvalidDataException($"Bank '{bank}': {exception.Message}", exception);
            }
        }
    }

    private CatalogBattleBankOwner CatalogBankOwner(ModelCatalogEntry entry, BattleModel native)
    {
        if (!TryPartyAddress(entry.ResourcePath, out int character, out bool weapon) || weapon && native.NativeWeaponUsesBodySkeleton == true)
        {
            throw new InvalidDataException("This battle model has no independent external gameplay banks.");
        }
        IGameNativeMemorySource memory = ReadNativeMemory();
        byte[] kernel = resources.Read(new ResourceKey("main/kernel.bin"));
        var actions = BattleActionKernelReader.ReadCatalogue(kernel, resources.TextLanguage(new("main/kernel.bin")), NativeActionFormulaResources.Read(resources), CombatFormulaResources.ReadExtensions(resources)).NativeActions;
        return new(character, weapon, memory, actions);
    }

    private BattleModel ReadCatalogBank(BattleModel native, CatalogBattleBankOwner owner, string bank)
    {
        (byte[] bytes, ModelBoundExternalBank? binding) = ModelExternalBankCatalog.ReadSource(owner.Memory, owner.Character, owner.Actions, bank, owner.Weapon, path => resources.Read(new ResourceKey(path)));
        return BattleResourceReader.ReadLinkedAnimationBank(native, bytes, owner.Weapon, binding?.BodyAnimationCount, binding?.LinkedAnimationBoneCount);
    }
}
