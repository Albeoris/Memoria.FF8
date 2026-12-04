namespace Memoria.FF8.Mods;

public enum TextureImportApplyResult
{
    Deferred,
    Applied,
    Failed
}

public sealed partial class ModRuntime
{
    private sealed record ExplicitTextureImport(TextureModInstallTransaction Transaction, ModPackage Package, ModCatalogSnapshot Candidate, long Epoch)
    {
        public ModPreparationResult? Preparation { get; set; }
    }

    private ExplicitTextureImport? explicitTextureImport;

    public void CancelTextureImport(TextureModInstallTransaction transaction)
    {
        if (Environment.CurrentManagedThreadId != ownerThread)
        {
            throw new InvalidOperationException("Texture imports must cancel on the runtime's owning thread.");
        }
        lock (gate)
        {
            if (explicitTextureImport is { } active && ReferenceEquals(active.Transaction, transaction))
            {
                active.Preparation?.Discard?.Invoke();
                explicitTextureImport = null;
            }
        }
    }

    public bool ApplyTextureImport(TextureModInstallTransaction transaction, ModPackage candidatePackage)
    {
        TextureImportApplyResult result = TryApplyTextureImport(transaction, candidatePackage);
        if (result == TextureImportApplyResult.Deferred)
        {
            CancelTextureImport(transaction);
        }
        return result == TextureImportApplyResult.Applied;
    }

    /// <summary>Prepares an immutable texture overlay before touching live files, then publishes on the owner thread.</summary>
    public TextureImportApplyResult TryApplyTextureImport(TextureModInstallTransaction transaction, ModPackage candidatePackage, Action? validateBeforeApply = null)
    {
        if (Environment.CurrentManagedThreadId != ownerThread)
        {
            throw new InvalidOperationException("Texture imports must publish on the runtime's owning thread.");
        }
        Action? afterCommit = null;
        Action<ModCatalogSnapshot>[] listeners = [];
        ModCatalogSnapshot? published = null;
        lock (gate)
        {
            ThrowIfDisposed();
            if (candidatePackage.Format != ModFormat.Memoria || !Path.GetFullPath(candidatePackage.RootDirectory).Equals(transaction.Destination, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The texture transaction does not match its destination package.");
            }
            if (explicitTextureImport is { } stale && (!ReferenceEquals(stale.Transaction, transaction) || stale.Epoch != localizationChangeEpoch))
            {
                stale.Preparation?.Discard?.Invoke();
                explicitTextureImport = null;
                diagnostics = Array.AsReadOnly(new[] { new ModDiagnostic("texture-import-stale", "Mod inputs changed during preparation. Review the import again.", candidatePackage.Id) });
                return TextureImportApplyResult.Failed;
            }
            ModPackage? existing = installedPackages.FirstOrDefault(package => package.Id.Equals(candidatePackage.Id, StringComparison.OrdinalIgnoreCase));
            if (existing is not null && !Path.GetFullPath(existing.RootDirectory).Equals(transaction.Destination, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Another package root owns this native mod identity.");
            }
            candidatePackage = existing ?? candidatePackage;
            if (!candidatePackage.RequestedEnabled)
            {
                validateBeforeApply?.Invoke();
                transaction.Apply();
                transaction.Commit();
                RequestRefreshCore(DateTime.MinValue);
                return TextureImportApplyResult.Applied;
            }
            if (existing?.Status == ModEffectiveStatus.IncompatibleEdition)
            {
                diagnostics = Array.AsReadOnly(new[] { new ModDiagnostic("texture-import-incompatible", "This existing package is incompatible with the selected edition. Import into a separate texture-only native package instead.", candidatePackage.Id) });
                return TextureImportApplyResult.Failed;
            }
            if (explicitTextureImport is null)
            {
                bool displacedRefresh = pending is not null || deferredDiscovery is not null;
                pendingPreparation?.Discard?.Invoke();
                deferredPreparation?.Discard?.Invoke();
                deferredPreparation = null;
                pending = null;
                pendingPreparation = null;
                pendingLighting = null;
                pendingFieldScenes3D = null;
                deferredDiscovery = null;
                if (displacedRefresh)
                {
                    // Rebuild any displaced catalog preparation even if this import never commits.
                    RequestRefreshCore(DateTime.MinValue);
                }
                HashSet<string> replaced = transaction.FrozenFiles.Select(file => file.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                IEnumerable<string> preservedPaths = catalog.Files.Concat(fileEntries.Values.Select(entry => entry.File)).Where(file => file.PackageId.Equals(candidatePackage.Id, StringComparison.OrdinalIgnoreCase) && !replaced.Contains(file.RelativePath)).Select(file => file.RelativePath);
                string[] contributions = preservedPaths.Concat(transaction.FrozenFiles.Select(file => file.RelativePath)).ToArray();
                PresentationPackageKind presentation = TexturePackageCompatibility.Classify(contributions, candidatePackage.HasLocalization);
                if (!isCompatible(ModFormat.Memoria) && presentation == PresentationPackageKind.None && !candidatePackage.LocalizationOnly)
                {
                    diagnostics = Array.AsReadOnly(new[] { new ModDiagnostic("texture-import-incompatible", "This package contains gameplay or unsupported contributions for the selected edition. Choose a separate texture-only native package.", candidatePackage.Id) });
                    return TextureImportApplyResult.Failed;
                }
                candidatePackage = candidatePackage with { TextureContentOnly = presentation == PresentationPackageKind.Texture, MoviePresentationOnly = presentation == PresentationPackageKind.Movie, UiAppearanceOnly = presentation == PresentationPackageKind.UiAppearance, GuardianFormContentOnly = GuardianFormMods.IsGuardianFormContentOnly(contributions) };
                List<ModPackage> packages = catalog.Packages.Where(package => !package.Id.Equals(candidatePackage.Id, StringComparison.OrdinalIgnoreCase)).Append(candidatePackage with { Status = ModEffectiveStatus.Active }).ToList();
                List<ModFile> files = catalog.Files.Where(file => !file.PackageId.Equals(candidatePackage.Id, StringComparison.OrdinalIgnoreCase) || !replaced.Contains(file.RelativePath)).ToList();
                foreach (TextureModOutput output in transaction.FrozenFiles)
                {
                    if (output.RelativePath is not (NativeModDescriptor.FileName or "mod.ini"))
                    {
                        byte[] frozen = output.Content;
                        files.Add(new(candidatePackage.Id, ModFormat.Memoria, output.RelativePath, ++fileRevision, () => frozen));
                    }
                }
                ModCatalogSnapshot initialCandidate = new(catalog.Generation + 1, packages, OrderFiles(files, packages), catalog.Diagnostics)
                {
                    Hardcore = catalog.Hardcore,
                    StatusPreferences = catalog.StatusPreferences,
                    UiAppearancePresets = catalog.UiAppearancePresets,
                    PreparedStatusMods = catalog.PreparedStatusMods
                };
                explicitTextureImport = new(transaction, candidatePackage, initialCandidate, localizationChangeEpoch);
            }
            ExplicitTextureImport active = explicitTextureImport;
            ModCatalogSnapshot candidate = active.Candidate;
            ModPreparationResult result;
            try
            {
                if (!GuardianForceRules.TryPrepare(candidate, out GuardianForceRules rules, out IReadOnlyList<ModDiagnostic> ruleErrors))
                {
                    diagnostics = Array.AsReadOnly(ruleErrors.Append(new ModDiagnostic("texture-import-failed", "GF rule preparation failed; destination and live generation remain unchanged.", candidatePackage.Id)).ToArray());
                    active.Preparation?.Discard?.Invoke();
                    explicitTextureImport = null;
                    return TextureImportApplyResult.Failed;
                }
                candidate.PreparedGuardianForceRules = rules;
                if (!AngelWingMods.TryPrepare(candidate, out AngelWingMods angelWingMods, out IReadOnlyList<ModDiagnostic> angelWingErrors))
                {
                    diagnostics = Array.AsReadOnly(angelWingErrors.Append(new ModDiagnostic("texture-import-failed", "Angel Wing rule preparation failed; destination and live generation remain unchanged.", candidatePackage.Id)).ToArray());
                    active.Preparation?.Discard?.Invoke();
                    explicitTextureImport = null;
                    return TextureImportApplyResult.Failed;
                }
                candidate.PreparedAngelWingMods = angelWingMods;
                if (!CommandSelectionMods.TryPrepare(candidate, out CommandSelectionMods commandSelectionMods, out IReadOnlyList<ModDiagnostic> commandSelectionErrors))
                {
                    diagnostics = Array.AsReadOnly(commandSelectionErrors.Append(new ModDiagnostic("texture-import-failed", "Automatic command rule preparation failed; destination and live generation remain unchanged.", candidatePackage.Id)).ToArray());
                    active.Preparation?.Discard?.Invoke();
                    explicitTextureImport = null;
                    return TextureImportApplyResult.Failed;
                }
                candidate.PreparedCommandSelectionMods = commandSelectionMods;
                if (!PostActionHpCostMods.TryPrepare(candidate, out PostActionHpCostMods postActionHpCosts, out IReadOnlyList<ModDiagnostic> postActionHpCostErrors))
                {
                    diagnostics = Array.AsReadOnly(postActionHpCostErrors.Append(new ModDiagnostic("texture-import-failed", "Post-action HP cost preparation failed; destination and live generation remain unchanged.", candidatePackage.Id)).ToArray());
                    active.Preparation?.Discard?.Invoke();
                    explicitTextureImport = null;
                    return TextureImportApplyResult.Failed;
                }
                candidate.PreparedPostActionHpCostMods = postActionHpCosts;
                result = prepare(candidate);
                active.Preparation = result;
            }
            catch (Exception exception) when (IsPreparationError(exception))
            {
                diagnostics = Array.AsReadOnly(new[] { new ModDiagnostic("texture-import-failed", exception.Message, candidatePackage.Id) });
                active.Preparation?.Discard?.Invoke();
                explicitTextureImport = null;
                return TextureImportApplyResult.Failed;
            }
            if (result.Deferred)
            {
                updateOutcome = ModUpdateOutcome.Updating;
                return TextureImportApplyResult.Deferred;
            }
            if (!result.Success)
            {
                result.Discard?.Invoke();
                explicitTextureImport = null;
                diagnostics = Array.AsReadOnly((result.Diagnostics ?? []).Append(new ModDiagnostic("texture-import-failed", "Texture preparation failed; destination and live generation remain unchanged.", candidatePackage.Id)).ToArray());
                return TextureImportApplyResult.Failed;
            }
            try
            {
                validateBeforeApply?.Invoke();
                transaction.Apply();
                transaction.Commit(result.Commit);
            }
            catch (Exception exception) when (IsPreparationError(exception))
            {
                result.Discard?.Invoke();
                explicitTextureImport = null;
                transaction.Dispose();
                diagnostics = Array.AsReadOnly(new[] { new ModDiagnostic("texture-import-failed", exception.Message, candidatePackage.Id) });
                return TextureImportApplyResult.Failed;
            }
            explicitTextureImport = null;
            diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(result.Diagnostics ?? []).ToArray());
            catalog = new(candidate.Generation, candidate.Packages, candidate.Files, diagnostics)
            {
                Hardcore = candidate.Hardcore,
                StatusPreferences = candidate.StatusPreferences,
                UiAppearancePresets = candidate.UiAppearancePresets,
                PreparedStatusMods = candidate.PreparedStatusMods,
                PreparedGuardianForceRules = candidate.PreparedGuardianForceRules,
                PreparedAngelWingMods = candidate.PreparedAngelWingMods,
                PreparedCommandSelectionMods = candidate.PreparedCommandSelectionMods,
                PreparedPostActionHpCostMods = candidate.PreparedPostActionHpCostMods
            };
            installedPackages = catalog.Packages;
            memoriaSettingsViews.Clear();
            pendingPreparation?.Discard?.Invoke();
            pending = null;
            pendingPreparation = null;
            pendingLighting = null;
            deferredDiscovery = null;
            lastIdentity = null;
            forceRevalidate = true;
            RequestRefreshCore(DateTime.MinValue);
            updateOutcome = ModUpdateOutcome.Idle;
            afterCommit = result.AfterCommit;
            listeners = subscribers.ToArray();
            published = catalog;
        }
        try
        {
            afterCommit?.Invoke();
        }
        catch (Exception exception)
        {
            lock (gate)
            {
                diagnostics = Array.AsReadOnly(diagnostics.Append(new ModDiagnostic("subscriber-failed", exception.Message)).ToArray());
            }
        }
        foreach (Action<ModCatalogSnapshot> listener in listeners)
        {
            try
            {
                listener(published!);
            }
            catch (Exception exception)
            {
                lock (gate)
                {
                    diagnostics = Array.AsReadOnly(diagnostics.Append(new ModDiagnostic("subscriber-failed", exception.Message)).ToArray());
                }
            }
        }
        return TextureImportApplyResult.Applied;
    }
}
