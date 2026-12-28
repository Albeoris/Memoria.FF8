using System.Collections.ObjectModel;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private UnitySpriteSheet? cardArt;
    private UnitySpriteSheet? cardFrames;
    private UnitySpriteSheet? cardLabels;
    private readonly Dictionary<string, DialogPage> cardDialogs = new(StringComparer.Ordinal);

    private UnitySpriteSheet CardSheet(CardAtlas sheet)
    {
        UnityTexturePacker layout = resources.ReadCardAtlas(sheet);
        Dictionary<string, UnityUiSprite> sprites = new(StringComparer.Ordinal);
        foreach (var (name, sprite) in layout.Sprites)
        {
            var rect = layout.TexelRect(name);
            sprites.Add(Path.GetFileNameWithoutExtension(name), sprite with
            {
                X = (int)rect.X,
                Y = (int)rect.Y,
                Width = (int)rect.Z,
                Height = (int)rect.W
            });
        }
        return new UnitySpriteSheet(device, new UnityUiAtlas(layout.Texture, layout.PixelSize, sprites));
    }

    private void DisposeQuadMist()
    {
        cardArt?.Dispose();
        cardFrames?.Dispose();
        cardLabels?.Dispose();
        cardArt = cardFrames = cardLabels = null;
    }

    private void DrawQuadMist(QuadMistMatch match, GameProgress progress, KeyboardInput keyboard, Rectangle bounds, string confirm, string cancel)
    {
        cardArt ??= CardSheet(CardAtlas.QuadMistCards);
        cardFrames ??= CardSheet(CardAtlas.QuadMistInterface);
        cardLabels ??= CardSheet(CardAtlas.QuadMistText);
        var painter = new QuadMistPainter(this, match, progress, bounds, cardArt, cardFrames, cardLabels);
        painter.Draw(keyboard, confirm, cancel);
    }

    private sealed class QuadMistPainter(Ff9Scene scene, QuadMistMatch match, GameProgress progress, Rectangle bounds, UnitySpriteSheet art, UnitySpriteSheet frames, UnitySpriteSheet labels)
    {
        private static readonly string[] Arrows = ["top", "righttop", "right", "rightbuttom", "buttom", "leftbuttom", "left", "lefttop"];
        private readonly float scale = Math.Min(bounds.Width / 1543f, bounds.Height / 1080f);

        private Rectangle Box(float x, float y, float w, float h)
        {
            int X(float v) => (int)MathF.Round(bounds.Center.X + (v - 771.5f) * scale);
            int Y(float v) => (int)MathF.Round(bounds.Center.Y + (v - 540) * scale);
            return new Rectangle(X(x), Y(y), X(x + w) - X(x), Y(y + h) - Y(y));
        }

        private string Message(string key)
        {
            return scene.resources.InterfaceText["QuadMist" + key].Replace("\\n", "\n", StringComparison.Ordinal);
        }

        private void Dialog(string key, KeyboardInput keyboard, Rectangle area)
        {
            if (!scene.cardDialogs.TryGetValue(key, out DialogPage? page))
            {
                page = DialogPage.Parse(Message(key)).Single();
                scene.cardDialogs.Add(key, page);
            }
            IReadOnlyList<MessagePart> parts = progress.MessageParts(scene.resources, null, page.Source, ReadOnlyDictionary<int, int>.Empty, code => ButtonLabel(keyboard, code));
            int margin = Math.Max(1, (int)MathF.Round(28 * scale));
            float size = Math.Max(1, 40 * scale);
            int width = Math.Max(1, area.Width - margin * 2);
            int height = Math.Max(1, area.Height - margin * 2);
            Ff9MessageLayout layout = scene.MeasureMessage(parts, null, width, size, page, centerChoices: true);
            if (layout.Height > height)
            {
                size *= height / layout.Height;
                layout = scene.MeasureMessage(parts, null, width, size, page, centerChoices: true);
            }
            width = Math.Min(width, (int)MathF.Ceiling(layout.Width));
            height = Math.Min(height, (int)MathF.Ceiling(layout.Height));
            Rectangle content = new(area.Center.X - width / 2, area.Center.Y - height / 2, width, height);
            Rectangle frame = content;
            frame.Inflate(margin, margin);
            scene.DrawDialogFrame(frame, true);
            scene.PaintMessage(layout, content, size, match.Yes ? 0 : 1);
        }

        private void Text(string line, float x, float y, float w, float size, Color color)
        {
            Rectangle clip = Box(x, y, w, size * 1.6f);
            if (clip.Width >= 1 && clip.Height >= 1)
            {
                scene.text.DrawLineClipped(scene.batch, line, Math.Max(1, size * scale), new Vector2(clip.Left, clip.Top), color, clip);
            }
        }

        private void Label(string key, float center, float top, int height)
        {
            int width = labels.WidthForHeight(key, height);
            labels.Draw(scene.batch, key, Box(center - width * 0.5f, top, width, height));
        }

        private void Pointer(float x, float y)
        {
            frames.Draw(scene.batch, $"card_cursor_{progress.Ticks / 3 % 7}", Box(x - 86, y - 28, 96, 56));
        }

        private void Card(QuadMistPiece piece, bool red, float x, float y, float factor = 1)
        {
            Rectangle At(int left, int top, int width, int height) => Box(x + left * factor, y + top * factor, width * factor, height * factor);
            string side = red ? "opponent" : "player";
            frames.Draw(scene.batch, $"card_{side}_bg", At(0, 0, 204, 248));
            art.Draw(scene.batch, $"card_{piece.Id:00}", At(18, 20, 168, 208));
            frames.Draw(scene.batch, $"card_{side}_frame", At(0, 0, 204, 248));
            for (int i = 0; i < Arrows.Length; i++)
            {
                if ((piece.Arrows & 1 << i) == 0)
                {
                    continue;
                }
                int left = i is 0 or 4 ? 82 : i < 4 ? 155 : 10;
                int top = i is 2 or 6 ? 104 : i is >= 3 and <= 5 ? 200 : 9;
                frames.Draw(scene.batch, "card_arrow_" + Arrows[i], At(left, top, 39, 39));
            }
            string label = piece.Label;
            for (int i = 0; i < label.Length; i++)
            {
                frames.Draw(scene.batch, "card_point_" + char.ToLowerInvariant(label[i]), At(34 + 34 * i, 172, 34, 34));
            }
        }

        public void Draw(KeyboardInput keyboard, string confirm, string cancel)
        {
            labels.Draw(scene.batch, "card_bg", Box(0, 0, 1543, 1080));
            if (match.Choosing)
            {
                DrawStock(keyboard, confirm, cancel);
            }
            else
            {
                DrawBoard();
            }

            if (match.Tutorial != 0)
            {
                Dialog("Tutorial" + match.Tutorial, keyboard, bounds);
                return;
            }

            string? dialog = match.Phase switch
            {
                QuadMistPhase.Confirm => "ConfirmSelection",
                QuadMistPhase.Quit => "EndCardGame",
                QuadMistPhase.ConfirmDiscard => "DiscardConfirm",
                QuadMistPhase.Insufficient => "YouDontHave5Cards",
                QuadMistPhase.Rematch => scene.resources.CardRules.TournamentStages.Contains(match.Stage) ? "TournamentDraw" : "Rematch",
                _ => null
            };
            if (dialog != null)
            {
                Dialog(dialog, keyboard, Box(260, 135, 1023, 810));
            }
        }

        private void DrawStock(KeyboardInput keyboard, string confirm, string cancel)
        {
            QuadMistCollection stock = progress.CardCollection;
            Label(match.Discarding ? "card_discard" : "card_selection", 771, 22, 86);
            frames.Draw(scene.batch, "card_tray_box", Box(62, 132, 774, 898));
            frames.Draw(scene.batch, "card_tray_box", Box(846, 132, 631, 898));

            Span<int> counts = stackalloc int[100];
            counts.Clear();
            foreach (int id in progress.Cards)
            {
                counts[id]++;
            }
            foreach (int index in match.Selection)
            {
                counts[progress.Cards[index]]--;
            }
            for (int i = 0; i < counts.Length; i++)
            {
                int cell = QuadMistCollection.GridIndex(i);
                int x = 96 + 71 * (cell % QuadMistMatch.Columns);
                int y = 172 + 71 * (cell / QuadMistMatch.Columns);
                string key = counts[i] == 0 ? "card_slot" : $"card_type{scene.resources.CardRules.Category(i)}_{(counts[i] > 1 ? "select" : "normal")}";
                frames.Draw(scene.batch, key, Box(x, y, 67, 67));
                if (counts[i] > 1)
                {
                    Text(counts[i].ToString(), x + 17, y + 25, 52, 31, Color.White);
                }
            }
            int cursor = QuadMistCollection.GridIndex(match.Cursor);
            Pointer(105 + 71 * (cursor % QuadMistMatch.Columns), 207 + 71 * (cursor / QuadMistMatch.Columns));
            Text($"{Message("SelectStock")} {progress.Cards.Count}", 114, 912, 325, 39, Color.White);
            Text($"{Message("SelectType")} {progress.Cards.Distinct().Count()}", 447, 912, 340, 39, Color.White);
            int[] copies = match.Copies(stock);
            int idNumber = match.Cursor + 1;
            Text($"{idNumber:00}  {(copies.Length == 0 ? "–" : scene.resources.CardNames[match.Cursor])}", 897, 162, 550, 44, Accent);
            if (copies.Length > 0)
            {
                Card(stock.Pieces[copies[match.Offset]], false, 908, 254, 1.22f);
                if (copies.Length > 1)
                {
                    string previous = ButtonLabel(keyboard, "L1");
                    string next = ButtonLabel(keyboard, "R1");
                    Text($"{previous}  {match.Offset + 1}/{copies.Length}  {next}", 906, 573, 480, 31, Color.LightBlue);
                }
            }
            Text($"{Message("SelectWin")}  {stock.Wins}", 1192, 284, 257, 36, Color.White);
            Text($"{Message("SelectLose")}  {stock.Losses}", 1192, 369, 257, 36, Color.White);
            Text($"{Message("SelectDraw")}  {stock.Draws}", 1192, 454, 257, 36, Color.White);
            if (match.Discarding)
            {
                Dialog("DiscardNotice", keyboard, Box(872, 640, 577, 300));
            }
            else
            {
                Label("text_select", 1008, 632, 45);
                Text($"{match.Selection.Count}/5", 1160, 624, 200, 39, Accent);
                for (int i = 0; i < match.Selection.Count; i++)
                {
                    Card(stock.Pieces[match.Selection[i]], false, 894 + 109 * i, 711, 0.51f);
                }
            }
            Text($"{confirm}   /   {cancel}", 899, 929, 550, 32, Color.LightBlue);
        }

        private void DrawBoard()
        {
            frames.Draw(scene.batch, scene.resources.Language == "JP" ? "card_mg_jp" : "card_mg", Box(268, 0, 1008, 1080));
            bool after = match.Phase is QuadMistPhase.Prize or QuadMistPhase.Transfer or QuadMistPhase.Rematch or QuadMistPhase.Insufficient;
            if (after)
            {
                DrawPrizes();
                return;
            }

            bool duel = match.Phase == QuadMistPhase.Battle && match.Defender >= 0;
            int[] targets = match.Phase == QuadMistPhase.Target ? match.DuelTargets() : [];
            int redScore = 0;
            int blueScore = 0;
            for (int cell = 0; cell < match.Board.Length; cell++)
            {
                int x = 352 + 205 * (cell % 4);
                int y = 39 + 251 * (cell / 4);
                int slot = match.Board[cell];
                if (slot < QuadMistMatch.Empty)
                {
                    frames.Draw(scene.batch, slot == QuadMistMatch.BlockA ? "block_a" : "block_b", Box(x, y, 204, 248));
                }
                else if (slot >= 0)
                {
                    if (match.DisplayRed(cell))
                    {
                        redScore++;
                    }
                    else
                    {
                        blueScore++;
                    }
                    if (!duel || cell != match.Origin && cell != match.Defender)
                    {
                        DrawPiece(cell, new Vector2(x, y));
                        if (targets.Length != 0 && cell != match.Origin && !targets.Contains(cell))
                        {
                            scene.batch.Draw(scene.UiPixel, Box(x, y, 204, 248), Color.Black * 0.55f);
                        }
                    }
                }
            }
            if (duel)
            {
                DrawDuel();
            }
            int[] enemy = match.Hand(false);
            for (int i = 0; i < enemy.Length; i++)
            {
                frames.Draw(scene.batch, "card_back", Box(77, 125 + 68 * i, 204, 248));
            }
            int[] hand = match.Hand(true);
            int yHand = 26;
            for (int i = 0; i < hand.Length; i++)
            {
                bool picked = match.HandSlot == hand[i] && match.Phase is QuadMistPhase.Hand or QuadMistPhase.Place;
                int x = picked ? 1237 : 1260;
                int y = yHand;
                yHand += picked ? 228 : 202;
                Card(match.Pieces[hand[i]], false, x, y, picked ? 0.9f : 0.8f);
                if (picked && match.Phase == QuadMistPhase.Hand)
                {
                    Pointer(x, y + 96);
                    if (match.ShowHandName)
                    {
                        string name = scene.resources.CardNames[match.Pieces[hand[i]].Id];
                        Rectangle box = Box(848, y + 62, 341, 83);
                        scene.DrawDialogFrame(box, true);
                        Text(name, 870, y + 76, 300, 35, Color.White);
                    }
                }
            }
            Label($"card_score_digit_{redScore}_red", 163, 716, 106);
            Label($"card_score_digit_{blueScore}_blue", 234, 898, 106);

            if (match.Phase is QuadMistPhase.Place or QuadMistPhase.Target)
            {
                Pointer(380 + 205 * (match.Cursor % 4), 156 + 251 * (match.Cursor / 4));
            }
            if (match.Phase == QuadMistPhase.Coin)
            {
                int tick = 90 - match.Delay * QuadMistMatch.TicksPerStep;
                int frame = ((match.PlayerTurn ? 0 : 4) + Math.Max(0, 40 - tick)) % 8 + 1;
                float travel = Math.Clamp((tick - 71) / 13f, 0, 1);
                float width = 188 * (1 - travel);
                float height = 180 * (1 - travel);
                if (width > 0)
                {
                    frames.Draw(scene.batch, $"coin_{frame:00}", Box(771 + (match.PlayerTurn ? 571 : -571) * travel - width / 2, 537 - height / 2, width, height));
                }
            }
            if (duel && match.Combo != 0 && match.DuelTick >= QuadMistMatch.ComboTick)
            {
                Label("text_combo", 770, 492, 86);
            }
            if (match.Phase == QuadMistPhase.Score)
            {
                string result = match.Result switch
                {
                    QuadMistResult.Win => "card_win",
                    QuadMistResult.Loss => "card_lose",
                    _ => "card_draw"
                };
                Label(result + "_shadow", 785, 458, 192);
                Label(result, 771, 444, 192);
                if (match.Perfect)
                {
                    Label("card_perfect_shadow", 785, 664, 160);
                    Label("card_perfect", 771, 650, 160);
                }
            }
        }

        private void DrawPiece(int cell, Vector2 position)
        {
            Card(match.Pieces[match.Board[cell]], match.DisplayRed(cell), position.X, position.Y);
            if (match.Phase != QuadMistPhase.Battle || (match.Flipped & 1 << cell) == 0)
            {
                return;
            }
            int tick = match.DuelTick - match.FlipTick(cell);
            if (tick >= 0 && tick < 28)
            {
                float opacity = cell == match.Loser ? ((tick & 4) == 0 ? 118 : 128) / 255f : Math.Min(tick * 30, (27 - tick) * 15) / 255f;
                scene.batch.Draw(scene.UiPixel, Box(position.X, position.Y, 204, 248), Color.White * Math.Clamp(opacity, 0, 1));
            }
        }

        private void DrawDuel()
        {
            static Vector2 Position(int cell) => new(352 + 205 * (cell % 4), 39 + 251 * (cell / 4));
            Vector2 attacker = Position(match.Origin);
            Vector2 defender = Position(match.Defender);
            int tick = match.DuelTick - QuadMistMatch.ImpactTick;
            int movement = Math.Max(0, tick < 7 ? tick : 15 - tick);
            Vector2 shift = (defender - attacker) * new Vector2(0.42f, 0.51f) * (movement * movement / 270f);
            DrawPiece(match.Defender, defender - shift);
            DrawPiece(match.Origin, attacker + shift);
            if (tick is >= 0 and <= 32)
            {
                Vector2 center = (attacker + defender) / 2 + new Vector2(102, 124);
                frames.Draw(scene.batch, $"bomb_{1 + (tick & 15) / 2:00}", Box(center.X - 110, center.Y - 110, 220, 220));
            }
            if (match.DuelTick < QuadMistMatch.NumbersEnd)
            {
                Points(attacker + shift, match.CardPoints(true));
                Points(defender - shift, match.CardPoints(false));
            }

            void Points(Vector2 card, int value)
            {
                string digits = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                float x = card.X + 102 - digits.Length * 24;
                foreach (char digit in digits)
                {
                    frames.Draw(scene.batch, $"card_point_{digit}", Box(x, card.Y + 84, 48, 48));
                    x += 48;
                }
            }
        }

        private void DrawPrizes()
        {
            if (match.Phase is QuadMistPhase.Rematch or QuadMistPhase.Insufficient)
            {
                return;
            }
            bool choose = match.Phase == QuadMistPhase.Prize;
            int[] slots = choose ? match.Prizes() : [match.Transferred[match.TransferIndex]];
            int x = 772 - 113 * slots.Length;
            frames.Draw(scene.batch, "card_tray_box", Box(133, 264, 1277, 551));
            foreach (int slot in slots)
            {
                Card(match.Pieces[slot], match.Red[slot], x, 414);
                if (choose && match.Cursor == slot)
                {
                    Pointer(x + 24, 548);
                }
                x += 226;
            }
            if (choose)
            {
                Label("text_select", 772, 310, 63);
                Text(scene.resources.CardNames[match.Pieces[match.Cursor].Id], 539, 698, 800, 41, Color.White);
                int owned = progress.Cards.Count(id => id == match.Pieces[match.Cursor].Id);
                Text($"{Message("SelectStock")} {owned}", 943, 698, 358, 41, Accent);
            }
            else
            {
                string names = string.Join(", ", slots.Select(i => scene.resources.CardNames[match.Pieces[i].Id]));
                string line = Message(match.Result == QuadMistResult.Win ? "Received" : "Lost").Replace("[CARD]", names, StringComparison.Ordinal);
                scene.DrawPanel(line, Box(158, 259, 1227, 540), Box(0, 0, 1, 395).Bottom, Math.Max(1, (int)(14 * scale)), 39 * scale, Accent);
            }
        }
    }
}
