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
        cardInput.Begin(null, default);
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
        cardInput.Begin(match, bounds);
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
            if (key == "DiscardNotice")
            {
                return;
            }
            scene.cardInput.Modal();
            if (layout.Lines.Any(entry => entry.Line.IsChoice))
            {
                foreach (Ff9MessageLine entry in layout.Lines.Where(entry => entry.Line.IsChoice))
                {
                    Rectangle row = new(frame.Left, content.Top + (int)entry.Position.Y, frame.Width, (int)Math.Ceiling(layout.LineHeight));
                    scene.cardInput.Add(row, entry.Line.SourceLineIndex == 0 ? QuadMistPointerAction.Yes : QuadMistPointerAction.No);
                }
            }
            else
            {
                scene.cardInput.Add(bounds, QuadMistPointerAction.Confirm);
            }
        }

        private void Text(string line, float x, float y, float w, float size, Color color)
        {
            Rectangle clip = Box(x, y, w, size * 1.6f);
            if (clip.Width >= 1 && clip.Height >= 1)
            {
                scene.text.DrawLineClipped(scene.batch, line, Math.Max(1, size * scale), new Vector2(clip.Left, clip.Top), color, clip);
            }
        }

        private void Label(string key, float center, float top, int height, float opacity = 1)
        {
            int width = labels.WidthForHeight(key, height);
            labels.Draw(scene.batch, key, Box(center - width * 0.5f, top, width, height), opacity: opacity);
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
                scene.cardInput.Add(Box(x, y, 71, 71), QuadMistPointerAction.Stock, i);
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
                scene.cardInput.Add(Box(908, 254, 204 * 1.22f, 248 * 1.22f), QuadMistPointerAction.Confirm);
                if (copies.Length > 1)
                {
                    string previous = ButtonLabel(keyboard, "L1");
                    string next = ButtonLabel(keyboard, "R1");
                    Text(previous, 906, 573, 134, 31, Color.LightBlue);
                    Text($"{match.Offset + 1}/{copies.Length}", 1050, 573, 128, 31, Color.White);
                    Text(next, 1196, 573, 220, 31, Color.LightBlue);
                    scene.cardInput.Add(Box(896, 560, 146, 62), QuadMistPointerAction.PreviousCopy);
                    scene.cardInput.Add(Box(1186, 560, 234, 62), QuadMistPointerAction.NextCopy);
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
                    scene.cardInput.Add(Box(894 + 109 * i, 711, 104, 127), QuadMistPointerAction.Unselect, i);
                }
            }
            Text(confirm, 899, 929, 264, 32, Color.LightBlue);
            Text(cancel, 1176, 929, 264, 32, Color.LightBlue);
            scene.cardInput.Add(Box(890, 912, 276, 76), QuadMistPointerAction.Confirm);
            scene.cardInput.Add(Box(1166, 912, 276, 76), QuadMistPointerAction.Cancel);
        }

        private void DrawBoard()
        {
            bool after = match.Phase is QuadMistPhase.ReturnHands or QuadMistPhase.Prize or QuadMistPhase.Transfer or QuadMistPhase.ReturnPrize or QuadMistPhase.Rematch or QuadMistPhase.Insufficient;
            if (after)
            {
                DrawPrizes();
                return;
            }

            frames.Draw(scene.batch, scene.resources.Language == "JP" ? "card_mg_jp" : "card_mg", Box(268, 0, 1008, 1080), opacity: match.Phase == QuadMistPhase.Blocks ? match.Fade : 1);
            bool duel = match.Phase == QuadMistPhase.Battle && match.Defender >= 0;
            int[] targets = match.Phase == QuadMistPhase.Target ? match.DuelTargets() : [];
            int redScore = 0;
            int blueScore = 0;
            for (int cell = 0; cell < match.Board.Length; cell++)
            {
                int x = 352 + 205 * (cell % 4);
                int y = 39 + 251 * (cell / 4);
                int slot = match.Board[cell];
                if (match.Phase is QuadMistPhase.Hand or QuadMistPhase.Place or QuadMistPhase.Target)
                {
                    scene.cardInput.Add(Box(x, y, 204, 248), QuadMistPointerAction.Cell, cell);
                }
                if (slot < QuadMistMatch.Empty)
                {
                    int tick = match.BlockTick(cell);
                    if (tick >= 0)
                    {
                        int size = tick < 9 ? 10 - tick : 0;
                        float w = size * 4 / 3 * (204f / 42);
                        float h = size * 5 / 3 * (248f / 51);
                        frames.Draw(scene.batch, slot == QuadMistMatch.BlockA ? "block_a" : "block_b", Box(x - w, y - h, 204 + w * 2, 248 + h * 2));
                    }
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
                        if (targets.Length != 0 && cell != match.Origin && (match.Delay > 0 || !targets.Contains(cell)))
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
            int thinking = match.OpponentSelection;
            int dealTick = match.DealTick;
            for (int i = 0; i < enemy.Length; i++)
            {
                int slide = Math.Max(0, 15 + i * 6 - dealTick);
                frames.Draw(scene.batch, "card_back", Box(77 + (thinking == i ? 58 : 0), 125 + 68 * i + slide * slide * 4.82f, 204, 248));
            }
            int[] hand = match.Hand(true);
            float factor = hand.Length == 5 ? 0.8f : 1;
            for (int i = 0; i < hand.Length; i++)
            {
                bool picked = match.HandSlot == hand[i] && match.Phase is QuadMistPhase.Hand or QuadMistPhase.Place;
                int x = 1254;
                int y = 39 + i * (hand.Length == 5 ? 202 : 251);
                Card(match.Pieces[hand[i]], false, x, y, factor);
                Rectangle slot = Box(x, y, 204 * factor, 248 * factor);
                if (match.Phase == QuadMistPhase.Hand)
                {
                    scene.cardInput.Add(slot, QuadMistPointerAction.Grab, hand[i]);
                    if (scene.cardInput.Dragged == hand[i])
                    {
                        scene.batch.Draw(scene.UiPixel, slot, Color.Black * 0.65f);
                    }
                }
                else if (match.Phase == QuadMistPhase.Place && !picked)
                {
                    scene.batch.Draw(scene.UiPixel, slot, Color.Black * 0.55f);
                }
                if (picked && match.Phase == QuadMistPhase.Hand && scene.cardInput.Dragged < 0)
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

            if (scene.cardInput.Dragged >= 0)
            {
                if (scene.cardInput.Destination is int cell and >= 0)
                {
                    scene.batch.Draw(scene.UiPixel, Box(352 + 205 * (cell % 4), 39 + 251 * (cell / 4), 204, 248), Color.White * 0.4f);
                }
                Point point = scene.cardInput.Position;
                Card(match.Pieces[scene.cardInput.Dragged], false, 771.5f + (point.X - bounds.Center.X) / scale - 102, 540 + (point.Y - bounds.Center.Y) / scale - 124);
            }
            if (match.Phase is QuadMistPhase.Place or QuadMistPhase.Target && match.Delay == 0)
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
                scene.cardInput.Add(bounds, QuadMistPointerAction.Confirm);
                string result = match.Result switch
                {
                    QuadMistResult.Win => "card_win",
                    QuadMistResult.Loss => "card_lose",
                    _ => "card_draw"
                };
                Label(result + "_shadow", 785, 458, 192, match.Fade);
                Label(result, 771, 444, 192, match.Fade);
                if (match.Perfect)
                {
                    Label("card_perfect_shadow", 785, 664, 160, match.Fade);
                    Label("card_perfect", 771, 650, 160, match.Fade);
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
            bool won = match.Result == QuadMistResult.Win;
            bool moving = match.Phase is QuadMistPhase.Transfer or QuadMistPhase.ReturnPrize;
            int current = moving ? match.Transferred[match.TransferIndex] : -1;
            int selected = match.Phase == QuadMistPhase.Prize ? match.Cursor : -1;
            int flash = match.Phase == QuadMistPhase.Transfer ? (QuadMistMatch.MoveSteps - match.Delay) * QuadMistMatch.TicksPerStep : 28;
            DrawHand(false);
            DrawHand(true);
            if (selected >= 0)
            {
                Vector2 position = InHand(false, selected - 5, 5) + new Vector2(58, 0);
                Card(match.Pieces[selected], match.Red[selected], position.X, position.Y);
                scene.cardInput.Add(Box(position.X, position.Y, 204, 248), QuadMistPointerAction.Prize, selected);
                Pointer(position.X + 24, position.Y + 124);
                Label("text_select", 772, 310, 63);
                int id = match.Pieces[selected].Id;
                int owned = progress.Cards.Count(card => card == id);
                Text(scene.resources.CardNames[id], 540, 461, 665, 45, Color.White);
                Text($"{Message("SelectStock")} {owned}", 540, 539, 665, 41, Accent);
            }
            if (moving)
            {
                Vector2 center = new(670, 416);
                Vector2 source = InHand(!won, match.Perfect ? 0 : current % 5, 5 - match.TransferIndex);
                if (!match.Perfect && won)
                {
                    source.X += 58;
                }
                Vector2 destination = InHand(won, 4 + match.TransferIndex, 5 + match.TransferIndex);
                Vector2 position = match.Phase == QuadMistPhase.Transfer
                    ? Vector2.Lerp(source, center, match.CardTravel)
                    : Vector2.Lerp(center, destination, match.CardTravel);
                Card(match.Pieces[current], !won, position.X, position.Y);
                if (match.Phase == QuadMistPhase.Transfer && match.Delay == 0)
                {
                    string name = scene.resources.CardNames[match.Pieces[current].Id];
                    string line = Message(won ? "Received" : "Lost").Replace("[CARD]", name, StringComparison.Ordinal);
                    scene.DrawPanel(line, Box(320, 675, 903, 358), Box(0, 0, 1, 711).Bottom, Math.Max(1, (int)(14 * scale)), 39 * scale, Accent, atTop: true, dialog: true);
                    scene.cardInput.Add(bounds, QuadMistPointerAction.Confirm);
                }
            }

            static Vector2 InHand(bool player, int index, int count) => new(player ? 1254 : 77, 120 + 617f * index / Math.Max(4, count - 1));

            void DrawHand(bool player)
            {
                IEnumerable<int> slots = Enumerable.Range(player ? 0 : 5, 5);
                if (moving)
                {
                    slots = player == won ? slots.Concat(match.Transferred.Take(match.TransferIndex)) : slots.Except(match.Transferred.Take(match.TransferIndex + 1));
                }
                int[] hand = slots.ToArray();
                for (int i = 0; i < hand.Length; i++)
                {
                    int slot = hand[i];
                    if (slot == selected)
                    {
                        continue;
                    }
                    Vector2 position = InHand(player, i, hand.Length);
                    if (match.Phase == QuadMistPhase.ReturnHands)
                    {
                        int cell = Array.IndexOf(match.Board, slot);
                        Vector2 from = new(352 + 205 * (cell % 4), 39 + 251 * (cell / 4));
                        position = Vector2.Lerp(from, position, match.CardTravel);
                    }
                    bool restoring = moving && !match.Perfect;
                    bool red = restoring && flash >= 9 ? !player : match.Red[slot];
                    Card(match.Pieces[slot], red, position.X, position.Y);
                    Rectangle area = Box(position.X, position.Y, 204, 248);
                    if (restoring && flash < 28)
                    {
                        scene.batch.Draw(scene.UiPixel, area, Color.White * (Math.Min(flash * 30, (27 - flash) * 15) / 255f));
                    }
                    if (!player && selected >= 0)
                    {
                        scene.cardInput.Add(area, QuadMistPointerAction.Prize, slot);
                    }
                }
            }
        }
    }
}
