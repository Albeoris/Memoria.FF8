using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private GameAssets? mappedAppearanceAssets;

    internal void PrepareMappedAppearance(string directory, GameResourceHost resources)
    {
        mappedAppearanceAssets?.Dispose();
        mappedAppearanceAssets = null;
        appearance = null;
        if (envelope.Ff8GuestsInFf7.Length > 0)
        {
            mappedAppearanceAssets = new GameAssets(directory, resources: resources.Resources, modelOverrides: resources);
            appearance = Ff7AppearanceSelection.Create(envelope.Ff8GuestsInFf7, installation, mappedAppearanceAssets);
            BindFieldCostumes();
        }
    }

    private void BindFieldCostumes()
    {
        if (appearance is Ff7AppearanceSelection.Selection selected)
        {
            selected.SetFieldCostumes(suspendedGuests.TryRead()?.Progression?.FieldContinuation?.Actors);
        }
    }

    public void SetAppearance(CharacterAppearanceMapping[] mappings, IFf7ActorAppearance? selected)
    {
        CombinedSessionSave prepared = CrossoverSaveAdapter.WithMappings(CaptureTransferState(), CharacterMappingAssociations.Normalize(mappings));
        prepared.Validate();
        OriginGameplayProfile? profile = PrepareOriginGameplayProfile(prepared, suspendedGuests.TryRead());
        if (!prepared.MappingsFor(SessionGame.Ff7, SessionGame.Ff9).SequenceEqual(envelope.MappingsFor(SessionGame.Ff7, SessionGame.Ff9)))
        {
            ReplaceCrossoverAppearance(prepared);
        }
        envelope = prepared;
        ReplaceOriginGameplayProfile(profile);
        RefreshCharacterIdentity();
        appearance = selected;
        BindFieldCostumes();
        renderer = null;
        renderedGeneration = -1;
        ResetInterpolationPresentation();
        ResetWorldPresentation();
    }
}
