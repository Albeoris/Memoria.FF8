using System.Numerics;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class WorldTests
{
    private static void TestTitleTiming()
    {
        WorldState state = new();
        Require(state.Title == -1 && state.TitlePhase(0) == 3 && state.TitleAlpha(90) == 0, "no title outside an introduction");
        ushort[] scenarios = [2400, 5990, 9605, 9890];
        for (int i = 0; i < scenarios.Length; i++)
        {
            state.Scenario = scenarios[i];
            Require(state.Title == i && state.TitleAlpha(20) == 0 && state.TitleAlpha(60) is > 0 and < 1 && state.TitleAlpha(120) == 1, "continent title fade in");
            Require(state.TitleAlpha(141) == 1 && state.TitleAlpha(160) is > 0 and < 1 && state.TitleAlpha(200) == 0 && state.TitlePhase(201) == 3, "continent title fade out");
        }
        state.Parameters[11] = 2;
        Require(state.TitlePhase(7) == 0 && state.TitlePhase(8) == 1 && state.TitlePhase(128) == 2 && state.TitlePhase(188) == 3, "scripted title start");
        Require(!state.CanChangeMap(186) && state.CanChangeMap(187), "navigation unlocks on the last title tick");
        state.Parameters[2] = 0;
        Require(!state.CanChangeMap(188) && !state.MiniMapVisible, "script hides and disables the map");
    }

    private static void TestNavigationGraphics(Ff9Resources resources, string root)
    {
        WorldResources mist = resources.LoadWorld(9000, 1, 2400);
        WorldResources all = resources.LoadWorld(9000, 1, 9980);
        Require(!mist.ExpandedMap && all.ExpandedMap && all.Destinations.Count == 64 && mist.Destinations.Count == 64, "both world navigation tables");
        Require(mist.Destinations[2] == new WorldDestination(2, new Vector2(156, 68), new Vector2(311680, -191323)) && all.Destinations[2] == mist.Destinations[2] with { Marker = new Vector2(190, 117) }, "destination marker and fixed-point landing");
        Vector3 position = new(1216, 0, -749);
        Require(Vector2.Distance(mist.FullMapPosition(position), new Vector2(754.868f, 649.587f)) < 0.01f && Vector2.Distance(all.FullMapPosition(position), new Vector2(917.75f, 428.844f)) < 0.01f, "map projections");
        Require(Vector2.Distance(mist.DestinationPosition(2), new Vector2(774.713f, 649.643f)) < 0.01f, "landmark projection");
        byte[] flags = new byte[100];
        flags[93] = 64;
        Require(all.DestinationFlags(flags) == 0xc7c0 && mist.DestinationFlags(flags) == 0x4000 && flags[93] == 64, "world map discoveries");
        RejectInvalid(() => all.DestinationFlags(new byte[99]));

        foreach (bool expanded in new[] { false, true })
        {
            UnityTexture2D texture = resources.ReadWorldMap(expanded);
            Require(texture is { Width: 1273, Height: 1080 } && texture.DecodeRgba32().Length == 1273 * 1080 * 4, "full map image");
            Require(ReferenceEquals(texture, resources.ReadWorldMap(expanded)), "map texture reuse");
        }
        UnityUiAtlas general = resources.ReadUiAtlas("General Atlas");
        string[] markers = ["world_map_full_pointer_location", "world_map_mini_pointer_camera", "world_map_mini_pointer_character", "world_map_mini_pointer_airship", "world_map_mini_pointer_chocobo", "cursor_hand_choice"];
        Require(markers.All(general.Sprites.ContainsKey), "navigation markers");
        WorldHud hud = resources.WorldHud;
        Require(hud.Full.Player.Duration == 0.7f && hud.Mini.Player.Duration == 2 && hud.Full.Ship.Size == new Vector2(32) && hud.Mini.Camera.Size == new Vector2(64, 40), "level navigation widgets");
        Require(hud.Full.Ship.ColorAt(0.5).X == 0 && hud.Full.Ship.ColorAt(1).X == 1 && hud.Mini.Chocobo.ColorAt(1).X == 0.5f, "navigation marker animation");
        UnityUiAtlas hints = resources.ReadUiAtlas("Chocograph Atlas");
        Require(hints.Sprites.ContainsKey("chocograph_map_frame") && Enumerable.Range(0, 24).All(index => hints.Sprites.ContainsKey($"chocograph_map_{index:D2}")), "all equipped Chocograph images");
        UnityUiAtlas buttons = resources.ReadUiAtlas("Screen Button Atlas");
        Require(buttons.Sprites.ContainsKey("world_map_mini_mistcontinent") && buttons.Sprites.ContainsKey("world_map_mini_all"), "miniature map images");

        foreach (string language in new[] { "US", "UK", "FR", "GR", "IT", "ES", "JP" })
        {
            using Ff9Resources localized = new(root, language);
            string suffix = language == "UK" ? "us" : language.ToLowerInvariant();
            WorldResources map = localized.LoadWorld(9000, 1, 9980);
            foreach (WorldDestination destination in map.Destinations)
            {
                if (map.HasDestination(destination.Id, ulong.MaxValue))
                {
                    Require(!string.IsNullOrWhiteSpace(map.DestinationName(destination.Id)), $"navigation label {language} {destination.Id}");
                }
            }
            for (int i = 0; i < 4; i++)
            {
                WorldTitleGraphic title = localized.ReadWorldTitle(i);
                Require(title.Text.Name.EndsWith("_" + suffix, StringComparison.Ordinal) && title.Shadow.Name.EndsWith("_shadow_" + suffix, StringComparison.Ordinal), $"localized title {language} {i}");
                Require(title.Text.DecodeRgba32().Length != 0 && title.Shadow.DecodeRgba32().Length != 0, "title and shadow texture decoding");
            }
        }
    }

    private static void TestNavigation(Ff9Resources resources, byte[] ready, byte[] afterTitle)
    {
        Ff9Session session = Ff9Session.Restore(resources, ready);
        Require(session.Progress.World!.MiniMapVisible, "first landing miniature map");
        Press(Ff9Session.SelectButton);
        Require(session.Progress.World.MiniMapVisible && session.State.UserControl, "title blocks map switching");

        session = Ff9Session.Restore(resources, afterTitle);
        session.Progress.World!.Parameters.Remove(4);
        session = Ff9Session.Restore(resources, session.Capture());
        Require(session.Progress.World!.MiniMapVisible, "restore map mode from event memory");
        int frame = session.State.Frame;
        Vector3 position = session.State.Actors[session.Machine.ControlId].Position;
        Press(Ff9Session.SelectButton);
        Require(session.Progress.World.MapMode == WorldMapMode.Full && !session.State.UserControl && session.State.Frame == frame, "open and pause world map");
        Press(0x400);
        Require(session.Progress.World.Destination == 1 && session.World!.DestinationName(1) == "Alexandria", "next known location");
        session = Ff9Session.Restore(resources, session.Capture());
        Press(0x800);
        Require(session.Progress.World!.Destination == 3 && session.World!.DestinationName(3) == "Ice Cavern", "previous location wraps over absent markers after restore");
        session.Tick(new FieldInput(Ff9Session.CancelButton));
        session.Tick(new FieldInput(Ff9Session.CancelButton));
        Require(session.Progress.World.MapMarkersHidden, "momentary map overlay control");
        session.Tick();
        session.Tick();
        Require(!session.Progress.World.MapMarkersHidden, "restore map markers on release");
        Vector2 cursor = session.Progress.World.MapPointer;
        Press(0, -1, 1);
        Require(session.Progress.World.Destination == -1 && session.Progress.World.MapPointer.X < cursor.X && session.Progress.World.MapPointer.Y > cursor.Y, "free cursor movement");
        Require(session.State.Frame == frame && session.State.Actors[session.Machine.ControlId].Position == position, "browsing does not advance scripts or the player");
        Press(Ff9Session.SelectButton);
        Require(session.Progress.World.MapMode == WorldMapMode.Hidden && session.State.UserControl && session.State.Frame > frame, "resume from full map");
        Press(Ff9Session.SelectButton, hold: 8);
        Require(session.Progress.World.MiniMapVisible, "held map button changes mode once");
        session.Progress.World.Destination = 64;
        RejectInvalid(() => Ff9Session.Restore(resources, session.Capture()));

        void Press(int button, int x = 0, int z = 0, int hold = 2)
        {
            for (int i = 0; i < hold; i++)
            {
                session.Tick(new FieldInput(button, x, z));
            }
            session.Tick();
            session.Tick();
        }
    }
}
