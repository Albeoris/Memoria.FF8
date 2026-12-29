using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vector2N = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private void DrawCondor(SpriteBatch batch, Rectangle bounds, Ff7CondorFrame frame)
    {
        Color allies = new(97, 236, 217);
        Color enemies = new(255, 131, 98);
        Color accent = new(255, 226, 115);
        Color back = new(9, 17, 44);
        Ff7CondorView view = Ff7CondorView.Battlefield(frame);
        int allyCount = frame.Allies.Count(unit => unit.Hp > 0);
        int enemyCount = frame.Enemies.Count(unit => unit.Hp > 0);
        int focus = frame.Menu == Ff7CondorMenu.SelectUnit ? frame.Choices[frame.MenuSelection].Slot : frame.SelectedSlot;
        Ff7CondorUnitState? selected = Ff7CondorHud.Unit(frame, focus);
        Ff7CondorUnitState? hover = Ff7CondorHud.Unit(frame, frame.HoverSlot);
        string? family = dialoguePreferences?.Invoke().UiFontFamily;
        if (frame.Menu == Ff7CondorMenu.Overview)
        {
            DrawOverview(Ff7CondorView.Overview);
            Label("Allies", 12, 72, 90, allies);
            Label($"{allyCount} / 20", 12, 88, 90);
            Label("Enemies", 224, 72, 84, enemies);
            Label($"{enemyCount} active", 224, 88, 84);
            Label($"{frame.WaveSize - frame.NextEnemy} to come", 224, 104, 84);
            Label("Front line", 12, 124, 90, accent);
            Label("Deploy above", 12, 140, 90);
            Label("the gold line", 12, 155, 90);
        }
        else
        {
            DrawBattlefield();
            DrawMenu();
        }
        Fill(0, 0, 320, 18, back);
        Fill(0, 222, 320, 18, back);
        Label($"Fort Condor {frame.Attack + 1}", 5, 2, 88, accent);
        Label($"{frame.Funds} gil", 98, 2, 85);
        Label($"Allies {allyCount}", 188, 2, 58, allies);
        Label($"Foes {enemyCount}", 251, 2, 64, enemies);
        Label(Ff7CondorHud.Hint(frame, sharedInput), 5, 224, 310);

        void DrawBattlefield()
        {
            if (frame.Phase is not (Ff7CondorPhase.Deployment or Ff7CondorPhase.Combat))
            {
                return;
            }
            int front = (int)view.Project(0, frame.DeploymentLine).Y;
            if (front is >= 18 and < 222)
            {
                for (int x = 0; x < 320; x += 8)
                {
                    Fill(x, front, 5, 1, accent);
                }
            }
            foreach (Ff7CondorUnitState ally in frame.Allies)
            {
                Health(ally, allies);
            }
            foreach (Ff7CondorUnitState enemy in frame.Enemies)
            {
                Health(enemy, enemies);
            }
            if (frame.Menu == Ff7CondorMenu.Target && selected is not null)
            {
                Guide(selected, view.Project(frame.CursorX, frame.CursorY), frame.CanTarget ? accent : enemies);
            }
            else if ((selected ?? hover) is { } unit)
            {
                if (frame.Menu == Ff7CondorMenu.Rotate || unit.Type is >= 5 and <= 8)
                {
                    int range = Session!.Condor!.Resources.ReadUnitType(unit.Type).Range;
                    Guide(unit, view.AimPoint(unit, range), accent);
                }
                else if (unit.TargetX != 0 || unit.TargetY != 0)
                {
                    Guide(unit, view.Project(unit.TargetX, unit.TargetY), unit.Slot < 20 ? allies : enemies);
                }
            }
            if (frame.Menu != Ff7CondorMenu.Pause)
            {
                Vector2N cursor = view.Project(frame.CursorX, frame.CursorY);
                bool allowed = frame.Menu == Ff7CondorMenu.Target ? frame.CanTarget : frame.CanPlace || frame.HoverSlot >= 0 || frame.Menu != Ff7CondorMenu.None;
                Crosshair((int)cursor.X, (int)cursor.Y, allowed ? accent : enemies);
            }
            if (Ff7CondorPresentation.ShowInset(frame))
            {
                DrawOverview(Ff7CondorView.Inset(frame));
            }
        }

        void Health(Ff7CondorUnitState unit, Color color)
        {
            Vector2N point = view.Project(unit.X, unit.Y);
            if (point.X is < 0 or > 320 || point.Y is < 18 or > 222 || unit.Hp <= 0)
            {
                return;
            }
            int x = Math.Clamp((int)point.X - 9, 0, 302);
            int y = Math.Min(218, (int)point.Y + 2);
            Fill(x, y, 18, 4, unit.Slot == focus || unit.Slot == frame.HoverSlot ? accent : Color.Black);
            Fill(x + 1, y + 1, 16, 2, back);
            Fill(x + 1, y + 1, Math.Clamp(16 * unit.Hp / unit.MaxHp, 1, 16), 2, color);
        }

        void Guide(Ff7CondorUnitState source, Vector2N target, Color color)
        {
            Vector2N origin = view.Project(source.X, source.Y);
            Vector2N offset = target - origin;
            float length = offset.Length();
            for (float distance = 6; distance < length; distance += 5)
            {
                Vector2N marker = origin + offset * (distance / length);
                if (marker.X is >= 0 and <= 318 && marker.Y is >= 18 and <= 220)
                {
                    Fill((int)marker.X, (int)marker.Y, 2, 2, color);
                }
            }
            if (target.X is >= 3 and <= 317 && target.Y is >= 21 and <= 219)
            {
                Border((int)target.X - 2, (int)target.Y - 2, 5, 5, color);
            }
        }

        void Crosshair(int x, int y, Color color)
        {
            x = Math.Clamp(x, 8, 312);
            y = Math.Clamp(y, 26, 214);
            for (int dx = -7; dx <= 7; dx += 14)
            {
                for (int dy = -7; dy <= 7; dy += 14)
                {
                    int cornerX = x + dx;
                    int cornerY = y + dy;
                    int left = dx < 0 ? cornerX : cornerX - 4;
                    int top = dy < 0 ? cornerY : cornerY - 4;
                    Fill(left - 1, cornerY - 1, 7, 3, Color.Black);
                    Fill(cornerX - 1, top - 1, 3, 7, Color.Black);
                    Fill(left, cornerY, 5, 1, color);
                    Fill(cornerX, top, 1, 5, color);
                }
            }
        }

        void DrawOverview(Ff7CondorView region)
        {
            int left = region.Left;
            int top = region.Top;
            int right = left + region.Width;
            int bottom = top + region.Height;
            Border(left - 1, top - 1, region.Width + 2, region.Height + 2, Color.SlateGray);
            Fill(left, (int)region.Project(0, frame.DeploymentLine).Y, region.Width, 1, accent);
            Vector2N start = region.Project(view.MapLeft, view.MapTop);
            Vector2N end = region.Project(view.MapLeft + view.Width, view.MapTop + view.Height);
            int y = Math.Max(top, (int)start.Y);
            if (end.Y > y)
            {
                Border((int)start.X, y, (int)(end.X - start.X), (int)end.Y - y, Color.White);
            }
            Mark(304, 416, accent, 4);
            foreach (Ff7CondorUnitState unit in frame.Allies)
            {
                Mark(unit.X, unit.Y, allies, 3);
            }
            foreach (Ff7CondorUnitState unit in frame.Enemies)
            {
                Mark(unit.X, unit.Y, enemies, 3);
            }

            void Mark(int mapX, int mapY, Color color, int size)
            {
                Vector2N point = region.Project(mapX, mapY);
                int x = Math.Clamp((int)point.X - size / 2, left, right - size);
                int z = Math.Clamp((int)point.Y - size / 2, top, bottom - size);
                Fill(x - 1, z - 1, size + 2, size + 2, Color.Black);
                Fill(x, z, size, size, color);
            }
        }

        void DrawMenu()
        {
            int x = frame.CursorX - frame.MapX < 160 ? 167 : 5;
            if (frame.Phase == Ff7CondorPhase.StartConfirmation)
            {
                Panel(57, 78, 206, 84);
                Label(DebugText("ff7.condor.start", "Begin the battle?"), 67, 84, 186, accent);
                Label(allyCount == 0 ? DebugText("ff7.condor.none", "No defenders deployed") : DebugValue("ff7.condor.ready", "{0} defenders in position", allyCount.ToString()), 67, 100, 186);
                Option(DebugText("ff7.condor.begin", "Start battle"), 67, 119, 186, frame.MenuSelection == 0);
                Option(DebugText("ff7.condor.deploy", "Continue deployment"), 67, 136, 186, frame.MenuSelection != 0);
                return;
            }
            if (frame.Phase is Ff7CondorPhase.Overrun or Ff7CondorPhase.Victory)
            {
                int top = 36 + frame.TextY;
                Panel(49, top, 222, 40);
                Label(frame.Phase == Ff7CondorPhase.Victory ? "Fort Condor defended!" : "Enemy breakthrough", 59, top + 5, 202, accent);
                Label($"Survivors {allyCount}     Enemies defeated {frame.NextEnemy - enemyCount}", 59, top + 21, 202);
                return;
            }
            if (frame.Phase is not (Ff7CondorPhase.Deployment or Ff7CondorPhase.Combat))
            {
                return;
            }
            switch (frame.Menu)
            {
                case Ff7CondorMenu.Recruit:
                    Ff7CondorChoice choice = frame.Choices[frame.MenuSelection];
                    Ff7CondorUnitType type = Session!.Condor!.Resources.ReadUnitType(choice.Type);
                    Panel(x, 82, 148, 79);
                    Label($"Hire   {frame.MenuSelection + 1} / {frame.Choices.Count}   {((choice.Type is >= 5 and <= 8) ? "Aim next" : "No refund")}", x + 7, 87, 134, accent);
                    Label($"{Ff7CondorHud.Name(choice.Type)}   {choice.Cost} gil", x + 7, 104, 134, choice.Available ? Color.White : enemies);
                    Label($"HP {type.Hp}    Power {type.Power}", x + 7, 121, 134);
                    Label(choice.Available ? Ff7CondorHud.Role(choice.Type) : frame.Funds < choice.Cost ? "Not enough gil" : "Unavailable", x + 7, 139, 134, choice.Available ? allies : enemies);
                    break;
                case Ff7CondorMenu.Commands:
                    Panel(x, 72, 148, 32 + 17 * frame.Choices.Count);
                    Label($"{Ff7CondorHud.Name(selected!.Type)}   HP {selected.Hp}/{selected.MaxHp}", x + 7, 78, 134, accent);
                    for (int i = 0; i < frame.Choices.Count; i++)
                    {
                        Ff7CondorChoice order = frame.Choices[i];
                        string label = order.Command switch
                        {
                            Ff7CondorCommand.Move => selected.Type == 12 ? DebugText("ff7.condor.repair", "Move or repair") : DebugText("ff7.condor.attack", "Move or attack"),
                            Ff7CondorCommand.Stop => selected.Type == 13 ? DebugText("ff7.condor.mine", "Lay mine") : DebugText("ff7.condor.stop", "Stop"),
                            Ff7CondorCommand.Remove => DebugText("ff7.condor.remove", "Remove (no refund)"),
                            Ff7CondorCommand.Rotate => DebugText("ff7.condor.rotate", "Aim"),
                            _ => throw new InvalidDataException("Unknown Condor unit command.")
                        };
                        Option(label, x + 7, 96 + 17 * i, 134, frame.MenuSelection == i, order.Available);
                    }
                    break;
                case Ff7CondorMenu.Pause:
                    Panel(100, 24, 120, 25);
                    Label(DebugText("ff7.condor.pause", "Battle paused"), 108, 29, 104, accent);
                    break;
                default:
                    Ff7CondorUnitState? unit = frame.Menu == Ff7CondorMenu.SelectUnit ? selected : hover ?? selected;
                    if (unit is null)
                    {
                        return;
                    }
                    int top = frame.CursorY - frame.MapY < 102 ? 174 : 90;
                    Panel(x, top, 148, 42);
                    string prefix = frame.Menu == Ff7CondorMenu.SelectUnit ? $"{frame.MenuSelection + 1}/{frame.Choices.Count}  " : "";
                    Label(prefix + Ff7CondorHud.Name(unit.Type), x + 7, top + 5, 134, unit.Slot < 20 ? allies : enemies);
                    Label($"HP {unit.Hp}/{unit.MaxHp}", x + 7, top + 22, 134);
                    break;
            }
        }

        void Option(string text, int x, int y, int width, bool active, bool enabled = true)
        {
            if (active && dialogueCanvas is not null)
            {
                Rectangle pointer = Logical(new Rectangle(x - 3, y + 2, 15, 10), bounds);
                dialogueCanvas.MenuPointer(new(pointer.X, pointer.Y, pointer.Width, pointer.Height));
            }
            if (active && dialogueCanvas is null)
            {
                Label(">", x, y, 12, accent);
            }
            Label(text, x + 14, y, width - 14, enabled ? Color.White : Color.Gray);
        }

        void Panel(int x, int y, int width, int height) => DrawWindow(batch, new Rectangle(x, y, width, height), bounds);

        void Fill(int x, int y, int width, int height, Color color)
        {
            if (width > 0 && height > 0)
            {
                batch.Draw(pixel, Logical(new Rectangle(x, y, width, height), bounds), color);
            }
        }

        void Border(int x, int y, int width, int height, Color color)
        {
            Fill(x, y, width, 1, color);
            Fill(x, y + height - 1, width, 1, color);
            Fill(x, y, 1, height, color);
            Fill(x + width - 1, y, 1, height, color);
        }

        void Label(string value, int x, int y, int width, Color? color = null)
        {
            Rectangle area = Logical(new Rectangle(x, y, width, 15), bounds);
            if (dialogueText is null)
            {
                Vector2 scale = new(Math.Min(bounds.Width / 320f, area.Width / (float)Math.Max(1, value.Length * 8)), bounds.Height / 240f);
                font.DrawPlain(batch, value, new Vector2(area.X, area.Y), scale, color == accent ? 6 : 7, area);
                return;
            }
            float size = bounds.Height / 22f;
            float measured = dialogueText.MeasureWrapped(value, size, float.PositiveInfinity, family).X;
            if (measured > area.Width)
            {
                size *= area.Width / measured;
            }
            dialogueText.DrawLine(batch, value, size, new Vector2(area.X, area.Y), color ?? Color.White, family);
        }
    }
}
