using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private string? identityFf8Directory;
    private Ff7CharacterPresentationIdentity characterIdentity = new([]);

    public void ConfigureCharacterIdentity(string? ff8Directory)
    {
        if (string.IsNullOrWhiteSpace(ff8Directory))
        {
            ff8Directory = null;
        }
        if (!string.Equals(identityFf8Directory, ff8Directory, StringComparison.Ordinal))
        {
            ReplaceGuestEffectResources();
        }
        identityFf8Directory = ff8Directory;
        PrepareGuestEffectResources();
        RefreshCharacterIdentity();
    }

    private void RefreshCharacterIdentity()
    {
        characterIdentity = ReadCharacterIdentity();
        DisposeNamingPresentation();
        commonDialoguePages.Clear();
        if (Session is not null)
        {
            AttachCharacterIdentity(Session);
        }
    }

    private void AttachCharacterIdentity(Ff7Session session)
    {
        characterIdentity = ReadCharacterIdentity();
        session.PresentationNameResolver = (character, nativeName) => characterIdentity.Resolve(character, nativeName).Name;
        ApplyMappedCombat(session);
    }

    private Ff7CharacterPresentationIdentity ReadCharacterIdentity()
    {
        Func<int, string>? defaultName = HasLocalizedText || installation.Language != "en" ? character => Ff7GameTextExport.CharacterName(installation, character) : null;
        return Ff7CharacterPresentationIdentity.FromSave(envelope, suspendedGuests.HasPayload ? suspendedGuests.Read() : null, defaultName, crossoverAppearance);
    }
}
