using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

internal sealed partial class GameResourceHost
{
    private IReadOnlyList<ModDiagnostic> ValidateFieldReplacementResources(ModCatalogSnapshot catalog, IReadOnlyList<EncodedResource> encodedResources, IResourceSource installedFallback, out IReadOnlyList<EncodedResource> acceptedResources)
    {
        acceptedResources = encodedResources;
        IGrouping<string, EncodedResource>[] fields = encodedResources.Where(resource => JunctionEncodedResources.FieldGroup(resource.Key) is not null).GroupBy(resource => JunctionEncodedResources.FieldGroup(resource.Key)!, StringComparer.OrdinalIgnoreCase).ToArray();
        if (fields.Length == 0)
        {
            return [];
        }
        ResourceService candidate = new(source, resourceLanguage);
        Dictionary<ResourceKey, EncodedResource> current = encodedResources.ToDictionary(resource => resource.Key);
        candidate.Prepare(null, encodedResources: current.Values).Commit();
        using GameAssets assets = new(gameDirectory, resources: candidate);
        List<ModDiagnostic> diagnostics = [];
        HashSet<string> rejectedFields = new(StringComparer.OrdinalIgnoreCase);
        foreach (IGrouping<string, EncodedResource> field in fields)
        {
            ModFile[] owners = field.Select(resource => catalog.Files.First(file => $"{file.PackageId}:{file.RelativePath}" == resource.Content.Provenance)).ToArray();
            try
            {
                if (owners.Length == 1 && field.First().Key.Path.EndsWith("/chara.one", StringComparison.Ordinal) && assets.IsUnlistedFieldModelLibrary(field.Key))
                {
                    rejectedFields.Add(field.Key);
                    diagnostics.Add(new("Junction.ArchiveOnlyFieldModel", $"{field.Key} is a model-only native archive with no runtime field-map identity.", owners[0].PackageId, owners[0].RelativePath));
                    continue;
                }
                FieldLogicResources inputs = assets.ReadFieldLogicResources(field.Key);
                if (!inputs.HasColorCorrections)
                {
                    ModFile[] scopeOwners = field.Where(resource => resource.ExclusiveScope == new ResourceKey($"field/{field.Key}")).Select(resource => catalog.Files.First(file => $"{file.PackageId}:{file.RelativePath}" == resource.Content.Provenance)).ToArray();
                    foreach (ModFile owner in (scopeOwners.Length > 0 ? scopeOwners : owners).GroupBy(file => file.PackageId).Select(group => group.FirstOrDefault(file => Path.GetExtension(file.RelativePath).Equals(".fs", StringComparison.OrdinalIgnoreCase)) ?? group.First()))
                    {
                        diagnostics.Add(new("Junction.MissingFieldColors", $"{field.Key}: PCB color corrections are absent; models retain their own palettes.", owner.PackageId, owner.RelativePath));
                    }
                }
                JsmResourceValidationResult validation = JsmResourceValidation.Validate(JsmProgram.Read(inputs.Program, inputs.ScriptActors.Count), inputs.Messages.Count);
                if (!validation.IsValid)
                {
                    rejectedFields.Add(field.Key);
                }
                foreach (JsmResourceValidationIssue issue in validation.Errors)
                {
                    foreach (ModFile owner in owners.DistinctBy(file => file.PackageId))
                    {
                        diagnostics.Add(new("Junction.InvalidFieldResource", $"{field.Key}, script {issue.ScriptId}, operation {issue.Operation} ({issue.Code}): {issue.Message} Selected Field replacement group was skipped; installed field resources remain active.", owner.PackageId, owner.RelativePath));
                    }
                }
                if (validation.DynamicMessageReferences > 0)
                {
                    foreach (ModFile owner in owners.DistinctBy(file => file.PackageId))
                    {
                        diagnostics.Add(new("Junction.DynamicFieldTextReference", $"{field.Key}: {validation.DynamicMessageReferences} message references depend on runtime values and remain subject to runtime bounds checks.", owner.PackageId, owner.RelativePath));
                    }
                }
                if (field.Any(resource => Path.GetExtension(resource.Key.Path) is ".map" or ".mim" or ".id" or ".ca" or ".one" or ".msk"))
                {
                    ResourceKey models = new($"field/{field.Key}/chara.one");
                    List<ModDiagnostic> fallback = [];
                    HashSet<int> replacedSlots = [];
                    GameAssets? repairedAssets = null;
                    try
                    {
                        while (true)
                        {
                            try
                            {
                                (repairedAssets ?? assets).LoadField(inputs.Id);
                                diagnostics.AddRange(fallback);
                                break;
                            }
                            catch (NativeFieldModelRigMismatchException exception) when (exception.ModelIndex is int slot && replacedSlots.Add(slot) && current.TryGetValue(models, out EncodedResource? selected) && installedFallback.Find(models) is { } original)
                            {
                                current[models] = GameAssets.UseOriginalForFieldModelSlot(selected, original, slot);
                                repairedAssets?.Dispose();
                                ResourceService repaired = new(source, resourceLanguage);
                                repaired.Prepare(null, encodedResources: current.Values).Commit();
                                repairedAssets = new GameAssets(gameDirectory, resources: repaired);
                                ModFile owner = owners.First(file => $"{file.PackageId}:{file.RelativePath}" == selected.Content.Provenance);
                                fallback.Add(new("Junction.FieldModelFallback", $"{models} slot {slot}: {exception.Message} The complete installed {source.Descriptor.Edition} model slot is used.", owner.PackageId, owner.RelativePath));
                            }
                        }
                    }
                    finally
                    {
                        repairedAssets?.Dispose();
                    }
                }
                if (field.Any(resource => Path.GetExtension(resource.Key.Path) == ".sfx"))
                {
                    assets.LoadFieldSoundEffects(inputs.Id);
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or ArgumentException or NotSupportedException or OverflowException or UnauthorizedAccessException)
            {
                rejectedFields.Add(field.Key);
                foreach (ModFile owner in owners.DistinctBy(file => file.PackageId))
                {
                    diagnostics.Add(new("Junction.InvalidFieldResource", $"{field.Key}: {exception.Message} Selected Field replacement group was skipped; installed field resources remain active.", owner.PackageId, owner.RelativePath));
                }
            }
        }
        acceptedResources = current.Values.Where(resource => JunctionEncodedResources.FieldGroup(resource.Key) is not string field || !rejectedFields.Contains(field)).ToArray();
        return diagnostics;
    }
}
