using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using InputFrame = Memoria.FF8.Runtime.InputFrame;
using MenuInput = Memoria.FF8.GameUi.MenuInput;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private MenuController? namingMenu;
    private MonoGameUiCanvas? namingCanvas;
    private Texture2D? uiPixel;
    private Texture2D UiPixel
    {
        get
        {
            if (uiPixel == null)
            {
                uiPixel = new Texture2D(device, 1, 1);
                uiPixel.SetData(new[] { Color.White });
            }
            return uiPixel;
        }
    }
    private NameWindowTheme? namingTheme;

    private sealed class NameWindowTheme(Ff9Scene scene) : UiTheme
    {
        public override void Panel(IUiCanvas canvas, UiRect bounds, string? caption = null, float captionFontSize = 0)
        {
            scene.Panel(MonoGameUiCanvas.FillRectangleFor(canvas.OutputBounds(bounds)));
            Caption(canvas, bounds, caption, captionFontSize);
        }

        public override void Selection(IUiCanvas canvas, UiRect bounds, bool underline = false)
        {
            scene.Highlight(MonoGameUiCanvas.FillRectangleFor(canvas.OutputBounds(bounds)));
        }
    }

    public bool IsTypingName => namingMenu?.IsTypingName == true;

    public void EnterNameCharacter(Ff9Session session, char character)
    {
        if (session.State.Naming.HasValue && namingMenu?.EnterNameCharacter(character) == true)
        {
            session.State.NameDraft = namingMenu.NameDraft;
        }
    }

    public bool UpdateNaming(Ff9Session session, InputFrame input, KeyboardInput keyboard, bool controllerConnected)
    {
        if (session.State.Naming is not int slot)
        {
            return false;
        }
        namingMenu ??= new MenuController { Presentation = preferences.MenuPresentation };
        if (!namingMenu.IsOpen)
        {
            if (namingCanvas == null)
            {
                namingCanvas = new MonoGameUiCanvas(device, batch, UiPixel, text, resources.RootDirectory)
                {
                    HostMenuPointer = new UiImageSource(UiImageKind.HostArtwork, 1)
                };
                namingCanvas.RegisterHostImage(1, general.CopySprite("cursor_hand_choice"));
            }
            PartyMember member = session.Progress.Party.Members[slot];
            string current = session.Progress.CharacterName(resources, member);
            string standard = resources.Catalog.CharacterNames[session.State.NamingCharacter ?? member.MenuType];
            if (GuestPortrait(member) is { } guest)
            {
                namingCanvas.SetBorrowedHostImage(0, guest);
            }
            else
            {
                faces ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Face Atlas"));
                namingCanvas.RegisterHostImage(0, faces.CopySprite(resources.Catalog.Portraits[member.SerialId]));
            }
            UiImageSource portrait = new(UiImageKind.HostArtwork, 0);
            namingMenu.NamingControllerConnected = controllerConnected;
            namingMenu.OpenNamePrompt(slot, session.State.NameDraft ?? current, session.AcceptName, new NamePromptOptions(Ff9Session.NameLimit, standard, portrait, Ff9Session.ValidNameDraft, resources.Language == "JP"));
            return true;
        }

        string before = namingMenu.NameDraft;
        if (input.MenuVertical != 0)
        {
            namingMenu.Navigate(input.MenuVertical < 0 ? MenuInput.Up : MenuInput.Down);
        }
        if (input.MenuHorizontal != 0)
        {
            namingMenu.Navigate(input.MenuHorizontal < 0 ? MenuInput.Left : MenuInput.Right);
        }
        if (input.MenuPage != 0)
        {
            namingMenu.Navigate(input.MenuPage < 0 ? MenuInput.PageLeft : MenuInput.PageRight);
        }
        if (keyboard.UiTabRequested)
        {
            namingMenu.Navigate(MenuInput.Tab);
        }
        if (input.Confirm || input.Cancel)
        {
            namingMenu.Navigate(input.Confirm ? MenuInput.Confirm : MenuInput.Cancel);
        }
        if (!namingMenu.IsOpen)
        {
            keyboard.SuppressHeldUiInput();
        }
        else if (before != namingMenu.NameDraft)
        {
            session.State.NameDraft = namingMenu.NameDraft;
        }
        return true;
    }

    private void DrawNaming(Rectangle bounds)
    {
        var image = resources.NameBackground;
        batch.Draw(UiTexture(image.Texture), new HudViewport(bounds).Area(image.Bounds), Color.White);
        namingTheme ??= new NameWindowTheme(this) { FontFamily = preferences.GetUiFontFamily(preferences.MenuPresentation) };
        UiView view = namingMenu!.BuildView();
        view.Resize(bounds.Width, bounds.Height);
        view.Draw(namingCanvas!, namingTheme);
    }

    private void DisposeNaming()
    {
        namingCanvas?.Dispose();
    }
}
