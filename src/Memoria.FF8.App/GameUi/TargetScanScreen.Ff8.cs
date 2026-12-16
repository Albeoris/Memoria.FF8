using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

internal static class Ff8TargetScan
{
    internal static NativeBattleScanRect NativeTextArea { get; } = new(0, 0, 320, 224);

    public static NativeBattlePreparedScanActor? VisibleActor(NativeBattlePreparedScan? scan)
    {
        if (scan?.Actor is not { TargetData: not null } actor)
        {
            return null;
        }
        for (int index = 0; index <= 2; index++)
        {
            if (NativeScanWindowTextProjection.IsVisible(scan.Text.Windows, index, NativeTextArea))
            {
                return actor;
            }
        }
        return null;
    }

    internal sealed class Projection
    {
        private LabelSource? labelSource;
        private Labels? labels;
        private BattleScanDrops? previousDrops;
        private int? previousLevel;
        private TargetScanDrops? projectedDrops;

        internal TargetScanDrops? ReadDrops(BattleScanDrops? drops, int? visibleLevel)
        {
            if (drops is null)
            {
                return null;
            }
            if (ReferenceEquals(previousDrops, drops) && previousLevel == visibleLevel)
            {
                return projectedDrops;
            }

            TargetScanDropBand[] bands = new TargetScanDropBand[drops.Bands.Length];
            double probability = 0;
            for (int index = 0; index < bands.Length; index++)
            {
                BattleScanDropBand band = drops.Bands[index];
                bool current = visibleLevel >= band.MinimumLevel && (band.MaximumLevel is null || visibleLevel <= band.MaximumLevel);
                string range = band.MaximumLevel is int maximum ? $"{band.MinimumLevel}–{maximum}" : $"{band.MinimumLevel}+";
                TargetScanDrop[] entries = band.Entries.Select(item => new TargetScanDrop(item.KnownName ?? "????", item.Quantity, item.Probability, item.Slot)).ToArray();
                bands[index] = new(range, current, entries);
                if (current || visibleLevel is null && index == 0)
                {
                    probability = entries.Sum(item => item.Probability);
                }
            }
            previousDrops = drops;
            previousLevel = visibleLevel;
            projectedDrops = new(probability, bands);
            return projectedDrops;
        }

        public TargetScanData Read(NativeBattleScanTextResources? nativeResources, NativeBattleScanTargetData data, string name, string description, ResourceService uiResources, string uiLanguage, bool maskVitals = false)
        {
            string nativeLanguage = uiResources.Source.Language;
            LabelSource source = new(nativeResources, nativeLanguage, uiResources, uiResources.CatalogGeneration, uiLanguage, data.ElementDefenses.Length, !data.StatusResistances.IsEmpty);
            if (LocalizationTextTrace.Enabled)
            {
                return Create(data, name, description, ReadLocalizedLabels(source), maskVitals);
            }
            if (labels is null || labelSource != source)
            {
                labels = ReadLocalizedLabels(source);
                labelSource = source;
            }
            return Create(data, name, description, labels, maskVitals);
        }

        private static Labels ReadLocalizedLabels(LabelSource source)
        {
            return ReadLabels(source.NativeResources, source.NativeLanguage, source.ElementCount, source.HasStatuses,
                (key, original) => SystemTextCatalog.TranslateCatalogKey(source.UiResources.Localize, key, original, source.UiLanguage));
        }

        private readonly record struct LabelSource(NativeBattleScanTextResources? NativeResources, string NativeLanguage, ResourceService UiResources, long CatalogGeneration, string UiLanguage, int ElementCount, bool HasStatuses);
    }

    public static TargetScanData Create(NativeBattleScanTextResources? resources, NativeBattleScanTargetData data, string name, string description, string language, Func<string, string, string> localize, bool maskVitals = false)
    {
        Labels labels = ReadLabels(resources, language, data.ElementDefenses.Length, !data.StatusResistances.IsEmpty, localize);
        return Create(data, name, description, labels, maskVitals);
    }

    private static TargetScanData Create(NativeBattleScanTargetData data, string name, string description, Labels labels, bool maskVitals)
    {
        TargetScanResistance[] elements = labels.Elements.Length == 0 ? [] : new TargetScanResistance[labels.Elements.Length];
        for (int index = 0; index < elements.Length; index++)
        {
            elements[index] = labels.Elements[index] with { Percent = data.ElementDefenses[index] - 800 };
        }
        TargetScanResistance[] statuses = labels.Statuses.Length == 0 ? [] : new TargetScanResistance[labels.Statuses.Length];
        for (int index = 0; index < statuses.Length; index++)
        {
            var (entry, resistanceIndex) = labels.Statuses[index];
            statuses[index] = entry with { Percent = data.StatusResistances[resistanceIndex] - 100 };
        }
        return new(labels.Title, name, description, maskVitals ? null : data.Level, maskVitals ? null : data.Hp, maskVitals ? null : data.MaximumHp, data.Strength, data.Vitality, data.Speed, data.Magic, data.Spirit, data.Evasion, elements, statuses);
    }

    private static Labels ReadLabels(NativeBattleScanTextResources? resources, string language, int elementCount, bool hasStatuses, Func<string, string, string> localize)
    {
        var encoding = NativeTextEncoding.Create(language);
        string? Misc(int id)
        {
            if (resources?.ReadEncodedMiscText(id) is not { } bytes)
            {
                return null;
            }
            int start = bytes is [5, _, ..] ? 2 : 0;
            string label = DialogueTextFormatter.Format(encoding.GetString(bytes.AsSpan()[start..])).Trim();
            return label.Length == 0 ? null : label;
        }

        TargetScanResistance[] elements = elementCount == 0 ? [] : new TargetScanResistance[elementCount];
        for (int index = 0; index < elements.Length; index++)
        {
            elements[index] = TargetScanScreen.Element(index, 0, localize, Misc(0x65 + index));
        }
        (TargetScanResistance Label, int ResistanceIndex)[] statuses = hasStatuses ? new (TargetScanResistance, int)[TargetScanScreen.Statuses.Length + AdditionalStatuses.Length + 1] : [];
        if (hasStatuses)
        {
            int index = 0;
            foreach (NativeStatusId status in TargetScanScreen.Statuses)
            {
                int resistanceIndex = (int)status < 16 ? (int)status : (int)status - 8;
                statuses[index++] = (TargetScanScreen.Status(status, 0, localize), resistanceIndex);
            }
            foreach (NativeStatusId status in AdditionalStatuses)
            {
                statuses[index++] = (TargetScanScreen.Status(status, 0, localize), (int)status - 8);
            }
            statuses[index] = (TargetScanScreen.Eject(0, localize), 24);
        }
        return new(SystemTextCatalog.Translate(localize, "battle.scan.title", "Scan"), elements, statuses);
    }

    private sealed record Labels(string Title, TargetScanResistance[] Elements, (TargetScanResistance Label, int ResistanceIndex)[] Statuses);

    private static readonly NativeStatusId[] AdditionalStatuses = [NativeStatusId.Doom, NativeStatusId.Petrifying, NativeStatusId.Vit0];
}
