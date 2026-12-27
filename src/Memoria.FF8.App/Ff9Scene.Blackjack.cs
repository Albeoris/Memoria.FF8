using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    internal Ff9Blackjack Blackjack { get; }
    private UnitySpriteSheet? blackjackCards;

    private void DrawBlackjack(BlackjackTable game, Rectangle bounds)
    {
        BlackjackHud hud = resources.Blackjack;
        HudViewport view = new(bounds);
        UnitySpriteSheet cards = blackjackCards ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("EndGame Atlas"));
        worldButtons ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Screen Button Atlas"));
        float playerY = game.Split == null ? 120 : 140;
        float activeY = game.Active == game.Player ? playerY : 96;
        for (int i = 0; i < 3; i++)
        {
            Card(game.ShuffleCard, 240 - i * 2, 10 - i);
        }
        Hand(game.Dealer, 10, 0);
        Hand(game.Player, playerY, game.Split == null ? 1 : 3);
        if (game.Split != null)
        {
            Hand(game.Split, 96, 5);
        }
        if (game.Receiving is { } receiving)
        {
            float t = 1 - game.TicksLeft / (float)BlackjackTable.DealTicks;
            float u = 1 - t;
            float travel = (0.63f * u * u * u + 3 * 1.45f * u * u * t) / 4.69f + (3 * u + t) * t * t;
            float y = receiving == game.Dealer ? 10 : activeY;
            Card(null, float.Lerp(240, 30 + receiving.Cards.Count * 13, travel), float.Lerp(10, y, travel));
        }
        if (game.Phase == BlackjackPhase.Result)
        {
            cardLabels ??= CardSheet(CardAtlas.QuadMistText);
            string label = game.Outcome switch { 1 => "card_win", -1 => "card_lose", _ => "card_draw" };
            float opacity = Math.Min(1, Math.Min(game.TicksLeft, BlackjackTable.ResultTicks - game.TicksLeft) * 16f / 255);
            Sprite(cardLabels, label + "_shadow", 108, activeY + 12, opacity: opacity);
            Sprite(cardLabels, label, 108, activeY + 12, opacity: opacity);
        }

        Label(hud.Bankroll);
        Label(hud.Amount, game.Chips.ToString());
        Label(hud.Wager);
        for (int i = 0; i < hud.Bets.Length; i++)
        {
            BlackjackButton button = hud.Bets[i];
            bool selected = game.Phase == BlackjackPhase.Wager && Blackjack.BetIndex == i;
            Button(button, selected, i == 1 ? game.Wager.ToString() : button.Label.Caption!);
        }
        for (int i = 0; i < hud.Moves.Length; i++)
        {
            BlackjackButton button = hud.Moves[i];
            bool enabled = (BlackjackMove)i switch
            {
                BlackjackMove.Split => game.CanSplit,
                BlackjackMove.Double => game.CanDouble,
                _ => true
            };
            bool selected = game.Phase == BlackjackPhase.Player && Blackjack.Move == (BlackjackMove)i;
            Button(button, selected, enabled ? button.Title : button.Label.Caption!);
        }
        cards.Draw(batch, hud.Back.Sprite, view.Area(hud.Back.Bounds));
        worldButtons.Draw(batch, hud.Icon.Sprite, view.Area(hud.Icon.Bounds));

        void Label(HudLabel label, string? value = null)
        {
            DrawHudLabel(view, label, default, value ?? label.Caption!);
        }

        void Button(BlackjackButton button, bool selected, string title)
        {
            Rectangle area = view.Area(button.Background.Bounds);
            cards.Draw(batch, button.Background.Sprite, area);
            Label(button.Label, title);
            if (selected)
            {
                DrawBattleHand(view.Area(button.Label.Bounds));
            }
        }

        void Hand(BlackjackHand hand, float y, int score)
        {
            bool hidden = hand == game.Dealer && !game.Revealed;
            for (int i = 0; i < hand.Cards.Count; i++)
            {
                Card(hidden && i == 1 ? null : hand.Cards[i], 30 + 13 * i, y);
            }
            if (!hidden && !game.Opening && hand.Cards.Count > 0)
            {
                Label(hud.Scores[score], hand.Total.ToString());
                if (hand != game.Dealer && hand.Total != 21 && hand.Minimum != hand.Total)
                {
                    Label(hud.Scores[score + 1], hand.Minimum.ToString());
                }
            }
        }

        void Card(int? card, float x, float y)
        {
            Sprite(cards, card.HasValue ? "card_white" : "card", x, y);
            if (card is not int id)
            {
                return;
            }
            int suit = id % 4;
            int rank = id / 4;
            string symbol = suit switch { 0 => "diamond", 1 => "club", 2 => "heart", _ => "spade" };
            string digit = rank switch { 9 => "j", 10 => "q", 11 => "k", 12 => "a", _ => (rank + 2).ToString() };
            string ink = suit is 0 or 2 ? "red" : "black";
            string value = $"card_digit_{digit}_{ink}_";
            string pip = $"card_{symbol}_";
            Sprite(cards, value + "normal", x, y, 3.49f, 3.89f, true);
            Sprite(cards, value + "invert", x, y, 22.4f, 30.3f, true);
            Sprite(cards, pip + "normal", x, y, 3.5f, 10.5f, true);
            Sprite(cards, pip + "invert", x, y, 22.4f, 24.4f, true);
            if (rank == 12)
            {
                Sprite(cards, pip + "normal", x, y, 3.4f + 22 * 0.42f, 3.9f + 30 * 0.45f, true);
            }
            else if (rank >= 9)
            {
                string face = rank switch { 9 => "card_jack", 10 => "card_queen", _ => "card_king" };
                Sprite(cards, face, x, y, 0.7f + 7 * 0.42f, 0.7f + 10 * 0.45f);
            }
            else
            {
                foreach (BlackjackPip mark in hud.Pips[rank])
                {
                    Sprite(cards, pip + (mark.Inverted ? "invert" : "normal"), x, y, 3.4f + mark.Position.X * 0.42f, 3.9f + mark.Position.Y * 0.45f, true);
                }
            }
        }

        void Sprite(UnitySpriteSheet sheet, string name, float x, float y, float dx = 0, float dy = 0, bool centered = false, float opacity = 1)
        {
            // Table positions use a 320 x 224 plane. Child sprites use ten pixels per local unit.
            Vector2 size = sheet.Size(name) / 10;
            Vector2 origin = new Vector2(dx, dy) - (centered ? size / 2 : Vector2.Zero);
            Vector2 scale = new Vector2(1543 * 0.069f, 1080 * 0.1f) * (view.Scale / 10);
            Vector2 position = bounds.Center.ToVector2() + new Vector2(1543 * (x / 320 - 0.5f), 1080 * (y / 224 - 0.5f)) * view.Scale + origin * scale;
            static Point Round(Vector2 v) => new((int)MathF.Round(v.X), (int)MathF.Round(v.Y));
            sheet.Draw(batch, name, new Rectangle(Round(position), Round(size * scale)), opacity: opacity);
        }
    }
}
