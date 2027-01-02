using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeRockTossTests
{
    public static void Run()
    {
        VerifyTimeline(1);
        VerifyTimeline(3);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            Ff7BattleExplosionMesh mesh = Ff7PcExecutableData.LoadBattleRockToss(installation);
            Check(mesh.Vertices[0] == new Vector3(0, -312, -27) && mesh.Faces[0].A is { Index: 11, U: 61, V: 126 } && mesh.Clut == 0x7808, "Rock Toss selected a different mesh or texture page.");
            NativeSceneEffectTests.CheckInstalled(installation, 0x92, 355, 20, Age, [(48, 0x1AF)], sourcePan: true, sourceSlot: 5);
            NativeSceneEffectTests.CheckInstalled(installation, 0x92, 355, 20, Age, [(193, 0x1AF)], sourcePan: true);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryRockTossController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets)
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767)
        {
            JointPoint = (actor, index) => (actor, index) switch
            {
                (4, 15) => new(-1100, -680, 1100),
                (0, 10) => new(425, -825, -721),
                (1, 10) => new(-320, -960, -1350),
                _ => throw new InvalidOperationException()
            }
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleRockToss(new(), 4, targets, context.NextCrt, owner: 7);
        Check(random == 40 && state.RockToss!.Fragments[0].Velocity == new Ff7BattleParticlePoint(173, -88, 567), "Rock Toss changed its initial velocity table.");
        int count = BitOperations.PopCount(targets);
        int end = count == 1 ? 29 : 33;
        int hits = 0;
        int flights = 0;
        int fragments = 0;
        for (int tick = 0; tick <= end; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < end), $"Rock Toss changed its owner lifetime on pass {tick}.");
            int mask = tick == 20 ? 1 : tick == 24 && count == 2 ? 2 : 0;
            Check(state.ImpactTargets == mask, $"Rock Toss changed its contact order on pass {tick}.");
            Check(mask == 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ Sound: 20, Actor: var slot }] && slot == mask - 1, $"Rock Toss changed the actor sound on pass {tick}.");
            Ff7BattlePrimaryRockTossDraw[] batch = state.Draws.Cast<Ff7BattlePrimaryRockTossDraw>().ToArray();
            flights += batch.Count(draw => draw.Resource == 0);
            fragments += batch.Count(draw => draw.Resource == 1);
            hits += batch.Count(draw => draw.Resource == 4);
            if (tick == 10)
            {
                Ff7BattlePrimaryRockTossDraw stone = batch.Single(draw => draw.Resource == 0 && draw.Frame == 10);
                Check(stone.Position == new Ff7BattleBraverPoint(-340, -2749, 190) && stone.Basis?.Up == new Ff7BattleBraverPoint(0, -979, -2365), $"Rock Toss changed its arc {stone}.");
            }
            if (tick == 20)
            {
                Ff7BattlePrimaryRockTossDraw split = batch.Single(draw => draw.Resource == 1);
                Check(split.Position == new Ff7BattleBraverPoint(420, -820, -720) && split.Fragments.All(part => part.Offset == default), "Rock Toss lost the truncated endpoint or advanced its fragments before drawing.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 21)
            {
                Check(batch.First(draw => draw.Resource == 4).Position == new Ff7BattleBraverPoint(416, -771, -427), "Rock Toss changed the impact velocity.");
            }
            if (tick == 27 && count == 1)
            {
                Ff7BattlePrimaryRockTossDraw split = batch.Single(draw => draw.Resource == 1);
                Check(split.Fragments[0].Offset == new Ff7BattleParticlePoint(1211, -616, 3969) && split.Fragments[^1].Offset == new Ff7BattleParticlePoint(-1204, 1939, 3521), "Rock Toss changed its final fragment offsets.");
            }
        }
        Check(state.RockToss is null && random == 40 + 20 * count && hits == 88 * count && flights == 20 * count && fragments == 8 * count, $"Rock Toss consumed {random} draws with {hits} sprites, {flights} model and {fragments} fragment draws.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
