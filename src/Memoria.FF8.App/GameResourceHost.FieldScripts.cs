using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameResourceHost
{
    private bool TryPrepareFieldScripts(ModCatalogSnapshot catalog, string? contentLanguage, IReadOnlyList<EncodedResource> selected, out IReadOnlyList<EncodedResource> effective, out IReadOnlyList<string> packageIds, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        effective = selected;
        packageIds = [];
        if (!FieldScriptMods.TryPrepare(catalog, out IReadOnlyList<OwnedFieldScriptPatch> patches, out diagnostics))
        {
            return false;
        }
        if (patches.Count == 0)
        {
            return true;
        }
        List<ModDiagnostic> errors = [];
        if (source.Descriptor.Edition != GameDataEdition.Classic)
        {
            diagnostics = patches.Select(patch => new ModDiagnostic("Memoria.UnsupportedFieldScriptProfile", "This field-script document requires the Classic PC JSM profile.", patch.PackageId, patch.RelativePath)).ToArray();
            return false;
        }
        foreach (var group in patches.SelectMany(owner => owner.Patch.Variables.Where(variable => variable.Scope == FieldScriptVariableScope.Global).Select(variable => (Owner: owner, Variable: variable)))
            .GroupBy(item => (item.Owner.PackageId, item.Variable.Name)))
        {
            if (group.Select(item => item.Variable.Initial).Distinct().Count() > 1)
            {
                errors.AddRange(group.Select(item => new ModDiagnostic("Memoria.ConflictingFieldScriptVariable", $"Global variable '{item.Variable.Name}' has inconsistent defaults across this package.", item.Owner.PackageId, item.Owner.RelativePath)));
            }
        }
        if (errors.Count != 0)
        {
            diagnostics = errors.AsReadOnly();
            return false;
        }

        ResourceService baseline = new(source, resourceLanguage);
        baseline.Prepare(null, encodedResources: selected).Commit();
        using GameAssets baselineAssets = new(gameDirectory, resources: baseline);
        Dictionary<ResourceKey, EncodedResource> combined = selected.ToDictionary(resource => resource.Key);
        List<string> acceptedPackages = [];
        List<(string Name, OwnedFieldScriptPatch[] Owners)> fields = [];
        foreach (IGrouping<int, OwnedFieldScriptPatch> group in patches.GroupBy(patch => patch.Patch.FieldId).OrderBy(group => group.Key))
        {
            OwnedFieldScriptPatch[] owners = group.ToArray();
            try
            {
                FieldScriptInputs inputs = baselineAssets.ReadFieldScriptInputs(group.Key);
                FieldScriptActor[] actors = owners.SelectMany(owner => owner.Patch.Actors).Where(actor => !actor.ScriptOnly).ToArray();
                FieldScriptActorModels? models = actors.Length > 0 ? baselineAssets.PrepareFieldScriptActorModels(group.Key) : null;
                if (actors.Length > 0)
                {
                    FieldWalkmesh mesh = baselineAssets.ReadFieldWalkmesh(group.Key);
                    foreach (FieldScriptActor actor in actors)
                    {
                        FieldScriptActorPlacement place = actor.Placement ?? throw new InvalidDataException($"Actor '{actor.Name}' requires a walkmesh placement.");
                        if (!FieldPartyTraceGeometry.ContainsPoint(mesh, place.Triangle, place.X, place.Y, place.Z))
                        {
                            throw new InvalidDataException($"Actor '{actor.Name}' position does not belong to walkmesh triangle {place.Triangle} at the selected height.");
                        }
                    }
                }
                FieldScriptCompilation result = FieldScriptCompiler.Compile(inputs.Program, inputs.Messages, inputs.Id, inputs.Name, inputs.Language, owners, contentLanguage,
                    models is null ? null : model => models.Resolve(model.FieldId, model.ModelId, model.IdleAnimation, model.WalkAnimation, model.RunAnimation));
                string origin = owners[0].SourceProvenance;
                foreach (var actor in result.Actors.Where(actor => actor.VisualAsset is not null))
                {
                    OwnedFieldScriptPatch owner = owners.First(item => FieldScriptVariableState.TryGetPackage(item.PackageId, out string package) && package == actor.Package && item.Patch.Actors.Any(definition => definition.Name == actor.Name));
                    ModFile? Find(string path) => catalog.Files.SingleOrDefault(file => file.PackageId == owner.PackageId && file.Format == ModFormat.Memoria && file.RelativePath.Equals(path, StringComparison.OrdinalIgnoreCase));
                    string path = actor.VisualAsset!;
                    ModFile file = Find(path) ?? throw new InvalidDataException($"{owner.PackageId}: actor '{actor.Name}' cannot find {path}.");
                    byte[] geometry = file.ReadBytes();
                    byte[]? springs = Find(path[..path.LastIndexOf('.')] + ".springs.glb")?.ReadBytes();
                    using IDisposable lease = baselineAssets.PinFieldModel(actor.ModelFieldId ?? inputs.Id, actor.ModelId!.Value, out FieldModel donor);
                    _ = FieldActorVisualAsset.Bind(donor, geometry, springs);
                    Add(FieldActorVisualAsset.Key(inputs.Name, actor.ObjectId), "glb", geometry);
                    if (springs is not null)
                    {
                        Add(FieldActorVisualAsset.Key(inputs.Name, actor.ObjectId, true), "glb", springs);
                    }
                }
                if (!ReferenceEquals(inputs.Program, result.Program))
                {
                    Add(new ResourceKey($"field/{inputs.Name}/{inputs.Name}.jsm"), "jsm", result.Program);
                }
                if (!ReferenceEquals(inputs.Messages, result.Messages))
                {
                    Add(new ResourceKey($"field/{inputs.Name}/{inputs.Name}.msd"), "msd", result.Messages);
                }
                if (models?.Replacement is byte[] one)
                {
                    Add(models.Key, "one", one);
                }
                if (result.Bindings is not null || result.TextOverlays.Count > 0 || result.Actors.Count > 0)
                {
                    FieldScriptResources resources = FieldScriptResources.Create(result.Program, result.Messages, result.Bindings, result.TextOverlays, result.Actors);
                    Add(FieldScriptResources.Key(inputs.Name), "memoria-field-script-v1", resources.Encode());
                }
                fields.Add((inputs.Name, owners));
                acceptedPackages.AddRange(owners.Select(owner => owner.PackageId));

                void Add(ResourceKey key, string format, byte[] bytes)
                {
                    ResourceKey? exclusiveScope = combined.GetValueOrDefault(key)?.ExclusiveScope;
                    combined[key] = new EncodedResource(key, format, catalog.Generation, origin, bytes, exclusiveScope);
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException or FormatException or InvalidOperationException or UnauthorizedAccessException)
            {
                errors.AddRange(owners.Select(owner => new ModDiagnostic("Memoria.InvalidFieldScript", exception.Message, owner.PackageId, owner.RelativePath)));
            }
        }
        if (errors.Count == 0)
        {
            ResourceService candidate = new(source, resourceLanguage);
            candidate.Prepare(null, encodedResources: combined.Values).Commit();
            using GameAssets candidateAssets = new(gameDirectory, resources: candidate);
            foreach ((string name, OwnedFieldScriptPatch[] owners) in fields)
            {
                try
                {
                    FieldLogicResources resources = candidateAssets.ReadFieldLogicResources(name);
                    JsmProgram program = JsmProgram.Read(resources.Program, resources.ScriptActors.Count);
                    JsmResourceValidationResult result = JsmResourceValidation.Validate(program, resources.Messages.Count);
                    if (!result.IsValid)
                    {
                        string detail = string.Join(" ", result.Errors.Take(8).Select(issue => $"Script {issue.ScriptId}, operation {issue.Operation}: {issue.Message}"));
                        throw new InvalidDataException(detail);
                    }
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException or InvalidOperationException or UnauthorizedAccessException)
                {
                    errors.AddRange(owners.Select(owner => new ModDiagnostic("Memoria.InvalidFieldScriptResource", exception.Message, owner.PackageId, owner.RelativePath)));
                }
            }
        }
        diagnostics = errors.AsReadOnly();
        if (errors.Count > 0)
        {
            return false;
        }
        effective = combined.Values.ToArray();
        packageIds = acceptedPackages.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return true;
    }
}
