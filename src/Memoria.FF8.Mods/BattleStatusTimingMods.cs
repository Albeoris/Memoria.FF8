using System.Text.Json;
using System.Text.Json.Serialization;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record BattleStatusTimingMods(BattleStatusTimingPolicy? Policy, IReadOnlySet<string> PackageIds)
{
    internal const string Contract = "native-status-timing-v1";
    public const string PayloadPath = "gameplay/status-timing.json";
    private const int MaximumSize = 32 * 1024;
    private const string InvalidDocument = "Memoria.InvalidBattleStatusTiming";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, BattleFatigueRule? Fatigue, BattleAutoRegenRule? AutoRegen, bool? PreserveCurseWhenIncapacitated,
        BattleAtbTimingRule? Atb, BattleStatusDurationRule? StatusDuration, BattleSummonTimingRule? Summon, BattleWaitTimingRule? Wait, BattleAutoStatusRule[]? AutoStatuses,
        BattleInitialAtbRule? InitialAtb, BattleAutoBerserkRule? AutoBerserk, bool? InclusiveLowHitPointThreshold);

    public static bool TryPrepare(ModCatalogSnapshot catalog, out BattleStatusTimingMods result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedBattleStatusTimingMods is { } prepared)
        {
            result = prepared;
            diagnostics = [];
            return true;
        }
        Dictionary<string, ModPackage> packages = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        BattleFatigueRule? fatigue = null;
        BattleAutoRegenRule? autoRegen = null;
        bool? preserveCurse = null;
        BattleAtbTimingRule? atb = null;
        BattleStatusDurationRule? duration = null;
        BattleSummonTimingRule? summon = null;
        BattleWaitTimingRule? wait = null;
        BattleInitialAtbRule? initialAtb = null;
        BattleAutoBerserkRule? autoBerserk = null;
        bool? inclusiveLowHp = null;
        Dictionary<uint, BattleAutoStatusRule> autoStatuses = [];
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        HashSet<(string PackageId, string Rule)> declarations = [];
        List<ModDiagnostic> errors = [];
        foreach (ModFile file in catalog.Files.Where(IsInput))
        {
            if (!packages.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("Battle status timing rules require a native mod descriptor.");
                }
                if (file.AbsolutePath is { } expected && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != expected)
                {
                    throw new InvalidDataException("Battle status timing rules must stay inside their mod directory.");
                }
                if (file.ContentStamp is { Length: > MaximumSize })
                {
                    throw new InvalidDataException("Battle status timing rules exceed their document size limit.");
                }
                byte[] source = file.ReadBytes();
                Document? document = source.Length <= MaximumSize ? JsonSerializer.Deserialize<Document>(source, Json) : null;
                if (document is not { SchemaVersion: 1 } || document is { Fatigue: null, AutoRegen: null, PreserveCurseWhenIncapacitated: null, Atb: null, StatusDuration: null, Summon: null, Wait: null, AutoStatuses: null or { Length: 0 }, InitialAtb: null, AutoBerserk: null, InclusiveLowHitPointThreshold: null })
                {
                    throw new InvalidDataException("Battle status timing requires bounded schema version 1 rule definitions.");
                }
                document.Fatigue?.Validate();
                document.AutoRegen?.Validate();
                document.Atb?.Validate();
                document.StatusDuration?.Validate();
                document.Summon?.Validate();
                document.InitialAtb?.Validate();
                document.AutoBerserk?.Validate();
                SelectRule(nameof(Document.Fatigue), document.Fatigue, ref fatigue);
                SelectRule(nameof(Document.AutoRegen), document.AutoRegen, ref autoRegen);
                SelectRule(nameof(Document.PreserveCurseWhenIncapacitated), document.PreserveCurseWhenIncapacitated, ref preserveCurse);
                SelectRule(nameof(Document.Atb), document.Atb, ref atb);
                SelectRule(nameof(Document.StatusDuration), document.StatusDuration, ref duration);
                SelectRule(nameof(Document.Summon), document.Summon, ref summon);
                SelectRule(nameof(Document.Wait), document.Wait, ref wait);
                SelectRule(nameof(Document.InitialAtb), document.InitialAtb, ref initialAtb);
                SelectRule(nameof(Document.AutoBerserk), document.AutoBerserk, ref autoBerserk);
                SelectRule(nameof(Document.InclusiveLowHitPointThreshold), document.InclusiveLowHitPointThreshold, ref inclusiveLowHp);
                if (document.AutoStatuses is { } entries)
                {
                    if (entries.Length > 24 || entries.Any(status => status is null))
                    {
                        throw new InvalidDataException("A permanent entry status list requires at most one rule per native passive flag.");
                    }
                    foreach (BattleAutoStatusRule autoStatus in entries)
                    {
                        autoStatus.Validate();
                        BattleAutoStatusRule? selected = autoStatuses.GetValueOrDefault(autoStatus.PassiveMask);
                        SelectRule($"{nameof(Document.AutoStatuses)}.{autoStatus.PassiveMask}", autoStatus, ref selected);
                        autoStatuses[autoStatus.PassiveMask] = selected!;
                    }
                }

                void SelectRule<T>(string rule, T supplied, ref T selected)
                {
                    if (supplied is null)
                    {
                        return;
                    }
                    if (!declarations.Add((package.Id, rule)))
                    {
                        throw new InvalidDataException($"'{package.Name}' declares battle status timing rule '{rule}' more than once.");
                    }
                    if (selected is null)
                    {
                        selected = supplied;
                        owners.Add(package.Id);
                    }
                }
            }
            catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                errors.Add(new(InvalidDocument, exception.Message, file.PackageId, file.RelativePath));
            }
        }

        ImmutableArray<BattleAutoStatusRule> permanent = autoStatuses.Values.ToImmutableArray();
        BattleStatusTimingPolicy? policy = fatigue is null && autoRegen is null && preserveCurse is not true && atb is null && duration is null && summon is null && wait is null && permanent.IsEmpty && initialAtb is null && autoBerserk is null && inclusiveLowHp is not true
            ? null : new(fatigue, autoRegen, preserveCurse is true, atb, duration, summon, wait, permanent, initialAtb, autoBerserk, inclusiveLowHp is true);
        result = errors.Count == 0 ? new(policy, owners) : new(null, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        diagnostics = errors.AsReadOnly();
        return errors.Count == 0;
    }

    private static bool IsInput(ModFile file)
    {
        return file.Format == ModFormat.Memoria && (file.CompatibilityContract == Contract || file.CompatibilityContract is null && file.RelativePath.Equals(PayloadPath, StringComparison.OrdinalIgnoreCase));
    }
}
