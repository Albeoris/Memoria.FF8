using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void TestFieldMapManifest()
    {
        FieldMapManifest maps = FieldMapManifest.Parse(
            "map,360,360,1,1,0,US,0,5,JP,5,1,ES,6,1,FR,7,1,GR,8,1,IT,9,1,UK,10,0"u8,
            "mapName,count,overlayIndex,spriteIndex,offset\rmap,3,0,-1,-5,1,-2,31,1,0,-11\rmap,-1,0,0,7"u8,
            "map,1,3,-23"u8);

        FieldCamera camera = new(320, 224, 256, 0, 0, 0, 0, 0, 0, 0, Matrix4x4.Identity);
        FieldSprite tile = new(0, 0, 0, 42, FieldBlend.Normal, 0, 0);
        FieldOverlay layer = new(0, 2, 16, 16, 0, 0, 3, 0, 0, 0, [tile]);
        FieldBackground scene = new(0, 0, 0, 2, [camera], [layer, layer], [], []);
        FieldTitleLayout layout = maps.Titles["map"];
        Require(!layout.Ranges.ContainsKey("UK"), "UK uses the base title when not separately supplied");
        FieldBackground localized = layout.Replace(scene, scene, layout.Ranges["JP"]);
        FieldBackground result = maps.ApplyDepth("map", localized);
        Require(result.Overlays[0].Depth == 65534 && result.Overlays[0].Origin.Depth == 65534 && result.Overlays[0].Sprites[0].AtlasIndex == 0, "relative overlay depth and unmodified tile");
        Require(result.Overlays[1].Depth == 31 && result.Overlays[1].Origin.Depth == 31 && result.Overlays[1].Sprites[0] is { Depth: 31, AtlasIndex: 5 }, "absolute overlay depth and relative tile depth");
        Require(scene.Overlays[1].Sprites[0] == tile && maps.ApplyDepth("map", localized, (1, 0)).Overlays[1].Sprites[0].Depth == 42, "original scene ownership and tile exclusion");
        Require(maps.MoveDepth("map", 0, 31) == 7 && maps.MoveDepth("map", 1, 31) == 31 && maps.SpriteDepth("map", 3) == -23, "layer motion and independent SPS slot offsets");
        Expect<InvalidDataException>(() => FieldMapManifest.Parse([], "map,1,2,-1"u8, []));
        Expect<InvalidDataException>(() => FieldMapManifest.Parse([], [], "map,2,0,3"u8));
        Expect<InvalidDataException>(() => layout.Replace(scene, scene, new FieldTitleRange(0, 2)));
    }

    private static void TestInstalledFieldMaps(string root)
    {
        int variants = 0;
        foreach (string language in new[] { "US", "JP", "FR", "GR", "IT", "ES", "UK" })
        {
            using Ff9Resources resources = new(root, language);
            TestInstalledCards(resources);
            TestInstalledManifests(resources);
            Require(resources.FieldMaps.Titles.Count == 40, "installed area titles");
            foreach ((string background, FieldTitleLayout layout) in resources.FieldMaps.Titles)
            {
                FieldBackground scene = resources.ReadFieldBackground(background);
                if (language == "US" || !layout.Ranges.TryGetValue(language, out FieldTitleRange range))
                {
                    Require(scene.Overlays.Sum(layer => layer.Sprites.Count) == layout.Ranges["US"].Count, "base area title");
                    continue;
                }
                int index = range.Start;
                for (int layer = layout.FirstOverlay; layer <= layout.LastOverlay; layer++)
                {
                    foreach (FieldSprite sprite in scene.Overlays[layer].Sprites)
                    {
                        Require(sprite.AtlasIndex == index++, "localized area title sprite order");
                    }
                }
                Require(index == range.Start + range.Count, "localized area title cell range");
                variants++;
            }

            if (language is "JP" or "FR")
            {
                FieldOverlay layer = resources.LoadField(1000).Background!.Overlays[12];
                Require(layer.Sprites[12].Depth == (language == "JP" ? 0 : -4080), "localized tile correction predicate");
            }
            if (language != "US")
            {
                continue;
            }

            TestInstalledBearings(resources);
            TestInstalledSprites(resources);
            Require(resources.LoadField(53).MoveDepth(29, 173, 100) == 73 && resources.LoadField(1610).MoveDepth(6, 123, 100) == 123, "field overlay move offsets");
            FieldResources absolute = resources.LoadField(2351);
            Require(absolute.MoveDepth(3, 0, 7) == 3000 && absolute.MoveDepth(17, 15, -16) == 3000 && absolute.MoveDepth(2, 15, -16) == 65535 && absolute.MoveDepth(18, 12, 9) == 21, "absolute depth predicate and relative wrapping");
            Require(resources.LoadField(308).SpriteDepth(0) == -1867 && resources.LoadField(253).SpriteDepth(1) == 100, "field SPS offsets");
            foreach (int field in new[] { 155, 1216, 1808 })
            {
                FieldResources scene = resources.LoadField(field);
                Require(scene.SpriteDepth(8) == 700 && scene.SpriteDepth(9) != 700, "SPS slot predicate");
            }
            foreach ((int field, int first, int second) in new[] { (2901, 644, 736), (2913, 646, 737), (2925, 990, 988) })
            {
                FieldResources scene = resources.LoadField(field);
                Require(scene.SpriteColorDivisor(first, 0) == 255 && scene.SpriteColorDivisor(second, 128) == 255 && scene.SpriteColorDivisor(second, -1) == 127 && scene.SpriteColorDivisor(first + 1, 128) == 127, "SPS color normalization predicates");
            }
        }
        Require(variants == 201, "localized BGS coverage");
    }

    private static void TestInstalledBearings(Ff9Resources resources)
    {
        Ff9Session session = Ff9Session.NewGame(resources);
        EventObject actor = session.Machine.Find(0)!;
        IEventHost host = session;
        Require(host.Evaluate(actor, 102, [-100, -1024]) == 4 && host.Evaluate(actor, 102, [51, -1024]) == -3, "positive and negative table rounding before the four-bit shift");
        Require(host.Evaluate(actor, 102, [0, 0]) == 0 && host.Evaluate(actor, 102, [0, 1024]) == -128 && host.Evaluate(actor, 102, [1024, 1024]) == -96, "signed octant boundaries");
        Require(host.Evaluate(actor, 93, [-100, -1024]) == 4, "absolute position bearing");

        byte[] entry = [0, 1, 0, 0, 4, 0, 0x55, 0, 32, 0x25, 0x23, 0, 0x9c, 0xff, 0, 0xfc, 4];
        byte[] code = [(byte)'E', (byte)'V', 2, 1, .. new byte[124], 8, 0, (byte)entry.Length, 0, 0, 0, 0, 0, .. entry];
        EventMachine machine = new(EventProgram.Parse(code), session, new byte[2048]);
        machine.Tick();
        FieldActor walker = session.State.Actors[0];
        Require(walker.Direction == 4 && walker.Position == new Vector3(-3, 0, -30), "scripted movement uses the installed bearing table");
    }
}
