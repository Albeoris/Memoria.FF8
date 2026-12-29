using System.Globalization;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Point2 = System.Numerics.Vector2;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private readonly BattleCounter[] health = new BattleCounter[4];
    private readonly BattleCounter[] magic = new BattleCounter[4];
    private Ff9Battle? displayedBattle;
    private string[]? autoFrames;

    internal struct BattleCounter
    {
        private int frame;
        private int amount;
        private int destination;
        private int step;
        private bool started;

        public int Update(int tick, int value, int maximum)
        {
            if (!started || tick < frame)
            {
                started = true;
                amount = value;
                destination = value;
                step = 0;
            }
            else if (amount != destination)
            {
                int distance = Math.Min(Math.Abs(destination - amount), (tick - frame) * step);
                amount += Math.Sign(destination - amount) * distance;
            }
            frame = tick;
            if (value != destination)
            {
                destination = value;
                int change = Math.Abs(value - amount);
                int duration = Math.Max(4, change * 16 / Math.Max(1, maximum));
                step = (change + duration - 1) / duration;
            }
            return amount;
        }
    }

    private readonly record struct HudViewport(Rectangle Bounds)
    {
        public float Scale => Math.Min(Bounds.Width / 1543f, Bounds.Height / 1080f);

        public Rectangle Area(HudBox box, Point2 origin = default)
        {
            Point2 position = box.Center + origin;
            float x = Bounds.Center.X + position.X * Scale;
            float y = Bounds.Center.Y - position.Y * Scale;
            Point2 size = box.Size * Scale;
            return new Rectangle((int)MathF.Round(x - size.X / 2), (int)MathF.Round(y - size.Y / 2), (int)MathF.Round(size.X), (int)MathF.Round(size.Y));
        }
    }

    private void DrawPartyHud(Ff9Battle battle, Rectangle bounds)
    {
        if (displayedBattle != battle)
        {
            displayedBattle = battle;
            Array.Clear(health);
            Array.Clear(magic);
        }
        BattleHud hud = resources.BattleHud;
        HudViewport viewport = new(bounds);
        int count = battle.Units.Count(unit => unit.IsPlayer && unit.Active && !unit.Expelled);
        if (count == 0)
        {
            return;
        }
        Point2 offset = hud.Rows[hud.Rows.Length - count].Center - hud.Rows[0].Center;
        Point2 origin = hud.PartyOrigin + offset;
        int display = battle.TargetDisplay;
        BattleTargetPanel? detail = display == 0 ? null : resources.TargetPanel(display);
        general.DrawSliced(batch, hud.Border.Sprite, viewport.Area(hud.Border.Bounds, origin), viewport.Scale);
        if (detail != null)
        {
            DrawHudLabel(viewport, hud.Captions[0], origin, hud.Captions[0].Caption!);
            DrawHudLabel(viewport, detail.Caption, offset, detail.Caption.Caption!);
        }
        else
        {
            foreach (HudLabel caption in hud.Captions)
            {
                DrawHudLabel(viewport, caption, origin, caption.Caption!);
            }
        }
        float phase = battle.Frame * 3f / Ff9Session.BattleTicksPerSecond % 2;
        float pulse = MathF.Abs(phase - 1);
        int index = 0;
        foreach (BattleUnit unit in battle.Units)
        {
            if (unit.Member == null || !unit.Active || unit.Expelled)
            {
                continue;
            }

            BattleHudRow row = hud.Rows[index++];
            Point2 center = origin + row.Center;
            if (!battle.AutoAttack && battle.ReadySlot == unit.Slot)
            {
                general.Draw(batch, row.Highlight.Sprite, viewport.Area(row.Highlight.Bounds, center));
            }
            Color? warning = !unit.Alive ? Color.IndianRed : unit.Hp * 6 <= unit.MaxHp ? Color.Yellow : null;
            int hp = health[unit.Slot].Update(battle.Frame, unit.Hp, unit.MaxHp);
            int mp = magic[unit.Slot].Update(battle.Frame, unit.Mp, unit.MaxMp);
            DrawHudLabel(viewport, row.Name, center, battle.CharacterName(unit.Member), warning);
            if (detail != null)
            {
                DrawTargetDetails(viewport, detail.Rows[index - 1], offset, display, unit, warning);
                continue;
            }
            DrawHudLabel(viewport, row.Hp, center, hp.ToString(CultureInfo.InvariantCulture), warning);
            DrawHudLabel(viewport, row.Mp, center, mp.ToString(CultureInfo.InvariantCulture), unit.Mp * 6 <= unit.MaxMp ? Color.Yellow : null);

            string gauge = (unit.Status & (1u << 19)) != 0 ? "battle_bar_haste" : (unit.Status & (1u << 20)) != 0 ? "battle_bar_slow" : row.Atb.Fill.Sprite;
            Bar(row.Atb, center, gauge, unit.Alive ? unit.Atb / (float)unit.MaxAtb : 0, !battle.AutoAttack && unit.CanAct && unit.Atb >= unit.MaxAtb);
            if (unit.GaugeEnabled)
            {
                Bar(row.Trance, center, row.Trance.Fill.Sprite, unit.Trance / 256f, !battle.AutoAttack && unit.Alive && unit.Trance == 255);
            }
        }

        void Bar(BattleBar bar, Point2 center, string sprite, float fraction, bool blink)
        {
            general.Draw(batch, bar.Background.Sprite, viewport.Area(bar.Background.Bounds, center));
            if (blink)
            {
                general.Draw(batch, bar.Highlight.Sprite, viewport.Area(bar.Highlight.Bounds, center), opacity: 0.6f);
            }
            general.Draw(batch, sprite, viewport.Area(bar.Fill.Bounds, center), fraction, blink ? pulse : 1);
        }
    }

    private void DrawTargetDetails(HudViewport viewport, BattleTargetRow row, Point2 offset, int display, BattleUnit unit, Color? warning)
    {
        if (display is 1 or 2)
        {
            int current = display == 1 ? unit.Hp : unit.Mp;
            int maximum = display == 1 ? unit.MaxHp : unit.MaxMp;
            Color color = display == 1 ? warning ?? Color.White : current * 6 <= maximum ? Color.Yellow : Color.White;
            DrawHudLabel(viewport, row.Values[0], offset, current.ToString(CultureInfo.InvariantCulture), color);
            DrawHudLabel(viewport, row.Values[1], offset, "/", color);
            DrawHudLabel(viewport, row.Values[2], offset, maximum.ToString(CultureInfo.InvariantCulture), color);
            return;
        }
        IReadOnlyDictionary<int, int> icons = display == 3 ? resources.Catalog.BattleDebuffIcons : resources.Catalog.BattleBuffIcons;
        int index = 0;
        foreach (var (mask, id) in icons)
        {
            if (index >= row.Icons.Length)
            {
                break;
            }
            if (((unit.Status | unit.PermanentStatuses) & (uint)mask) != 0)
            {
                IconSheet().Draw(batch, resources.Catalog.Icons[id], viewport.Area(row.Icons[index++], offset));
            }
        }
    }

    private void DrawHudLabel(HudViewport viewport, HudLabel label, Point2 origin, string value, Color? color = null, float opacity = 1)
    {
        Rectangle area = viewport.Area(label.Bounds, origin);
        if (value.Length == 0 || area.Width < 1 || area.Height < 1)
        {
            return;
        }

        float size = Math.Max(1, label.FontSize * viewport.Scale);
        float width = SystemTextLayout.MeasureAdvance(value, size, text.FontFamily);
        if (width > area.Width)
        {
            size *= area.Width / width;
            width = area.Width;
        }
        float x = area.Left + (area.Width - width) * (label.Alignment + 1) / 2;
        Color rgb = color ?? new Color(label.Color.X, label.Color.Y, label.Color.Z, label.Color.W);
        text.DrawOutlinedClipped(batch, value, size, new Vector2(x, area.Center.Y), area.Width + size, rgb * opacity, Color.Black * opacity, Math.Max(1, viewport.Scale * 2), area);
    }

    private void DrawAutoIndicator(Rectangle bounds, Ff9Battle battle)
    {
        HudViewport viewport = new(bounds);
        HudAnimation auto = resources.BattleHud.Auto;
        autoFrames ??= general.AnimationFrames(auto.Prefix);
        double seconds = battle.Frame / (double)Ff9Session.FieldTicksPerSecond;
        string sprite = autoFrames[auto.Frame(seconds, autoFrames.Length)];
        HudBox area = auto.Icon.Bounds;
        if (auto.Snap)
        {
            Vector2 size = general.Size(sprite);
            area = area with { Size = new Point2(size.X, size.Y) };
        }
        general.Draw(batch, sprite, viewport.Area(area));
        DrawHudLabel(viewport, auto.Caption, default, resources.InterfaceText["Auto"], opacity: auto.Opacity(seconds));
    }

    internal static HudBox MessageBounds(BattleHud hud, HudBox box, bool title, bool multiline)
    {
        // The script resizes the parent widget. Preserve the anchored padding of each child.
        HudBox frame = hud.MessageFrame.Bounds;
        int width = (title ? 128 : 240) * 1543 / 320;
        int height = !title && multiline ? 200 : 120;
        Point2 center = new(title ? 0 : -10, 505 - height / 2);
        return new HudBox(center + box.Center - frame.Center, new Point2(width, height) + box.Size - frame.Size);
    }

    private void DrawBattleMessage(Rectangle bounds, IReadOnlyList<MessagePart> parts, bool title, bool multiline, DialogState? dialog, int visibleCharacters)
    {
        HudViewport viewport = new(bounds);
        BattleHud hud = resources.BattleHud;
        Rectangle Area(HudBox box) => viewport.Area(MessageBounds(hud, box, title, multiline));
        Rectangle content = Area(hud.Message.Bounds);
        float size = hud.Message.FontSize * viewport.Scale;
        Ff9MessageLayout layout = MeasureMessage(parts, dialog, content.Width, size);
        if (layout.Width <= 0)
        {
            return;
        }

        windows.DrawTiled(batch, hud.MessageBody.Sprite, Area(hud.MessageBody.Bounds), viewport.Scale);
        windows.DrawSliced(batch, hud.MessageFrame.Sprite, Area(hud.MessageFrame.Bounds), viewport.Scale);
        int width = Math.Min(content.Width, (int)MathF.Ceiling(layout.Width));
        int height = Math.Min(content.Height, (int)MathF.Ceiling(layout.Height));
        PaintMessage(layout, new Rectangle(content.Center.X - width / 2, content.Center.Y - height / 2, width, height), size, dialog?.Selection, visibleCharacters);
    }
}
