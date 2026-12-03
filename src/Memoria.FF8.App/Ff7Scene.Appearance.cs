using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    public void SetAppearance(CharacterAppearanceMapping[] mappings, IFf7ActorAppearance? selected)
    {
        CombinedSessionSave prepared = CrossoverSaveAdapter.WithMappings(CaptureTransferState(), CharacterMappingAssociations.Normalize(mappings));
        prepared.Validate();
        OriginGameplayProfile? profile = PrepareOriginGameplayProfile(prepared, suspendedGuests.TryRead());
        envelope = prepared;
        ReplaceOriginGameplayProfile(profile);
        RefreshCharacterIdentity();
        appearance = selected;
        renderer = null;
        renderedGeneration = -1;
        ResetInterpolationPresentation();
        ResetWorldPresentation();
    }
}
