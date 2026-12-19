using System.Globalization;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private MenuController? namingMenus;
    private long namingRequest = -1;
    private readonly Dictionary<int, int> namingPortraits = [];
    private NativeMenuArtwork? namingArtwork;
    private bool namingDraftEdited;
    private static int nextNamingPortrait;

    public bool EnterText(char character, Keys key)
    {
        if (focusPaused || debugMenu)
        {
            return false;
        }
        if (ActivePlayerMenu is { IsModSearchEditing: true } mods)
        {
            return !userPaused && error is null && !char.IsControl(character) && sharedInput.AllowsNameText(key) && mods.EnterModSearchCharacter(character);
        }
        if (ActivePlayerMenu is { IsEditingName: true } menu)
        {
            return menu.EnterNameCharacter(character);
        }
        if (namingMenus is null)
        {
            return false;
        }
        string before = namingMenus.NameDraft;
        bool accepted = namingMenus.EnterNameCharacter(character);
        namingDraftEdited |= before != namingMenus.NameDraft;
        return accepted;
    }

    private bool UpdateNamingMenu(bool controllerConnected)
    {
        if (Session!.Host.Process.Menu is not { Mode: 6, Completed: false } menu)
        {
            namingMenus?.Close();
            namingRequest = -1;
            return false;
        }
        if (dialogueCanvas is null || dialoguePreferences is null)
        {
            throw new InvalidOperationException("FFVII naming requires the shared host presentation context.");
        }
        if (namingMenus is null)
        {
            namingMenus = new MenuController();
            ConnectMenuLanguage(namingMenus);
        }
        namingMenus.Presentation = dialoguePreferences().MenuPresentation;
        if (namingRequest != menu.RequestId)
        {
            bool japanese = installation.Language == "ja";
            string displayName = Ff7CharacterDisplayName.Resolve(Session.Progress.Characters, menu.Parameter, japanese, installation);
            Ff7CharacterDisplayIdentity identity = characterIdentity.Resolve(menu.Parameter, displayName);
            UiImageSource portrait = identity.PortraitGame == SessionGame.Ff8 ? MappedNamingPortrait(identity.PortraitCharacter) : NativeMenuPortrait(identity.PortraitCharacter);
            namingDraftEdited = false;
            namingMenus.NamingControllerConnected = japanese && controllerConnected;
            namingMenus.OpenNamePrompt(menu.Parameter, identity.Name, name => CompleteIdentityNaming(menu.RequestId, menu.Parameter, name, identity.PresentationOwned), NamingOptions(identity, portrait, japanese));
            namingRequest = menu.RequestId;
        }
        if (semanticInput.MenuVertical != 0)
        {
            NavigateNaming(semanticInput.MenuVertical < 0 ? MenuInput.Up : MenuInput.Down);
        }
        if (semanticInput.MenuHorizontal != 0)
        {
            NavigateNaming(semanticInput.MenuHorizontal < 0 ? MenuInput.Left : MenuInput.Right);
        }
        if (sharedInput.UiTabRequested)
        {
            NavigateNaming(MenuInput.Tab);
        }
        if (semanticInput.Confirm)
        {
            NavigateNaming(MenuInput.Confirm);
        }
        if (semanticInput.Cancel)
        {
            NavigateNaming(MenuInput.Cancel);
        }
        return true;
    }

    internal static NamePromptOptions NamingOptions(Ff7CharacterDisplayIdentity identity, UiImageSource portrait, bool japanese)
    {
        if (identity.PresentationOwned)
        {
            return new(GameNames.MaximumLength, identity.DefaultName, portrait, GameNames.IsValidDraft, JapanesePages: japanese);
        }
        // Keeping the existing name leaves the native record untouched. Only a rename needs to fit the original encoding.
        const int nativeLimit = 9;
        int length = Math.Clamp(StringInfo.ParseCombiningCharacters(identity.Name).Length, nativeLimit, GameNames.MaximumLength);
        bool Accepts(string value) => value == identity.Name || StringInfo.ParseCombiningCharacters(value).Length <= nativeLimit && FieldText.TryEncodeName(value, japanese, stackalloc byte[12]);
        return new(length, identity.Name, portrait, Accepts, JapanesePages: japanese);
    }

    private void NavigateNaming(MenuInput input)
    {
        string before = namingMenus!.NameDraft;
        namingMenus.Navigate(input);
        namingDraftEdited |= before != namingMenus.NameDraft;
    }

    private void CompleteIdentityNaming(long request, int character, string name, bool presentationOwned)
    {
        if (!presentationOwned)
        {
            Session!.CompleteNamingMenu(request, name);
            return;
        }
        Ff7Menu menu = Session!.Host.Process.Menu ?? throw new InvalidOperationException("No FFVII naming menu is active.");
        if (menu.Mode != 6 || menu.Parameter != character || menu.RequestId != request || menu.Completed)
        {
            throw new InvalidOperationException("Only the current FFVII naming menu can accept a presentation name.");
        }
        CombinedSessionSave prepared = Ff7CharacterPresentationIdentity.AcceptPresentationName(envelope, character, name, namingDraftEdited);
        Session.Host.CompleteMenu(request);
        envelope = prepared;
        characterIdentity = ReadCharacterIdentity();
        commonDialoguePages.Clear();
    }

    private void DrawNamingMenu(Rectangle bounds)
    {
        if (namingMenus?.IsOpen != true)
        {
            return;
        }
        UiPreferences preferences = dialoguePreferences!();
        UiTheme theme = dialogueTheme?.Invoke() ?? standaloneMenuTheme.Resolve(preferences);
        UiView view = namingMenus.BuildView();
        view.Resize(bounds.Width, bounds.Height);
        view.Draw(dialogueCanvas!, theme);
    }

    private UiImageSource MappedNamingPortrait(int characterId)
    {
        if (!namingPortraits.TryGetValue(characterId, out int portraitId))
        {
            namingArtwork ??= NativeMenuArtwork.Load(identityFf8Directory ?? throw new InvalidOperationException("Mapped character portraits require the selected FFVIII installation."));
            var portrait = namingArtwork.GetCharacterPortrait(characterId);
            Color[] colors = portrait.Pixels.Select(pixel => Color.FromNonPremultiplied(pixel.R, pixel.G, pixel.B, pixel.A)).ToArray();
            portraitId = Interlocked.Increment(ref nextNamingPortrait);
            dialogueCanvas!.RegisterHostImage(portraitId, UploadTexture(portrait.Width, portrait.Height, colors));
            namingPortraits.Add(characterId, portraitId);
        }
        return new(UiImageKind.HostArtwork, portraitId);
    }

    private void DisposeNamingPresentation()
    {
        foreach (int portrait in namingPortraits.Values)
        {
            dialogueCanvas?.UnregisterHostImage(portrait);
        }
        namingPortraits.Clear();
        namingArtwork = null;
        namingDraftEdited = false;
        namingMenus?.Close();
        namingMenus = null;
        namingRequest = -1;
    }
}
