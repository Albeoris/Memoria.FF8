using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Point2 = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private const string PartyMainContainer = "Main Menu Container";
    private PartyMenu? displayedMenu;
    private string? partyContainer;
    private float partyOpeningSeconds;
    private float commandExpansion;
    private float partyFade;
    internal bool FastForward { get; set; }

    private static string PartyContainer(PartyPage page) => page switch
    {
        PartyPage.EquipCommands or PartyPage.Gear or PartyPage.Equipment => "Equip Container",
        PartyPage.ItemCommands or PartyPage.Arrange or PartyPage.ArrangeSource or PartyPage.ArrangeTarget or PartyPage.Inventory or PartyPage.Target or PartyPage.KeyItems or PartyPage.KeyItemDetails => "Item Container",
        PartyPage.Ability or PartyPage.Support or PartyPage.Magic or PartyPage.MagicTarget => "Ability Container",
        PartyPage.Status => "Status Container",
        PartyPage.Card => "Card Container",
        PartyPage.Config => "Config Container",
        _ => PartyMainContainer
    };

    private void UpdatePartyTransition(PartyMenu? menu, TimeSpan elapsed)
    {
        UpdateCombatTutorial(menu, elapsed);
        if (menu == null)
        {
            displayedMenu = null;
            partyContainer = null;
            return;
        }
        string container = PartyContainer(menu.Page);
        bool main = container == PartyMainContainer;
        float seconds = (float)elapsed.TotalSeconds;
        if (menu != displayedMenu)
        {
            displayedMenu = menu;
            partyOpeningSeconds = main && seconds > 0 ? 0 : float.PositiveInfinity;
            commandExpansion = main ? 1 : 0;
            partyFade = 0;
        }
        else if (partyContainer != container)
        {
            // A still frame or a restored submenu has no preceding animation to play.
            if (seconds == 0)
            {
                commandExpansion = main ? 1 : 0;
            }
            partyFade = seconds == 0 ? 0 : 1;
            partyOpeningSeconds = float.PositiveInfinity;
        }
        partyContainer = container;
        partyOpeningSeconds += seconds;
        float step = seconds * (FastForward ? 2 : 1) / resources.PartyTransitions.ClipSeconds;
        partyFade = Math.Max(0, partyFade - step);
        commandExpansion = Math.Clamp(commandExpansion + (main ? step : -step), 0, 1);
    }

    private void DrawPartyTransition(HudViewport view, PartyMenu menu)
    {
        if (partyFade > 0)
        {
            batch.Draw(UiPixel, view.Bounds, Color.Black * partyFade);
        }
        if (commandExpansion is > 0 and < 1)
        {
            DrawPartyCommandColumn(view, menu);
        }
    }

    private void DrawPartyCommandColumn(HudViewport view, PartyMenu menu)
    {
        PartyWidget commands = resources.PartyHud("Submenu Container")["SubMenu Panel"];
        PartyWidget frame = commands["Frame Background"];
        PartyTransitions transition = resources.PartyTransitions;
        HudBox border = frame["Border"].Sprite.Bounds;
        float contraction = Math.Min(1 - commandExpansion, 1 - transition.MinimumClip / border.Size.Y);
        float shrink = Math.Min(border.Size.Y - transition.MinimumHeight, contraction * border.Size.Y);
        if (shrink > 0)
        {
            HudSprite shadow = frame["Shadow"].Sprite;
            HudSprite body = frame["Body"].Sprite;
            general.DrawSliced(batch, shadow.Sprite, Contract(shadow.Bounds), view.Scale);
            windows.DrawTiled(batch, body.Sprite, Contract(body.Bounds), view.Scale);
            windows.DrawSliced(batch, frame["Border"].Sprite.Sprite, Contract(border), view.Scale);
        }
        else
        {
            DrawPartyFrame(view, frame);
        }
        Point2 shift = new(0, transition.Shift * contraction);
        float top = border.Center.Y + border.Size.Y / 2;
        float bottom = top - border.Size.Y + shrink;
        IReadOnlyList<PartyWidget> buttons = commands["Content Panel"]["Table"].Children;
        for (int i = 0; i < buttons.Count; i++)
        {
            PartyWidget button = buttons[i];
            float center = button.Origin.Y + shift.Y;
            if (center < bottom || center > top)
            {
                continue;
            }
            if (i == menu.CommandIndex && shrink == 0)
            {
                DrawPartyHighlight(view, button, menu.Page == PartyPage.Main);
            }
            if (button.Find("Spliter") is { } divider && divider.Origin.Y + shift.Y > bottom && divider.Origin.Y + shift.Y < top)
            {
                DrawPartyBorder(view, divider, shift);
            }
            DrawPartyLabel(view, button["Label"], offset: shift);
        }

        Rectangle Contract(HudBox box)
        {
            return view.Area(new HudBox(box.Center + new Point2(0, shrink / 2), box.Size - new Point2(0, shrink)));
        }
    }
}
