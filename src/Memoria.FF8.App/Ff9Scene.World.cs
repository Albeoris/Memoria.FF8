using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private readonly Dictionary<UnityTexture2D, Texture2D> worldImages = [];
    private UnitySpriteSheet? worldButtons;
    private UnitySpriteSheet? chocographs;
    private WorldTitleGraphic? continentTitle;
    private int continentIndex = -1;

    private void DrawWorldInterface(Ff9Session session, Rectangle bounds)
    {
        if (session.Progress.World is not WorldState state || session.World is not WorldResources map)
        {
            return;
        }
        float scale = Math.Min(bounds.Height / 1080f, bounds.Width / 1546f);
        if ((state.MapMode == WorldMapMode.Full || state.MiniMapVisible) && session.State.Actors.TryGetValue(session.Machine.ControlId, out FieldActor? player) && session.Machine.ControlId != 0)
        {
            DrawWorldMap(session, map, state, player, bounds, scale);
        }
        if (state.MiniMapVisible && session.Progress.Chocograph is >= 1 and <= 24)
        {
            WorldHud hud = resources.WorldHud;
            Vector2 point = new Vector2(bounds.Center.X, bounds.Center.Y) + new Vector2(hud.ChocographCenter.X, -hud.ChocographCenter.Y) * scale;
            chocographs ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Chocograph Atlas"));
            string sprite = $"chocograph_map_{session.Progress.Chocograph - 1:D2}";
            chocographs.DrawRotated(batch, "chocograph_map_frame", point, new Vector2(hud.ChocographFrame.X, hud.ChocographFrame.Y) * scale, 0, false);
            chocographs.DrawRotated(batch, sprite, point, new Vector2(hud.ChocographSize.X, hud.ChocographSize.Y) * scale, 0, false);
        }
        float opacity = state.TitleAlpha(session.State.Frame);
        if (opacity > 0)
        {
            if (continentTitle == null || continentIndex != state.Title)
            {
                continentTitle = resources.ReadWorldTitle(state.Title);
                continentIndex = state.Title;
            }
            Vector2 position = new(bounds.Center.X, bounds.Center.Y - 144 * scale);
            DrawTitle(continentTitle.Shadow);
            DrawTitle(continentTitle.Text);

            void DrawTitle(UnityTexture2D source)
            {
                Vector2 center = new(source.Width * 0.5f, source.Height * 0.5f);
                batch.Draw(WorldTexture(source), position, null, Color.White * opacity, 0, center, scale, SpriteEffects.None, 0);
            }
        }
    }

    private void DrawWorldMap(Ff9Session session, WorldResources map, WorldState state, FieldActor player, Rectangle bounds, float scale)
    {
        bool full = state.MapMode == WorldMapMode.Full;
        Vector2 center = new(bounds.Center.X, bounds.Center.Y);
        WorldHud hud = resources.WorldHud;
        WorldMapMarkers markers = full ? hud.Full : hud.Mini;
        Vector2 origin = full ? center + new Vector2(hud.FullOrigin.X, -hud.FullOrigin.Y) * scale : new Vector2(bounds.Right - 500 * scale, bounds.Bottom - 360 * scale);
        Vector2 miniSize = new(470, 390);
        if (full)
        {
            batch.Draw(triangles.Target, bounds, Color.Black);
            Texture2D background = WorldTexture(resources.ReadWorldMap(map.ExpandedMap));
            Vector2 size = new(1278f / background.Width, 1080f / background.Height);
            batch.Draw(background, center, null, Color.White, 0, new Vector2(background.Width, background.Height) / 2, size * scale, SpriteEffects.None, 0);
            if (state.MapMarkersHidden)
            {
                return;
            }

            ulong flags = map.DestinationFlags(session.Machine.Globals);
            foreach (WorldDestination location in map.Destinations)
            {
                if (map.HasDestination(location.Id, flags))
                {
                    Vector2 point = Screen(map.DestinationPosition(location.Id));
                    general.DrawRotated(batch, "world_map_full_pointer_location", point, new Vector2(36, 36) * scale, 0, false);
                }
            }
        }
        else
        {
            worldButtons ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("Screen Button Atlas"));
            string name = map.ExpandedMap ? "world_map_mini_all" : "world_map_mini_mistcontinent";
            worldButtons.DrawRotated(batch, name, origin + new Vector2(235, -195) * scale, miniSize * scale, 0, false, 150f / 255);
        }

        foreach (FieldActor actor in session.State.Actors.Values)
        {
            if (actor == player || actor.Model < 0 || (actor.Flags & 1) == 0 || actor.Index is < 3 or > 10)
            {
                continue;
            }
            DrawMarker(actor.Index <= 7 ? markers.Chocobo : markers.Ship, ActorPoint(actor), 0);
        }

        Vector2 playerPoint = ActorPoint(player);
        DrawMarker(markers.Camera, playerPoint, Rotation(state.CameraYaw), true);
        DrawMarker(markers.Player, playerPoint, Rotation(player.Direction * 16 + player.WalkRemainder));

        if (full)
        {
            if (state.ConfirmDestination)
            {
                string dialog = FieldMessages.PlainText(resources.InterfaceText["NavigateDialog"]).Replace("\\n", "\n", StringComparison.Ordinal);
                string[] lines = dialog.Replace("{0}", map.DestinationName(state.Destination), StringComparison.Ordinal).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length >= 3)
                {
                    int selected = lines.Length - (state.AcceptDestination ? 2 : 1);
                    lines[selected] = "▶  " + lines[selected];
                }
                DrawPanel(string.Join('\n', lines), bounds, bounds.Center.Y + (int)(128 * scale), Math.Max(4, (int)(24 * scale)), Math.Max(9, 40 * scale), Color.White, dialog: true);
                return;
            }
            if (!state.MapPointerVisible)
            {
                return;
            }
            Vector2 hand = Screen(state.PointerPosition(map)) + new Vector2(-57, 31) * scale;
            general.DrawRotated(batch, "cursor_hand_choice", hand, new Vector2(114, 62) * scale, 0, false);
            if (state.Destination >= 0)
            {
                int margin = Math.Max(4, (int)MathF.Round(24 * scale));
                int edge = (int)MathF.Round(center.Y - 490 * scale);
                DrawPanel(map.DestinationName(state.Destination), bounds, edge, margin, Math.Max(9, 40 * scale), Color.White, atTop: true, dialog: true);
            }
        }

        void DrawMarker(WorldMarker marker, Vector2 point, float angle, bool pivotLeft = false)
        {
            System.Numerics.Vector4 color = marker.ColorAt(session.Progress.Ticks / (double)Ff9Session.FieldTicksPerSecond);
            Color tint = new(color.X, color.Y, color.Z, 1f);
            general.DrawRotated(batch, marker.Sprite, point, new Vector2(marker.Size.X, marker.Size.Y) * scale, angle, pivotLeft, color.W, tint);
        }

        Vector2 ActorPoint(FieldActor actor)
        {
            System.Numerics.Vector3 position = actor.Position / WorldGrid.FixedPointScale;
            return Screen(full ? map.FullMapPosition(position) : map.NavigationPosition(position) * new System.Numerics.Vector2(miniSize.X, miniSize.Y));
        }

        Vector2 Screen(System.Numerics.Vector2 position) => origin + new Vector2(position.X, -position.Y) * scale;
        static float Rotation(int bearing) => bearing * (MathF.Tau / 4096) + MathF.PI / 2;
    }

    private Texture2D WorldTexture(UnityTexture2D source)
    {
        if (worldImages.TryGetValue(source, out Texture2D? texture))
        {
            return texture;
        }
        byte[] rgba = source.DecodeRgba32();
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int alpha = rgba[i + 3];
            rgba[i] = (byte)((rgba[i] * alpha + 127) / 255);
            rgba[i + 1] = (byte)((rgba[i + 1] * alpha + 127) / 255);
            rgba[i + 2] = (byte)((rgba[i + 2] * alpha + 127) / 255);
        }
        texture = new Texture2D(device, source.Width, source.Height);
        texture.SetData(rgba);
        worldImages.Add(source, texture);
        return texture;
    }

    private void DisposeWorldInterface()
    {
        foreach (Texture2D texture in worldImages.Values)
        {
            texture.Dispose();
        }
        worldImages.Clear();
        worldButtons?.Dispose();
        chocographs?.Dispose();
    }
}
