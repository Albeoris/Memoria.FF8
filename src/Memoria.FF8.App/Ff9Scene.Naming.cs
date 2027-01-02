using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using InputFrame = Memoria.FF8.Runtime.InputFrame;
using MenuInput = Memoria.FF8.GameUi.MenuInput;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private MenuController? namingMenu;
    internal event Action<MenuSound>? MenuSoundRequested;
    private NameHud? namingHud;
    private PartyMember? namingMember;
    private string? namingGuestProfile;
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
            if (session.State.NameDraft != namingMenu.NameDraft)
            {
                MenuSoundRequested?.Invoke(character == '\b' ? MenuSound.Cancel : MenuSound.Confirm);
            }
            else if (!char.IsControl(character) && !char.IsHighSurrogate(character))
            {
                MenuSoundRequested?.Invoke(MenuSound.Error);
            }
            session.State.NameDraft = namingMenu.NameDraft;
        }
    }

    public bool UpdateNaming(Ff9Session session, InputFrame input, KeyboardInput keyboard, bool controllerConnected)
    {
        if (session.State.Naming is not int slot)
        {
            return false;
        }
        if (namingMenu == null)
        {
            namingMenu = new MenuController { Presentation = preferences.MenuPresentation };
            namingMenu.SoundRequested += sound => MenuSoundRequested?.Invoke(sound);
        }
        if (!namingMenu.IsOpen)
        {
            PartyMember member = session.Progress.Party.Members[slot];
            int character = session.State.NamingCharacter ?? member.MenuType;
            namingHud = resources.ReadNameHud(character);
            namingMember = member;
            namingGuestProfile = session.BattleGuests?.Name(slot);
            namingMenu.NamingControllerConnected = controllerConnected;
            OpenNamingMenu(namingMenu, session, resources);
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
            if (!input.Confirm)
            {
                MenuSoundRequested?.Invoke(before == namingMenu.NameDraft ? MenuSound.Error : MenuSound.Cancel);
            }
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

    internal static void OpenNamingMenu(MenuController menu, Ff9Session session, Ff9Resources resources)
    {
        int slot = session.State.Naming ?? throw new InvalidOperationException("No character is being named.");
        PartyMember member = session.Progress.Party.Members[slot];
        string standard = session.BattleGuests?.DefaultName(slot) ?? resources.Catalog.CharacterNames[session.State.NamingCharacter ?? member.MenuType];
        bool guest = session.State.NamingGuest;
        int limit = guest ? Ff9Session.GuestNameLimit : Ff9Session.NameLimit;
        menu.OpenNamePrompt(slot, session.State.NameDraft ?? session.CharacterName(member), session.AcceptName, new NamePromptOptions(limit, standard, AcceptsDraft: value => Ff9Session.ValidNameDraft(value, guest), JapanesePages: resources.Language == "JP"));
    }

    private void DrawNaming(Rectangle bounds)
    {
        HudViewport viewport = new(bounds);
        NameHud hud = namingHud!;
        MenuController menu = namingMenu!;
        PartyMember member = namingMember!;
        batch.Draw(UiPixel, bounds, Color.Black);
        if (hud.Background is { } image && namingGuestProfile == null)
        {
            batch.Draw(UiTexture(image.Texture), viewport.Area(image.Bounds), Color.White);
        }
        else
        {
            // Guest characters have a portrait instead of a full naming illustration.
            Rectangle page = viewport.Area(new(default, new(1543, 1080)));
            batch.Draw(UiPixel, page, Color.WhiteSmoke);
            int height = page.Height / 2;
            DrawPortrait(member, page.Left + page.Width / 8, page.Center.Y - height / 2, height);
        }
        DrawNameLabel(viewport, hud.Profile, namingGuestProfile ?? hud.Profile.Caption!);
        general.DrawPadded(batch, hud.Header.Sprite, viewport.Area(hud.Header.Bounds));
        general.DrawPadded(batch, hud.Line.Sprite, viewport.Area(hud.Line.Bounds));
        general.DrawPadded(batch, hud.Reset.Sprite, viewport.Area(hud.Reset.Bounds));
        DrawNameLabel(viewport, hud.Input, menu.NameDraft, menu.IsTypingName);
        if (string.IsNullOrWhiteSpace(menu.NameDraft) || menu.Message.Length > 0)
        {
            DrawNameLabel(viewport, hud.Warning, string.IsNullOrWhiteSpace(menu.NameDraft) ? hud.Warning.Caption! : menu.Message);
        }
        if (menu.IsTypingName)
        {
            DrawBattleHand(viewport.Area(hud.Input.Bounds));
            string limit = namingGuestProfile != null ? $"{System.Globalization.StringInfo.ParseCombiningCharacters(menu.NameDraft).Length} / {Ff9Session.GuestNameLimit}" : hud.Limit.Caption!;
            DrawNameLabel(viewport, hud.Limit, $"{limit}\n\nTab   ·   {resources.InterfaceText["Keyboard"]}");
            general.DrawPadded(batch, hud.Confirm.Sprite, viewport.Area(hud.Confirm.Bounds));
            DrawNameLabel(viewport, hud.ConfirmLabel, hud.ConfirmLabel.Caption!);
            return;
        }

        // The shared gamepad keyboard occupies the space normally used by instructions and confirmation.
        float left = hud.Profile.Bounds.Center.X - hud.Profile.Bounds.Size.X / 2;
        float top = hud.Limit.Bounds.Center.Y + hud.Limit.Bounds.Size.Y / 2;
        UiRect area = new(1543f / 2 + left, 540 - top, hud.Profile.Bounds.Size.X, 540 + top - 28);
        namingTheme ??= new NameWindowTheme(this) { FontFamily = preferences.GetUiFontFamily(preferences.MenuPresentation) };
        UiView view = menu.BuildNamePad(1543, 1080, area);
        view.Resize(bounds.Width, bounds.Height);
        view.Draw(MenuCanvas, namingTheme);
    }

    private void DrawNameLabel(HudViewport viewport, HudLabel label, string value, bool caret = false)
    {
        Rectangle area = viewport.Area(label.Bounds);
        Color color = new(label.Color.X, label.Color.Y, label.Color.Z, label.Color.W);
        string[] lines = value.Split('\n');
        float size = Math.Max(1, label.FontSize * viewport.Scale);
        float width = lines.Max(line => SystemTextLayout.MeasureAdvance(line, size, text.FontFamily));
        float height = SystemTextLayout.LineHeight(size, text.FontFamily);
        size *= Math.Min(1, Math.Min(area.Width / Math.Max(1, width), area.Height / (height * lines.Length)));
        height = SystemTextLayout.LineHeight(size, text.FontFamily);
        float y = area.Center.Y - lines.Length * height / 2;
        foreach (string line in lines)
        {
            float advance = SystemTextLayout.MeasureAdvance(line, size, text.FontFamily);
            float x = area.Left + (area.Width - advance) * (label.Alignment + 1) / 2;
            if (line.Length > 0)
            {
                text.DrawLineClipped(batch, line, size, new Vector2(x, y), color, area);
            }
            if (caret)
            {
                int thickness = Math.Max(1, (int)MathF.Round(viewport.Scale * 2));
                batch.Draw(UiPixel, new Rectangle(Math.Min((int)(x + advance) + thickness, area.Right - thickness), (int)(area.Center.Y - size / 2), thickness, (int)size), color);
            }
            y += height;
        }
    }
}
