using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFlyingSickleTests
{
    public static void Run()
    {
        CheckSequence(false);
        CheckSequence(true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Flying Sickle. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        CheckLaunchPage(installation);
        NativeSceneEffectTests.CheckInstalled(installation, 0x22, 131, 17, Age, [(97, 0x1FC), (437, 0x1FC), (673, 0x1FC)], sourcePan: true);
    }

    private static void CheckLaunchPage(Ff7Installation installation)
    {
        const string directory = "ff7/data/battle/special/kama/";
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        PcTexture texture = archive.ReadTexture(archive.Find(directory + "kama03.tex").Single());
        IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> frames = BattleBillboard.Read(archive.ReadEntry(archive.Find(directory + "hassya.s").Single()));
        Check(texture is { Width: 256, Height: 256, BytesPerPixel: 1 } && texture.Palettes.All(palette => palette[0] == 0) && frames.Count == 8, "Unexpected Flying Sickle launch page.");
        Check(texture.Pixels.Span[..32768].ContainsAnyExcept((byte)0), "Flying Sickle lost its upper texture region.");
        foreach (IReadOnlyList<BattleBillboardQuad> frame in frames)
        {
            BattleBillboardQuad quad = frame.Single();
            Check(quad is { V: >= 128, Width: > 0, Height: > 0, TexturePage: 0x2D }, "Flying Sickle launch no longer references the lower page.");
            for (int row = quad.V; row < quad.V + quad.Height; row++)
            {
                Check(!texture.Pixels.Span.Slice(row * texture.Width + quad.U, quad.Width).ContainsAnyExcept((byte)0), "Flying Sickle launch has visible texels.");
            }
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryFlyingSickleController>().SingleOrDefault()?.Age - 1;

    private static void CheckSequence(bool group)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(selector == 0, "Flying Sickle lost its joint selector.");
            return slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);
        }
        Vector3 Point(int slot, int bone, Vector3 offset)
        {
            Check(slot < 2 && bone == 17 && offset == Vector3.Zero, "Flying Sickle lost the primary target selector or current actor joint.");
            return Joint(slot, 0);
        }
        Ff7BattlePrimaryContext context = new(Point, _ => default, _ => 999, random.NextCrt, JointPoint: Joint, JointSelector: (slot, selector) => slot == 0 && selector == 0 ? 17 : 18);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleFlyingSickle(new(), 4, group ? (ushort)3 : (ushort)1, owner: 8);
        int draws = 0;
        int last = group ? 43 : 39;
        for (int tick = 0; tick <= last; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            draws += state.Draws.Count;
            int expected = tick == 17 ? 1 : group && tick == 21 ? 2 : 0;
            Check(state.HasOwner(8) == (tick < last) && state.ImpactTargets == expected, $"Flying Sickle changed owner or contact timing at {tick}.");
            Check(expected == 0 ? state.Hitmarks.Count == 0 : state.Hitmarks.Single() is { Target: 0, Style: 9 }, $"Flying Sickle changed the hitmark at {tick}.");
            if (!group && tick <= 34)
            {
                Ff7BattlePrimaryFlyingSickleModelDraw model = state.Draws.OfType<Ff7BattlePrimaryFlyingSickleModelDraw>().Single();
                if (tick == 0)
                {
                    Check(model.Position is { X: 90, Y: -575, Z: 312 } && model.Basis.Up is { X: 3166, Y: 774, Z: 2479 }, $"Flying Sickle changed its launch or rotation. {model}");
                    Check(state.Draws.OfType<Ff7BattlePrimaryFlyingSickleSpriteDraw>().Single() is { Launch: true, Position: { X: -259, Y: -1133, Z: 634 } }, "Flying Sickle changed the muzzle position.");
                }
                if (tick == 16)
                {
                    Check(state.Draws.OfType<Ff7BattlePrimaryFlyingSickleSpriteDraw>().Count() == 6, "Flying Sickle lost overlapping hit sprites.");
                    state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                }
                if (tick == 17)
                {
                    Check(model.Position is { X: 1925, Y: -706, Z: -1991 } && model.Basis.Right is { X: -2524, Y: 0, Z: 3225 }, $"Flying Sickle changed its contact position or orientation. {model}");
                }
                if (tick == 34)
                {
                    Check(model.Position is { X: 66, Y: -315, Z: 263 }, $"Flying Sickle changed its final return. {model.Position}");
                }
            }
        }
        Check(!state.HasCallbacks && draws == (group ? 158 : 79) && (group || random.Capture().CrtSeed == 0x491C86CD), "Flying Sickle changed the native packet or random count.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
